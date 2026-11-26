using System.IO;
using System.Runtime.InteropServices;

namespace ImageView.App;

internal static class FolderImageIndex
{
    internal static readonly IComparer<string> FileNameComparer = Comparer<string>.Create((left, right) =>
    {
        int order = StrCmpLogicalW(Path.GetFileName(left), Path.GetFileName(right));
        return order != 0 ? order : StringComparer.OrdinalIgnoreCase.Compare(left, right);
    });

    public static string[] FindNeighbors(string path, IReadOnlySet<string> supportedExtensions)
    {
        string fullPath = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(fullPath);
        if (directory == null) return new[] { fullPath };
        // Enumerate names only; never decode every image just to build the navigation list.
        return Directory.EnumerateFiles(directory)
            .Where(file => supportedExtensions.Contains(Path.GetExtension(file)) || string.Equals(file, fullPath, StringComparison.OrdinalIgnoreCase))
            .OrderBy(file => file, FileNameComparer).ToArray();
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int StrCmpLogicalW(string left, string right);
}
