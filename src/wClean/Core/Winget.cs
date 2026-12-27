using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading;

namespace WClean.Core;

public sealed class AppUpdate
{
    public string Name = "", Id = "", From = "", To = "", Source = "";
    public bool Installable => Id.Length > 0 && !Id.Contains('\u2026') && Id.All(c => char.IsLetterOrDigit(c) || "._-+".Contains(c));
}

public static class Winget
{
    /// <summary>
    /// Läser tabellen från winget. Rubrikerna är översatta, så kolumnerna hittas på plats:
    /// namn, id, version, tillgänglig och källa, i den ordningen.
    /// </summary>
    public static List<AppUpdate> Parse(string output)
    {
        var list = new List<AppUpdate>();
        var lines = output.Split('\n').Select(l => { var s = l.TrimEnd('\r'); return s.Substring(s.LastIndexOf('\r') + 1); }).ToArray();
        for (var i = 1; i < lines.Length; i++)
        {
            if (lines[i].Length < 20 || lines[i].Trim('-').Length > 0) continue;
            var h = lines[i - 1];
            var cols = Enumerable.Range(0, h.Length).Where(x => h[x] != ' ' && (x == 0 || h[x - 1] == ' ')).ToArray();
            if (cols.Length < 4) continue;
            for (var r = i + 1; r < lines.Length; r++)
            {
                var l = lines[r];
                if (l.Length <= cols[3]) break;
                // Sammanfattningar och namn med dubbelbreda tecken följer inte kolumnerna.
                if (cols.Skip(1).Take(3).Any(c => l[c] == ' ' || l[c - 1] != ' ')) continue;
                string Cell(int n) => l.Substring(cols[n], (n + 1 < cols.Length ? Math.Min(cols[n + 1], l.Length) : l.Length) - cols[n]).Trim();
                list.Add(new AppUpdate { Name = Cell(0), Id = Cell(1), From = Cell(2), To = Cell(3), Source = cols.Length > 4 && l.Length > cols[4] ? Cell(4) : "" });
            }
        }
        return list;
    }

    /// <summary>Null betyder att winget saknas.</summary>
    public static List<AppUpdate>? Find(CancellationToken ct)
    {
        try
        {
            var r = Run.Exe("winget", "upgrade --accept-source-agreements --disable-interactivity", ct, null, Encoding.UTF8);
            return Parse(r.Out);
        }
        catch (Win32Exception) { return null; }
    }

    public static bool Install(AppUpdate u, CancellationToken ct)
    {
        if (!u.Installable) return false;
        var src = u.Source.Length > 0 && u.Source.All(char.IsLetterOrDigit) ? " --source " + u.Source : "";
        return Run.Exe("winget", $"upgrade --id {u.Id} --exact{src} --silent --accept-package-agreements --accept-source-agreements --disable-interactivity", ct, null, Encoding.UTF8).Code == 0;
    }
}
