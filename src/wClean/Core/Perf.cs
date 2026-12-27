using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Threading;

namespace WClean.Core;

public sealed class ProcGroup
{
    public string Key = "", Name = "", Path = "";
    public double Cpu;
    public long Memory;
    public bool System;
}

[DataContract]
public sealed class DampedProc
{
    [DataMember] public int Pid { get; set; }
    [DataMember] public long Started { get; set; }
    [DataMember] public string Priority { get; set; } = "";
}

/// <summary>Allt som behövs för att återställa, även om wClean avbryts medan läget är på.</summary>
[DataContract]
public sealed class PerfState
{
    [DataMember] public bool Active { get; set; }
    [DataMember] public List<DampedProc> Procs { get; set; } = new();
    [DataMember] public string Overlay { get; set; } = "";
    [DataMember] public List<RegChange> Reg { get; set; } = new();
}

public static class Perf
{
    static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "Idle", "System", "Registry", "Memory Compression", "Secure System", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "LsaIso", "svchost", "fontdrvhost",
        "dwm", "explorer", "sihost", "ctfmon", "taskhostw", "RuntimeBroker", "audiodg", "conhost", "dllhost", "MsMpEng", "NisSrv", "SecurityHealthService", "SecurityHealthSystray",
        "StartMenuExperienceHost", "ShellExperienceHost", "ShellHost", "SearchHost", "TextInputHost", "ApplicationFrameHost", "SystemSettings", "LogonUI", "Taskmgr", "WUDFHost", "wClean"
    };
    static readonly HashSet<string> DefaultDamp = new(StringComparer.OrdinalIgnoreCase)
    {
        "OneDrive", "ms-teams", "Teams", "Dropbox", "GoogleDriveFS", "CCXProcess", "Creative Cloud", "AdobeCollabSync", "AdobeIPCBroker", "EpicGamesLauncher",
        "steamwebhelper", "PhoneExperienceHost", "Widgets", "WidgetService", "MicrosoftEdgeUpdate", "GoogleUpdate", "OfficeClickToRun"
    };

    public static bool IsProtected(string name) => Protected.Contains(name);
    public static bool Damps(Settings s, string key) => s.Damp.TryGetValue(key, out var v) ? v : DefaultDamp.Contains(key);

    /// <summary>Mäter processortid mellan två tillfällen. Procent av hela processorn.</summary>
    public static List<ProcGroup> Sample(int ms, CancellationToken ct)
    {
        var a = Times();
        var sw = Stopwatch.StartNew();
        ct.WaitHandle.WaitOne(ms);
        ct.ThrowIfCancellationRequested();
        var total = sw.Elapsed.TotalMilliseconds * Environment.ProcessorCount;
        var groups = new Dictionary<string, ProcGroup>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
            using (p)
                try
                {
                    if (p.Id == 0) continue;
                    var key = p.ProcessName;
                    if (!groups.TryGetValue(key, out var g))
                        groups[key] = g = new ProcGroup { Key = key, Name = key, System = p.SessionId == 0 || IsProtected(key) };
                    g.Memory += p.PrivateMemorySize64;
                    if (g.Path.Length == 0 && !g.System) { var (name, path) = Describe(p); g.Path = path ?? ""; if (name is not null) g.Name = name; }
                    if (a.TryGetValue(p.Id, out var t0)) g.Cpu += Math.Max(0, (p.TotalProcessorTime - t0).TotalMilliseconds) / total * 100;
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
        return groups.Values.OrderByDescending(g => g.Cpu).ThenByDescending(g => g.Memory).ToList();
    }

    // Att läsa filinformation är dyrt, så varje programnamn slås bara upp en gång.
    static readonly Dictionary<string, (string? name, string? path)> Names = new(StringComparer.OrdinalIgnoreCase);
    static (string? name, string? path) Describe(Process p)
    {
        var key = p.ProcessName;
        if (!Names.TryGetValue(key, out var n)) Names[key] = n = ReadDescription(p);
        return n;
    }

    static (string? name, string? path) ReadDescription(Process p)
    {
        try { var m = p.MainModule; var d = m?.FileVersionInfo.FileDescription; return (string.IsNullOrWhiteSpace(d) ? null : d!.Trim(), m?.FileName); }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or System.IO.FileNotFoundException) { return (null, null); }
    }

    static Dictionary<int, TimeSpan> Times()
    {
        var d = new Dictionary<int, TimeSpan>();
        foreach (var p in Process.GetProcesses())
            using (p)
                try { d[p.Id] = p.TotalProcessorTime; } catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
        return d;
    }

    /// <summary>Slår på läget. save anropas innan varje slags ändring görs, så att ett avbrott går att återställa.</summary>
    public static (PerfState state, List<string> problems) Enable(IRegistry reg, Func<string, bool> damp, bool muteToasts, Action<PerfState> save)
    {
        var s = new PerfState { Active = true };
        var problems = new List<string>();
        foreach (var p in Process.GetProcesses())
            using (p)
                try
                {
                    if (p.Id == 0 || p.SessionId == 0 || IsProtected(p.ProcessName) || !damp(p.ProcessName)) continue;
                    s.Procs.Add(new DampedProc { Pid = p.Id, Started = p.StartTime.ToUniversalTime().Ticks, Priority = p.PriorityClass.ToString() });
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
        if (PowerGetEffectiveOverlayScheme(out var old) == 0) s.Overlay = old.ToString();
        var toast = new RegWrite(@"HKCU\Software\Microsoft\Windows\CurrentVersion\PushNotifications", "ToastEnabled", RegValue.DWord(0));
        if (muteToasts)
        {
            var before = reg.Get(toast.Path, toast.Name);
            if (before?.Data != "0") s.Reg.Add(new RegChange { Path = toast.Path, Name = toast.Name, Old = before, New = toast.Value });
        }
        save(s);

        foreach (var d in s.Procs)
            WithProc(d, p => { p.PriorityClass = ProcessPriorityClass.Idle; Throttle(p.Handle, true); });
        if (s.Overlay.Length == 0 || PowerSetActiveOverlayScheme(BestPerformance) != 0) problems.Add("Energiläget gick inte att höja på den här datorn.");
        if (s.Reg.Count > 0) reg.Set(toast.Path, toast.Name, toast.Value);
        return (s, problems);
    }

    public static void Disable(IRegistry reg, PerfState s)
    {
        foreach (var d in s.Procs)
            WithProc(d, p =>
            {
                Throttle(p.Handle, false);
                if (Enum.TryParse<ProcessPriorityClass>(d.Priority, out var c)) p.PriorityClass = c;
            });
        // Har användaren själv bytt energiläge under tiden får det valet stå kvar.
        if (Guid.TryParse(s.Overlay, out var o) && PowerGetEffectiveOverlayScheme(out var now) == 0 && now == BestPerformance) PowerSetActiveOverlayScheme(o);
        RegEngine.Undo(reg, s.Reg);
    }

    static void WithProc(DampedProc d, Action<Process> act)
    {
        try
        {
            using var p = Process.GetProcessById(d.Pid);
            // Samma nummer kan ha återanvänts av ett annat program.
            if (p.StartTime.ToUniversalTime().Ticks == d.Started) act(p);
        }
        catch (Exception e) when (e is ArgumentException or Win32Exception or InvalidOperationException) { }
    }

    static readonly Guid BestPerformance = new("ded574b5-45a0-4f42-8737-46345c09c238");
    [DllImport("powrprof.dll")] static extern uint PowerSetActiveOverlayScheme(Guid scheme);
    [DllImport("powrprof.dll")] static extern uint PowerGetEffectiveOverlayScheme(out Guid scheme);

    [StructLayout(LayoutKind.Sequential)] struct Throttling { public uint Version, Control, State; }
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetProcessInformation(IntPtr h, int cls, ref Throttling t, int size);
    static void Throttle(IntPtr h, bool eco)
    {
        // Control = 0 lämnar tillbaka beslutet till Windows.
        var t = new Throttling { Version = 1, Control = eco ? 1u : 0u, State = eco ? 1u : 0u };
        SetProcessInformation(h, 4, ref t, Marshal.SizeOf(typeof(Throttling)));
    }
}
