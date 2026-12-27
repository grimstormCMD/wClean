using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
    readonly UniformGrid chip = new() { Rows = 10, Columns = 10, Width = 230, Height = 230 };
    readonly UniformGrid key = new() { Columns = 2, HorizontalAlignment = HorizontalAlignment.Left };
    bool sampling;

    public HomeView(MainWindow m) : base(m) => timer.Tick += async (_, _) => { if (M.IsActive) await Sample(); };
    public override string Label => "Prestanda";
    public override string Icon => "\uEC4A";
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
        try { procs = await Task.Run(() => { var l = Core.Perf.Sample(1000, default); foreach (var p in l) Icons.Of(p.Path); return l; }); DrawBar(); }
        finally { sampling = false; }
    }

    const string Own = "#FFFFFF", Sys = "#7F9FDB", Rest = "#24FFFFFF";

    /// <summary>Processorn som hundra rutor, en för varje procent.</summary>
    void DrawBar()
    {
        double damp = 0, own = 0, sys = 0;
        foreach (var p in procs)
            if (p.System) sys += p.Cpu; else if (Core.Perf.Damps(M.Settings, p.Key)) damp += p.Cpu; else own += p.Cpu;
        var rest = Math.Max(0, 100 - damp - own - sys);
        var parts = new[] { (v: own, color: Own, name: "Dina program"), (v: damp, color: Amber, name: "Går att dämpa"), (v: sys, color: Sys, name: "Windows"), (v: rest, color: Rest, name: "Ledigt") };
        if (chip.Children.Count == 0)
            for (var i = 0; i < 100; i++) chip.Children.Add(new Border { CornerRadius = new CornerRadius(4), Margin = new Thickness(2) });
        // Rutorna fylls nedifrån, så att de lediga blir kvar överst.
        double upTo = 0; var cell = 0;
        foreach (var (v, color, _) in parts)
        {
            upTo += v;
            var end = color == Rest ? 100 : Math.Min(100, (int)Math.Round(upTo));
            for (; cell < end; cell++) ((Border)chip.Children[(9 - cell / 10) * 10 + cell % 10]).Background = Hex(color);
        }
        key.Children.Clear();
        foreach (var (v, color, name) in parts)
        {
            var dot = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(4), Background = Hex(color), Margin = new Thickness(0, 0, 9, 0) };
            var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 18, 0) };
            item.Children.Add(dot);
            item.Children.Add(new TextBlock { Text = $"{v:0} %", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, Width = 42 });
            item.Children.Add(new TextBlock { Text = name, Foreground = Hex(Soft) });
            key.Children.Add(item);
        }
        AutomationProperties.SetName(chip, "Så används processorn just nu. " + string.Join(", ", parts.Select(p => $"{p.name} {p.v:0} %")));
    }
    const string Soft = "#D3DEF7";

    public override UIElement Build()
    {
        if (procs.Count > 0) timer.Start();
        foreach (var e in new FrameworkElement[] { chip, key }) (e.Parent as Panel)?.Children.Remove(e);
        DrawBar();
        var on = M.Perf.Active;
        TextBlock White(string s, double size, bool bold) { var t = Text(s, size, "Ink", bold); t.Foreground = bold ? Brushes.White : Hex(Soft); return t; }
        var h1 = White(on ? "Prestandaläget är på" : "Ge kraften till det du gör", 34, true); h1.FontFamily = Display; h1.LineHeight = 40;
        var act = Btn(on ? "Stäng av läget" : "Slå på prestandaläget", Toggle, "Accent").At(0, 22, 0, 18); act.HorizontalAlignment = HorizontalAlignment.Left;
        var left = Stack(h1, White(on ? "De valda programmen är dämpade och energiläget är höjt. Allt återställs när du stänger av läget eller stänger wClean." : "Prestandaläget dämpar de program du väljer och höjer energiläget tills du stänger av det.", 15, false).At(0, 10), act, key);
        left.VerticalAlignment = VerticalAlignment.Center;
        var right = Stack(chip, White("Processorn just nu, en ruta är 1 %", 12, false).At(2, 8)).At(36); right.VerticalAlignment = VerticalAlignment.Center;
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition()); top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(right, 1); top.Children.Add(left); top.Children.Add(right);
        var hero = new Border { Padding = new Thickness(32, 28, 30, 24), CornerRadius = new CornerRadius(18), Child = top };
        hero.SetResourceReference(Border.BackgroundProperty, on ? "HeroOn" : "Hero");

        var rows = procs.Where(p => !p.System).OrderByDescending(p => Core.Perf.Damps(M.Settings, p.Key)).ThenByDescending(p => p.Cpu).ThenByDescending(p => p.Memory).Take(12).Select(p =>
            (UIElement)Row(p.Name, $"{Fmt.Size(p.Memory)} minne", Meter($"{p.Cpu:0.0} %", p.Cpu),
                Switch("Dämpa " + p.Name, Core.Perf.Damps(M.Settings, p.Key), v => { M.Settings.Damp[p.Key] = v; M.SaveSettings(); DrawBar(); }, !on), AppTile(p.Name, p.Path))).ToList();
        var list = Stack(Head("Program att dämpa").At(2, 28, 0, 2), Text(on ? "Stäng av prestandaläget om du vill ändra valen." : "De du slår på fortsätter att köra i prestandaläget, men får vänta på programmet du använder.", 14, "Mut").At(2, 0, 0, 12),
            rows.Count == 0 ? Empty("\uE9D9", "Mäter vilka program som använder processorn.") : Card(rows),
            Head("Medan läget är på"),
            Card(Row("Pausa aviseringar", "Appar visar inga meddelanden.", null, Switch("Pausa aviseringar", M.Settings.MuteToasts, v => { M.Settings.MuteToasts = v; M.SaveSettings(); }, !on), Tile("\uE7ED"))));
        Border? warn = null;
        if (wrongUser)
        {
            warn = Card(Row("wClean körs med ett annat konto", "Du är inloggad med ett annat konto. Personliga inställningar ändras då för fel användare.", null, null, Tile("\uE7BA", true))).At(0, 0, 0, 14);
        }
        var page = Stack(warn, hero, list);
        page.Margin = new Thickness(24, 20, 24, 40); page.MaxWidth = 940;
        return page;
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
    sealed class Item { public string Id = "", Group = "", Name = "", Desc = "", Value = "", After = "", File = ""; public bool On, Locked; public Func<bool, IEnumerable<RegWrite>> Set = _ => Array.Empty<RegWrite>(); }

    readonly string title, intro, empty, icon; readonly bool count;
    readonly Func<List<Item>> read;
    List<Item>? items;
    readonly Dictionary<string, bool> pend = new();

    SettingsView(MainWindow m, string icon, string title, string intro, string empty, bool count, Func<List<Item>> read) : base(m) { this.icon = icon; this.title = title; this.intro = intro; this.empty = empty; this.count = count; this.read = read; }

    public static SettingsView Startup(MainWindow m) => new(m, "\uE7E8", "Autostart", "Program som startar med Windows gör uppstarten långsammare. De går fortfarande att öppna som vanligt.", "Inga program startar med Windows.", true, () =>
        Core.Startup.List(m.Reg).Select(i => new Item
        {
            Id = i.ApprovedPath + "|" + i.ApprovedName, Group = i.Keep ? "Behåll" : "Startar med Windows", Name = i.Name, File = Icons.Of(i.File) is null ? "" : i.File, Desc = i.Publisher.Length > 0 ? i.Publisher : i.Command,
            On = i.Enabled, Locked = i.Keep, Value = i.Keep ? "Skyddar datorn" : "", Set = on => new[] { Core.Startup.Toggle(i, on) }
        }).ToList());

    static SettingsView From(MainWindow m, string icon, string title, string intro, IReadOnlyList<Tweak> tweaks) => new(m, icon, title, intro, "", false, () =>
        tweaks.Where(t => Tweaks.Available(t, m.Reg)).Select(t => new Item { Id = t.Id, Group = t.Group, Name = t.Name, Desc = t.Desc, After = t.After, On = t.IsOn(m.Reg), Set = on => t.Set(m.Reg, on) }).ToList());
    public static SettingsView Tune(MainWindow m) => From(m, "\uE9E9", "Finjustera", "Varaktiga val som gäller även när prestandaläget är av.", Tweaks.Tune);
    public static SettingsView Simplify(MainWindow m) => From(m, "\uE771", "Förenkla", "Ta bort det som stör och ställ in skrivbordet på ett ställe.", Tweaks.Simplify);

    public override string Label => title;
    public override string Icon => icon;
    static readonly Dictionary<string, string> Symbol = new()
    {
        ["trans"] = "\uE81E", ["anim"] = "\uE768", ["gamemode"] = "\uE7FC", ["windowed"] = "\uE7F4", ["hags"] = "\uE950", ["ads"] = "\uE789", ["adid"] = "\uE779", ["tailored"] = "\uE8EC",
        ["menu"] = "\uE8FD", ["left"] = "\uE90C", ["ext"] = "\uE7C3", ["widgets"] = "\uE8A9"
    };
    public override string Badge => count && items?.Count(i => i.On && !i.Locked) is > 0 and var n ? n.ToString() : "";
    public override async Task Load() => items = await Task.Run(read);
    public override string Pending => pend.Count == 0 ? "" : pend.Count == 1 ? "En ändring väntar" : pend.Count + " ändringar väntar";
    public override void Clear() => pend.Clear();
    public void Refresh() { if (items is not null) items = read(); pend.Clear(); }

    public override UIElement Build()
    {
        var p = Page(title, intro);
        if (items is null) p.Children.Add(Empty(icon, "Läser in.").At(0, 24));
        else if (items.Count == 0) p.Children.Add(Empty(icon, empty).At(0, 24));
        else
            foreach (var g in items.GroupBy(i => i.Group))
            {
                p.Children.Add(Head(g.Key));
                p.Children.Add(Card(g.Select(i =>
                {
                    var on = pend.TryGetValue(i.Id, out var w) ? w : i.On;
                    var val = Text(pend.ContainsKey(i.Id) ? "Väntar" : i.Value, 13, pend.ContainsKey(i.Id) ? "Warn" : "Ink", pend.ContainsKey(i.Id));
                    return (UIElement)Row(i.Name, (i.Desc + " " + i.After).Trim(), val, i.Locked ? null : Switch(i.Name, on, v =>
                    {
                        if (v == i.On) pend.Remove(i.Id); else pend[i.Id] = v;
                        val.Text = v == i.On ? i.Value : "Väntar"; val.FontWeight = v == i.On ? FontWeights.Normal : FontWeights.Bold;
                        val.SetResourceReference(TextBlock.ForegroundProperty, v == i.On ? "Ink" : "Warn");
                        M.DrawFoot();
                    }), Symbol.TryGetValue(i.Id, out var s) ? Tile(s) : AppTile(i.Name, i.File));
                })));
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
    static readonly Dictionary<string, string> Symbol = new() { ["tmp"] = "\uE7C3", ["upd"] = "\uE896", ["cache"] = "\uE774", ["err"] = "\uEBE8", ["bin"] = "\uE74D", ["dl"] = "\uE8B7" };
    public CleanView(MainWindow m) : base(m) { }
    public override string Label => "Städa";
    public override string Icon => "\uE75C";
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
        if (areas is null) { p.Children.Add(Empty(Icon, "Räknar filer.").At(0, 24)); return p; }
        foreach (var g in areas.GroupBy(a => a.Group))
        {
            p.Children.Add(Head(g.Key));
            p.Children.Add(Card(g.Select(a => (UIElement)Row(a.Name, a.Desc, Text(a.Count == 0 ? "Tomt" : Fmt.Size(a.Size), 14, a.Count == 0 ? "Mut" : "Ink", a.Count > 0), a.Count == 0 ? null : Switch(a.Name, pick.Contains(a.Id), v => { if (v) pick.Add(a.Id); else pick.Remove(a.Id); M.DrawFoot(); }), Tile(Symbol[a.Id])))));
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
    public override string Icon => "\uE895";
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
        if (apps is null || apps.Count == 0) p.Children.Add(Empty("\uE71D", appNote));
        else p.Children.Add(Card(apps.Select(a => (UIElement)Row(a.Name, $"{a.From} är installerad, {a.To} finns." + (Major(a) ? " Stor uppdatering, kontrollera tillägg och licens först." : ""), Text(a.Installable ? "" : "Uppdatera i programmet", 13, "Mut"), a.Installable ? Sw(a.Name, "a" + a.Id) : null, AppTile(a.Name)))));
        p.Children.Add(Head("Drivrutiner"));
        if (drivers is null || drivers.Count == 0) p.Children.Add(Empty("\uE950", driverNote));
        else p.Children.Add(Card(drivers.Select(d => (UIElement)Row(d.Title, (d.Installed.Length > 0 ? $"{d.Installed} är installerad. " : "") + $"Den nya är från {d.Date:yyyy-MM-dd}.", Text(Fmt.Size(d.Size), 13, "Mut"), Sw(d.Title, "d" + d.Id), Tile("\uE950")))));
        p.Children.Add(Text("Version på grafikkort och BIOS finns under Underhåll. De uppdateras hos tillverkaren.", 13, "Mut").At(2, 16));
        var again = Btn("Sök igen", () => M.Reload(this)).At(0, 14); again.HorizontalAlignment = HorizontalAlignment.Left;
        p.Children.Add(again);
        return p;
    }

    public override void Review()
    {
        List<AppUpdate> a = PickedApps; List<DriverUpdate> d = PickedDrivers;
        M.Review("Installera de här uppdateringarna?", "Spara ditt arbete och stäng programmen först." + (d.Count > 0 ? " En återställningspunkt skapas innan drivrutiner byts." : ""),
            a.Select(x => new ReviewItem { Name = x.Name, Change = $"{x.From} blir {x.To}", Undo = "Går inte att ångra", Ok = false })
             .Concat(d.Select(x => new ReviewItem { Name = x.Title, Change = $"Ny version från {x.Date:yyyy-MM-dd}. Den gamla går att få tillbaka i Enhetshanteraren eller med återställningspunkten.", Undo = "Går att återställa" })), "Installera", async () =>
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
    public override string Icon => "\uE90F";
    public override string Badge => health?.Count(h => h.warn) is > 0 and var n ? n.ToString() : "";
    public override async Task Load() => health = await Task.Run(Health.Read);
    static string Symbol(string name, string val) => name switch { "Minne" => "\uEEA0", "Batteri" => "\uE83F", "Minnesintegritet" => "\uEA18", "BIOS" => "\uE950", _ => val == "Grafikkort" ? "\uE7F4" : "\uEDA2" };

    public override UIElement Build()
    {
        var p = Page("Underhåll", "Håll datorn frisk med Windows egna verktyg.", Head("Kör när du vill"));
        var tools = new List<UIElement>();
        void Tool(string icon, string name, string desc, string btn, string start, Func<Progress2, CancellationToken, string> run) =>
            tools.Add(Row(name, desc, Text(last.TryGetValue(name, out var l) ? l : "", 13, "Ok", true), Btn(btn, async () =>
            {
                var msg = "";
                if (!await M.Work(start, (pr, ct) => { pr.Step(start); msg = run(pr, ct); })) return;
                last[name] = "Klart nyss"; M.Show(); M.Toast(msg);
            }), Tile(icon)));
        Tool("\uEDA2", "Optimera diskar", "Windows väljer rätt metod för SSD och mekanisk disk.", "Optimera", "Optimerar diskar", (pr, ct) => { Run.Must(Run.System32("defrag.exe"), "/C /O /U", ct, pr.Text); return "Diskarna är optimerade."; });
        Tool("\uEA18", "Kontrollera systemfiler", "Reparerar skadade Windows-filer. Tar ofta 10 minuter eller mer.", "Kontrollera", "Kontrollerar systemfiler", (pr, ct) =>
        {
            var r = Run.Exe(Run.System32("sfc.exe"), "/scannow", ct, pr.Text, System.Text.Encoding.Unicode);
            return r.Code == 0 ? "Kontrollen är klar. Windows systemfiler är hela eller reparerade." : "Alla fel gick inte att reparera. Detaljer finns i C:\\Windows\\Logs\\CBS\\CBS.log.";
        });
        Tool("\uE7B8", "Rensa gamla Windows-delar", "Tar bort ersatta delar efter uppdateringar. Kan ta en stund.", "Rensa", "Rensar gamla Windows-delar", (pr, ct) => { Run.Must(Run.System32("dism.exe"), "/English /Online /Cleanup-Image /StartComponentCleanup", ct, pr.Text); return "Gamla Windows-delar är borttagna."; });
        p.Children.Add(Card(tools));
        p.Children.Add(Head("Datorns hälsa"));
        if (health is null) p.Children.Add(Empty("\uE9D9", "Läser av datorn."));
        else p.Children.Add(Card(health.Select(h => (UIElement)Row(h.name, h.desc, Text(h.val, 14, h.warn ? "Warn" : h.val is "Bra" or "Frisk" ? "Ok" : "Mut", true), null, Tile(Symbol(h.name, h.val), h.warn)))));
        return p;
    }
}

sealed class HistoryView : View
{
    public HistoryView(MainWindow m) : base(m) { }
    public override string Label => "Historik";
    public override string Icon => "\uE81C";
    public override UIElement Build()
    {
        var p = Page("Historik", "Allt wClean har ändrat. Inställningar går att ångra när som helst.");
        if (M.History.Count == 0) p.Children.Add(Empty(Icon, "Inget är ändrat än. När du gör något i wClean syns det här.").At(0, 24));
        else p.Children.Add(Card(M.History.Take(200).Select(e => (UIElement)Row(e.Title, $"{e.At:yyyy-MM-dd HH:mm}. {e.Text}", Text(e.Undone ? e.Note.Length > 0 ? e.Note : "Ångrad" : e.Note, 13, "Mut"), e.CanUndo ? Btn("Ångra", () => Undo(e)) : null, Tile(e.Undone ? "\uE7A7" : e.Reg.Count > 0 ? "\uE713" : "\uE73E")))).At(0, 22));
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
