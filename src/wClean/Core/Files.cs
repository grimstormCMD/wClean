using System;
using System.Collections.Generic;
using System.IO;

namespace WClean.Core;

public static class Files
{
    /// <summary>Alla filer under roten. Länkar till andra mappar följs aldrig.</summary>
    public static IEnumerable<FileInfo> Walk(string root, TimeSpan minAge, DateTime now, Func<FileInfo, bool>? only = null)
    {
        var top = new DirectoryInfo(root);
        if (!top.Exists || (top.Attributes & FileAttributes.ReparsePoint) != 0) yield break;
        var stack = new Stack<DirectoryInfo>();
        stack.Push(top);
        while (stack.Count > 0)
        {
            FileSystemInfo[] items;
            try { items = stack.Pop().GetFileSystemInfos(); }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException) { continue; }
            foreach (var i in items)
            {
                if ((i.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (i is DirectoryInfo d) stack.Push(d);
                else if (i is FileInfo f && now - Newest(f) >= minAge && (only is null || only(f))) yield return f;
            }
        }
    }

    // En fil som packats upp nyss kan ha ett gammalt ändringsdatum, så den senaste av tiderna gäller.
    public static DateTime Newest(FileInfo f) => f.CreationTime > f.LastWriteTime ? f.CreationTime : f.LastWriteTime;
}
