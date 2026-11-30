using System.IO;

namespace DiskLens.App.Services.SafeCleanup;

internal static class CleanupFileRules
{
    private static readonly HashSet<string> PreservedDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Documents", "Downloads", "Desktop", "Pictures", "Videos", "Music", "SaveGames", "Saved Games",
        "WeChat Files", "WXWork Files", "UserData", "Local Storage", "Session Storage", "IndexedDB",
        "Network", "Preferences", "Credentials", "TokenBroker", "IdentityCache", "Extensions", "Service Worker",
        ".git", ".ssh", "Auto-Save", "Autosave", "Drafts", "Recovery", "Backup", "Backups",
    };
    private static readonly HashSet<string> PreservedFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cookies", "Login Data", "History", "Bookmarks", "Preferences", "Secure Preferences",
        "Local State", "Web Data", "CURRENT", "LOCK",
    };
    private static readonly HashSet<string> PreservedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".pdf", ".psd", ".ai", ".prproj",
        ".aep", ".lrcat", ".lrcat-data", ".sav", ".sqlite", ".sqlite3", ".kdbx", ".pem", ".pfx", ".lnk", ".url",
        ".lock", ".ini", ".key", ".bak", ".backup", ".crdownload", ".part", ".opj", ".opju", ".py", ".rs",
    };

    internal static bool IsDescendant(string directory, string path) =>
        path.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    internal static bool AllowsChildDirectory(CleanupLocation location, string path)
    {
        if (!IsDescendant(location.Directory, path) || !IsCanonical(path)) return false;
        if (location.Rule.ReviewOnly || location.ReviewOnly) return true;
        if (location.FileKind == CleanupFileKind.Original)
            return location.Rule.AllowsSubfolder(location.Directory, path);
        if (PreservedDirectoryNames.Contains(Path.GetFileName(path))) return false;
        if (location.FileKind == CleanupFileKind.UpdatePackage)
            return string.Equals(Path.GetDirectoryName(path), location.Directory, StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(path).Equals("pending", StringComparison.OrdinalIgnoreCase);
        return true;
    }

    internal static bool AllowsFile(CleanupLocation location, string path)
    {
        var directory = location.Directory;
        if (location.Rule.ReviewOnly || location.ReviewOnly
            || !IsDescendant(directory, path) || !IsCanonical(path)) return false;
        if (location.FileKind == CleanupFileKind.Original) return location.Rule.AllowsFile(directory, path);

        var name = Path.GetFileName(path);
        var extension = Path.GetExtension(name).ToLowerInvariant();
        if (PreservedFileNames.Contains(name) || PreservedExtensions.Contains(extension)) return false;
        for (var parent = Path.GetDirectoryName(path); parent is not null && !parent.Equals(directory, StringComparison.OrdinalIgnoreCase);
            parent = Path.GetDirectoryName(parent))
            if (!AllowsChildDirectory(location, parent)) return false;

        return location.FileKind switch
        {
            CleanupFileKind.Chromium => IsChromiumCacheFile(directory, path, name),
            CleanupFileKind.Gpu => IsGpuCacheFile(directory, path, name, extension),
            CleanupFileKind.Logs => IsLog(name, extension),
            CleanupFileKind.Temp => CleanupRule.IsGeneratedTempName(name),
            CleanupFileKind.ErrorReport => extension is ".dmp" or ".mdmp" or ".hdmp" or ".wer" or ".etl",
            CleanupFileKind.UpdatePackage => extension is ".exe" or ".msi" or ".msix" or ".msixbundle" or ".blockmap" or ".nupkg",
            CleanupFileKind.Cache => true,
            _ => false,
        };
    }

    internal static int RetentionDays(CleanupLocation location) => location.FileKind switch
    {
        CleanupFileKind.Logs or CleanupFileKind.Temp => 7,
        CleanupFileKind.UpdatePackage => 14,
        _ => location.Rule.RetentionDays,
    };

    private static bool IsCanonical(string path) => path.Length > 3 && path[1] == ':'
        && !path.AsSpan(2).Contains(':') && Path.GetFullPath(path) == path;

    private static bool IsLog(string name, string extension) => extension is ".log" or ".etl" or ".odl" or ".odlgz" or ".dmp" or ".wer"
        || (name.Contains(".log.", StringComparison.OrdinalIgnoreCase)
            && (extension is ".gz" or ".zip" || (extension.Length > 1 && int.TryParse(extension.AsSpan(1), out _))));

    private static bool IsChromiumCacheFile(string directory, string path, string name)
    {
        var parent = Path.GetDirectoryName(path)!;
        if (Path.GetFileName(parent) == "index-dir") parent = Path.GetDirectoryName(parent)!;
        return IsChromiumSubdirectory(directory, parent) && CleanupRule.IsEdgeCacheFile(parent, path, name);
    }

    private static bool IsChromiumSubdirectory(string directory, string path)
    {
        if (path.Equals(directory, StringComparison.OrdinalIgnoreCase)) return true;
        return Path.GetDirectoryName(path)?.Equals(directory, StringComparison.OrdinalIgnoreCase) == true
            && Path.GetFileName(path) is "Cache_Data" or "js" or "wasm";
    }

    private static bool IsGpuCacheFile(string directory, string path, string name, string extension) =>
        IsChromiumCacheFile(directory, path, name)
        || extension is ".bin" or ".idx" or ".val" or ".nvph" or ".nvps" or ".nvfx" or ".toc" or ".cache" or ".shader";
}
