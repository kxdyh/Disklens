using System.IO;

namespace DiskLens.App.Services.SafeCleanup;

internal enum CleanupCategory
{
    Temp, CrashDumps, EdgeCache, DirectXCache, NpmCache, PipCache, Updaters, WpsOldVersions,
    JetBrainsCache, JianyingCache, PlaywrightBrowsers, DingtalkCache, UvCache, ForzaCache,
    AndroidStudioLogs, SynologyLogs, OneDriveLogs, SogouPdfLogs, MeituCache, WondershareLogs,
    JsPackageCache, DoubaoShaders, MiktexCache, OriginLabTemp, TeamViewerLogs, OfficePlusTemp,
    GradleCache, NuGetCache, MavenCache, HuggingFaceCache, CargoCache, IdmDownloads, NeatDownloads,
    VsCodeCache, AdobeMediaCache, AdobeCameraRawCache, AdobeAppCache, WpsCache, ISlideLogs,
    GameLogs, ElectronCache,
}
internal enum CleanupMode { Recycle, DeletePermanently }
internal enum CleanupOutcome { Processed, Changed, InUse, Unavailable, CannotRecycle, Failed, Cancelled }
internal enum CleanupGroupKind { Recommended, Cache, Review }
internal enum CleanupFileKind { Original, Cache, Chromium, Gpu, Logs, Temp, ErrorReport, UpdatePackage }

internal sealed record CleanupRule(
    CleanupCategory Category, string Title, string Impact,
    string UpstreamId, int RetentionDays = 0, CleanupGroupKind Kind = CleanupGroupKind.Cache)
{
    internal static IReadOnlyList<CleanupRule> All { get; } =
    [
        new(CleanupCategory.Temp, "过期临时文件",
            "仅处理至少 7 天未更新、名称符合自动生成规则的临时文件。", "temp", 7, CleanupGroupKind.Recommended),
        new(CleanupCategory.CrashDumps, "崩溃转储与错误报告",
            "保留最近 14 天的转储和错误报告。正在排查崩溃时，建议取消勾选。", "crash-reports", 14, CleanupGroupKind.Recommended),
        new(CleanupCategory.EdgeCache, "浏览器缓存",
            "关闭浏览器后重新检查即可选择网页缓存。离线网页数据、账号、历史记录和下载成品保留。", UpstreamId: "browser-cache"),
        new(CleanupCategory.DirectXCache, "显卡着色器缓存",
            "游戏或图形应用会重建缓存，首次启动可能较慢。", UpstreamId: "gpu-cache"),
    ];

    public bool Recommended => Kind == CleanupGroupKind.Recommended;
    public bool ReviewOnly => Kind == CleanupGroupKind.Review;

    internal bool AllowsFile(string directory, string path)
    {
        if (!path.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(Path.GetFullPath(path), path, StringComparison.Ordinal)
            || path.AsSpan(2).Contains(':')) return false;
        var inRoot = Path.GetDirectoryName(path) == directory;
        var name = Path.GetFileName(path);
        return Category switch
        {
            CleanupCategory.Temp => inRoot && IsGeneratedTempName(name),
            CleanupCategory.CrashDumps => inRoot && IsCrashDumpName(name),
            // These are dedicated cache directories. Match cache files only and
            // leave an unrelated file placed there by a user alone.
            CleanupCategory.EdgeCache => IsEdgeCacheFile(directory, path, name),
            CleanupCategory.DirectXCache => IsShaderCacheName(directory, path),
            _ => false,
        };
    }

    private static bool IsCrashDumpName(string name)
    {
        var process = name.LastIndexOf(".exe.", StringComparison.OrdinalIgnoreCase);
        if (process < 1 || process + 9 >= name.Length || !name.EndsWith(".dmp", StringComparison.OrdinalIgnoreCase))
            return false;
        var pid = name.AsSpan(process + 5, name.Length - process - 9);
        return uint.TryParse(pid, System.Globalization.NumberStyles.None, null, out var id) && id > 0;
    }

    internal static bool IsGeneratedTempName(string name)
    {
        if (!name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) return false;
        var stem = name.AsSpan(0, name.Length - 4);
        // GetTempFileName with the conventional tmp prefix or a generated GUID.
        return Guid.TryParseExact(stem, "N", out _) || Guid.TryParseExact(stem, "D", out _)
            || (stem.Length is >= 7 and <= 11 && stem.StartsWith("tmp", StringComparison.OrdinalIgnoreCase)
                && IsHex(stem[3..]));
    }

    internal bool AllowsSubfolder(string directory, string path)
    {
        if (Path.GetDirectoryName(path) != directory) return false;
        var name = Path.GetFileName(path);
        return Category switch
        {
            CleanupCategory.EdgeCache => name == "index-dir",
            CleanupCategory.DirectXCache => name.Length is >= 8 and <= 16 && IsHex(name.AsSpan()),
            _ => false,
        };
    }

    internal static bool IsEdgeCacheFile(string directory, string path, string name)
    {
        if (Path.GetDirectoryName(path) == Path.Combine(directory, "index-dir"))
            return name == "the-real-index";
        if (Path.GetDirectoryName(path) != directory) return false;
        if (name is "index" or "data_0" or "data_1" or "data_2" or "data_3") return true;
        if (name.Length == 8 && name.StartsWith("f_", StringComparison.Ordinal)) return IsHex(name.AsSpan(2));
        return name.Length == 18 && name[16] == '_' && name[17] is '0' or '1' or 's'
            && IsHex(name.AsSpan(0, 16));
    }

    private static bool IsShaderCacheName(string directory, string path)
    {
        var parent = Path.GetDirectoryName(path)!;
        var bucket = Path.GetFileName(parent);
        if (Path.GetDirectoryName(parent) != directory || bucket.Length is < 8 or > 16 || !IsHex(bucket))
            return false;
        if (Path.GetExtension(path).ToLowerInvariant() is not (".val" or ".idx")) return false;
        var stem = Path.GetFileNameWithoutExtension(path);
        return stem.Length >= 36 && Guid.TryParseExact(stem.AsSpan(0, 36), "D", out _)
            && (stem.Length == 36 || stem[36..].StartsWith("_VEN_", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsHex(ReadOnlySpan<char> text)
    {
        foreach (var c in text)
            if (!char.IsAsciiHexDigit(c)) return false;
        return text.Length > 0;
    }
}

internal sealed record CleanupFile(string Path, CleanupFileStamp Stamp, CleanupLocation Location)
{
    public long Bytes => Stamp.Bytes;
}

internal sealed record CleanupRoots(string Profile, string? Local, string? Roaming, string Volume);

internal sealed record CleanupLocation(CleanupRule Rule, string Directory, CleanupFileKind FileKind,
    bool ReviewOnly = false, string[]? Applications = null);

internal sealed record CleanupGroup(CleanupRule Rule, IReadOnlyList<CleanupLocation> Locations,
    IReadOnlyList<CleanupFile> Files, bool Available, long MeasuredBytes = 0)
{
    public long SelectedBytes { get; } = Files.Sum(file => file.Bytes);
}

internal sealed record CleanupScan(string? Volume, IReadOnlyList<CleanupGroup> Groups, int SkippedLocations,
    CleanupRecycleBinSummary? RecycleBin = null)
{
    internal IReadOnlyList<CustomCleanupCheck> CustomItems { get; init; } = [];
    internal bool CustomListReadFailed { get; init; }
}

internal sealed record CleanupPlan(IReadOnlyList<CleanupGroup> Groups, IReadOnlyList<CustomCleanupCheck> CustomItems)
{
    internal int Count { get; } = Groups.Sum(group => group.Files.Count) + CustomItems.Count;
    internal long Bytes { get; } = Groups.Sum(group => group.SelectedBytes) + CustomItems.Sum(item => item.Bytes);

    internal static CleanupPlan Create(CleanupScan scan, IReadOnlySet<CleanupCategory> categories,
        IReadOnlySet<string>? customPaths)
    {
        var groups = scan.Groups.Where(group => group.Available && !group.Rule.ReviewOnly
            && categories.Contains(group.Rule.Category)).ToArray();
        if (customPaths is null || customPaths.Count == 0) return new(groups, []);

        var custom = new List<CustomCleanupCheck>();
        foreach (var item in scan.CustomItems.Where(item => item.Status == CustomCleanupStatus.Ready && customPaths.Contains(item.Path))
                     .OrderBy(item => item.Path.Length))
        {
            if (!custom.Any(parent => parent.Entry.IsDirectory && CustomCleanupStore.ContainsPath(parent.Path, item.Path)))
                custom.Add(item);
        }
        var distinctGroups = new List<CleanupGroup>();
        foreach (var group in groups)
        {
            var files = group.Files.Where(file => !custom.Any(item => item.Entry.IsDirectory
                ? CustomCleanupStore.ContainsPath(item.Path, file.Path)
                : string.Equals(item.Path, file.Path, StringComparison.OrdinalIgnoreCase))).ToArray();
            if (files.Length > 0)
                distinctGroups.Add(new(group.Rule, group.Locations, files, group.Available, group.MeasuredBytes));
        }
        return new(distinctGroups, custom);
    }
}

internal sealed record CleanupRecycleBinSummary(long Files, long Bytes);
internal sealed record CleanupIssue(string Path, CleanupOutcome Reason);
internal sealed record CleanupProgress(int Handled, int Total);
internal sealed record CleanupVolumeChange(string Volume, long Bytes);
internal sealed record CleanupResult(CleanupMode Mode, IReadOnlyList<string> ProcessedPaths, IReadOnlyList<string> AffectedPaths,
    long ProcessedBytes, IReadOnlyList<CleanupVolumeChange> VolumeChanges, IReadOnlyList<CleanupIssue> Issues, int UnstartedCount,
    bool Stopped, bool IncludesCustomItems);
