using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WClean.Core;
using static WClean.Ui.H;

namespace WClean.Ui;

sealed class HomeView : View
{
    List<ProcGroup> procs = new();
    bool wrongUser;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(3) };
    readonly Grid bar = new() { Height = 104 };
    readonly TextBlock free = new() { Foreground = Brushes.White, FontSize = 15, FontWeight = FontWeights.SemiBold };
    readonly WrapPanel key = new();
    bool sampling;

    public HomeView(MainWindow m) : base(m) => timer.Tick += async (_, _) => { if (M.IsActive) await Sample(); };
    public override string Label => "Prestanda";
    public override void Hidden() => timer.Stop();

    public override async Task Load()
    {
        wrongUser = await Task.Run(Health.WrongUser);
        await Sample();
        timer.Start();
    }

    async Task Sample()
    {
        if (sampling) return;
        sampling = true;
        try { procs = await Task.Run(() => Core.Perf.Sample(1000, default)); DrawBar(); }
        finally { sampling = false; }
    }

    void DrawBar()
    {
        double damp = 0, own = 0, sys = 0;
        foreach (var p in procs)
            if (p.System) sys += p.Cpu; else if (Core.Perf.Damps(M.Settings, p.Key)) damp += p.Cpu; else own += p.Cpu;
        var rest = Math.Max(0, 100 - damp - own - sys);
        bar.Children.Clear(); bar.ColumnDefinitions.Clear();
        var parts = new[] { (own, "#FFFFFF", "Dina program"), (damp, "#FF7A4D", "Program att dämpa"), (sys, "#6FA3A3", "Windows"), (rest, "#0F5A5F", "") };
        key.Children.Clear();
        foreach (var (v, c, name) in parts)
        {
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(v, .4), GridUnitType.Star) });
            var b = new Border { Background = Hex(c), CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 0, 3, 0) };
            Grid.SetColumn(b, bar.ColumnDefinitions.Count - 1);
            bar.Children.Add(b);
            if (name.Length == 0) continue;
            var dot = new Border { Width = 13, Height = 13, CornerRadius = new CornerRadius(4), Background = Hex(c), Margin = new Thickness(0, 0, 8, 0) };
            var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 24, 0) };
            item.Children.Add(dot); item.Children.Add(new TextBlock { Text = $"{name} {v:0} %", Foreground = Brushes.White, FontSize = 14 });
            key.Children.Add(item);
        }
        free.Text = $"{rest:0} % ledigt";
        AutomationProperties.SetName(bar, string.Join(", ", parts.Select(p => $"{(p.Item3.Length > 0 ? p.Item3 : "Ledigt")} {p.Item1:0} %")));
    }

    public override UIElement Build()
    {
        if (procs.Count > 0) timer.Start();
        foreach (var e in new FrameworkElement[] { bar, free, key }) (e.Parent as Panel)?.Children.Remove(e);
        var on = M.Perf.Active;
        TextBlock White(string s, double size, bool bold) { var t = Text(s, size, "Bg", bold); t.Foreground = bold ? Brushes.White : Hex("#D5F0EC"); return t; }
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition()); top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var h1 = White(on ? "Prestandaläget är på" : "Ge kraften till det du gör", 38, true); h1.LineHeight = 42;
        top.Children.Add(Stack(h1, White(on ? "De valda programmen är dämpade och energiläget är höjt. Allt återställs när du stänger av läget eller stänger wClean." : "Prestandaläget dämpar de program du väljer och höjer energiläget tills du stänger av det.", 15, false).At(0, 10)));
        var act = Btn(on ? "Stäng av läget" : "Slå på prestandaläget", Toggle, "Accent").At(28); act.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetColumn(act, 1); top.Children.Add(act);
        var line = new DockPanel().At(0, 26, 0, 9); DockPanel.SetDock(free, Dock.Right); line.Children.Add(free); line.Children.Add(new TextBlock { Text = "Så används processorn just nu", Foreground = Brushes.White, FontSize = 15 });
        var hero = new Border { Background = Hex("#063B3F"), Padding = new Thickness(44, 34, 44, 34), Child = Stack(top, line, bar, key) };

        var list = Stack(Text("Program i bakgrunden", 21, "Ink", true), Text(on ? "Stäng av prestandaläget om du vill ändra valen." : "Välj vilka som ska dämpas i prestandaläget. De fortsätter att köra, men får vänta på programmet du använder.", 14, "Mut").At(0, 4, 0, 12));
        if (procs.Count == 0) list.Children.Add(Text("Mäter.", 15, "Mut"));
        foreach (var p in procs.Where(p => !p.System).OrderByDescending(p => Core.Perf.Damps(M.Settings, p.Key)).ThenByDescending(p => p.Cpu).ThenByDescending(p => p.Memory).Take(12))
            list.Children.Add(Row(p.Name, $"{p.Cpu:0.0} % av processorn, {Fmt.Size(p.Memory)} minne", null,
                Switch("Dämpa " + p.Name, Core.Perf.Damps(M.Settings, p.Key), v => { M.Settings.Damp[p.Key] = v; M.SaveSettings(); DrawBar(); }, !on)));
        list.Children.Add(Row("Pausa aviseringar i läget", "Appar visar inga meddelanden medan prestandaläget är på.", null, Switch("Pausa aviseringar i läget", M.Settings.MuteToasts, v => { M.Settings.MuteToasts = v; M.SaveSettings(); }, !on)));
        list.Margin = new Thickness(44, 28, 44, 44); list.MaxWidth = 900;
        Border? warn = null;
        if (wrongUser)
        {
            warn = new Border { Padding = new Thickness(44, 12, 44, 12), Child = Text("wClean körs med ett annat konto än det du är inloggad på. Personliga inställningar ändras då för fel användare.", 15, "Warn", true) };
            warn.SetResourceReference(Border.BackgroundProperty, "Side");
        }
        return Stack(warn, hero, list);
    }

    async void Toggle()
    {
        if (M.Perf.Active)
        {
            if (await M.Work("Återställer", (_, _) => M.StopPerf())) M.Toast("Prestandaläget är av. Det som läget ändrade är återställt.");
            await Sample();
            return;
        }
        var names = procs.Where(p => !p.System && Core.Perf.Damps(M.Settings, p.Key)).Select(p => p.Name).Distinct().ToList();
        const string undo = "Återställs när läget stängs av";
        var items = new List<ReviewItem>();
        if (names.Count > 0) items.Add(new ReviewItem { Name = "Dämpa program", Change = string.Join(", ", names), Undo = undo });
        items.Add(new ReviewItem { Name = "Höj energiläget", Change = "Bästa prestanda. Ger mer värme och drar mer ström.", Undo = undo });
        if (M.Settings.MuteToasts) items.Add(new ReviewItem { Name = "Pausa aviseringar", Change = "Appar visar inga meddelanden.", Undo = undo });
        M.Review("Slå på prestandaläget?", "Det här ändras medan läget är på.", items, "Slå på", async () =>
        {
            var problems = new List<string>();
            var s = M.Settings;
            if (await M.Work("Slår på prestandaläget", (_, _) => (M.Perf, problems) = Core.Perf.Enable(M.Reg, k => Core.Perf.Damps(s, k), s.MuteToasts, st => { M.Perf = st; M.Store.Save("prestandalage", st); })))
                M.Toast(problems.Count > 0 ? "Prestandaläget är på. " + string.Join(" ", problems) : "Prestandaläget är på.");
            M.Show();
            await Sample();
        });
    }
}

/// <summary>Autostart, Finjustera och Förenkla fungerar likadant: välj, granska, gör, ångra.</summary>
sealed class SettingsView : View
{
    sealed class Item { public string Id = "", Group = "", Name = "", Desc = "", Value = "", After = ""; public bool On, Locked; public Func<bool, IEnumerable<RegWrite>> Set = _ => Array.Empty<RegWrite>(); }

    readonly string title, intro, empty; readonly bool count;
    readonly Func<List<Item>> read;
    List<Item>? items;
    readonly Dictionary<string, bool> pend = new();

    SettingsView(MainWindow m, string title, string intro, string empty, bool count, Func<List<Item>> read) : base(m) { this.title = title; this.intro = intro; this.empty = empty; this.count = count; this.read = read; }

    public static SettingsView Startup(MainWindow m) => new(m, "Autostart", "Program som startar med Windows gör uppstarten långsammare. De går fortfarande att öppna som vanligt.", "Inga program startar med Windows.", true, () =>
        Core.Startup.List(m.Reg).Select(i => new Item
        {
            Id = i.ApprovedPath + "|" + i.ApprovedName, Group = i.Keep ? "Behåll" : "Startar med Windows", Name = i.Name, Desc = i.Publisher.Length > 0 ? i.Publisher : i.Command,
            On = i.Enabled, Locked = i.Keep, Value = i.Keep ? "Skyddar datorn" : "", Set = on => new[] { Core.Startup.Toggle(i, on) }
        }).ToList());

    static SettingsView From(MainWindow m, string title, string intro, IReadOnlyList<Tweak> tweaks) => new(m, title, intro, "", false, () =>
        tweaks.Where(t => Tweaks.Available(t, m.Reg)).Select(t => new Item { Id = t.Id, Group = t.Group, Name = t.Name, Desc = t.Desc, After = t.After, On = t.IsOn(m.Reg), Set = on => t.Set(m.Reg, on) }).ToList());
    public static SettingsView Tune(MainWindow m) => From(m, "Finjustera", "Varaktiga val som gäller även när prestandaläget är av.", Tweaks.Tune);
    public static SettingsView Simplify(MainWindow m) => From(m, "Förenkla", "Ta bort det som stör och ställ in skrivbordet på ett ställe.", Tweaks.Simplify);

    public override string Label => title;
    public override string Badge => count && items?.Count(i => i.On && !i.Locked) is > 0 and var n ? n.ToString() : "";
    public override async Task Load() => items = await Task.Run(read);
    public override string Pending => pend.Count == 0 ? "" : pend.Count == 1 ? "En ändring väntar" : pend.Count + " ändringar väntar";
    public override void Clear() => pend.Clear();
    public void Refresh() { if (items is not null) items = read(); pend.Clear(); }

    public override UIElement Build()
    {
        var p = Page(title, intro);
        if (items is null) p.Children.Add(Text("Läser in.", 15, "Mut").At(0, 24));
        else if (items.Count == 0) p.Children.Add(Text(empty).At(0, 24));
        else
            foreach (var g in items.GroupBy(i => i.Group))
            {
                p.Children.Add(Head(g.Key));
                foreach (var i in g)
                {
                    var on = pend.TryGetValue(i.Id, out var w) ? w : i.On;
                    var val = Text(pend.ContainsKey(i.Id) ? "Väntar" : i.Value, 14, pend.ContainsKey(i.Id) ? "Warn" : "Ink", pend.ContainsKey(i.Id));
                    p.Children.Add(Row(i.Name, (i.Desc + " " + i.After).Trim(), val, i.Locked ? null : Switch(i.Name, on, v =>
                    {
                        if (v == i.On) pend.Remove(i.Id); else pend[i.Id] = v;
                        val.Text = v == i.On ? i.Value : "Väntar"; val.FontWeight = v == i.On ? FontWeights.Normal : FontWeights.Bold;
                        val.SetResourceReference(TextBlock.ForegroundProperty, v == i.On ? "Ink" : "Warn");
                        M.DrawFoot();
                    })));
                }
            }
        return p;
    }

    public override void Review()
    {
        var pick = items!.Where(i => pend.ContainsKey(i.Id)).Select(i => (i, on: pend[i.Id])).ToList();
        M.Review("Gör de här ändringarna?", "Nuvarande värden sparas först, så att du kan ångra i Historik.", pick.Select(x => new ReviewItem { Name = x.i.Name, Change = ((x.on ? "Av blir på. " : "På blir av. ") + x.i.After).Trim() }), "Gör ändringar", async () =>
        {
            List<RegChange> done = new();
            if (!await M.Work("Gör ändringar", (_, _) => done = RegEngine.Apply(M.Reg, pick.SelectMany(x => x.i.Set(x.on)).ToList()))) return;
            M.Log(new HistoryEntry { Title = pick.Count == 1 ? "En inställning ändrades" : pick.Count + " inställningar ändrades", Text = string.Join(". ", pick.Select(x => x.i.Name + ": " + (x.on ? "på" : "av"))), Reg = done });
            Refresh();
            M.Show();
            M.Toast(pick.Count == 1 ? "Ändringen är gjord." : pick.Count + " ändringar är gjorda.");
        });
    }
}

sealed class CleanView : View
{
    List<CleanArea>? areas;
    readonly HashSet<string> pick = new();
    public CleanView(MainWindow m) : base(m) { }
    public override string Label => "Städa";
    IEnumerable<CleanArea> Picked => areas?.Where(a => a.Count > 0 && pick.Contains(a.Id)) ?? Enumerable.Empty<CleanArea>();
    public override string Badge => areas?.Where(a => a.Default).Sum(a => a.Size) is > 1 << 20 and var n ? Fmt.Size(n) : "";
    public override string Pending => Picked.Any() ? Fmt.Size(Picked.Sum(a => a.Size)) + " valt att städa" : "";
    public override void Clear() => pick.Clear();

    public override async Task Load()
    {
        var first = areas is null;
        var a = Cleaner.Areas();
        await Task.Run(() => { foreach (var x in a) Cleaner.Measure(x, default); });
        areas = a;
        if (first) foreach (var x in a.Where(x => x.Default)) pick.Add(x.Id);
    }

    public override UIElement Build()
    {
        var p = Page("Städa", "Välj vad som ska bort. Dina egna filer är aldrig förvalda.");
        if (areas is null) { p.Children.Add(Text("Räknar filer.", 15, "Mut").At(0, 24)); return p; }
        foreach (var g in areas.GroupBy(a => a.Group))
        {
            p.Children.Add(Head(g.Key));
            foreach (var a in g)
                p.Children.Add(Row(a.Name, a.Desc, Text(a.Count == 0 ? "Tomt" : Fmt.Size(a.Size), 14), a.Count == 0 ? null : Switch(a.Name, pick.Contains(a.Id), v => { if (v) pick.Add(a.Id); else pick.Remove(a.Id); M.DrawFoot(); })));
        }
        p.Children.Add(Btn("Räkna igen", () => M.Reload(this)).At(0, 24)); ((Button)p.Children[p.Children.Count - 1]).HorizontalAlignment = HorizontalAlignment.Left;
        return p;
    }

    public override void Review()
    {
        var list = Picked.ToList();
        M.Review("Städa det här?", "Kontrollera listan. Det som är markerat går inte att ångra.", list.Select(a =>
        {
            var b = Cleaner.RunningBlockers(a).Length > 0;
            return new ReviewItem
            {
                Name = a.Name, Change = $"{Fmt.Size(a.Size)} i {a.Count} filer." + (a.Undoable ? " Utrymmet frigörs när papperskorgen töms." : "") + (b ? " Stäng webbläsaren först, annars hoppas den över." : ""),
                Undo = a.Undoable ? "Hamnar i papperskorgen" : "Går inte att ångra", Ok = a.Undoable
            };
        }), "Städa", async () =>
        {
            long freed = 0; var skipped = 0; var moved = 0L; var done = new List<string>();
            var ok = await M.Work("Städar", (p, ct) =>
            {
                foreach (var a in list)
                {
                    p.Step("Städar " + a.Name.ToLowerInvariant());
                    var (b, s) = Cleaner.Clean(a, ct);
                    if (a.Undoable) moved += b; else freed += b;
                    skipped += s;
                    if (b > 0) done.Add(a.Name);
                }
            });
            // Även en avbruten städning har tagit bort filer och ska synas i historiken.
            if (done.Count > 0) M.Log(new HistoryEntry { Title = "Städning, " + Fmt.Size(freed) + " frigjordes", Text = string.Join(", ", done), Note = moved > 0 ? "Hämtade filer finns i papperskorgen" : "Går inte att ångra" });
            if (ok) M.Toast($"{Fmt.Size(freed)} frigjordes." + (moved > 0 ? $" {Fmt.Size(moved)} flyttades till papperskorgen." : "") + (skipped > 0 ? $" {skipped} filer används och hoppades över." : ""));
            M.Reload(this);
        });
    }
}

sealed class UpdatesView : View
{
    List<AppUpdate>? apps; List<DriverUpdate>? drivers;
    string appNote = "Söker efter nya versioner.", driverNote = "Frågar Windows Update. Det kan ta en minut.";
    readonly HashSet<string> pick = new();
    public UpdatesView(MainWindow m) : base(m) { }
    public override string Label => "Uppdatera";
    public override string Badge => (apps?.Count ?? 0) + (drivers?.Count ?? 0) is > 0 and var n ? n.ToString() : "";
    List<AppUpdate> PickedApps => apps?.Where(a => pick.Contains("a" + a.Id)).ToList() ?? new();
    List<DriverUpdate> PickedDrivers => drivers?.Where(d => pick.Contains("d" + d.Id)).ToList() ?? new();
    public override string Pending => PickedApps.Count + PickedDrivers.Count is > 0 and var n ? n == 1 ? "En uppdatering vald" : n + " uppdateringar valda" : "";
    public override void Clear() => pick.Clear();

    public override async Task Load()
    {
        apps = null; drivers = null; pick.Clear();
        appNote = "Söker efter nya versioner."; driverNote = "Frågar Windows Update. Det kan ta en minut.";
        var d = Task.Run(Drivers.Find);
        try { apps = await Task.Run(() => Winget.Find(default)); appNote = apps is null ? "Windows pakethanterare winget saknas. Installera Appinstalleraren från Microsoft Store." : "Alla program som winget känner till är uppdaterade."; }
        catch (Exception e) when (e is InvalidOperationException or System.IO.IOException) { appNote = "Sökningen misslyckades. " + e.Message; }
        if (apps is not null) foreach (var a in apps.Where(a => a.Installable && !Major(a))) pick.Add("a" + a.Id);
        M.Redraw(this);
        try { drivers = await d; driverNote = "Windows Update har inga nyare drivrutiner till din dator."; }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or System.Management.ManagementException) { driverNote = "Windows Update svarade inte. " + e.Message; }
    }

    /// <summary>Ett nytt första versionstal kan ändra hur programmet fungerar, så det är aldrig förvalt.</summary>
    static bool Major(AppUpdate a) => a.From.TrimStart('<', '>', ' ').Split('.')[0] != a.To.Split('.')[0] && !Browser(a);
    static bool Browser(AppUpdate a) => new[] { "Google.Chrome", "Mozilla.Firefox", "Microsoft.Edge", "Brave.Brave" }.Any(b => a.Id.StartsWith(b, StringComparison.OrdinalIgnoreCase));

    public override UIElement Build()
    {
        var p = Page("Uppdatera", "Appar och drivrutiner som har en nyare version. Drivrutiner är aldrig förvalda, för en som fungerar behöver sällan bytas.");
        FrameworkElement Sw(string name, string id) => Switch(name, pick.Contains(id), v => { if (v) pick.Add(id); else pick.Remove(id); M.DrawFoot(); });
        p.Children.Add(Head("Program"));
        if (apps is null || apps.Count == 0) p.Children.Add(Text(appNote, 15, "Mut"));
        else foreach (var a in apps)
            p.Children.Add(Row(a.Name, $"{a.From} är installerad, {a.To} finns." + (Major(a) ? " Stor uppdatering, kontrollera tillägg och licens först." : ""), Text(a.Installable ? "" : "Uppdatera i programmet", 14), a.Installable ? Sw(a.Name, "a" + a.Id) : null));
        p.Children.Add(Head("Drivrutiner"));
        if (drivers is null || drivers.Count == 0) p.Children.Add(Text(driverNote, 15, "Mut"));
        else foreach (var d in drivers)
            p.Children.Add(Row(d.Title, (d.Installed.Length > 0 ? $"{d.Installed} är installerad. " : "") + $"Den nya är från {d.Date:yyyy-MM-dd}.", Text(Fmt.Size(d.Size), 14), Sw(d.Title, "d" + d.Id)));
        p.Children.Add(Text("Version på grafikkort och BIOS finns under Underhåll. De uppdateras hos tillverkaren.", 14, "Mut").At(0, 20));
        var again = Btn("Sök igen", () => M.Reload(this)).At(0, 14); again.HorizontalAlignment = HorizontalAlignment.Left;
        p.Children.Add(again);
        return p;
    }

    public override void Review()
    {
        List<AppUpdate> a = PickedApps; List<DriverUpdate> d = PickedDrivers;
        M.Review("Installera de här uppdateringarna?", "Spara ditt arbete och stäng programmen först." + (d.Count > 0 ? " En återställningspunkt skapas innan drivrutiner byts." : ""),
            a.Select(x => new ReviewItem { Name = x.Name, Change = $"{x.From} blir {x.To}", Undo = "Går inte att ångra", Ok = false })
             .Concat(d.Select(x => new ReviewItem { Name = x.Title, Change = $"Ny version från {x.Date:yyyy-MM-dd}", Undo = "Återställs i Enhetshanteraren eller med återställningspunkten" })), "Installera", async () =>
        {
            var done = new List<string>(); var failed = new List<string>(); var reboot = false;
            await M.Work("Installerar", (p, ct) =>
            {
                foreach (var x in a) { p.Step("Uppdaterar " + x.Name); (Winget.Install(x, ct) ? done : failed).Add(x.Name); }
                if (d.Count == 0) return;
                p.Step("Skapar en återställningspunkt");
                if (!Health.RestorePoint("wClean: före drivrutiner")) throw new InvalidOperationException("Drivrutinerna installerades inte, för Windows kunde inte skapa en återställningspunkt. Slå på Systemskydd för C: och försök igen.");
                ct.ThrowIfCancellationRequested();
                p.Step("Installerar drivrutiner. Går inte att avbryta nu");
                var (ok, rb) = Drivers.Install(d.Select(x => x.Id).ToList());
                reboot = rb;
                if (ok == d.Count) done.AddRange(d.Select(x => x.Title)); else failed.Add($"{d.Count - ok} av {d.Count} drivrutiner");
                if (ok > 0 && ok < d.Count) done.Add($"{ok} drivrutiner");
            });
            if (done.Count > 0) M.Log(new HistoryEntry { Title = done.Count == 1 ? "En uppdatering installerades" : done.Count + " uppdateringar installerades", Text = string.Join(", ", done), Note = "Ångras utanför wClean" });
            if (failed.Count > 0) M.Toast("Det här gick inte att uppdatera: " + string.Join(", ", failed) + ".");
            else if (done.Count > 0) M.Toast((done.Count == 1 ? "Uppdateringen är klar." : done.Count + " uppdateringar är klara.") + (reboot ? " Starta om datorn." : ""));
            M.Reload(this);
        });
    }
}

sealed class CareView : View
{
    List<(string name, string desc, string val, bool warn)>? health;
    readonly Dictionary<string, string> last = new();
    public CareView(MainWindow m) : base(m) { }
    public override string Label => "Underhåll";
    public override string Badge => health?.Count(h => h.warn) is > 0 and var n ? n.ToString() : "";
    public override async Task Load() => health = await Task.Run(Health.Read);

    public override UIElement Build()
    {
        var p = Page("Underhåll", "Håll datorn frisk med Windows egna verktyg.", Head("Kör när du vill"));
        void Tool(string name, string desc, string btn, string start, Func<Progress2, CancellationToken, string> run) =>
            p.Children.Add(Row(name, desc, Text(last.TryGetValue(name, out var l) ? l : "", 14), Btn(btn, async () =>
            {
                var msg = "";
                if (!await M.Work(start, (pr, ct) => { pr.Step(start); msg = run(pr, ct); })) return;
                last[name] = "Klart nyss"; M.Show(); M.Toast(msg);
            })));
        Tool("Optimera diskar", "Windows väljer rätt metod för SSD och mekanisk disk.", "Optimera", "Optimerar diskar", (pr, ct) => { Run.Must(Run.System32("defrag.exe"), "/C /O /U", ct, pr.Text); return "Diskarna är optimerade."; });
        Tool("Kontrollera systemfiler", "Reparerar skadade Windows-filer. Tar ofta 10 minuter eller mer.", "Kontrollera", "Kontrollerar systemfiler", (pr, ct) =>
        {
            var r = Run.Exe(Run.System32("sfc.exe"), "/scannow", ct, pr.Text, System.Text.Encoding.Unicode);
            return r.Code == 0 ? "Kontrollen är klar. Windows systemfiler är hela eller reparerade." : "Alla fel gick inte att reparera. Detaljer finns i C:\\Windows\\Logs\\CBS\\CBS.log.";
        });
        Tool("Rensa gamla Windows-delar", "Tar bort ersatta delar efter uppdateringar. Kan ta en stund.", "Rensa", "Rensar gamla Windows-delar", (pr, ct) => { Run.Must(Run.System32("dism.exe"), "/English /Online /Cleanup-Image /StartComponentCleanup", ct, pr.Text); return "Gamla Windows-delar är borttagna."; });
        p.Children.Add(Head("Datorns hälsa"));
        if (health is null) p.Children.Add(Text("Läser av datorn.", 15, "Mut"));
        else foreach (var (name, desc, val, warn) in health) p.Children.Add(Row(name, desc, Text(val, 14, warn ? "Warn" : "Ink", warn)));
        return p;
    }
}

sealed class HistoryView : View
{
    public HistoryView(MainWindow m) : base(m) { }
    public override string Label => "Historik";
    public override UIElement Build()
    {
        var p = Page("Historik", "Allt wClean har ändrat. Inställningar går att ångra när som helst.");
        if (M.History.Count == 0) p.Children.Add(Text("Inget är ändrat än. När du gör något i wClean syns det här.").At(0, 24));
        else p.Children.Add(Stack(M.History.Take(200).Select(e => (UIElement)Row(e.Title, $"{e.At:yyyy-MM-dd HH:mm}. {e.Text}", Text(e.Undone ? e.Note.Length > 0 ? e.Note : "Ångrad" : e.Note, 14, "Mut"), e.CanUndo ? Btn("Ångra", () => Undo(e)) : null)).ToArray()).At(0, 22));
        return p;
    }

    async void Undo(HistoryEntry e)
    {
        var skipped = 0;
        if (!await M.Work("Ångrar", (_, _) => skipped = RegEngine.Undo(M.Reg, e.Reg))) return;
        e.Undone = true;
        if (skipped > 0) e.Note = "Delvis ångrad";
        M.SaveHistory();
        M.RefreshSettings();
        M.Show();
        M.Toast(skipped > 0 ? $"{skipped} värden har ändrats av något annat sedan dess och lämnades som de är." : "Tidigare inställningar är tillbaka.");
    }
}
