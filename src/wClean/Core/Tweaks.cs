using System;
using System.Collections.Generic;
using System.Linq;

namespace WClean.Core;

public sealed class Tweak
{
    public string Id = "", Group = "", Name = "", Desc = "", After = "";
    /// <summary>Kan läggas in i en ny Windows-installation.</summary>
    public bool ForIso;
    public Func<IRegistry, bool> IsOn = _ => false;
    public Func<IRegistry, bool, IEnumerable<RegWrite>> Set = (_, _) => Array.Empty<RegWrite>();
}

public static class Tweaks
{
    const string Cv = @"HKCU\Software\Microsoft\Windows\CurrentVersion";
    const string Adv = Cv + @"\Explorer\Advanced";
    const string Menu = @"HKCU\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32";
    const string Gpu = @"HKCU\Software\Microsoft\DirectX\UserGpuPreferences";

    static Tweak Flag(string id, string group, string name, string desc, bool defaultOn, bool iso, string after, int on, int off, params (string path, string name)[] keys) => new()
    {
        Id = id, Group = group, Name = name, Desc = desc, After = after, ForIso = iso,
        // På om minst ett värde är på. Av kräver att alla är av.
        IsOn = r => keys.Any(k => r.Get(k.path, k.name) is { Kind: "DWord" } v ? (int)v.ToNative() != off : defaultOn),
        Set = (_, want) => keys.Select(k => new RegWrite(k.path, k.name, RegValue.DWord(want ? on : off)))
    };

    /// <summary>Byter ett val i en sträng av typen "A=1;B=0;" och lämnar resten.</summary>
    public static string WithOption(string? s, string key, string value)
    {
        var parts = (s ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Where(p => !p.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)).ToList();
        parts.Add(key + "=" + value);
        return string.Join(";", parts) + ";";
    }

    public static readonly IReadOnlyList<Tweak> Tune = new[]
    {
        Flag("trans", "Utseende", "Genomskinliga fönster", "Stäng av för ett enklare och lite snabbare utseende.", true, false, "", 1, 0, (Cv + @"\Themes\Personalize", "EnableTransparency")),
        new Tweak
        {
            Id = "anim", Group = "Utseende", Name = "Animerade fönster", Desc = "Fönster glider när de minimeras och förstoras.", After = "Gäller efter nästa inloggning.",
            IsOn = r => r.Get(@"HKCU\Control Panel\Desktop\WindowMetrics", "MinAnimate")?.Data != "0",
            Set = (_, on) => new[] { new RegWrite(@"HKCU\Control Panel\Desktop\WindowMetrics", "MinAnimate", RegValue.Text(on ? "1" : "0")) }
        },
        Flag("gamemode", "Spel", "Spelläge i Windows", "Windows prioriterar spelet du kör.", true, false, "", 1, 0, (@"HKCU\Software\Microsoft\GameBar", "AutoGameModeEnabled")),
        new Tweak
        {
            Id = "windowed", Group = "Spel", Name = "Optimering för spel i fönster", Desc = "Kortare fördröjning i spel med DirectX 10 och 11.", After = "Starta om spelet.",
            IsOn = r => (r.Get(Gpu, "DirectXUserGlobalSettings")?.Data ?? "").IndexOf("SwapEffectUpgradeEnable=1", StringComparison.OrdinalIgnoreCase) >= 0,
            Set = (r, on) => new[] { new RegWrite(Gpu, "DirectXUserGlobalSettings", RegValue.Text(WithOption(r.Get(Gpu, "DirectXUserGlobalSettings")?.Data, "SwapEffectUpgradeEnable", on ? "1" : "0"))) }
        },
        new Tweak
        {
            Id = "hags", Group = "Spel", Name = "GPU-schemaläggning", Desc = "Låter grafikkortet avlasta processorn. Visas bara när drivrutinen stöder det.", After = "Kräver omstart.",
            IsOn = r => r.Get(Hags, "HwSchMode")?.Data == "2",
            Set = (_, on) => new[] { new RegWrite(Hags, "HwSchMode", RegValue.DWord(on ? 2 : 1)) }
        }
    };
    const string Hags = @"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers";

    /// <summary>Drivrutinen skapar värdet när funktionen stöds.</summary>
    public static bool Available(Tweak t, IRegistry r) => t.Id != "hags" || r.Get(Hags, "HwSchMode") is not null;

    const string Cdm = Cv + @"\ContentDeliveryManager";
    public static readonly IReadOnlyList<Tweak> Simplify = new[]
    {
        Flag("ads", "Mindre störningar", "Reklam och förslag i Windows", "Tips i Start, Inställningar och på låsskärmen.", true, true, "", 1, 0,
            (Cdm, "SubscribedContent-338387Enabled"), (Cdm, "SubscribedContent-338388Enabled"), (Cdm, "SubscribedContent-338389Enabled"), (Cdm, "SubscribedContent-338393Enabled"),
            (Cdm, "SubscribedContent-353694Enabled"), (Cdm, "SubscribedContent-353696Enabled"), (Cdm, "SystemPaneSuggestionsEnabled"), (Cdm, "SoftLandingEnabled"),
            (Cv + @"\UserProfileEngagement", "ScoobeSystemSettingEnabled"), (Adv, "Start_IrisRecommendations")),
        Flag("adid", "Mindre störningar", "Annons-id", "Låter appar visa anpassad reklam.", true, true, "", 1, 0, (Cv + @"\AdvertisingInfo", "Enabled")),
        Flag("tailored", "Mindre störningar", "Erbjudanden från diagnostikdata", "Låter Microsoft anpassa tips efter hur du använder datorn.", true, true, "", 1, 0, (Cv + @"\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled")),
        new Tweak
        {
            Id = "menu", Group = "Skrivbordet", Name = "Full högerklicksmeny direkt", Desc = "Du slipper Visa fler alternativ.", After = "Gäller efter nästa inloggning.", ForIso = true,
            IsOn = r => r.Get(Menu, "") is not null,
            Set = (_, on) => new[] { new RegWrite(Menu, "", on ? RegValue.Text("") : null) { Prune = true } }
        },
        new Tweak
        {
            Id = "left", Group = "Skrivbordet", Name = "Startknappen till vänster", Desc = "Annars ligger den i mitten.", ForIso = true,
            IsOn = r => r.Get(Adv, "TaskbarAl")?.Data == "0",
            Set = (_, on) => new[] { new RegWrite(Adv, "TaskbarAl", RegValue.DWord(on ? 0 : 1)) }
        },
        Flag("ext", "Skrivbordet", "Visa filändelser", "Du ser till exempel .exe och .pdf i Utforskaren.", false, true, "Öppna ett nytt fönster i Utforskaren.", 0, 1, (Adv, "HideFileExt")),
        Flag("widgets", "Skrivbordet", "Widgetar i aktivitetsfältet", "Nyheter och väder. Gäller alla som använder datorn.", true, true, "Gäller efter omstart.", 1, 0, (@"HKLM\SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests"))
    };
}
