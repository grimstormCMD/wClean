using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography;
using System.Threading;

namespace WClean.Core;

public sealed class IsoInfo
{
    public string Path = "", Version = "", Arch = "", Language = "", Sha256 = "";
    public int ProIndex;
    public bool Signed;
    /// <summary>Byggnumret för 26H2, senaste versionen när wClean gjordes.</summary>
    public const int Latest = 26300;
    public int Build => int.TryParse(Version.Split('.').ElementAtOrDefault(2), out var b) ? b : 0;
}

public sealed class IsoOptions
{
    public List<Tweak> Tweaks = new();
    public bool RemoveApps;
    public bool Custom => Tweaks.Count > 0 || RemoveApps;
}

public sealed class Progress2
{
    readonly Action<string, int?> report;
    public Progress2(Action<string, int?> report) => this.report = report;
    string step = "";
    public void Step(string s) { step = s; report(s, null); }
    public void Text(string t) { if (Run.Percent(t) is { } p) report(step, p); }
    public void Pct(int p) => report(step, p);
}

public static class Iso
{
    /// <summary>Förinstallerade appar som kan utelämnas. Alla finns i Microsoft Store.</summary>
    static readonly string[] Extras = { "Microsoft.MicrosoftSolitaireCollection", "Microsoft.BingNews", "Clipchamp.Clipchamp", "Microsoft.MicrosoftOfficeHub" };
    static string Dism => Run.System32("dism.exe");

    internal static T Mounted<T>(string iso, Func<string, T> use)
    {
        // Avbryt gäller inte här, annars kan skivan bli kvar monterad.
        var had = Run.Ps($"(Get-DiskImage -ImagePath {Run.Q(iso)}).Attached")[0] == "True";
        var letter = Run.Ps($"$i=Get-DiskImage -ImagePath {Run.Q(iso)}; if(-not $i.Attached){{$i=Mount-DiskImage -ImagePath {Run.Q(iso)} -Access ReadOnly -PassThru}};" +
                            "for($n=0;$n -lt 40;$n++){$l=($i|Get-Volume).DriveLetter;if($l){break};Start-Sleep -Milliseconds 250};if(-not $l){throw 'ISO-filen fick ingen enhetsbokstav.'};$l")[0];
        try { return use(letter + @":\"); }
        finally { if (!had) Run.Ps($"Dismount-DiskImage -ImagePath {Run.Q(iso)} | Out-Null"); }
    }

    static string InstallImage(string root) =>
        new[] { "install.wim", "install.esd" }.Select(n => System.IO.Path.Combine(root, "sources", n)).FirstOrDefault(File.Exists)
        ?? throw new InvalidOperationException("Filen är inte en Windows-ISO. Den saknar sources\\install.wim.");

    public static IsoInfo Inspect(string iso, Progress2 p, CancellationToken ct)
    {
        p.Step("Kontrollerar ISO-filen");
        var info = Mounted(iso, root =>
        {
            var img = InstallImage(root);
            var sig = Run.Ps($"$s=Get-AuthenticodeSignature -LiteralPath {Run.Q(root + "setup.exe")};\"$($s.Status)|$($s.SignerCertificate.Subject)\"", ct)[0];
            var r = new IsoInfo { Path = iso, Signed = sig.StartsWith("Valid|") && sig.Contains("O=Microsoft Corporation") };
            foreach (var l in Run.Ps($"Get-WindowsImage -ImagePath {Run.Q(img)}|%{{$d=Get-WindowsImage -ImagePath {Run.Q(img)} -Index $_.ImageIndex;\"$($d.ImageIndex)`t$($d.EditionId)`t$($d.Version)`t$($d.Architecture)`t$($d.Languages -join ',')\"}}", ct))
            {
                var c = l.Split('\t');
                if (c.Length < 5 || c[1] != "Professional") continue;
                r.ProIndex = int.Parse(c[0]); r.Version = c[2]; r.Arch = c[3] == "9" ? "x64" : c[3] == "12" ? "Arm64" : c[3]; r.Language = c[4];
                break;
            }
            return r;
        });
        if (info.ProIndex == 0) throw new InvalidOperationException("ISO-filen innehåller inte Windows 11 Pro. Välj Windows 11 (multi-edition ISO) på Microsofts sida.");
        p.Step("Räknar ut kontrollsumman");
        info.Sha256 = Hash(iso, p, ct);
        return info;
    }

    static string Hash(string file, Progress2 p, CancellationToken ct)
    {
        using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
        using var h = SHA256.Create();
        var buf = new byte[1 << 20];
        long done = 0; var last = -1; int n;
        while ((n = s.Read(buf, 0, buf.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            h.TransformBlock(buf, 0, n, null, 0);
            done += n;
            var pc = (int)(done * 100 / s.Length);
            if (pc != last) p.Pct(last = pc);
        }
        h.TransformFinalBlock(buf, 0, 0);
        return BitConverter.ToString(h.Hash!).Replace("-", "");
    }

    /// <summary>Gör en ny ISO med bara Pro. Arbetsmappen skapas av wClean och tas bort efteråt.</summary>
    public static void Build(IsoInfo src, IsoOptions opt, string output, Progress2 p, CancellationToken ct)
    {
        output = System.IO.Path.GetFullPath(output);
        if (string.Equals(output, System.IO.Path.GetFullPath(src.Path), StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Välj ett annat namn än Microsofts ISO-fil.");
        var drive = new DriveInfo(System.IO.Path.GetPathRoot(output)!);
        var need = new FileInfo(src.Path).Length * (opt.Custom ? 5 : 2) + (1L << 30);
        if (drive.AvailableFreeSpace < need) throw new InvalidOperationException($"Det behövs ungefär {Fmt.Size(need)} ledigt på {drive.Name}.");
        var work = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(output)!, "wClean-arbete-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        var media = System.IO.Path.Combine(work, "media");
        Directory.CreateDirectory(media);
        try
        {
            var wim = System.IO.Path.Combine(media, "sources", "install.wim");
            Mounted(src.Path, root =>
            {
                p.Step("Kopierar installationsfiler");
                Copy(root, media, ct, "install.wim", "install.esd");
                p.Step("Plockar ut Windows 11 Pro");
                Run.Must(Dism, $"/English /Export-Image /SourceImageFile:\"{InstallImage(root)}\" /SourceIndex:{src.ProIndex} /DestinationImageFile:\"{wim}\" /Compress:max /CheckIntegrity", ct, p.Text);
                return 0;
            });
            // Utan den här filen väljer installationen utgåva efter en Home-nyckel som ligger i datorns BIOS.
            File.WriteAllText(System.IO.Path.Combine(media, "sources", "ei.cfg"), "[EditionID]\r\nProfessional\r\n[Channel]\r\nRetail\r\n[VL]\r\n0\r\n");
            if (opt.Custom) Customize(wim, System.IO.Path.Combine(work, "mount"), opt, p, ct);
            p.Step("Skriver ISO-filen");
            var part = output + ".del";
            try { Write(media, part, "WCLEAN_W11PRO", p, ct); if (File.Exists(output)) File.Delete(output); File.Move(part, output); }
            finally { File.Delete(part); }
        }
        finally { p.Step("Tar bort arbetsfiler"); DeleteWork(work); }
    }

    internal static void DeleteWork(string work)
    {
        // Filer och mappar från en ISO kan vara skrivskyddade.
        foreach (var f in new DirectoryInfo(work).EnumerateFileSystemInfos("*", SearchOption.AllDirectories)) f.Attributes = f is DirectoryInfo ? FileAttributes.Directory : FileAttributes.Normal;
        Directory.Delete(work, true);
    }

    internal static void Copy(string from, string to, CancellationToken ct, params string[] skip)
    {
        var r = Run.Exe(Run.System32("robocopy.exe"), $"\"{from.TrimEnd('\\')}\\.\" \"{to.TrimEnd('\\')}\\.\" /E /DCOPY:T /A-:RSH /R:2 /W:2 /NFL /NDL /NJH /NP" + (skip.Length > 0 ? " /XF " + string.Join(" ", skip) : ""), ct);
        if (r.Code >= 8) throw new IOException("Kopieringen misslyckades. " + r.Out.Trim());
    }

    static void Customize(string wim, string mount, IsoOptions opt, Progress2 p, CancellationToken ct)
    {
        Directory.CreateDirectory(mount);
        p.Step("Öppnar Windows-avbilden");
        var save = false;
        try
        {
            Run.Must(Dism, $"/English /Mount-Image /ImageFile:\"{wim}\" /Index:1 /MountDir:\"{mount}\"", ct, p.Text);
            if (opt.RemoveApps)
            {
                p.Step("Tar bort förinstallerade appar");
                Run.Ps($"Get-AppxProvisionedPackage -Path {Run.Q(mount)}|?{{@({string.Join(",", Extras.Select(Run.Q))}) -contains $_.DisplayName}}|%{{Remove-AppxProvisionedPackage -Path {Run.Q(mount)} -PackageName $_.PackageName|Out-Null}}", ct);
            }
            if (opt.Tweaks.Count > 0) { p.Step("Lägger in dina val"); OfflineTweaks(mount, opt.Tweaks); }
            ct.ThrowIfCancellationRequested();
            save = true;
        }
        finally
        {
            p.Step(save ? "Sparar Windows-avbilden" : "Stänger Windows-avbilden");
            // Körs utan avbrott, så att avbilden aldrig blir kvar öppen.
            var r = Run.Exe(Dism, $"/English /Unmount-Image /MountDir:\"{mount}\" " + (save ? "/Commit" : "/Discard"), default, p.Text);
            if (r.Code != 0) Run.Exe(Dism, $"/English /Unmount-Image /MountDir:\"{mount}\" /Discard");
            if (save && r.Code != 0) throw new InvalidOperationException("Dina val gick inte att spara i avbilden. " + r.Out.Trim());
        }
    }

    internal static void OfflineTweaks(string mount, IEnumerable<Tweak> tweaks)
    {
        var reg = Run.System32("reg.exe");
        var hives = new[] { ("wClean_User", System.IO.Path.Combine(mount, @"Users\Default\NTUSER.DAT")), ("wClean_Soft", System.IO.Path.Combine(mount, @"Windows\System32\config\SOFTWARE")) };
        var loaded = new List<string>();
        try
        {
            foreach (var (name, file) in hives) { Run.Must(reg, $"load HKLM\\{name} \"{file}\""); loaded.Add(name); }
            var r = new OfflineRegistry(new WinRegistry());
            foreach (var t in tweaks) RegEngine.Apply(r, t.Set(r, t.IsOn(new WinRegistry())));
        }
        finally
        {
            GC.Collect(); GC.WaitForPendingFinalizers();
            foreach (var name in loaded) Run.Must(reg, $"unload HKLM\\{name}");
        }
    }

    /// <summary>Bygger en startbar ISO med Windows inbyggda IMAPI, för både UEFI och äldre BIOS.</summary>
    internal static void Write(string folder, string output, string label, Progress2 p, CancellationToken ct)
    {
        dynamic New(string id) => Activator.CreateInstance(Type.GetTypeFromProgID(id, true)!)!;
        var streams = new List<IStream>();
        dynamic fsi = New("IMAPI2FS.MsftFileSystemImage");
        try
        {
            fsi.FileSystemsToCreate = 4; // UDF, klarar filer över 4 GB
            fsi.UDFRevision = 0x102;
            fsi.FreeMediaBlocks = 0;     // ingen gräns för storleken
            fsi.VolumeName = label;
            var boots = new List<object>();
            foreach (var (file, platform) in new[] { (@"boot\etfsboot.com", 0), (@"efi\microsoft\boot\efisys.bin", 0xEF) })
            {
                var path = System.IO.Path.Combine(folder, file);
                if (!File.Exists(path)) { if (platform == 0) continue; throw new InvalidOperationException("Startfilen för UEFI saknas i ISO-filen."); }
                SHCreateStreamOnFileEx(path, 0x20, 0, false, null, out var s);
                streams.Add(s);
                dynamic b = New("IMAPI2FS.BootOptions");
                b.AssignBootImage(s);
                b.PlatformId = platform;
                b.Emulation = 0;
                b.Manufacturer = "Microsoft";
                boots.Add(b);
            }
            fsi.BootImageOptionsArray = boots.ToArray();
            fsi.Root.AddTree(folder, false);
            dynamic result = fsi.CreateResultImage();
            var img = (IStream)result.ImageStream;
            var total = (long)(int)result.TotalBlocks * (int)result.BlockSize;
            var buf = new byte[1 << 20];
            var got = Marshal.AllocHGlobal(4);
            try
            {
                using var o = new FileStream(output, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
                long done = 0; var last = -1;
                while (done < total)
                {
                    ct.ThrowIfCancellationRequested();
                    img.Read(buf, buf.Length, got);
                    var n = Marshal.ReadInt32(got);
                    if (n == 0) break;
                    o.Write(buf, 0, n);
                    done += n;
                    var pc = (int)(done * 100 / total);
                    if (pc != last) p.Pct(last = pc);
                }
                if (done != total) throw new IOException("ISO-filen blev inte komplett.");
            }
            finally { Marshal.FreeHGlobal(got); Marshal.FinalReleaseComObject(img); }
        }
        finally
        {
            Marshal.FinalReleaseComObject(fsi);
            foreach (var s in streams) Marshal.ReleaseComObject(s);
            GC.Collect(); GC.WaitForPendingFinalizers();
        }
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateStreamOnFileEx(string file, uint mode, uint attrs, bool create, IStream? template, out IStream stream);
}

/// <summary>Riktar användarens och datorns inställningar till en Windows-avbild som inte är startad.</summary>
sealed class OfflineRegistry : IRegistry
{
    readonly IRegistry inner;
    public OfflineRegistry(IRegistry inner) => this.inner = inner;
    internal static string Map(string p) =>
        p.StartsWith(@"HKCU\", StringComparison.OrdinalIgnoreCase) ? @"HKLM\wClean_User\" + p.Substring(5) :
        p.StartsWith(@"HKLM\SOFTWARE\", StringComparison.OrdinalIgnoreCase) ? @"HKLM\wClean_Soft\" + p.Substring(14) :
        throw new ArgumentException("Går inte att lägga i en avbild: " + p);
    public RegValue? Get(string path, string name) => inner.Get(Map(path), name);
    public void Set(string path, string name, RegValue? value) => inner.Set(Map(path), name, value);
    public bool KeyExists(string path) => !path.Contains('\\') || path.Equals(@"HKLM\SOFTWARE", StringComparison.OrdinalIgnoreCase) || inner.KeyExists(Map(path));
    public void DeleteKeyIfEmpty(string path) => inner.DeleteKeyIfEmpty(Map(path));
    public IReadOnlyList<string> ValueNames(string path) => inner.ValueNames(Map(path));
}
