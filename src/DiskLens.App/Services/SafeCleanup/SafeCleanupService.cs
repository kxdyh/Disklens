using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace DiskLens.App.Services.SafeCleanup;

internal sealed class SafeCleanupService
{
    private readonly string _profileDirectory;
    private readonly string _localDirectory;
    private readonly string _roamingDirectory;
    private readonly TimeProvider _clock;
    private readonly Func<CleanupRecycleBinSummary?> _readRecycleBin;
    private readonly Func<string, bool> _isProcessRunning;
    internal CustomCleanupStore CustomList { get; }

    public SafeCleanupService() : this(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        TimeProvider.System,
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), WindowsCleanupRecycler.QueryRecycleBin,
        customList: new CustomCleanupStore()) { }

    internal SafeCleanupService(string profileDirectory, string localDirectory, TimeProvider clock,
        string? roamingDirectory = null, Func<CleanupRecycleBinSummary?>? readRecycleBin = null,
        Func<string, bool>? isProcessRunning = null, CustomCleanupStore? customList = null)
    {
        _profileDirectory = profileDirectory;
        _localDirectory = localDirectory;
        _roamingDirectory = roamingDirectory ?? Path.Combine(profileDirectory, "AppData", "Roaming");
        _clock = clock;
        _readRecycleBin = readRecycleBin ?? (() => null);
        _isProcessRunning = isProcessRunning ?? IsProcessRunning;
        CustomList = customList ?? new CustomCleanupStore(Path.Combine(profileDirectory, "AppData", "Roaming", "DiskLens"));
    }

    public Task<CleanupScan> ScanAsync(CancellationToken token) =>
        Task.Run(() => Scan(token), token);

    // Ephemeral user selection: never scan built-in categories or read/write the saved cleanup list.
    internal Task<CleanupScan> InspectSelectionAsync(IReadOnlyList<CustomCleanupEntry> entries, CancellationToken token) =>
        Task.Run(() =>
        {
            var items = new List<CustomCleanupCheck>();
            foreach (var entry in entries.DistinctBy(item => item.Path, StringComparer.OrdinalIgnoreCase))
            {
                token.ThrowIfCancellationRequested();
                items.Add(CustomList.CanSave(entry.Path) ? CustomCleanupTarget.Inspect(entry, token)
                    : new(entry, CustomCleanupStatus.Unavailable));
            }
            return new CleanupScan(null, [], 0) { CustomItems = items };
        }, token);

    public Task<CleanupResult> ExecuteAsync(CleanupScan scan, IReadOnlySet<CleanupCategory> categories,
        CleanupMode mode, IProgress<CleanupProgress>? progress, CancellationToken token, IReadOnlySet<string>? customPaths = null)
    {
        if (mode is not (CleanupMode.Recycle or CleanupMode.DeletePermanently))
            throw new ArgumentOutOfRangeException(nameof(mode));
        var completion = new TaskCompletionSource<CleanupResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = new Thread(() =>
        {
            try { completion.SetResult(Execute(scan, CleanupPlan.Create(scan, categories, customPaths), mode, progress, token)); }
            catch (Exception error) { completion.SetException(error); }
        }) { Name = "DiskLens safe cleanup" };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        return completion.Task;
    }

    private CleanupScan Scan(CancellationToken token)
    {
        IReadOnlyList<CustomCleanupEntry> saved = [];
        var customListReadFailed = false;
        try { saved = CustomList.Load(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            customListReadFailed = true;
        }
        var customItems = new List<CustomCleanupCheck>(saved.Count);
        foreach (var entry in saved)
        {
            token.ThrowIfCancellationRequested();
            customItems.Add(CustomCleanupTarget.Inspect(entry, token));
        }
        var scan = ScanBuiltIn(token);
        return scan with { CustomItems = customItems, CustomListReadFailed = customListReadFailed };
    }

    private CleanupScan ScanBuiltIn(CancellationToken token)
    {
        var groups = new List<CleanupGroup>();
        if (ResolveRoots() is not { } roots) return new(null, groups, 0, _readRecycleBin());
        var skippedLocations = 0;
        var now = _clock.GetUtcNow().UtcDateTime;
        var discovered = CleanupCatalog.Discover(roots, token);
        var countedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var browserProcesses = RunningBrowserProcesses(discovered);
        foreach (var locations in discovered.GroupBy(location => location.Rule).OrderBy(group => group.Key.Category))
        {
            var matchingLocations = new List<CleanupLocation>();
            var files = new List<CleanupFile>();
            long measuredBytes = 0;
            foreach (var discoveredLocation in locations.OrderBy(location => location.Rule.ReviewOnly || location.ReviewOnly))
            {
                var location = discoveredLocation;
                if (IsApplicationRunning(location, browserProcesses))
                    location = location with { ReviewOnly = true };
                token.ThrowIfCancellationRequested();
                using var parent = CleanupDirectoryLease.TryOpen(roots.Volume, location.Directory, out var reason);
                if (parent is null)
                {
                    if (reason != CleanupOutcome.Changed) skippedLocations++;
                    continue;
                }
                var before = files.Count;
                var measuredBefore = measuredBytes;
                var review = location.Rule.ReviewOnly || location.ReviewOnly;
                ScanDirectory(location, location.Directory, now, review, files, countedPaths, ref measuredBytes,
                    ref skippedLocations, token, 0);
                if (files.Count != before || measuredBytes != measuredBefore) matchingLocations.Add(location);
            }
            if (matchingLocations.Count == 0) continue;
            groups.Add(new(locations.Key, matchingLocations.ToArray(), files.ToArray(), files.Count > 0, measuredBytes));
        }
        return new(roots.Volume, groups, skippedLocations, _readRecycleBin());
    }

    private static void ScanDirectory(CleanupLocation location, string current, DateTime now, bool review,
        List<CleanupFile> files, HashSet<string> countedPaths, ref long measuredBytes, ref int skippedLocations,
        CancellationToken token, int depth)
    {
        try
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(current))
            {
                token.ThrowIfCancellationRequested();
                FileAttributes attributes;
                try { attributes = File.GetAttributes(entry); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { continue; }
                if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0) continue;
                if ((attributes & FileAttributes.Directory) != 0)
                {
                    if (depth >= 64 || !CleanupFileRules.AllowsChildDirectory(location, entry)) continue;
                    using var child = CleanupFileAccess.OpenDirectory(entry);
                    if (CleanupFileAccess.IsPlainDirectory(child))
                        ScanDirectory(location, entry, now, review, files, countedPaths, ref measuredBytes,
                            ref skippedLocations, token, depth + 1);
                    else skippedLocations++;
                    continue;
                }
                if (review)
                {
                    if (countedPaths.Contains(entry)) continue;
                    try { measuredBytes += new FileInfo(entry).Length; }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
                }
                else if (CleanupFileRules.AllowsFile(location, entry) && !countedPaths.Contains(entry))
                {
                    using var handle = CleanupFileAccess.OpenFile(entry, null);
                    if (CleanupFileAccess.TryReadStamp(handle, out var stamp) && IsOldEnough(location, stamp, now))
                    {
                        countedPaths.Add(entry);
                        files.Add(new(entry, stamp, location));
                    }
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (error is not (FileNotFoundException or DirectoryNotFoundException)) skippedLocations++;
        }
    }

    private CleanupResult Execute(CleanupScan scan, CleanupPlan plan,
        CleanupMode mode, IProgress<CleanupProgress>? progress, CancellationToken token)
    {
        var total = plan.Count;
        if (token.IsCancellationRequested)
            return CancelledBeforeStart();

        var roots = ResolveRoots();
        var volume = scan.Volume ?? string.Empty;
        var currentLocations = Array.Empty<CleanupLocation>();
        if (plan.Groups.Count > 0 && roots is not null && string.Equals(roots.Volume, volume, StringComparison.OrdinalIgnoreCase))
        {
            try { currentLocations = CleanupCatalog.Discover(roots, token).ToArray(); }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return CancelledBeforeStart();
            }
        }
        var indexedLocations = currentLocations.ToLookup(location => location.Rule.Category);
        var browserProcesses = RunningBrowserProcesses(currentLocations);
        var volumes = plan.CustomItems.Select(item => item.Volume)
            .Concat(currentLocations.Length > 0 ? [volume] : Array.Empty<string>())
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var freeBefore = volumes.ToDictionary(drive => drive, ReadFreeSpace);
        var processed = new List<string>();
        var affected = new List<string>();
        var issues = new List<CleanupIssue>();
        long processedBytes = 0;
        var handled = 0;
        var cancelled = false;
        using var recycler = mode == CleanupMode.Recycle ? new WindowsCleanupRecycler() : null;
        foreach (var item in plan.CustomItems)
        {
            if (token.IsCancellationRequested || cancelled) break;
            var removal = CustomList.CanSave(item.Path)
                ? CustomCleanupTarget.Remove(item, mode, recycler, token) : new(CleanupOutcome.Unavailable);
            Record(item.Path, removal.Outcome, removal.Bytes, removal.Affected);
        }
        foreach (var group in plan.Groups)
        {
            var locations = indexedLocations[group.Rule.Category]
                .Where(location => !location.Rule.ReviewOnly && !location.ReviewOnly)
                .ToDictionary(location => location.Directory, StringComparer.OrdinalIgnoreCase);
            foreach (var candidate in group.Files)
            {
                if (token.IsCancellationRequested || cancelled) break;
                var outcome = CleanupOutcome.Unavailable;
                if (locations.TryGetValue(candidate.Location.Directory, out var location))
                    outcome = IsApplicationRunning(location, browserProcesses) ? CleanupOutcome.InUse
                        : ProcessFile(volume, location, candidate, mode, recycler);
                var success = outcome == CleanupOutcome.Processed;
                Record(candidate.Path, outcome, success ? candidate.Bytes : 0, success);
            }
            if (token.IsCancellationRequested || cancelled) break;
        }
        var volumeChanges = new List<CleanupVolumeChange>();
        foreach (var (drive, before) in freeBefore)
        {
            if (before.HasValue && ReadFreeSpace(drive) is { } after)
                volumeChanges.Add(new(drive, after - before.Value));
        }
        var unstarted = total - handled;
        return new(mode, processed, affected, processedBytes, volumeChanges, issues, unstarted,
            cancelled || unstarted > 0, plan.CustomItems.Count > 0);

        CleanupResult CancelledBeforeStart() => new(mode, [], [], 0, [], [], total, true, plan.CustomItems.Count > 0);

        void Record(string path, CleanupOutcome outcome, long bytes, bool changedDisk)
        {
            if (outcome == CleanupOutcome.Processed) processed.Add(path);
            else issues.Add(new(path, outcome));
            if (changedDisk) affected.Add(path);
            processedBytes += bytes;
            handled++;
            cancelled = outcome == CleanupOutcome.Cancelled;
            if (handled % 24 == 0 || handled == total || cancelled) progress?.Report(new(handled, total));
        }
    }

    private CleanupOutcome ProcessFile(string volume, CleanupLocation location, CleanupFile file,
        CleanupMode mode, WindowsCleanupRecycler? recycler)
    {
        if (!CleanupFileRules.AllowsFile(location, file.Path)) return CleanupOutcome.Unavailable;
        using var parent = CleanupDirectoryLease.TryOpen(volume, Path.GetDirectoryName(file.Path)!, out var failure);
        if (parent is null) return failure;
        using var handle = CleanupFileAccess.OpenFile(file.Path, mode);
        if (handle.IsInvalid)
        {
            return Marshal.GetLastWin32Error() switch
            {
                2 or 3 => CleanupOutcome.Changed,
                32 or 33 => CleanupOutcome.InUse,
                _ => CleanupOutcome.Unavailable,
            };
        }
        if (!CleanupFileAccess.TryReadStamp(handle, out var stamp) || stamp != file.Stamp
            || !IsOldEnough(location, stamp, _clock.GetUtcNow().UtcDateTime)) return CleanupOutcome.Changed;

        if (recycler is not null)
        {
            // Revalidate the name immediately before calling the Shell. This
            // also protects against another operation replacing the entry.
            return recycler.Recycle(file.Path, () =>
            {
                using var current = CleanupFileAccess.OpenFile(file.Path, null);
                return CleanupFileAccess.TryReadStamp(current, out var currentStamp) && currentStamp == stamp;
            });
        }

        if (!CleanupFileAccess.DeleteOnClose(handle)) return CleanupOutcome.Failed;
        handle.Dispose();
        return CleanupFileAccess.IsMissing(file.Path) ? CleanupOutcome.Processed : CleanupOutcome.Failed;
    }

    private CleanupRoots? ResolveRoots()
    {
        if (!Path.IsPathFullyQualified(_profileDirectory)) return null;
        try
        {
            var profile = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_profileDirectory));
            var volume = Path.GetPathRoot(profile);
            if (volume is null || volume.Length != 3 || volume[1] != ':' || profile.Length <= volume.Length)
                return null;
            var disk = new DriveInfo(volume);
            if (!disk.IsReady || disk.DriveType != DriveType.Fixed
                || !string.Equals(disk.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase)) return null;
            return new(profile, StandardDirectory(profile, "Local", _localDirectory),
                StandardDirectory(profile, "Roaming", _roamingDirectory), volume);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    private static string? StandardDirectory(string profile, string name, string actual)
    {
        if (!Path.IsPathFullyQualified(actual)) return null;
        var expected = Path.Combine(profile, "AppData", name);
        return string.Equals(expected, Path.TrimEndingDirectorySeparator(Path.GetFullPath(actual)),
            StringComparison.OrdinalIgnoreCase) ? expected : null;
    }

    private HashSet<string> RunningBrowserProcesses(IEnumerable<CleanupLocation> locations) =>
        locations.SelectMany(location => location.Applications ?? [])
            .Distinct(StringComparer.OrdinalIgnoreCase).Where(_isProcessRunning)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static bool IsProcessRunning(string name)
    {
        var processes = Process.GetProcessesByName(name);
        foreach (var process in processes) process.Dispose();
        return processes.Length > 0;
    }

    private static bool IsApplicationRunning(CleanupLocation location, HashSet<string> browserProcesses) =>
        location.Applications?.Any(browserProcesses.Contains) == true;

    private static bool IsOldEnough(CleanupLocation location, CleanupFileStamp file, DateTime now)
    {
        var retention = CleanupFileRules.RetentionDays(location);
        return retention == 0 || Math.Max(file.Created, file.Modified) <= now.AddDays(-retention).ToFileTimeUtc();
    }

    private static long? ReadFreeSpace(string volume)
    {
        if (volume.Length == 0) return null;
        try { return new DriveInfo(volume).AvailableFreeSpace; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }
}
