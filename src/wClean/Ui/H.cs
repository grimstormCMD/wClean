using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace WClean.Ui;

/// <summary>Små byggklossar för vyerna. Färger hämtas ur temat så att de byts direkt.</summary>
static class H
{
    // Blått är wClean, bärnsten är kraft som går att få tillbaka. Bärnsten används inte till något annat.
    public const string Amber = "#FFB627";
    static readonly Dictionary<string, (string light, string dark)> Colors = new()
    {
        ["Bg"] = ("#EEF2F8", "#0E1525"), ["Surf"] = ("#FFFFFF", "#172036"), ["Side"] = ("#E1E8F3", "#0A101D"), ["Ink"] = ("#101B33", "#EDF2FC"), ["Mut"] = ("#55617A", "#A3B0C9"),
        ["Line"] = ("#E3E8F1", "#263253"), ["Edge"] = ("#B4C0D4", "#435278"), ["Sel"] = ("#FFFFFF", "#1D2947"), ["Hov"] = ("#D5DEED", "#151E34"),
        ["Pri"] = ("#1F55D6", "#7BA3FF"), ["PriText"] = ("#FFFFFF", "#0A1530"), ["Tile"] = ("#E5ECFC", "#223059"), ["TileInk"] = ("#1F55D6", "#A6C1FF"),
        ["Warn"] = ("#A63C08", "#FFB08A"), ["WarnTile"] = ("#FCE9DF", "#43291F"), ["Ok"] = ("#176445", "#7ED9AE"), ["On"] = ("#1F55D6", "#4A7DF2"), ["Off"] = ("#78859C", "#56658A"),
        ["Hero"] = ("#12234A", "#17264F"), ["HeroOn"] = ("#1F55D6", "#2249B4"), ["Toast"] = ("#12234A", "#263660")
    };

    public static readonly FontFamily Symbols = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    public static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");

    public static SolidColorBrush Hex(string s) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(s)); b.Freeze(); return b; }

    public static void Theme(ResourceDictionary r, bool dark) { foreach (var c in Colors) r[c.Key] = Hex(dark ? c.Value.dark : c.Value.light); }

    public static TextBlock Text(string s, double size = 14, string color = "Ink", bool bold = false)
    {
        var t = new TextBlock { Text = s, FontSize = size, TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
        t.SetResourceReference(TextBlock.ForegroundProperty, color);
        return t;
    }

    public static T At<T>(this T e, double l = 0, double t = 0, double r = 0, double b = 0) where T : FrameworkElement { e.Margin = new Thickness(l, t, r, b); return e; }

    public static StackPanel Stack(params UIElement?[] kids) { var p = new StackPanel(); foreach (var k in kids) if (k is not null) p.Children.Add(k); return p; }

    public static WrapPanel Wrap(params UIElement?[] kids) { var p = new WrapPanel(); foreach (var k in kids) if (k is not null) p.Children.Add(k); return p; }

    /// <summary>En symbol ur Windows egen ikonfont.</summary>
    public static TextBlock Glyph(string code, double size = 16, string color = "Ink")
    {
        var t = Text(code, size, color);
        t.FontFamily = Symbols; t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center;
        return t;
    }

    static Border Square(UIElement child, string color)
    {
        var b = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(9), Child = child };
        b.SetResourceReference(Border.BackgroundProperty, color);
        return b;
    }
    public static Border Tile(string code, bool warn = false) => Square(Glyph(code, 17, warn ? "Warn" : "TileInk"), warn ? "WarnTile" : "Tile");

    /// <summary>Programmets egen ikon, eller första bokstaven när ikonen saknas.</summary>
    public static FrameworkElement AppTile(string name, string path = "")
    {
        if (Icons.Of(path) is { } src)
        {
            var i = new Image { Source = src, Width = 28, Height = 28 };
            RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality);
            return new Border { Width = 36, Height = 36, Child = i };
        }
        var c = name.FirstOrDefault(char.IsLetterOrDigit);
        var t = Text(c == 0 ? "" : char.ToUpperInvariant(c).ToString(), 16, "TileInk", true);
        t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center;
        return Square(t, "Tile");
    }

    /// <summary>Märket: samma rutor som i prestandavyn.</summary>
    public static FrameworkElement Mark()
    {
        var g = new UniformGrid { Rows = 3, Columns = 3, Margin = new Thickness(5) };
        for (var i = 0; i < 9; i++) g.Children.Add(new Border { Margin = new Thickness(1), CornerRadius = new CornerRadius(1.5), Background = Hex(i == 2 ? Amber : i is 0 or 1 or 5 ? "#6E95EA" : "#FFFFFF") });
        return new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(7), Background = Hex("#1F55D6"), Child = g };
    }

    public static Button Btn(string text, Action click, string style = "Btn")
    {
        var b = new Button { Content = text };
        b.SetResourceReference(FrameworkElement.StyleProperty, style);
        b.Click += (_, _) => click();
        return b;
    }

    public static ToggleButton Switch(string name, bool on, Action<bool> change, bool enabled = true)
    {
        var s = new ToggleButton { IsChecked = on, IsEnabled = enabled, VerticalAlignment = VerticalAlignment.Center };
        s.SetResourceReference(FrameworkElement.StyleProperty, "Switch");
        AutomationProperties.SetName(s, name);
        s.Click += (_, _) =>
        {
            // Knoppen glider bara om användaren har animationer på i Windows.
            if (SystemParameters.ClientAreaAnimation && s.Template.FindName("k", s) is UIElement k)
            {
                var move = new TranslateTransform();
                k.RenderTransform = move;
                move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(s.IsChecked == true ? -20 : 20, 0, TimeSpan.FromMilliseconds(140)) { EasingFunction = new CubicEase() });
            }
            change(s.IsChecked == true);
        };
        return s;
    }

    /// <summary>En rad med ikon, namn och förklaring till vänster och ett värde och en kontroll till höger.</summary>
    public static Border Row(string name, string desc, UIElement? value = null, UIElement? control = null, UIElement? icon = null)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = Stack(Text(name, 14, "Ink", true), desc.Length > 0 ? Text(desc, 13, "Mut").At(0, 2) : null);
        text.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(text, 1);
        g.Children.Add(text);
        void Put(UIElement? e, int col, double left, double right) { if (e is not FrameworkElement f) return; Grid.SetColumn(f, col); f.VerticalAlignment = VerticalAlignment.Center; f.Margin = new Thickness(left, 0, right, 0); g.Children.Add(f); }
        // Gränsen sitter på texten och inte på kolumnen. Annars klipps lång text i stället för att radbrytas.
        if (value is TextBlock v) { v.MaxWidth = 240; v.TextAlignment = TextAlignment.Right; }
        Put(icon, 0, 0, 14); Put(value, 2, 16, 0); Put(control, 3, 16, 0);
        var b = new Border { Child = g, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(18, 11, 18, 11), MinHeight = 62 };
        b.SetResourceReference(Border.BorderBrushProperty, "Line");
        return b;
    }

    /// <summary>En yta som håller ihop rader som hör till samma sak.</summary>
    public static Border Card(params UIElement?[] rows)
    {
        var s = Stack(rows);
        if (s.Children.Count > 0 && s.Children[0] is Border first) first.BorderThickness = new Thickness(0);
        var b = new Border { Child = s, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1) };
        b.SetResourceReference(Border.BackgroundProperty, "Surf");
        b.SetResourceReference(Border.BorderBrushProperty, "Line");
        return b;
    }
    public static Border Card(IEnumerable<UIElement> rows) => Card(rows.ToArray<UIElement?>());

    /// <summary>Visas i stället för en lista som är tom eller inte är klar.</summary>
    public static Border Empty(string code, string text)
    {
        var t = Text(text, 14, "Mut"); t.TextAlignment = TextAlignment.Center; t.MaxWidth = 460;
        return Card(new Border { Padding = new Thickness(24, 30, 24, 30), Child = Stack(Glyph(code, 28, "TileInk").At(0, 0, 0, 12), t) });
    }

    /// <summary>Tal med en liten stapel under.</summary>
    public static StackPanel Meter(string text, double percent)
    {
        var t = Text(text, 14, "Ink", true); t.HorizontalAlignment = HorizontalAlignment.Right;
        var fill = new Border { CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = 72 * Math.Min(100, Math.Max(0, percent)) / 100 };
        fill.SetResourceReference(Border.BackgroundProperty, "Pri");
        var track = new Border { Width = 72, Height = 4, CornerRadius = new CornerRadius(2), Child = fill, Margin = new Thickness(0, 5, 0, 0) };
        track.SetResourceReference(Border.BackgroundProperty, "Line");
        return Stack(t, track);
    }

    public static StackPanel Page(string title, string intro, params UIElement?[] kids)
    {
        var h = Text(title, 32, "Ink", true); h.FontFamily = Display;
        var i = Text(intro, 15, "Mut").At(0, 6); i.MaxWidth = 640; i.HorizontalAlignment = HorizontalAlignment.Left;
        var p = Stack(new UIElement?[] { h, i }.Concat(kids).ToArray());
        p.Margin = new Thickness(24, 24, 24, 40);
        p.MaxWidth = 940;
        return p;
    }

    public static TextBlock Head(string s) => Text(s, 16, "Ink", true).At(2, 28, 0, 10);

    /// <summary>Rubrik för ett steg som ska göras i ordning.</summary>
    public static StackPanel Step(int n, string s)
    {
        var no = Text(n.ToString(), 13, "PriText", true); no.HorizontalAlignment = HorizontalAlignment.Center; no.VerticalAlignment = VerticalAlignment.Center;
        var dot = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Child = no }; dot.SetResourceReference(Border.BackgroundProperty, "Pri");
        var t = Text(s, 16, "Ink", true).At(10); t.VerticalAlignment = VerticalAlignment.Center;
        var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 28, 0, 10) };
        p.Children.Add(dot); p.Children.Add(t);
        return p;
    }
}
