using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace WClean.Core;

public sealed class UsbDisk
{
    public int Number;
    public string Name = "", Id = "", Bus = "", Letters = "";
    public long Size;
    public bool System;

    /// <summary>Bara USB-minnen i rimlig storlek. Större diskar är oftast någons lagring och visas aldrig.</summary>
    public string? Reject =>
        System ? "Windows använder disken." :
        Bus != "USB" ? "Disken är inte ansluten med USB." :
        Size < 7_500_000_000 ? "Minnet behöver vara minst 8 GB." :
        Size > 260_000_000_000 ? "Disken är större än 256 GB." : null;

    public bool SameAs(UsbDisk o) => Number == o.Number && Id == o.Id && Size == o.Size && Name == o.Name;
}

public static class Usb
{
    const long FatMax = uint.MaxValue; // en fil i FAT32 är högst 4 GB minus 1 byte

    public static List<UsbDisk> List(CancellationToken ct = default) =>
        Run.Ps("Get-Disk|%{$n=$_.Number;$l=(Get-Partition -DiskNumber $n -ErrorAction SilentlyContinue|?{$_.DriveLetter}|%{\"$($_.DriveLetter):\"}) -join ' ';" +
               "\"$n`t$($_.FriendlyName)`t$($_.UniqueId)|$($_.SerialNumber)`t$($_.BusType)`t$($_.Size)`t$($_.IsBoot -or $_.IsSystem)`t$l\"}", ct)
           .Select(l => l.Split('\t')).Where(c => c.Length == 7)
           .Select(c => new UsbDisk { Number = int.Parse(c[0]), Name = c[1].Trim(), Id = c[2], Bus = c[3], Size = long.Parse(c[4]), System = c[5] != "False", Letters = c[6] })
           .ToList();

    public static void Write(string iso, UsbDisk disk, Progress2 p, CancellationToken ct)
    {
        if (disk.Reject is { } why) throw new InvalidOperationException(why);
        WriteTo(iso, disk, p, ct);
    }

    /// <summary>Raderar disken. Den som anropar har redan kontrollerat att disken får användas.</summary>
    internal static void WriteTo(string iso, UsbDisk disk, Progress2 p, CancellationToken ct)
    {
        Iso.Mounted(iso, root =>
        {
            var src = Path.Combine(root, "sources");
            var wim = new FileInfo(Path.Combine(src, "install.wim"));
            var split = wim.Exists && wim.Length > FatMax;
            var files = Directory.GetFiles(root, "*", SearchOption.AllDirectories).Select(f => new FileInfo(f)).Where(f => !split || f.FullName != wim.FullName).ToList();
            if (files.FirstOrDefault(f => f.Length > FatMax) is { } big) throw new InvalidOperationException($"{big.Name} är för stor för ett startbart USB-minne. Skapa en ISO i wClean först.");
            if (files.Sum(f => f.Length) + (split ? wim.Length : 0) > Math.Min(disk.Size, 32L << 30) - (200L << 20)) throw new InvalidOperationException("ISO-filen får inte plats på USB-minnet.");

            // Diskar kan byta nummer när något kopplas in eller ur, så kontrollera igen precis före raderingen.
            p.Step("Kontrollerar USB-minnet");
            if (List(ct).SingleOrDefault(d => d.Number == disk.Number) is not { System: false } now || !now.SameAs(disk))
                throw new InvalidOperationException("USB-minnet har bytts ut eller kopplats ur. Ingenting har raderats.");
            ct.ThrowIfCancellationRequested();
            p.Step("Raderar och förbereder USB-minnet");
            var letter = Run.Ps($"$n={disk.Number};if((Get-Disk -Number $n).PartitionStyle -ne 'RAW'){{Clear-Disk -Number $n -RemoveData -RemoveOEM -Confirm:$false}};" +
                "if((Get-Disk -Number $n).PartitionStyle -eq 'RAW'){Initialize-Disk -Number $n -PartitionStyle MBR|Out-Null}else{Set-Disk -Number $n -PartitionStyle MBR};" +
                "$free=(Get-Disk -Number $n).LargestFreeExtent;$a=@{DiskNumber=$n;IsActive=$true;AssignDriveLetter=$true};" +
                "if($free -gt 32GB){$a.Size=32000MB}else{$a.UseMaximumSize=$true};" +
                "$q=New-Partition @a;$q|Format-Volume -FileSystem FAT32 -NewFileSystemLabel WCLEAN -Confirm:$false|Out-Null;(Get-Partition -DiskNumber $n -PartitionNumber $q.PartitionNumber).DriveLetter").Last();
            var to = letter + @":\";
            p.Step("Kopierar Windows till USB-minnet");
            Iso.Copy(root, to, ct, split ? new[] { "install.wim" } : Array.Empty<string>());
            if (split)
            {
                p.Step("Delar upp och kopierar Windows-avbilden");
                Run.Must(Run.System32("dism.exe"), $"/English /Split-Image /ImageFile:\"{wim.FullName}\" /SWMFile:\"{to}sources\\install.swm\" /FileSize:3800 /CheckIntegrity", ct, p.Text);
            }
            p.Step("Kontrollerar kopian");
            foreach (var f in files)
            {
                ct.ThrowIfCancellationRequested();
                var c = new FileInfo(to + f.FullName.Substring(root.Length));
                if (!c.Exists || c.Length != f.Length) throw new IOException($"{f.Name} kopierades inte rätt. Prova ett annat USB-minne.");
            }
            Run.Ps($"Write-VolumeCache -DriveLetter {letter}");
            return 0;
        });
    }
}
