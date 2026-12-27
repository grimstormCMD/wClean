using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using Microsoft.Win32;
using WClean.Core;

namespace WClean.Ui;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        var i = Array.IndexOf(args, "--render");
        try { return Start(args, i); }
        catch (Exception e)
        {
            if (i >= 0) File.WriteAllText(Path.Combine(args[i + 1], "fel.txt"), e.ToString());
            else MessageBox.Show("wClean kunde inte starta.\n\n" + e, "wClean");
            return 1;
        }
    }

    static int Start(string[] args, int i)
    {
        // Texterna är på svenska, så tal och datum ska vara det också.
        CultureInfo.DefaultThreadCurrentCulture = Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("sv-SE");
        using var one = new Mutex(true, @"Local\wClean-app", out var first);
        if (!first) { MessageBox.Show("wClean är redan öppet.", "wClean"); return 0; }
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Styles.xaml")!)
            app.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(s));
        var win = new MainWindow(new Store(i >= 0 ? Path.Combine(args[i + 1], "data") : null));
        app.DispatcherUnhandledException += (_, e) =>
        {
            if (i >= 0) { File.WriteAllText(Path.Combine(args[i + 1], "fel.txt"), e.Exception.ToString()); Environment.Exit(1); }
            win.Toast("Något gick fel: " + e.Exception.Message);
            e.Handled = true;
        };
        app.SessionEnding += (_, _) => win.StopPerf();
        if (i >= 0) win.Loaded += async (_, _) => { await win.RenderAll(args[i + 1]); app.Shutdown(); };
        app.Run(win);
        return 0;
    }

    public static bool WindowsIsDark() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;
}
