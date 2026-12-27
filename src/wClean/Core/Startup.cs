using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace WClean.Core;

public sealed class StartupItem
{
    public string Name = "", Command = "", Publisher = "", ApprovedPath = "", ApprovedName = "", File = "";
    public bool Enabled;
    public bool Keep;
}

/// <summary>Använder samma register som Aktivitetshanteraren. Själva startposten tas aldrig bort.</summary>
public static class Startup
{
    const string Cv = @"SOFTWARE\Microsoft\Windows\CurrentVersion";
    const string Approved = Cv + @"\Explorer\StartupApproved";

    // Jämn första byte betyder på, udda betyder av. Saknas värdet är programmet på.
    public static bool IsEnabled(RegValue? v) => v is null || v.Kind != "Binary" || v.Data.Length < 2 || (v.ToBytes()[0] & 1) == 0;

    public static RegValue State(bool on, DateTime utcNow)
    {
        var b = new byte[12];
        b[0] = (byte)(on ? 2 : 3);
        if (!on) BitConverter.GetBytes(utcNow.ToFileTimeUtc()).CopyTo(b, 4);
        return RegValue.Bytes(b);
    }

    public static string? ExePath(string command)
    {
        var c = Environment.ExpandEnvironmentVariables(command.Trim());
        if (c.StartsWith("\"")) { var e = c.IndexOf('"', 1); return e > 1 ? c.Substring(1, e - 1) : null; }
        var i = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return i > 0 ? c.Substring(0, i + 4) : null;
    }

    public static List<StartupItem> List(IRegistry reg)
    {
        var list = new List<StartupItem>();
        void Add(string name, string cmd, string approved, string approvedName)
        {
            var exe = ExePath(cmd);
            string pub = "", title = name;
            if (exe is not null && File.Exists(exe))
            {
                var v = FileVersionInfo.GetVersionInfo(exe);
                pub = v.CompanyName?.Trim() ?? "";
                if (!string.IsNullOrWhiteSpace(v.FileDescription)) title = v.FileDescription!.Trim();
            }
            list.Add(new StartupItem
            {
                Name = title, Command = cmd, File = exe ?? cmd, Publisher = pub, ApprovedPath = approved, ApprovedName = approvedName,
                Enabled = IsEnabled(reg.Get(approved, approvedName)),
                Keep = name.IndexOf("SecurityHealth", StringComparison.OrdinalIgnoreCase) >= 0
            });
        }
        foreach (var (run, ap) in new[]
        {
            (@"HKCU\" + Cv + @"\Run", @"HKCU\" + Approved + @"\Run"),
            (@"HKLM\" + Cv + @"\Run", @"HKLM\" + Approved + @"\Run"),
            (@"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", @"HKLM\" + Approved + @"\Run32")
        })
            foreach (var n in reg.ValueNames(run))
                if (n.Length > 0 && reg.Get(run, n)?.Data is { Length: > 0 } cmd) Add(n, cmd, ap, n);

        foreach (var (folder, hive) in new[] { (Environment.SpecialFolder.Startup, "HKCU"), (Environment.SpecialFolder.CommonStartup, "HKLM") })
        {
            var dir = Environment.GetFolderPath(folder);
            if (!Directory.Exists(dir)) continue;
            foreach (var f in Directory.GetFiles(dir).Where(f => !f.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase)))
                Add(Path.GetFileNameWithoutExtension(f), f, hive + "\\" + Approved + @"\StartupFolder", Path.GetFileName(f));
        }
        return list.OrderBy(i => i.Keep).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static RegWrite Toggle(StartupItem i, bool on) => new(i.ApprovedPath, i.ApprovedName, State(on, DateTime.UtcNow));
}
