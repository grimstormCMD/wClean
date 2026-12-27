using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using WClean.Core;
using static WClean.Ui.H;

namespace WClean.Ui;

sealed class ReviewItem
{
    public string Name = "", Change = "", Undo = "Går att ångra";
    public bool Ok = true;
}

abstract class View
{
    protected View(MainWindow m) => M = m;
    protected readonly MainWindow M;
    public abstract string Label { get; }
    /// <summary>Symbol ur Windows ikonfont.</summary>
    public abstract string Icon { get; }
    public virtual string Badge => "";
    /// <summary>Hämtar data första gången vyn visas.</summary>
    public virtual Task Load() => Task.CompletedTask;
    public abstract UIElement Build();
    /// <summary>Text i listen längst ner när något är valt.</summary>
    public virtual string Pending => "";
    public virtual void Clear() { }
    public virtual void Review() { }
    public virtual void Hidden() { }
}

sealed class MainWindow : Window
{
    public readonly Store Store;
    public readonly Settings Settings;
    public readonly List<HistoryEntry> History;
    public readonly IRegistry Reg = new WinRegistry();
    public PerfState Perf;
    readonly List<View> views;
    readonly StackPanel nav = new();
    readonly ScrollViewer body = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    readonly StackPanel foot = new();
    readonly HashSet<View> loaded = new();
    View current;
    bool reviewing;
    CancellationTokenSource? busy;
    string toast = "";

    public MainWindow(Store store)
    {
        Store = store;
        Settings = store.Load<Settings>("installningar");
        History = store.Load<List<HistoryEntry>>("historik");
        Perf = store.Load<PerfState>("prestandalage");
        Title = "wClean";
        Width = 1200; Height = 820; MinWidth = 1020; MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 14;
        UseLayoutRounding = true;
        using (var s = typeof(MainWindow).Assembly.GetManifestResourceStream("wClean.ico")!) Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        SetResourceReference(BackgroundProperty, "Bg");
        SetResourceReference(ForegroundProperty, "Ink");

        views = new List<View> { new HomeView(this), SettingsView.Startup(this), SettingsView.Tune(this), new CleanView(this), new UpdatesView(this), SettingsView.Simplify(this), new CareView(this), new IsoView(this), new HistoryView(this) };
        current = views[0];
        ApplyTheme();
        SystemEvents.UserPreferenceChanged += OnPreference;

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(232) });
        root.ColumnDefinitions.Add(new ColumnDefinition());
        var side = new DockPanel { LastChildFill = true };
        var name = Text("wClean", 20, "Ink", true).At(11); name.FontFamily = Display; name.VerticalAlignment = VerticalAlignment.Center;
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 22) };
        brand.Children.Add(Mark()); brand.Children.Add(name);
        DockPanel.SetDock(brand, Dock.Top);
        var theme = ThemePicker();
        DockPanel.SetDock(theme, Dock.Bottom);
        side.Children.Add(brand); side.Children.Add(theme);
        side.Children.Add(new ScrollViewer { Content = nav, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        var sideBox = new Border { Child = side, Padding = new Thickness(12, 20, 12, 16) };
        sideBox.SetResourceReference(Border.BackgroundProperty, "Side");
        root.Children.Add(sideBox);
        var main = new DockPanel();
        DockPanel.SetDock(foot, Dock.Bottom);
        main.Children.Add(foot); main.Children.Add(body);
        Grid.SetColumn(main, 1);
        root.Children.Add(main);
        Content = root;

        if (Perf.Active) { StopPerf(); toast = "Prestandaläget var på när wClean avbröts. Nu är det avstängt och återställt."; }
        // Först när fönstret visas finns tråden som bakgrundsarbetet ska återvända till.
        Loaded += (_, _) => Go(current);
    }

    // ---- Tema ----
    void OnPreference(object s, UserPreferenceChangedEventArgs e) => Dispatcher.BeginInvoke(new Action(ApplyTheme));
    void ApplyTheme()
    {
        var dark = Settings.Theme == "dark" || Settings.Theme == "auto" && Program.WindowsIsDark();
        Theme(Application.Current.Resources, dark);
        var h = new WindowInteropHelper(this).Handle;
        var v = dark ? 1 : 0;
        if (h == IntPtr.Zero) return;
        DwmSetWindowAttribute(h, 20, ref v, 4);
        // Namnlisten får samma färg som menyn, så att fönstret blir en helhet.
        var c = ((SolidColorBrush)Application.Current.Resources["Side"]).Color;
        var rgb = c.R | c.G << 8 | c.B << 16;
        DwmSetWindowAttribute(h, 35, ref rgb, 4);
    }
    protected override void OnSourceInitialized(EventArgs e) { base.OnSourceInitialized(e); ApplyTheme(); }
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int size);

    UIElement ThemePicker()
    {
        var g = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        foreach (var (id, label) in new[] { ("auto", "Auto"), ("light", "Ljust"), ("dark", "Mörkt") })
        {
            var r = new RadioButton { Content = label, GroupName = "tema", IsChecked = Settings.Theme == id };
            r.SetResourceReference(StyleProperty, "Seg");
            r.Checked += (_, _) => { Settings.Theme = id; SaveSettings(); ApplyTheme(); };
            g.Children.Add(r);
        }
        var b = new Border { Child = g, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(2) };
        b.SetResourceReference(Border.BorderBrushProperty, "Edge");
        return Stack(Text("Utseende", 13, "Mut").At(12, 12, 0, 6), b);
    }

    public void SaveSettings() => Store.Save("installningar", Settings);
    public void Log(HistoryEntry e) { History.Insert(0, e); Store.Save("historik", History); }
    public void RefreshSettings() { foreach (var v in views.OfType<SettingsView>()) v.Refresh(); }
    public void SaveHistory() => Store.Save("historik", History);

    public void StopPerf()
    {
        if (!Perf.Active) return;
        Core.Perf.Disable(Reg, Perf);
        Perf = new PerfState();
        Store.Delete("prestandalage");
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (busy is not null)
        {
            if (MessageBox.Show(this, "wClean arbetar fortfarande. Vill du avbryta arbetet?", "wClean", MessageBoxButton.YesNo) == MessageBoxResult.Yes) busy.Cancel();
            e.Cancel = true;
            return;
        }
        StopPerf();
        SystemEvents.UserPreferenceChanged -= OnPreference;
        base.OnClosing(e);
    }

    // ---- Navigering ----
    public void Go<T>() where T : View => Go(views.OfType<T>().First());
    public void Go(string label) => Go(views.First(v => v.Label == label));

    async void Go(View v)
    {
        if (busy is not null) return;
        if (v != current) current.Hidden();
        current = v; reviewing = false;
        Show(true);
        await EnsureLoaded(v);
    }

    async Task EnsureLoaded(View v)
    {
        if (!loaded.Add(v)) return;
        try { await v.Load(); }
        catch (Exception e) when (e is not OutOfMemoryException) { loaded.Remove(v); Toast("Det gick inte att läsa in " + v.Label + ". " + e.Message); }
        if (current == v && !reviewing) Show();
        else DrawNav();
    }
    public void Reload(View v) { loaded.Remove(v); if (current == v) Go(v); }

    public void Show(bool top = false)
    {
        DrawNav();
        if (!reviewing) body.Content = current.Build();
        if (top) body.ScrollToTop();
        DrawFoot();
    }

    /// <summary>Ritar om bara om vyn visas, så att en sökning i bakgrunden inte stör en annan vy.</summary>
    public void Redraw(View v) { if (v == current && !reviewing) Show(); else DrawNav(); }

    void DrawNav()
    {
        nav.Children.Clear();
        foreach (var v in views)
        {
            var d = new DockPanel();
            var badge = Text(v.Badge, 12, "Mut"); badge.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(badge, Dock.Right);
            var icon = Glyph(v.Icon, 16, v == current ? "Pri" : "Mut"); DockPanel.SetDock(icon, Dock.Left);
            d.Children.Add(badge); d.Children.Add(icon.At(0, 0, 12)); d.Children.Add(new TextBlock { Text = v.Label });
            var r = new RadioButton { Content = d, GroupName = "nav", IsChecked = v == current, IsEnabled = busy is null, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(r, v.Label);
            r.SetResourceReference(StyleProperty, "Nav");
            r.Click += (_, _) => Go(v);
            nav.Children.Add(r.At(0, 0, 0, 3));
        }
    }

    // ---- Listen längst ner ----
    public void Toast(string s) { toast = s; DrawFoot(); }

    public void DrawFoot()
    {
        if (busy is not null) return;
        foot.Children.Clear();
        if (!reviewing && current.Pending.Length > 0)
            foot.Children.Add(Bar("Surf", "Ink", current.Pending, Btn("Rensa val", () => { current.Clear(); Show(); }), Btn("Granska ändringar", () => { toast = ""; current.Review(); }, "Primary")));
        if (toast.Length > 0) foot.Children.Add(Bar("Toast", "", toast, Btn("Stäng", () => Toast(""))));
    }

    static Border Bar(string bg, string ink, string text, params UIElement[] right)
    {
        var d = new DockPanel();
        foreach (var r in right.Reverse()) { DockPanel.SetDock(r, Dock.Right); ((FrameworkElement)r).Margin = new Thickness(12, 0, 0, 0); d.Children.Add(r); }
        var t = Text(text, 15, ink.Length > 0 ? ink : "Bg", true);
        if (ink.Length == 0) t.Foreground = Brushes.White;
        AutomationProperties.SetLiveSetting(t, AutomationLiveSetting.Polite);
        t.VerticalAlignment = VerticalAlignment.Center;
        d.Children.Add(t);
        var b = new Border { Child = d, Padding = new Thickness(20, 12, 12, 12), Margin = new Thickness(24, 0, 24, 14), MaxWidth = 940, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1) };
        b.SetResourceReference(Border.BackgroundProperty, bg);
        b.SetResourceReference(Border.BorderBrushProperty, ink.Length > 0 ? "Edge" : bg);
        return b;
    }

    // ---- Granskning ----
    public void Review(string title, string text, IEnumerable<ReviewItem> items, string button, Action go, string? confirm = null)
    {
        reviewing = true;
        var act = Btn(button, () => { reviewing = false; go(); }, "Primary").At(12);
        var rows = items.Select(i =>
        {
            var u = Text(i.Undo, 14, i.Ok ? "Ok" : "Warn", !i.Ok); u.TextAlignment = TextAlignment.Right;
            return (UIElement)Row(i.Name, i.Change, u, null, Tile(i.Ok ? "\uE7A7" : "\uE7BA", !i.Ok));
        }).ToList();
        if (confirm is not null)
        {
            act.IsEnabled = false;
            rows.Add(Row(confirm, "", null, Switch(confirm, false, on => act.IsEnabled = on)));
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(Btn("Avbryt", () => { reviewing = false; Show(); }));
        buttons.Children.Add(act);
        var p = Page(title, text, new UIElement[] { Card(rows).At(0, 22, 0, 20), buttons });
        body.Content = p;
        body.ScrollToTop();
        DrawFoot();
    }

    // ---- Arbete i bakgrunden ----
    /// <summary>Kör ett arbete med förlopp. Fel visas i listen. Ger falskt om det avbröts eller misslyckades.</summary>
    public async Task<bool> Work(string start, Action<Progress2, CancellationToken> act)
    {
        if (busy is not null) return false;
        busy = new CancellationTokenSource();
        toast = "";
        var label = Text(start, 15, "Bg", true); label.Foreground = Brushes.White;
        var bar = new ProgressBar { Height = 6, IsIndeterminate = true, BorderThickness = new Thickness(0), Foreground = Hex(Amber), Background = Hex("#33FFFFFF") };
        Button stop = null!;
        stop = Btn("Avbryt", () => { busy?.Cancel(); stop.IsEnabled = false; label.Text = "Avbryter och återställer"; });
        var d = new DockPanel(); DockPanel.SetDock(stop, Dock.Right); d.Children.Add(stop.At(20)); d.Children.Add(Stack(label, bar.At(0, 8)));
        var b = new Border { Child = d, Padding = new Thickness(20, 14, 14, 14), Margin = new Thickness(24, 0, 24, 14), MaxWidth = 940, CornerRadius = new CornerRadius(12) }; b.SetResourceReference(Border.BackgroundProperty, "Toast");
        foot.Children.Clear(); foot.Children.Add(b);
        body.IsEnabled = false; body.Opacity = .5;
        DrawNav();
        SetThreadExecutionState(0x80000001);
        var ct = busy.Token;
        var p = new Progress2((s, pct) => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (busy is null || ct.IsCancellationRequested) return;
            label.Text = pct is { } n ? $"{s}, {n} %" : s;
            bar.IsIndeterminate = pct is null; bar.Value = pct ?? 0;
        })));
        var ok = false;
        try { await Task.Run(() => act(p, ct)); ok = true; }
        catch (OperationCanceledException) { toast = "Avbrutet."; }
        catch (Exception e) when (e is not OutOfMemoryException) { toast = (e as AggregateException)?.InnerException?.Message ?? e.Message; }
        finally
        {
            busy.Dispose(); busy = null;
            SetThreadExecutionState(0x80000000);
            body.IsEnabled = true; body.Opacity = 1;
            Show();
        }
        return ok;
    }
    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);

    // ---- Bilder av alla vyer, för granskning ----
    internal async Task RenderAll(string dir)
    {
        foreach (var v in views) await EnsureLoaded(v);
        History.Insert(0, new HistoryEntry { Title = "Städning, 328 MB frigjordes", Text = "Temporära filer", Note = "Går inte att ångra" });
        History.Insert(0, new HistoryEntry { Title = "En inställning ändrades", Text = "Annons-id: av", Reg = new List<RegChange> { new RegChange() } });
        foreach (var dark in new[] { false, true })
        {
            Settings.Theme = dark ? "dark" : "light"; ApplyTheme();
            Perf.Active = true; current = views[0]; Show(true); await Snap(dir, dark ? "mork-pa" : "ljus-pa"); Perf.Active = false;
            views.OfType<IsoView>().First().Demo(); current = views[7]; Show(true); await Snap(dir, dark ? "mork-iso" : "ljus-iso");
            Width = 1020; Height = 560; current = views[0]; Show(true); Toast("Prestandaläget är av. Det som läget ändrade är återställt."); await Snap(dir, dark ? "mork-smal" : "ljus-smal"); Toast(""); Width = 1200; Height = 820;
            for (var i = 0; i < views.Count; i++)
            {
                current = views[i]; reviewing = false; Show(true);
                await Snap(dir, $"{(dark ? "mork" : "ljus")}-{i + 1}");
                if (current.Pending.Length > 0) { current.Review(); await Snap(dir, $"{(dark ? "mork" : "ljus")}-{i + 1}-granska"); }
            }
        }
    }

    async Task Snap(string dir, string name)
    {
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        var r = (FrameworkElement)Content;
        var bmp = new RenderTargetBitmap((int)r.ActualWidth, (int)r.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var back = new DrawingVisual();
        using (var c = back.RenderOpen()) c.DrawRectangle(Background, null, new Rect(0, 0, r.ActualWidth, r.ActualHeight));
        bmp.Render(back); bmp.Render(r);
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(Path.Combine(dir, name + ".png"));
        enc.Save(f);
    }
}
