using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WClean.Core;
using Xunit;

public sealed class FakeRegistry : IRegistry
{
    public readonly Dictionary<string, Dictionary<string, RegValue>> Keys = new(StringComparer.OrdinalIgnoreCase) { ["HKCU"] = new(), ["HKLM"] = new() };
    public string FailOn = "";
    public RegValue? Get(string p, string n) => Keys.TryGetValue(p, out var k) && k.TryGetValue(n, out var v) ? v : null;
    public bool KeyExists(string p) => Keys.ContainsKey(p);
    public IReadOnlyList<string> ValueNames(string p) => Keys.TryGetValue(p, out var k) ? k.Keys.ToList() : new List<string>();
    public void Set(string p, string n, RegValue? v)
    {
        if (n == FailOn && FailOn != "") throw new UnauthorizedAccessException("nej");
        if (v is null) { if (Keys.TryGetValue(p, out var k)) k.Remove(n); return; }
        for (var q = p; ; q = q.Substring(0, q.LastIndexOf('\\'))) { if (!Keys.ContainsKey(q)) Keys[q] = new(); if (!q.Contains("\\")) break; }
        Keys[p][n] = v;
    }
    public void DeleteKeyIfEmpty(string p) { if (Keys.TryGetValue(p, out var k) && k.Count == 0 && !Keys.Keys.Any(x => x.StartsWith(p + "\\"))) Keys.Remove(p); }
}

public class LogicTests
{
    static string Temp() { var d = Path.Combine(Path.GetTempPath(), "wclean-test-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); return d; }

    [Fact]
    public void Undo_restores_old_values_and_removes_created_keys()
    {
        var r = new FakeRegistry();
        r.Set(@"HKCU\A", "x", RegValue.DWord(1));
        var c = RegEngine.Apply(r, new[] { new RegWrite(@"HKCU\A", "x", RegValue.DWord(0)), new RegWrite(@"HKCU\B\C", "y", RegValue.Text("hej")) });
        Assert.Equal("0", r.Get(@"HKCU\A", "x")!.Data);
        Assert.Equal(0, RegEngine.Undo(r, c));
        Assert.Equal("1", r.Get(@"HKCU\A", "x")!.Data);
        Assert.False(r.KeyExists(@"HKCU\B"));
        Assert.True(r.KeyExists("HKCU"));
    }

    [Fact]
    public void Undo_leaves_values_someone_else_changed()
    {
        var r = new FakeRegistry();
        var c = RegEngine.Apply(r, new[] { new RegWrite(@"HKCU\A", "x", RegValue.DWord(0)) });
        r.Set(@"HKCU\A", "x", RegValue.DWord(7));
        Assert.Equal(1, RegEngine.Undo(r, c));
        Assert.Equal("7", r.Get(@"HKCU\A", "x")!.Data);
    }

    [Fact]
    public void Apply_rolls_back_when_one_write_fails()
    {
        var r = new FakeRegistry { FailOn = "stopp" };
        Assert.Throws<UnauthorizedAccessException>(() => RegEngine.Apply(r, new[] { new RegWrite(@"HKCU\A", "x", RegValue.DWord(0)), new RegWrite(@"HKCU\A", "stopp", RegValue.DWord(0)) }));
        Assert.False(r.KeyExists(@"HKCU\A"));
    }

    public static IEnumerable<object[]> AllTweaks() => Tweaks.Tune.Concat(Tweaks.Simplify).Select(t => new object[] { t.Id });

    [Theory, MemberData(nameof(AllTweaks))]
    public void Every_tweak_reads_back_what_it_wrote_and_can_be_undone(string id)
    {
        var t = Tweaks.Tune.Concat(Tweaks.Simplify).Single(x => x.Id == id);
        var r = new FakeRegistry();
        var before = t.IsOn(r);
        var a = RegEngine.Apply(r, t.Set(r, !before));
        Assert.Equal(!before, t.IsOn(r));
        var b = RegEngine.Apply(r, t.Set(r, before));
        Assert.Equal(before, t.IsOn(r));
        RegEngine.Undo(r, b);
        RegEngine.Undo(r, a);
        Assert.Equal(before, t.IsOn(r));
        Assert.Equal(2, r.Keys.Count);
    }

    [Fact]
    public void Turning_off_the_classic_menu_removes_the_key()
    {
        var t = Tweaks.Simplify.Single(x => x.Id == "menu");
        var r = new FakeRegistry();
        RegEngine.Apply(r, t.Set(r, true));
        RegEngine.Apply(r, t.Set(r, false));
        Assert.DoesNotContain(r.Keys.Keys, k => k.EndsWith("InprocServer32"));
    }

    [Theory]
    [InlineData(null, "A=1;")]
    [InlineData("VRROptimizeEnable=1;A=0;", "VRROptimizeEnable=1;A=1;")]
    public void Option_strings_keep_other_options(string? before, string after) => Assert.Equal(after, Tweaks.WithOption(before, "A", "1"));

    [Fact]
    public void Startup_state_matches_task_manager_format()
    {
        Assert.True(Startup.IsEnabled(null));
        Assert.True(Startup.IsEnabled(RegValue.Bytes(new byte[] { 6, 0, 0, 0 })));
        var off = Startup.State(false, DateTime.UtcNow);
        Assert.False(Startup.IsEnabled(off));
        Assert.Equal(12, off.ToBytes().Length);
        Assert.True(Startup.IsEnabled(Startup.State(true, DateTime.UtcNow)));
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\A\\a.exe\" --tyst", @"C:\Program Files\A\a.exe")]
    [InlineData(@"C:\A\b.exe /x", @"C:\A\b.exe")]
    public void Exe_path_is_found_in_command(string cmd, string exe) => Assert.Equal(exe, Startup.ExePath(cmd));

    [Fact]
    public void Winget_table_is_read_by_position()
    {
        var o = "   - \r   \\ \r\r\n" +
                "Namn                ID               Version   Tillgänglig  Källa\r\n" +
                "-------------------------------------------------------------------\r\n" +
                "7-Zip 24.07 (x64)   7zip.7zip        24.07     24.09        winget\r\n" +
                "Ett långt program   Foo.Barbarbarba… 1.0       2.0          winget\r\n" +
                "Okänd               Foo.Unknown      < 3.1     4.0          winget\r\n" +
                "3 uppgraderingar är tillgängliga.\r\n";
        var l = Winget.Parse(o);
        Assert.Equal(3, l.Count);
        Assert.Equal(("7-Zip 24.07 (x64)", "7zip.7zip", "24.07", "24.09", "winget"), (l[0].Name, l[0].Id, l[0].From, l[0].To, l[0].Source));
        Assert.True(l[0].Installable);
        Assert.False(l[1].Installable);
        Assert.Equal("< 3.1", l[2].From);
        Assert.Empty(Winget.Parse("Inget installerat paket hittades.\r\n"));
    }

    [Fact]
    public void An_id_that_could_change_the_command_is_refused() => Assert.False(new AppUpdate { Id = "a --all" }.Installable);

    [Fact]
    public void Walk_skips_new_files_and_never_follows_links()
    {
        var d = Temp(); var outside = Temp();
        try
        {
            File.WriteAllText(Path.Combine(outside, "viktig.txt"), "x");
            Directory.CreateDirectory(Path.Combine(d, "sub"));
            File.WriteAllText(Path.Combine(d, "sub", "a.tmp"), "x");
#if NET
            Directory.CreateSymbolicLink(Path.Combine(d, "lank"), outside);
#else
            Run.Must(Run.System32("cmd.exe"), $"/c mklink /J \"{Path.Combine(d, "lank")}\" \"{outside}\"");
#endif
            Assert.Empty(Files.Walk(d, TimeSpan.FromDays(1), DateTime.Now));
            Assert.Equal(new[] { "a.tmp" }, Files.Walk(d, TimeSpan.FromDays(1), DateTime.Now.AddDays(2)).Select(f => f.Name));
        }
        finally { Directory.Delete(Path.Combine(d, "lank")); Directory.Delete(d, true); Assert.True(File.Exists(Path.Combine(outside, "viktig.txt"))); Directory.Delete(outside, true); }
    }

    [Fact]
    public void Store_round_trips_history_and_keeps_a_broken_file()
    {
        var d = Temp();
        try
        {
            var s = new Store(d);
            var e = new HistoryEntry { Title = "Å", Reg = { new RegChange { Path = @"HKCU\A", Name = "x", New = RegValue.DWord(1), CreatedKeys = { @"HKCU\A" } } } };
            s.Save("historik", new List<HistoryEntry> { e });
            s.Save("historik", new List<HistoryEntry> { e });
            var back = s.Load<List<HistoryEntry>>("historik").Single();
            Assert.Equal("Å", back.Title); Assert.True(back.CanUndo); Assert.Null(back.Reg[0].Old); Assert.Equal("1", back.Reg[0].New!.Data);
            File.WriteAllText(Path.Combine(d, "historik.json"), "{trasig");
            Assert.Empty(s.Load<List<HistoryEntry>>("historik"));
            Assert.True(File.Exists(Path.Combine(d, "historik.json.trasig")));
        }
        finally { Directory.Delete(d, true); }
    }

    static UsbDisk Stick() => new() { Number = 2, Name = "Stick", Id = "1", Bus = "USB", Size = 16_000_000_000 };

    [Fact]
    public void Only_reasonable_usb_sticks_can_be_erased()
    {
        Assert.Null(Stick().Reject);
        var a = Stick(); a.Bus = "NVMe"; Assert.NotNull(a.Reject);
        a = Stick(); a.System = true; Assert.NotNull(a.Reject);
        a = Stick(); a.Size = 2_000_000_000_000; Assert.NotNull(a.Reject);
        a = Stick(); a.Size = 4_000_000_000; Assert.NotNull(a.Reject);
        a = Stick(); a.Id = "2"; Assert.False(a.SameAs(Stick()));
    }

    [Fact]
    public void Paths_cannot_become_code() => Assert.Equal("'a''; Remove-Item x; ''\u2019\u2019'", Run.Q("a'; Remove-Item x; '\u2019"));

    [Fact]
    public void Percent_reads_the_last_number() { Assert.Equal(42, Run.Percent("[= 10.0% ]\r[== 42.7% ]")); Assert.Null(Run.Percent("klart")); }

    [Fact]
    public void Offline_paths_go_to_the_mounted_hives()
    {
        Assert.Equal(@"HKLM\wClean_User\Software\X", OfflineRegistry.Map(@"HKCU\Software\X"));
        Assert.Equal(@"HKLM\wClean_Soft\Policies", OfflineRegistry.Map(@"HKLM\SOFTWARE\Policies"));
        Assert.Throws<ArgumentException>(() => OfflineRegistry.Map(@"HKLM\SYSTEM\X"));
    }
}
