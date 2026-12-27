using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace WClean.Core;

public sealed class CleanArea
{
    public string Id = "", Group = "", Name = "", Desc = "";
    public bool Default, Undoable;
    /// <summary>Program som måste vara stängda.</summary>
    public string[] Blockers = Array.Empty<string>();
    public Func<IEnumerable<FileInfo>> Files = () => Enumerable.Empty<FileInfo>();
    public bool IsRecycleBin;
    public long Size;
    public int Count;
}

public static class Cleaner
{
    static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static string Roaming => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    static string Windows => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    static string Common => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

    static IEnumerable<string> BrowserCaches()
    {
        foreach (var b in new[] { @"Google\Chrome\User Data", @"Microsoft\Edge\User Data", @"BraveSoftware\Brave-Browser\User Data" })
        {
            var root = Path.Combine(Local, b);
            if (!Directory.Exists(root)) continue;
            foreach (var p in Directory.GetDirectories(root).Where(d => Path.GetFileName(d) == "Default" || Path.GetFileName(d).StartsWith("Profile ")))
                foreach (var c in new[] { @"Cache\Cache_Data", "Code Cache", "GPUCache" }) yield return Path.Combine(p, c);
        }
        var ff = Path.Combine(Local, @"Mozilla\Firefox\Profiles");
        if (Directory.Exists(ff)) foreach (var p in Directory.GetDirectories(ff)) yield return Path.Combine(p, "cache2");
    }

    public static List<CleanArea> Areas()
    {
        var day = TimeSpan.FromDays(1);
        IEnumerable<FileInfo> All(TimeSpan age, params string[] roots) => roots.SelectMany(r => Core.Files.Walk(r, age, DateTime.Now));
        const string safe = "Säkert att städa", own = "Kan vara dina egna filer";
        return new List<CleanArea>
        {
            new() { Id = "tmp", Group = safe, Name = "Temporära filer", Desc = "Rester från program, äldre än ett dygn.", Default = true, Files = () => All(day, Path.Combine(Local, "Temp"), Path.Combine(Windows, "Temp")) },
            new() { Id = "upd", Group = safe, Name = "Uppdateringsrester", Desc = "Hämtade uppdateringsfiler äldre än tio dagar. Windows hämtar igen vid behov.", Default = true, Files = () => All(TimeSpan.FromDays(10), Path.Combine(Windows, @"SoftwareDistribution\Download")) },
            new() { Id = "cache", Group = safe, Name = "Webbläsarnas cache", Desc = "Lösenord och kakor rörs aldrig. Webbläsaren måste vara stängd.", Default = true, Blockers = new[] { "chrome", "msedge", "brave", "firefox" }, Files = () => All(TimeSpan.Zero, BrowserCaches().ToArray()) },
            new() { Id = "err", Group = safe, Name = "Felrapporter", Desc = "Gamla rapporter om program som kraschat.", Default = true, Files = () => All(day, Path.Combine(Local, "CrashDumps"), Path.Combine(Local, @"Microsoft\Windows\WER"), Path.Combine(Common, @"Microsoft\Windows\WER")) },
            new() { Id = "bin", Group = own, Name = "Papperskorgen", Desc = "Töms för gott.", IsRecycleBin = true },
            new() { Id = "dl", Group = own, Name = "Hämtade filer äldre än sex månader", Desc = "Flyttas till papperskorgen, så du kan ta tillbaka dem.", Undoable = true, Files = OldDownloads }
        };
    }

    static IEnumerable<FileInfo> OldDownloads()
    {
        var dir = Known.Downloads();
        return dir is null || !Directory.Exists(dir) ? Enumerable.Empty<FileInfo>()
            : new DirectoryInfo(dir).GetFiles().Where(f => f.Name != "desktop.ini" && DateTime.Now - Core.Files.Newest(f) > TimeSpan.FromDays(182));
    }

    public static void Measure(CleanArea a, CancellationToken ct)
    {
        a.Size = 0; a.Count = 0;
        if (a.IsRecycleBin)
        {
            var q = new QueryInfo { Size = Marshal.SizeOf(typeof(QueryInfo)) };
            if (SHQueryRecycleBin(null, ref q) == 0) { a.Size = q.Bytes; a.Count = (int)q.Items; }
            return;
        }
        foreach (var f in a.Files())
        {
            ct.ThrowIfCancellationRequested();
            try { a.Size += f.Length; a.Count++; } catch (IOException) { }
        }
    }

    public static string[] RunningBlockers(CleanArea a) => a.Blockers.Where(b =>
    {
        var ps = Process.GetProcessesByName(b);
        foreach (var p in ps) p.Dispose();
        return ps.Length > 0;
    }).ToArray();

    /// <summary>Städar området och ger antalet byte som togs bort. Filer som används hoppas över.</summary>
    public static (long bytes, int skipped) Clean(CleanArea a, CancellationToken ct)
    {
        if (RunningBlockers(a).Length > 0) return (0, a.Count);
        if (a.IsRecycleBin)
        {
            Measure(a, ct);
            if (a.Count == 0) return (0, 0);
            return SHEmptyRecycleBin(IntPtr.Zero, null, 7) == 0 ? (a.Size, 0) : (0, a.Count);
        }
        long bytes = 0; var skipped = 0;
        foreach (var f in a.Files().ToList())
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var len = f.Length;
                if (a.Undoable)
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(f.FullName, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                else
                {
                    if (f.IsReadOnly) f.IsReadOnly = false;
                    f.Delete();
                }
                bytes += len;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { ct.ThrowIfCancellationRequested(); skipped++; }
        }
        return (bytes, skipped);
    }

    [StructLayout(LayoutKind.Sequential)] struct QueryInfo { public int Size; public long Bytes, Items; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBin(string? root, ref QueryInfo q);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBin(IntPtr hwnd, string? root, uint flags);
}

public static class Known
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
    public static string? Downloads()
    {
        var hr = SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out var p);
        try { return hr == 0 ? Marshal.PtrToStringUni(p) : null; } finally { Marshal.FreeCoTaskMem(p); }
    }
}
