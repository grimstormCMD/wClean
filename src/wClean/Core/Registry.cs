using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using Microsoft.Win32;

namespace WClean.Core;

/// <summary>Ett registervärde i en form som går att spara i historiken.</summary>
[DataContract]
public sealed class RegValue
{
    [DataMember] public string Kind { get; set; } = "";
    [DataMember] public string Data { get; set; } = "";

    public static RegValue DWord(int v) => new() { Kind = "DWord", Data = v.ToString(CultureInfo.InvariantCulture) };
    public static RegValue Text(string v) => new() { Kind = "String", Data = v };
    public static RegValue Bytes(byte[] v) => new() { Kind = "Binary", Data = BitConverter.ToString(v).Replace("-", "") };

    public static RegValue? From(object? raw, RegistryValueKind kind) => raw switch
    {
        null => null,
        int i => DWord(i),
        long l => new RegValue { Kind = "QWord", Data = l.ToString(CultureInfo.InvariantCulture) },
        byte[] b => Bytes(b),
        string s => new RegValue { Kind = kind == RegistryValueKind.ExpandString ? "ExpandString" : "String", Data = s },
        string[] m => new RegValue { Kind = "MultiString", Data = string.Join("\0", m) },
        _ => throw new NotSupportedException("Okänd registertyp: " + kind)
    };

    public RegistryValueKind NativeKind => (RegistryValueKind)Enum.Parse(typeof(RegistryValueKind), Kind);

    public byte[] ToBytes() => Enumerable.Range(0, Data.Length / 2).Select(i => Convert.ToByte(Data.Substring(i * 2, 2), 16)).ToArray();

    public object ToNative() => Kind switch
    {
        "DWord" => int.Parse(Data, CultureInfo.InvariantCulture),
        "QWord" => long.Parse(Data, CultureInfo.InvariantCulture),
        "Binary" => ToBytes(),
        "MultiString" => Data.Split('\0'),
        _ => Data
    };

    public static bool Same(RegValue? a, RegValue? b) => a is null ? b is null : b is not null && a.Kind == b.Kind && a.Data == b.Data;
}

public interface IRegistry
{
    RegValue? Get(string path, string name);
    /// <summary>Skriver värdet. Null tar bort det.</summary>
    void Set(string path, string name, RegValue? value);
    bool KeyExists(string path);
    /// <summary>Tar bort nyckeln bara om den är helt tom.</summary>
    void DeleteKeyIfEmpty(string path);
    IReadOnlyList<string> ValueNames(string path);
}

/// <summary>Sökvägar skrivs HKCU\... eller HKLM\... och läses alltid i 64-bitarsvyn.</summary>
public sealed class WinRegistry : IRegistry
{
    static (RegistryKey root, string sub) Open(string path)
    {
        var i = path.IndexOf('\\');
        var hive = path.Substring(0, i) switch
        {
            "HKCU" => RegistryHive.CurrentUser,
            "HKLM" => RegistryHive.LocalMachine,
            var x => throw new ArgumentException("Okänd registergren: " + x)
        };
        return (RegistryKey.OpenBaseKey(hive, RegistryView.Registry64), path.Substring(i + 1));
    }

    public RegValue? Get(string path, string name)
    {
        var (root, sub) = Open(path);
        using (root)
        using (var k = root.OpenSubKey(sub))
        {
            var raw = k?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            return raw is null ? null : RegValue.From(raw, k!.GetValueKind(name));
        }
    }

    public void Set(string path, string name, RegValue? value)
    {
        var (root, sub) = Open(path);
        using (root)
        {
            if (value is null)
            {
                using var k = root.OpenSubKey(sub, true);
                k?.DeleteValue(name, false);
                return;
            }
            using var c = root.CreateSubKey(sub, true) ?? throw new InvalidOperationException("Kunde inte öppna " + path);
            c.SetValue(name, value.ToNative(), value.NativeKind);
        }
    }

    public bool KeyExists(string path)
    {
        var (root, sub) = Open(path);
        using (root) using (var k = root.OpenSubKey(sub)) return k is not null;
    }

    public void DeleteKeyIfEmpty(string path)
    {
        var (root, sub) = Open(path);
        using (root)
        {
            using (var k = root.OpenSubKey(sub)) if (k is null || k.ValueCount > 0 || k.SubKeyCount > 0) return;
            root.DeleteSubKey(sub, false);
        }
    }

    public IReadOnlyList<string> ValueNames(string path)
    {
        var (root, sub) = Open(path);
        using (root) using (var k = root.OpenSubKey(sub)) return k?.GetValueNames() ?? Array.Empty<string>();
    }
}

public sealed class RegWrite
{
    public RegWrite(string path, string name, RegValue? value) { Path = path; Name = name; Value = value; }
    public string Path { get; }
    public string Name { get; }
    public RegValue? Value { get; }
    /// <summary>Ta även bort nyckeln om den blir tom. Behövs där själva nyckeln har betydelse.</summary>
    public bool Prune { get; set; }
}

[DataContract]
public sealed class RegChange
{
    [DataMember] public string Path { get; set; } = "";
    [DataMember] public string Name { get; set; } = "";
    [DataMember] public RegValue? Old { get; set; }
    [DataMember] public RegValue? New { get; set; }
    /// <summary>Nycklar som inte fanns tidigare, den djupaste först.</summary>
    [DataMember] public List<string> CreatedKeys { get; set; } = new();
}

public static class RegEngine
{
    /// <summary>Gör alla ändringar eller ingen. Tidigare värden följer med i svaret.</summary>
    public static List<RegChange> Apply(IRegistry reg, IEnumerable<RegWrite> writes)
    {
        var done = new List<RegChange>();
        try
        {
            foreach (var w in writes)
            {
                var old = reg.Get(w.Path, w.Name);
                if (RegValue.Same(old, w.Value)) continue;
                var change = new RegChange { Path = w.Path, Name = w.Name, Old = old, New = w.Value };
                if (w.Value is not null)
                    for (var p = w.Path; p.IndexOf('\\') > 0 && !reg.KeyExists(p); p = p.Substring(0, p.LastIndexOf('\\')))
                        change.CreatedKeys.Add(p);
                done.Add(change);
                reg.Set(w.Path, w.Name, w.Value);
                if (w.Prune && w.Value is null) reg.DeleteKeyIfEmpty(w.Path);
            }
            return done;
        }
        catch
        {
            Undo(reg, done);
            throw;
        }
    }

    /// <summary>Återställer. Värden som någon annan har ändrat sedan dess lämnas orörda och räknas i svaret.</summary>
    public static int Undo(IRegistry reg, IEnumerable<RegChange> changes)
    {
        var skipped = 0;
        foreach (var c in changes.Reverse())
        {
            var now = reg.Get(c.Path, c.Name);
            if (RegValue.Same(now, c.Old)) { }
            else if (!RegValue.Same(now, c.New)) { skipped++; continue; }
            else reg.Set(c.Path, c.Name, c.Old);
            foreach (var k in c.CreatedKeys) reg.DeleteKeyIfEmpty(k);
        }
        return skipped;
    }
}
