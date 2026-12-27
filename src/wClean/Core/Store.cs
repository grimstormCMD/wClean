using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace WClean.Core;

[DataContract]
public sealed class HistoryEntry
{
    [DataMember] public string Id { get; set; } = Guid.NewGuid().ToString("N");
    [DataMember] public DateTime At { get; set; } = DateTime.Now;
    [DataMember] public string Title { get; set; } = "";
    [DataMember] public string Text { get; set; } = "";
    [DataMember] public string Note { get; set; } = "";
    [DataMember] public bool Undone { get; set; }
    [DataMember] public List<RegChange> Reg { get; set; } = new();
    public bool CanUndo => !Undone && Reg.Count > 0;
}

[DataContract]
public sealed class Settings
{
    [DataMember] public string Theme { get; set; } = "auto";
    [DataMember] public bool MuteToasts { get; set; } = true;
    /// <summary>Användarens val per processnamn. Saknas namnet gäller förvalet.</summary>
    [DataMember] public Dictionary<string, bool> Damp { get; set; } = new();
}

/// <summary>Sparar till en temporär fil först, så att ett avbrott aldrig lämnar en halv fil.</summary>
public sealed class Store
{
    readonly string dir;
    public Store(string? dir = null)
    {
        this.dir = dir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "wClean");
        Directory.CreateDirectory(this.dir);
    }

    public T Load<T>(string name) where T : class, new()
    {
        var file = Path.Combine(dir, name + ".json");
        if (!File.Exists(file)) return new T();
        try
        {
            using var s = File.OpenRead(file);
            return (T?)new DataContractJsonSerializer(typeof(T)).ReadObject(s) ?? new T();
        }
        catch (SerializationException)
        {
            // Behåll den trasiga filen, den kan innehålla värden som behövs för att ångra.
            File.Copy(file, file + ".trasig", true);
            return new T();
        }
    }

    public void Save<T>(string name, T value) where T : class
    {
        var file = Path.Combine(dir, name + ".json");
        var tmp = file + ".ny";
        using (var s = File.Create(tmp)) { new DataContractJsonSerializer(typeof(T)).WriteObject(s, value); s.Flush(true); }
        if (File.Exists(file)) File.Replace(tmp, file, null); else File.Move(tmp, file);
    }

    public void Delete(string name) => File.Delete(Path.Combine(dir, name + ".json"));
}
