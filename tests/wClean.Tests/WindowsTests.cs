using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using WClean.Core;
using Xunit;

/// <summary>Körs mot riktiga Windows med administratörsbehörighet, i det automatiska bygget.</summary>
[Collection("windows")]
public class WindowsTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetPathRoot(Path.GetFullPath("."))!, "wclean-test-" + Guid.NewGuid().ToString("N").Substring(0, 8));
    static readonly Progress2 Quiet = new((_, _) => { });
    public WindowsTests() => Directory.CreateDirectory(dir);
    public void Dispose() => Iso.DeleteWork(dir);
    string D(params string[] p) { var x = Path.Combine(new[] { dir }.Concat(p).ToArray()); Directory.CreateDirectory(Path.GetDirectoryName(x)!); return x; }

    [Fact]
    public void Long_text_in_a_row_wraps_instead_of_being_cut()
    {
        double column = 0, width = 0, height = 0; Exception? error = null;
        var t = new Thread(() =>
        {
            try
            {
                var value = WClean.Ui.H.Text("Återställs i Enhetshanteraren eller med återställningspunkten");
                var row = WClean.Ui.H.Row("Namn", "Förklaring", value);
                row.Measure(new System.Windows.Size(700, 500)); row.Arrange(new System.Windows.Rect(0, 0, 700, 500));
                column = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(value).Width - 16; width = value.ActualWidth; height = value.ActualHeight;
            }
            catch (Exception e) { error = e; }
        });
        t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
        Assert.Null(error);
        Assert.InRange(width, 100, column + .5);
        Assert.True(height > 30, $"Texten ligger på en rad, höjd {height}.");
    }

    [Fact]
    public void Registry_round_trip()
    {
        var r = new WinRegistry(); const string k = @"HKCU\Software\wCleanTest\Under";
        var c = RegEngine.Apply(r, new[] { new RegWrite(k, "d", RegValue.DWord(-1)), new RegWrite(k, "", RegValue.Text("")), new RegWrite(k, "b", RegValue.Bytes(new byte[] { 1, 255 })) });
        Assert.True(RegValue.Same(r.Get(k, "b"), RegValue.Bytes(new byte[] { 1, 255 })));
        Assert.Equal("", r.Get(k, "")!.Data);
        Assert.Equal(0, RegEngine.Undo(r, c));
        Assert.False(r.KeyExists(@"HKCU\Software\wCleanTest"));
    }

    [Fact]
    public void Performance_mode_damps_and_restores()
    {
        using var p = Process.Start(new ProcessStartInfo(Run.System32("PING.EXE"), "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            if (p.SessionId == 0) return; // Tjänstsession, där läget aldrig rör något.
            var before = p.PriorityClass;
            var saved = 0;
            var (s, _) = Perf.Enable(new FakeRegistry(), n => n.Equals("PING", StringComparison.OrdinalIgnoreCase), true, _ => saved++);
            p.Refresh();
            Assert.Equal(1, saved);
            Assert.Equal(ProcessPriorityClass.Idle, p.PriorityClass);
            Perf.Disable(new FakeRegistry(), s);
            p.Refresh();
            Assert.Equal(before, p.PriorityClass);
        }
        finally { p.Kill(); }
    }

    [Fact]
    public void Reads_the_computer_without_errors()
    {
        Assert.NotEmpty(Perf.Sample(300, default));
        Assert.NotEmpty(Health.Read());
        Startup.List(new WinRegistry());
        foreach (var a in Cleaner.Areas()) Cleaner.Measure(a, default);
        Assert.Contains(Usb.List(), d => d.System);
        Assert.All(Usb.List().Where(d => d.System), d => Assert.NotNull(d.Reject));
    }

    string Media()
    {
        var m = Path.Combine(dir, "media");
        File.WriteAllBytes(D("media", "boot", "etfsboot.com"), new byte[4096]);
        File.WriteAllBytes(D("media", "efi", "microsoft", "boot", "efisys.bin"), new byte[1474560]);
        File.WriteAllBytes(D("media", "efi", "boot", "bootx64.efi"), new byte[5000]);
        File.WriteAllText(D("media", "sources", "läs mig.txt"), "åäö");
        var src = Path.Combine(dir, "win");
        File.Copy(@"C:\Users\Default\NTUSER.DAT", D("win", "Users", "Default", "NTUSER.DAT"));
        Run.Must(Run.System32("reg.exe"), $"save HKLM\\SOFTWARE\\Microsoft\\Notepad \"{D("win", "Windows", "System32", "config", "SOFTWARE")}\" /y");
        Run.Must(Run.System32("dism.exe"), $"/English /Capture-Image /ImageFile:\"{Path.Combine(m, "sources", "install.wim")}\" /CaptureDir:\"{src}\" /Name:Test");
        return m;
    }

    [Fact]
    public void Builds_an_iso_with_the_users_choices_and_writes_it_to_a_disk()
    {
        var iso = Path.Combine(dir, "kalla.iso"); var made = Path.Combine(dir, "ny.iso");
        Iso.Write(Media(), iso, "TEST", Quiet, default);
        // El Torito: startposten ligger i sektor 17.
        using (var f = File.OpenRead(iso)) { var b = new byte[2048]; f.Position = 17 * 2048; f.Read(b, 0, b.Length); Assert.Contains("EL TORITO", System.Text.Encoding.ASCII.GetString(b)); }

        var tweaks = Tweaks.Simplify.Where(t => t.ForIso).ToList();
        Iso.Build(new IsoInfo { Path = iso, ProIndex = 1, Signed = true }, new IsoOptions { Tweaks = tweaks }, made, Quiet, default);
        Assert.Empty(Directory.GetDirectories(dir, "wClean-arbete-*"));
        var mount = D("mount", "x"); mount = Path.GetDirectoryName(mount)!;
        Iso.Mounted(made, root =>
        {
            Assert.Equal("åäö", File.ReadAllText(root + @"sources\läs mig.txt"));
            Assert.Contains("Professional", File.ReadAllText(root + @"sources\ei.cfg"));
            Run.Must(Run.System32("dism.exe"), $"/English /Apply-Image /ImageFile:\"{root}sources\\install.wim\" /Index:1 /ApplyDir:\"{mount}\"");
            return 0;
        });
        Run.Must(Run.System32("reg.exe"), $"load HKLM\\wCleanCheck \"{mount}\\Users\\Default\\NTUSER.DAT\"");
        try { Assert.NotNull(new WinRegistry().Get(@"HKLM\wCleanCheck\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled")); }
        finally { GC.Collect(); GC.WaitForPendingFinalizers(); Run.Must(Run.System32("reg.exe"), "unload HKLM\\wCleanCheck"); }

        // En virtuell disk i stället för ett USB-minne.
        var vhd = Path.Combine(dir, "usb.vhdx"); var script = Path.Combine(dir, "dp.txt");
        var before = Usb.List().Select(d => d.Number).ToList();
        File.WriteAllText(script, $"create vdisk file=\"{vhd}\" maximum=9000 type=expandable\r\nselect vdisk file=\"{vhd}\"\r\nattach vdisk\r\n");
        Run.Must(Run.System32("diskpart.exe"), $"/s \"{script}\"");
        try
        {
            UsbDisk? disk = null;
            for (var i = 0; i < 40 && (disk = Usb.List().FirstOrDefault(d => !before.Contains(d.Number))) is null; i++) Thread.Sleep(250);
            Assert.NotNull(disk!.Reject);
            var wrong = new UsbDisk { Number = disk.Number, Name = disk.Name, Id = "fel", Size = disk.Size };
            Assert.Throws<InvalidOperationException>(() => Usb.WriteTo(made, wrong, Quiet, default));
            Usb.WriteTo(made, disk, Quiet, default);
            var root = Usb.List().Single(d => d.Number == disk.Number).Letters.Split(' ')[0] + "\\";
            Assert.Equal("FAT32", new DriveInfo(root).DriveFormat);
            Assert.True(File.Exists(root + @"efi\boot\bootx64.efi"));
            // En andra skrivning ska klara en disk som redan har innehåll.
            Usb.WriteTo(made, disk, Quiet, default);
        }
        finally
        {
            File.WriteAllText(script, $"select vdisk file=\"{vhd}\"\r\ndetach vdisk\r\n");
            Run.Must(Run.System32("diskpart.exe"), $"/s \"{script}\"");
        }
    }

    [Fact]
    public void A_cancelled_build_leaves_nothing_behind()
    {
        var iso = Path.Combine(dir, "kalla.iso"); var made = Path.Combine(dir, "ny.iso");
        Iso.Write(Media(), iso, "TEST", Quiet, default);
        using var stop = new CancellationTokenSource();
        var p = new Progress2((s, _) => { if (s.StartsWith("Plockar")) stop.Cancel(); });
        Assert.ThrowsAny<OperationCanceledException>(() => Iso.Build(new IsoInfo { Path = iso, ProIndex = 1, Signed = true }, new IsoOptions(), made, p, stop.Token));
        Assert.False(File.Exists(made));
        Assert.Empty(Directory.GetDirectories(dir, "wClean-arbete-*"));
        Assert.Equal("False", Run.Ps($"(Get-DiskImage -ImagePath {Run.Q(iso)}).Attached")[0]);
    }
}
