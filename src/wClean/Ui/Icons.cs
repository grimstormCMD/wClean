using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WClean.Ui;

/// <summary>Programmens egna ikoner. Hämtas i bakgrunden och sparas, så att listorna ritas direkt.</summary>
static class Icons
{
    static readonly ConcurrentDictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? Of(string path) => path.Length == 0 ? null : Cache.GetOrAdd(path, Read);

    static ImageSource? Read(string path)
    {
        if (!File.Exists(path)) return null;
        var i = new FileInfoData();
        const uint icon = 0x100;
        if (SHGetFileInfo(path, 0, ref i, (uint)Marshal.SizeOf(i), icon) == IntPtr.Zero || i.Icon == IntPtr.Zero) return null;
        try { var b = Imaging.CreateBitmapSourceFromHIcon(i.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); b.Freeze(); return b; }
        catch (Exception e) when (e is COMException or ArgumentException) { return null; }
        finally { DestroyIcon(i.Icon); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct FileInfoData
    {
        public IntPtr Icon; public int Index; public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string Type;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SHGetFileInfo(string path, uint attr, ref FileInfoData info, uint size, uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
}
