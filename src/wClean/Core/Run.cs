using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace WClean.Core;

public sealed class RunResult
{
    public int Code;
    public string Out = "";
    public string Err = "";
}

public static class Run
{
    public static string System32(string exe) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), exe);

    /// <summary>Kör ett program dolt. Avbryts körningen stoppas programmet.</summary>
    public static RunResult Exe(string file, string args, CancellationToken ct = default, Action<string>? onText = null, Encoding? enc = null)
    {
        var si = new ProcessStartInfo(file, args)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true
        };
        if (enc is not null) si.StandardOutputEncoding = si.StandardErrorEncoding = enc;
        using var p = new Process { StartInfo = si };
        p.Start();
        p.StandardInput.Close();
        var err = new StringBuilder();
        p.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (err) err.AppendLine(e.Data); };
        p.BeginErrorReadLine();
        using var stop = ct.Register(() => { try { p.Kill(); } catch (InvalidOperationException) { } catch (Win32Exception) { } });
        var all = new StringBuilder();
        var buf = new char[1024];
        int n;
        while ((n = p.StandardOutput.Read(buf, 0, buf.Length)) > 0)
        {
            var s = new string(buf, 0, n);
            all.Append(s);
            onText?.Invoke(s);
        }
        p.WaitForExit();
        ct.ThrowIfCancellationRequested();
        lock (err) return new RunResult { Code = p.ExitCode, Out = all.ToString(), Err = err.ToString() };
    }

    public static string Must(string file, string args, CancellationToken ct = default, Action<string>? onText = null)
    {
        var r = Exe(file, args, ct, onText);
        if (r.Code != 0 && r.Code != 3010) throw new InvalidOperationException($"{Path.GetFileName(file)} misslyckades (kod {r.Code}). {Tail(r.Err + r.Out)}");
        return r.Out;
    }

    static string Tail(string s) { s = s.Trim(); return s.Length > 400 ? s.Substring(s.Length - 400) : s; }

    /// <summary>Text i ett PowerShell-skript. Enkla citattecken dubblas, så att en sökväg aldrig kan bli kod.</summary>
    public static string Q(string s) => "'" + Regex.Replace(s, "['\u2018\u2019\u201a\u201b]", m => m.Value + m.Value) + "'";

    /// <summary>Kör PowerShell och ger raderna. Fel i skriptet blir ett undantag.</summary>
    public static List<string> Ps(string script, CancellationToken ct = default)
    {
        var full = "$ErrorActionPreference='Stop';$ProgressPreference='SilentlyContinue';[Console]::OutputEncoding=[Text.Encoding]::UTF8;" +
                   "try{" + script + "}catch{[Console]::Error.WriteLine($_.Exception.Message);exit 1}";
        var r = Exe(System32(@"WindowsPowerShell\v1.0\powershell.exe"),
            "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(full)), ct, null, Encoding.UTF8);
        if (r.Code != 0) throw new InvalidOperationException(Tail(r.Err));
        return r.Out.Split('\n').Select(l => l.Trim('\r', '\uFEFF')).Where(l => l.Length > 0).ToList();
    }

    static readonly Regex Pct = new(@"(\d{1,3})(?:[.,]\d+)?\s?%");
    /// <summary>Läser det senaste procenttalet ur text från DISM och liknande.</summary>
    public static int? Percent(string text)
    {
        var m = Pct.Matches(text);
        if (m.Count == 0) return null;
        var v = int.Parse(m[m.Count - 1].Groups[1].Value, CultureInfo.InvariantCulture);
        return v <= 100 ? v : null;
    }
}

public static class Fmt
{
    static readonly CultureInfo Sv = CultureInfo.GetCultureInfo("sv-SE");
    public static string Size(long b) =>
        b >= 1L << 30 ? (b / (double)(1L << 30)).ToString("0.0", Sv) + " GB" :
        b >= 1L << 20 ? (b / (double)(1L << 20)).ToString("0", Sv) + " MB" :
        b > 0 ? "under 1 MB" : "0 MB";
}
