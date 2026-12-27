using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace WClean.Ui;

/// <summary>Små byggklossar för vyerna. Färger hämtas ur temat så att de byts direkt.</summary>
static class H
{
    static readonly Dictionary<string, (string light, string dark)> Colors = new()
    {
        ["Bg"] = ("#FFFFFF", "#0B1C1E"), ["Ink"] = ("#10292B", "#E6F2F0"), ["Mut"] = ("#466163", "#9DBAB8"), ["Side"] = ("#F1F8F6", "#10272A"), ["Line"] = ("#D3E2E0", "#264144"),
        ["Sel"] = ("#D5F0EC", "#1B4A4D"), ["Hov"] = ("#E6F5F2", "#17383B"), ["Warn"] = ("#A63A12", "#FF9A76"), ["Ok"] = ("#0B5A5F", "#7FD6CD"), ["Pri"] = ("#063B3F", "#D5F0EC"),
        ["PriText"] = ("#FFFFFF", "#063B3F"), ["Edge"] = ("#8AA5A4", "#57807F"), ["On"] = ("#0B7A78", "#1F918D"), ["Off"] = ("#6D8786", "#557170"), ["Toast"] = ("#10292B", "#1F5659")
    };

    public static SolidColorBrush Hex(string s) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(s)); b.Freeze(); return b; }

    public static void Theme(ResourceDictionary r, bool dark) { foreach (var c in Colors) r[c.Key] = Hex(dark ? c.Value.dark : c.Value.light); }

    public static TextBlock Text(string s, double size = 15, string color = "Ink", bool bold = false)
    {
        var t = new TextBlock { Text = s, FontSize = size, TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal };
        t.SetResourceReference(TextBlock.ForegroundProperty, color);
        return t;
    }

    public static T At<T>(this T e, double l = 0, double t = 0, double r = 0, double b = 0) where T : FrameworkElement { e.Margin = new Thickness(l, t, r, b); return e; }

    public static StackPanel Stack(params UIElement?[] kids) { var p = new StackPanel(); foreach (var k in kids) if (k is not null) p.Children.Add(k); return p; }

    public static WrapPanel Wrap(params UIElement?[] kids) { var p = new WrapPanel(); foreach (var k in kids) if (k is not null) p.Children.Add(k); return p; }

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
        s.Click += (_, _) => change(s.IsChecked == true);
        return s;
    }

    /// <summary>En rad med namn och förklaring till vänster och ett värde och en kontroll till höger.</summary>
    public static Border Row(string name, string desc, UIElement? value = null, UIElement? control = null)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MaxWidth = 260 });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(Stack(Text(name, 15, "Ink", true), desc.Length > 0 ? Text(desc, 14, "Mut") : null));
        void Put(UIElement? e, int col) { if (e is not FrameworkElement f) return; Grid.SetColumn(f, col); f.VerticalAlignment = VerticalAlignment.Center; f.Margin = new Thickness(16, 0, 0, 0); g.Children.Add(f); }
        Put(value, 1); Put(control, 2);
        var b = new Border { Child = g, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 11, 0, 11), MinHeight = 60 };
        b.SetResourceReference(Border.BorderBrushProperty, "Line");
        return b;
    }

    public static StackPanel Page(string title, string intro, params UIElement?[] kids)
    {
        var h = Text(title, 36, "Ink", true);
        var p = Stack(new UIElement?[] { h, Text(intro, 15, "Mut").At(0, 8, 0, 0) }.Concat(kids).ToArray());
        ((TextBlock)p.Children[1]).MaxWidth = 640;
        ((TextBlock)p.Children[1]).HorizontalAlignment = HorizontalAlignment.Left;
        p.Margin = new Thickness(44, 32, 44, 44);
        p.MaxWidth = 900;
        p.HorizontalAlignment = HorizontalAlignment.Stretch;
        return p;
    }

    public static TextBlock Head(string s)
    {
        var t = Text(s, 19, "Ink", true).At(0, 30, 0, 10);
        return t;
    }
}
