using System.IO;
using System.Text.Json;

namespace DiskLens.App.Services.SafeCleanup;

internal sealed record CustomCleanupEntry(string Path, bool IsDirectory);

internal sealed class CustomCleanupStore
{
    private static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;
    private static readonly char[] InvalidFileNameCharacters = Path.GetInvalidFileNameChars();
    private static readonly string[] ProtectedDirectories =
    [
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
    ];
    private readonly string _path;
    private readonly string _dataDirectory;

    internal CustomCleanupStore(string? directory = null)
    {
        _dataDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory ?? AppDataDirectory.GetPath()));
        _path = Path.Combine(_dataDirectory, "custom-cleanup.json");
    }

    internal bool CanSave(string path)
    {
        if (path.Length <= 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\'
            || path.AsSpan(2).Contains(':') || path.Contains('/') || path.Contains('\0')) return false;
        try
        {
            if (!string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), path, StringComparison.Ordinal))
                return false;
        }
        catch (Exception error) when (error is ArgumentException or IOException or NotSupportedException) { return false; }

        // Protect the saved list and reject paths Windows can interpret as aliases.
        return !path[3..].Split('\\').Any(part => part.Length == 0 || part.EndsWith(' ') || part.EndsWith('.')
                   || part.IndexOfAny(InvalidFileNameCharacters) >= 0
                   || part.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase))
            && !ContainsPath(path, _dataDirectory) && !ContainsPath(_dataDirectory, path)
            && !ProtectedDirectories.Any(directory => directory.Length > 0 && ContainsPath(path, directory));
    }

    internal static bool ContainsPath(string parent, string path) => PathComparer.Equals(parent, path)
        || path.Length > parent.Length && path[parent.Length] == '\\' && path.StartsWith(parent, StringComparison.OrdinalIgnoreCase);

    internal IReadOnlyList<CustomCleanupEntry> Load()
    {
        try
        {
            using var stream = File.Open(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var entries = JsonSerializer.Deserialize<CustomCleanupEntry[]>(stream)
                ?? throw new JsonException("Invalid cleanup list.");
            return entries.OfType<CustomCleanupEntry>().Where(entry => entry.Path is not null && CanSave(entry.Path))
                .DistinctBy(entry => entry.Path, PathComparer).ToArray();
        }
        catch (FileNotFoundException) { return []; }
        catch (DirectoryNotFoundException) { return []; }
    }

    internal Task<int> AddAsync(IReadOnlyList<CustomCleanupEntry> selected) => ChangeAsync(entries =>
    {
        var changed = 0;
        foreach (var entry in selected)
        {
            if (!CanSave(entry.Path) || entries.TryGetValue(entry.Path, out var existing) && existing.IsDirectory == entry.IsDirectory)
                continue;
            entries[entry.Path] = entry;
            changed++;
        }
        return changed;
    });

    internal Task<int> RemoveAsync(CustomCleanupEntry entry) => ChangeAsync(entries =>
        entries.TryGetValue(entry.Path, out var current) && current.IsDirectory == entry.IsDirectory
            && entries.Remove(entry.Path) ? 1 : 0);

    private async Task<int> ChangeAsync(Func<Dictionary<string, CustomCleanupEntry>, int> edit)
    {
        Directory.CreateDirectory(_dataDirectory);
        using var gate = await OpenWriteLockAsync().ConfigureAwait(false);
        var entries = Load().ToDictionary(entry => entry.Path, PathComparer);
        var changed = edit(entries);
        if (changed == 0) return 0;

        var temporaryPath = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 4096, FileOptions.Asynchronous))
            {
                await JsonSerializer.SerializeAsync(stream, entries.Values).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporaryPath, _path, overwrite: true);
        }
        finally
        {
            try { File.Delete(temporaryPath); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return changed;
    }

    private async Task<FileStream> OpenWriteLockAsync()
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return File.Open(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException error) when (attempt < 40 && (error.HResult & 0xffff) is 32 or 33)
            {
                await Task.Delay(50).ConfigureAwait(false);
            }
        }
    }
}
