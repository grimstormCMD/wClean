using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using WClean.Core;
using static WClean.Ui.H;

namespace WClean.Ui;

sealed class IsoView : View
{
    const string Site = "https://www.microsoft.com/software-download/windows11";
    IsoInfo? src; string made = ""; bool myTweaks = true, noExtras;
    List<UsbDisk>? disks; UsbDisk? disk;
    public IsoView(MainWindow m) : base(m) { }
    public override string Label => "Installera om";
    public override string Icon => "\uE88E";
    public override async Task Load()
    {
        disks = (await Task.Run(() => Usb.List())).Where(d => d.Reject is null).ToList();
        disk = disk is null ? null : disks.FirstOrDefault(d => d.SameAs(disk));
    }

    public override UIElement Build()
    {
        var p = Page("Installera om", "Gör en ISO med Windows 11 Pro och en startbar USB, så att du kan installera om en dator från grunden.");
        p.Children.Add(Step(1, "Hämta Windows från Microsoft"));
        var get = new List<UIElement>();
        // Utforskaren öppnar länken, så att webbläsaren inte ärver administratörsbehörighet.
        get.Add(Row("Senaste versionen", "Välj Windows 11 (multi-edition ISO) och ditt språk på Microsofts sida.", null, Btn("Öppna sidan", () => Process.Start("explorer.exe", Site)?.Dispose()), Tile("\uE774")));
        get.Add(Row("ISO-filen", src is null ? "Välj filen när hämtningen är klar." : src.Path, null, Btn(src is null ? "Välj fil" : "Byt fil", PickFile), Tile("\uE958")));
        if (src is not null)
        {
            var old = src.Build < IsoInfo.Latest;
            get.Add(Row("Windows 11 Pro", $"Version {src.Version}, {src.Language}, {src.Arch}." + (old ? " Det kan vara en äldre version än 26H2. Hämta en ny på Microsofts sida om du vill ha den senaste." : ""), Text(src.Signed ? "Signerad av Microsoft" : "Saknar Microsofts signatur", 14, src.Signed && !old ? "Ok" : "Warn", !src.Signed), null, Tile("\uEA18")));
            var sha = new TextBox { Padding = new Thickness(0), Margin = new Thickness(-2, 2, 0, 0), Text = src.Sha256, IsReadOnly = true, BorderThickness = new Thickness(0), Background = System.Windows.Media.Brushes.Transparent, FontSize = 13, TextWrapping = TextWrapping.Wrap };
            sha.SetResourceReference(Control.ForegroundProperty, "Mut");
            get.Add(new Border { Padding = new Thickness(68, 0, 18, 14), Child = Stack(Text("Kontrollsumma att jämföra med Microsofts sida (SHA-256):", 13, "Mut"), sha) });
        }
        p.Children.Add(Card(get));
        p.Children.Add(Step(2, "Skapa ISO med bara Pro"));
        var make = Btn("Skapa ISO", Make, "Primary"); make.IsEnabled = src is { Signed: true };
        p.Children.Add(Card(Row("Ta med mina val i Förenkla", "Nya konton på datorn får samma inställningar som du har nu.", null, Switch("Ta med mina val i Förenkla", myTweaks, v => myTweaks = v), Tile("\uE771")),
            Row("Utelämna förinstallerade appar", "Solitaire Collection, Nyheter, Clipchamp och Microsoft 365. De finns i Microsoft Store.", null, Switch("Utelämna förinstallerade appar", noExtras, v => noExtras = v), Tile("\uE71D")),
            Row("Ny ISO", made.Length > 0 ? made : "Tar 10 till 40 minuter. Stäng av båda valen för en Windows utan anpassningar.", null, make, Tile("\uE958"))));
        p.Children.Add(Step(3, "Gör en startbar USB"));
        if (disks is null) p.Children.Add(Empty("\uE88E", "Letar efter USB-minnen."));
        else if (disks.Count == 0) p.Children.Add(Card(Row("Inget USB-minne hittades", "Sätt i ett på minst 8 GB. Diskar över 256 GB visas inte, för att skydda din lagring.", null, Btn("Sök igen", () => M.Reload(this)), Tile("\uE88E"))));
        else
        {
            p.Children.Add(Card(disks.Select(d =>
            {
                var r = new RadioButton { Content = "Välj", GroupName = "usb", IsChecked = disk is not null && d.SameAs(disk), Width = 72 };
                r.SetResourceReference(FrameworkElement.StyleProperty, "Seg");
                r.Checked += (_, _) => { disk = d; M.Show(); };
                return (UIElement)Row(d.Name, $"{Fmt.Size(d.Size)}" + (d.Letters.Length > 0 ? ", " + d.Letters : ""), null, r, Tile("\uE88E"));
            })));
            var write = Btn("Skriv till USB", WriteUsb, "Primary"); write.IsEnabled = disk is not null && (made.Length > 0 || src is { Signed: true });
            var buttons = Wrap(Btn("Sök igen", () => M.Reload(this)), write.At(12)).At(0, 12); buttons.HorizontalAlignment = HorizontalAlignment.Right;
            p.Children.Add(buttons);
        }
        p.Children.Add(Text("Datorn du installerar på behöver en giltig licens för Windows 11 Pro och uppfylla Windows systemkrav. Säkerhetskopiera dina filer innan du installerar om.", 14, "Mut").At(0, 24));
        return p;
    }

    internal void Demo() => src = new IsoInfo { Path = @"C:\Win11.iso", Version = "10.0.26300.1", Language = "sv-SE", Arch = "x64", Signed = true, Sha256 = new string('A', 64) };
    async void PickFile()
    {
        var d = new OpenFileDialog { Filter = "ISO-filer|*.iso", InitialDirectory = Known.Downloads() ?? "" };
        if (d.ShowDialog(M) != true) return;
        IsoInfo? got = null;
        if (await M.Work("Kontrollerar ISO-filen", (p, ct) => got = Iso.Inspect(d.FileName, p, ct))) { src = got; made = ""; M.Show(); }
    }

    async void Make()
    {
        var s = src!;
        var d = new SaveFileDialog { Filter = "ISO-filer|*.iso", FileName = "Windows11-Pro-wClean.iso", InitialDirectory = Path.GetDirectoryName(s.Path) };
        if (d.ShowDialog(M) != true) return;
        var opt = new IsoOptions { RemoveApps = noExtras, Tweaks = myTweaks ? Tweaks.Simplify.Where(t => t.ForIso).ToList() : new() };
        if (!await M.Work("Skapar ISO", (p, ct) => Iso.Build(s, opt, d.FileName, p, ct))) return;
        made = d.FileName;
        M.Log(new HistoryEntry { Title = "En ISO med Windows 11 Pro skapades", Text = made });
        M.Show();
        M.Toast("ISO-filen är klar.");
    }

    void WriteUsb()
    {
        var d = disk!; var iso = made.Length > 0 ? made : src!.Path;
        M.Review("Radera USB-minnet och skriv Windows?", "Kontrollera att det är rätt minne.", new[]
        {
            new ReviewItem { Name = d.Name, Change = $"{Fmt.Size(d.Size)}" + (d.Letters.Length > 0 ? $", {d.Letters}" : "") + ". Alla filer på minnet raderas.", Undo = "Går inte att ångra", Ok = false },
            new ReviewItem { Name = "Windows-fil", Change = iso, Undo = "Ändras inte" }
        }, "Radera och skriv", async () =>
        {
            if (!await M.Work("Skriver till USB", (p, ct) => Usb.Write(iso, d, p, ct))) { M.Reload(this); return; }
            M.Log(new HistoryEntry { Title = "En startbar USB skapades", Text = d.Name, Note = "Går inte att ångra" });
            disk = null;
            M.Reload(this);
            M.Toast("USB-minnet är klart. Starta datorn från det för att installera om.");
        }, "Jag har kontrollerat att rätt minne är valt");
    }
}
