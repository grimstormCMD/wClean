using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;

namespace WClean.Core;

public sealed class DriverUpdate
{
    public string Id = "", Title = "", Maker = "", Installed = "";
    public DateTime Date;
    public long Size;
}

/// <summary>Drivrutiner från Windows Update, samma källa som Valfria uppdateringar i Inställningar.</summary>
public static class Drivers
{
    public static List<DriverUpdate> Find()
    {
        var installed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using (var s = new ManagementObjectSearcher("SELECT HardWareID, DriverVersion, DriverDate FROM Win32_PnPSignedDriver"))
            foreach (ManagementBaseObject o in s.Get())
                using (o)
                    if (o["HardWareID"] is string id && o["DriverVersion"] is string v)
                        installed[id] = v + (o["DriverDate"] is string d ? " från " + ManagementDateTimeConverter.ToDateTime(d).Year : "");
        var list = new List<DriverUpdate>();
        foreach (var u in Search())
        {
            string hw = u.DriverHardwareID;
            list.Add(new DriverUpdate
            {
                Id = u.Identity.UpdateID, Title = u.Title, Maker = u.DriverProvider, Date = u.DriverVerDate, Size = (long)u.MaxDownloadSize,
                Installed = installed.TryGetValue(hw, out var v) ? v : ""
            });
        }
        return list;
    }

    static dynamic Session()
    {
        dynamic s = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session", true)!)!;
        s.ClientApplicationID = "wClean";
        return s;
    }

    static IEnumerable<dynamic> Search()
    {
        dynamic res = Session().CreateUpdateSearcher().Search("IsInstalled=0 and Type='Driver' and IsHidden=0");
        for (var i = 0; i < (int)res.Updates.Count; i++) yield return res.Updates.Item(i);
    }

    /// <summary>Installerar valda drivrutiner. Ger antal lyckade och om omstart krävs.</summary>
    public static (int ok, bool reboot) Install(ICollection<string> ids)
    {
        dynamic pick = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.UpdateColl", true)!)!;
        foreach (var u in Search())
            if (ids.Contains((string)u.Identity.UpdateID)) { if (!(bool)u.EulaAccepted) u.AcceptEula(); pick.Add(u); }
        if ((int)pick.Count == 0) return (0, false);
        dynamic s = Session();
        dynamic d = s.CreateUpdateDownloader();
        d.Updates = pick;
        d.Download();
        dynamic inst = s.CreateUpdateInstaller();
        inst.Updates = pick;
        dynamic r = inst.Install();
        var ok = 0;
        for (var i = 0; i < (int)pick.Count; i++) if ((int)r.GetUpdateResult(i).ResultCode == 2) ok++;
        return (ok, (bool)r.RebootRequired);
    }
}

public static class Health
{
    static IEnumerable<ManagementBaseObject> Query(string scope, string q)
    {
        using var s = new ManagementObjectSearcher(scope, q);
        foreach (ManagementBaseObject o in s.Get()) yield return o;
    }

    /// <summary>Rader med namn, beskrivning och läge. En kontroll som inte går att göra visas inte.</summary>
    public static List<(string name, string desc, string val, bool warn)> Read()
    {
        var l = new List<(string, string, string, bool)>();
        void Try(Action a) { try { a(); } catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException or InvalidCastException or FormatException) { } }
        Try(() =>
        {
            var d = new System.IO.DriveInfo(Environment.GetFolderPath(Environment.SpecialFolder.Windows).Substring(0, 3));
            var low = d.AvailableFreeSpace < Math.Max(d.TotalSize / 10, 15L << 30);
            l.Add(("Ledigt utrymme", $"{Fmt.Size(d.AvailableFreeSpace)} av {Fmt.Size(d.TotalSize)} på {d.Name}", low ? "Lite kvar" : "Bra", low));
        });
        Try(() =>
        {
            foreach (var o in Query(@"root\Microsoft\Windows\Storage", "SELECT FriendlyName, MediaType, HealthStatus FROM MSFT_PhysicalDisk"))
            {
                var h = Convert.ToInt32(o["HealthStatus"]); var hdd = Convert.ToInt32(o["MediaType"]) == 3;
                l.Add((((string)o["FriendlyName"]).Trim(), hdd ? "Mekanisk disk. En SSD gör stor skillnad om Windows ligger här." : "Disk", h == 0 ? "Frisk" : h == 1 ? "Varning" : "Fel", h != 0));
            }
        });
        Try(() =>
        {
            foreach (var o in Query(@"root\cimv2", "SELECT TotalVisibleMemorySize, FreePhysicalMemory FROM Win32_OperatingSystem"))
            {
                long t = Convert.ToInt64(o["TotalVisibleMemorySize"]) * 1024, f = Convert.ToInt64(o["FreePhysicalMemory"]) * 1024;
                var low = f < t / 8;
                l.Add(("Minne", $"{Fmt.Size(f)} av {Fmt.Size(t)} är ledigt just nu", low ? "Nästan fullt" : "Bra", low));
            }
        });
        Try(() =>
        {
            var full = Query(@"root\wmi", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity").Sum(o => Convert.ToDouble(o["FullChargedCapacity"]));
            var design = Query(@"root\wmi", "SELECT DesignedCapacity FROM BatteryStaticData").Sum(o => Convert.ToDouble(o["DesignedCapacity"]));
            if (full > 0 && design > 0)
            {
                var p = Math.Min(100, (int)Math.Round(full / design * 100));
                l.Add(("Batteri", $"Håller {p} % av den ursprungliga kapaciteten", p >= 70 ? "Bra" : "Slitet", p < 70));
            }
        });
        Try(() =>
        {
            foreach (var o in Query(@"root\Microsoft\Windows\DeviceGuard", "SELECT SecurityServicesRunning FROM Win32_DeviceGuard"))
            {
                var on = o["SecurityServicesRunning"] is uint[] r && r.Contains(2u);
                l.Add(("Minnesintegritet", "Skyddar datorn men kan sänka prestandan i vissa spel. wClean ändrar den inte.", on ? "På" : "Av", false));
            }
        });
        Try(() =>
        {
            foreach (var o in Query(@"root\cimv2", "SELECT SMBIOSBIOSVersion, ReleaseDate, Manufacturer FROM Win32_BIOS"))
                l.Add(("BIOS", $"Version {o["SMBIOSBIOSVersion"]} från {ManagementDateTimeConverter.ToDateTime((string)o["ReleaseDate"]).Year}. Uppdateras hos {o["Manufacturer"]}, aldrig av wClean.", "Bara visning", false));
        });
        Try(() =>
        {
            foreach (var o in Query(@"root\cimv2", "SELECT Name, DriverVersion, DriverDate FROM Win32_VideoController"))
                if (o["DriverDate"] is string d)
                    l.Add(((string)o["Name"], $"Drivrutin {o["DriverVersion"]} från {ManagementDateTimeConverter.ToDateTime(d).ToString("MMMM yyyy", CultureInfo.GetCultureInfo("sv-SE"))}. Nyare finns ofta hos tillverkaren.", "Grafikkort", false));
        });
        return l;
    }

    /// <summary>Skapar en återställningspunkt. Falskt om systemskyddet är av.</summary>
    public static bool RestorePoint(string text)
    {
        try
        {
            using var c = new ManagementClass(@"root\default", "SystemRestore", null);
            using var p = c.GetMethodParameters("CreateRestorePoint");
            p["Description"] = text; p["RestorePointType"] = 10; p["EventType"] = 100;
            using var r = c.InvokeMethod("CreateRestorePoint", p, null);
            return Convert.ToUInt32(r["ReturnValue"]) == 0;
        }
        catch (Exception e) when (e is ManagementException or COMException) { return false; }
    }

    /// <summary>Den som är inloggad på skrivbordet. Skiljer den sig från wCleans konto gäller valen fel användare.</summary>
    public static bool WrongUser()
    {
        try
        {
            foreach (var o in Query(@"root\cimv2", "SELECT UserName FROM Win32_ComputerSystem"))
                return o["UserName"] is string u && !u.Equals(Environment.UserDomainName + "\\" + Environment.UserName, StringComparison.OrdinalIgnoreCase);
        }
        catch (ManagementException) { }
        return false;
    }
}
