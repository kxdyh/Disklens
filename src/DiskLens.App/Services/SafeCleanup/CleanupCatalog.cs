using System.IO;
using Microsoft.Win32;
using static DiskLens.App.Services.SafeCleanup.CleanupCategory;
using static DiskLens.App.Services.SafeCleanup.CleanupFileKind;

namespace DiskLens.App.Services.SafeCleanup;

// Paths adapted from disk-butler/src-tauri/src/cleanup.rs (MIT, YGTQ3).
// Source revision and license are recorded in NOTICE.md.
internal static class CleanupCatalog
{
    private static readonly CleanupRule[] ImportedRules =
    [
        Rule(NpmCache, "npm-cache", "npm 缓存", "再次安装依赖时，npm 可能需要重新下载。"),
        Rule(PipCache, "pip-cache", "pip 缓存", "再次安装依赖时，pip 可能需要重新下载。"),
        Rule(Updaters, "updaters", "软件更新包残留", "检查超过 14 天的更新安装包。更新前请确认软件未在等待安装。"),
        Rule(WpsOldVersions, "wps-old-versions", "WPS 旧版本残留", "按注册表确认当前安装版本。请先核对旧版本是否仍用于回滚。", CleanupGroupKind.Review),
        Rule(JetBrainsCache, "jetbrains-cache", "JetBrains IDE 索引缓存", "索引和缓存可按需清理。其余 JetBrains 数据仅供查看。"),
        Rule(JianyingCache, "jianying-cache", "剪映缓存", "再次使用云端素材或打开旧项目时，可能需要重新下载素材。"),
        Rule(PlaywrightBrowsers, "playwright-browsers", "Playwright 测试浏览器内核", "请用 Playwright 的卸载命令管理浏览器内核，以便同步更新安装记录。", CleanupGroupKind.Review),
        Rule(DingtalkCache, "dingtalk-cache", "钉钉网页缓存", "下次打开钉钉网页时会重新加载缓存。"),
        Rule(UvCache, "uv-cache", "uv 缓存", "使用 uv 的缓存管理功能可避免影响链接到缓存的 Python 环境。", CleanupGroupKind.Review),
        Rule(ForzaCache, "forza-cef-cache", "极限竞速：地平线 4 网页缓存", "游戏商店和活动网页会重新加载。"),
        Rule(AndroidStudioLogs, "androidstudio-logs", "Android Studio 日志与临时文件", "旧日志用于排查问题。项目与 SDK 保留。"),
        Rule(SynologyLogs, "synology-logs", "Synology Drive 日志与临时文件", "保留同步文件。清理旧日志前请确认无需排查同步故障。"),
        Rule(OneDriveLogs, "onedrive-logs", "OneDrive 日志", "保留同步文件。客户端会继续生成新日志。"),
        Rule(SogouPdfLogs, "sogoupdf-logs", "搜狗 PDF 日志", "旧运行日志会被清理，PDF 文档保留。"),
        Rule(MeituCache, "meitu-cache", "美图秀秀缓存", "下次使用时会重新生成缓存。"),
        Rule(WondershareLogs, "wondershare-logs", "万兴 PDF 日志与临时文件", "旧日志和临时文件会被清理，编辑的文档保留。"),
        Rule(JsPackageCache, "js-pkg-cache", "Yarn／pnpm 缓存", "请用 Yarn 或 pnpm 自带的命令清理包缓存。", CleanupGroupKind.Review),
        Rule(DoubaoShaders, "doubao-shadercache", "豆包着色器缓存", "下次启动会重建图形缓存。"),
        Rule(MiktexCache, "miktex-cache", "MiKTeX 字体与包缓存", "再次编译文档时可能重建缓存。"),
        Rule(OriginLabTemp, "originlab-temp", "Origin 数据分析临时文件", "旧临时文件会被清理。请先关闭 Origin 并保存项目。"),
        Rule(TeamViewerLogs, "teamviewer-logs", "TeamViewer 运行日志", "旧日志用于排查连接问题。"),
        Rule(OfficePlusTemp, "officeplus-temp", "OfficePLUS 模板插件临时文件", "临时产物会被清理，已保存的演示文稿保留。"),
        Rule(GradleCache, "gradle-cache", "Gradle 构建缓存", "由 Gradle 管理缓存及其索引。清理后可能需要重新下载依赖或编译。", CleanupGroupKind.Review),
        Rule(NuGetCache, "nuget-cache", "NuGet 包缓存", "请用 NuGet 的缓存管理命令清理，以便完整移除包和还原记录。", CleanupGroupKind.Review),
        Rule(MavenCache, "maven-cache", "Maven 本地仓库", "本地仓库可能含手动安装的包。请在确认来源后，用 Maven 或资源管理器处理。", CleanupGroupKind.Review),
        Rule(HuggingFaceCache, "hf-cache", "Hugging Face 模型缓存", "模型需要重新下载。建议用 Hugging Face 的缓存管理命令按模型处理。", CleanupGroupKind.Review),
        Rule(CargoCache, "cargo-cache", "Cargo 注册表缓存", "请按 Cargo 工具链清理缓存。构建 Rust 项目时可能重新下载依赖。", CleanupGroupKind.Review),
        Rule(IdmDownloads, "idm-dwnldata", "IDM 未完成下载分块", "此位置包含续传任务。请在 IDM 中取消并删除不再需要的任务。", CleanupGroupKind.Review),
        Rule(NeatDownloads, "neatdm-cache", "NeatDM 下载数据", "目录可能包含记录、配置和未完成任务。请在 NeatDM 中删除相应的任务。", CleanupGroupKind.Review),
        Rule(VsCodeCache, "vscode-cache", "VS Code 缓存", "下次启动会重建界面与代码缓存。"),
        Rule(AdobeMediaCache, "adobe-media-cache", "Adobe 媒体缓存", "打开旧项目时可能重新生成音频和预览缓存。"),
        Rule(AdobeCameraRawCache, "adobe-cameraraw-cache", "Adobe Camera Raw 缓存", "再次打开 RAW 文件时需重新生成预览。"),
        Rule(AdobeAppCache, "adobe-app-cache", "Adobe 应用缓存", "Photoshop 和 Lightroom 会重建缓存。"),
        Rule(WpsCache, "wps-cache", "WPS 缓存", "下次使用时可能重建缓存。文档和云同步目录保留。"),
        Rule(ISlideLogs, "islide-logs", "iSlide PPT 插件日志", "下次使用插件时会继续写入日志。"),
        Rule(GameLogs, "game-logs", "游戏运行日志与缓存", "只检查列出的日志、转储和缓存目录。游戏存档保留。"),
        Rule(ElectronCache, "electron-cache", "网页型应用缓存（Electron）", "已识别的 Chromium 缓存会重建。账号和应用数据保留。"),
    ];

    internal static IReadOnlyList<CleanupRule> Rules { get; } = [.. CleanupRule.All, .. ImportedRules];
    private static readonly Dictionary<CleanupCategory, CleanupRule> ByCategory = Rules.ToDictionary(rule => rule.Category);

    private static string? Combine(string? root, string relative) =>
        root is null ? null : Path.Combine(root, relative);

    private static IEnumerable<string> Children(string? path, CancellationToken token)
    {
        if (path is null) yield break;
        var volume = Path.GetPathRoot(path);
        if (volume is null) yield break;
        using (var lease = CleanupDirectoryLease.TryOpen(volume, path, out _))
        {
            if (lease is null) yield break;
            IEnumerator<string> entries;
            try { entries = Directory.EnumerateDirectories(path).GetEnumerator(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { yield break; }
            using (entries)
            {
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    string entry;
                    try { if (!entries.MoveNext()) break; entry = entries.Current; }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException) { yield break; }
                    using var child = CleanupFileAccess.OpenDirectory(entry);
                    if (CleanupFileAccess.IsPlainDirectory(child)) yield return entry;
                }
            }
        }
    }

    private static string Name(string path) => Path.GetFileName(Path.TrimEndingDirectorySeparator(path));

    private static readonly string[] JetBrainsProducts =
        ["IntelliJIdea", "IdeaIC", "PyCharm", "WebStorm", "GoLand", "Rider", "CLion",
        "PhpStorm", "DataGrip", "DataSpell", "RubyMine", "RustRover", "Aqua", "AndroidStudio"];

    private static bool IsJetBrainsProduct(string name) => JetBrainsProducts.Any(
        product => name.StartsWith(product, StringComparison.OrdinalIgnoreCase));

    private static bool IsWondershareProduct(string name) => name.StartsWith("PDFelement", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("PDFThumbnail", StringComparison.OrdinalIgnoreCase);

    private static bool IsPhotoshop(string name) => name.StartsWith("Adobe Photoshop", StringComparison.OrdinalIgnoreCase);
    private static readonly HashSet<string> ElectronExclusions = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "Google", "360Chrome", "360ChromeX", "360SE6", "Code", "JianyingPro",
        "Meitu", "Temp", "Packages", "Tencent", "Quark", "CentBrowser", "NeatDM",
        "com.diskbutler.app", "DiskLens", "OneDrive", "Mozilla", "SynologyDrive",
    };

    private static bool IsExcludedElectronApp(string name) => ElectronExclusions.Contains(name)
        || name.StartsWith("DingTalk", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("WeChat", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("WXWork", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Download", StringComparison.OrdinalIgnoreCase);

    private static readonly string[] WpsUninstallPaths =
    [
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
        @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
    ];

    private static HashSet<string> InstalledWpsVersions()
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            foreach (var path in WpsUninstallPaths)
            {
                using var uninstall = baseKey.OpenSubKey(path, writable: false);
                if (uninstall is null) continue;
                foreach (var name in uninstall.GetSubKeyNames())
                {
                    using var app = uninstall.OpenSubKey(name, writable: false);
                    if (app?.GetValue("DisplayName") is not string display
                        || !display.Contains("WPS Office", StringComparison.OrdinalIgnoreCase)
                        || app.GetValue("DisplayVersion") is not string version
                        || !Version.TryParse(version.Trim(), out _)) continue;
                    result.Add(version.Trim());
                }
            }
        }
        return result;
    }

    private static void AddWpsOldVersions(string? local, List<CleanupLocation> locations, CancellationToken token)
    {
        var root = Combine(local, @"Kingsoft\WPS Office");
        var directories = Children(root, token).ToArray();
        if (directories.Length < 2) return;
        HashSet<string> installed;
        try { installed = InstalledWpsVersions(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return; }
        if (installed.Count != 1) return;
        var installedName = installed.Single();
        if (!directories.Any(directory => Name(directory) == installedName)) return;
        var current = Version.Parse(installedName);
        foreach (var directory in directories)
            if (Version.TryParse(Name(directory), out var version) && version < current)
                locations.Add(new(ByCategory[WpsOldVersions], directory, CleanupFileKind.Cache));
    }

    private sealed class LocationComparer : IEqualityComparer<(CleanupCategory Category, string Directory)>
    {
        public bool Equals((CleanupCategory Category, string Directory) left, (CleanupCategory Category, string Directory) right) =>
            left.Category == right.Category && string.Equals(left.Directory, right.Directory, StringComparison.OrdinalIgnoreCase);
        public int GetHashCode((CleanupCategory Category, string Directory) value) =>
            HashCode.Combine(value.Category, StringComparer.OrdinalIgnoreCase.GetHashCode(value.Directory));
    }

    private static CleanupRule Rule(CleanupCategory category, string id, string title, string impact,
        CleanupGroupKind kind = CleanupGroupKind.Cache) => new(category, title, impact, id, Kind: kind);

    internal static IReadOnlyList<CleanupLocation> Discover(CleanupRoots roots, CancellationToken token)
    {
        var local = roots.Local;
        var roaming = roots.Roaming;
        var profile = roots.Profile;
        var locations = new List<CleanupLocation>();

        Add(local, CleanupCategory.Temp, Original, "Temp");
        Add(local, CrashDumps, Original, @"CrashDumps");
        Add(local, CrashDumps, ErrorReport, @"Microsoft\Windows\WER\ReportArchive", @"Microsoft\Windows\WER\ReportQueue",
            @"Microsoft\Windows\WER\Temp");
        AddReview(local, CrashDumps, @"Microsoft\Windows\WER");
        Add(local, NpmCache, CleanupFileKind.Cache, @"npm-cache");
        Add(local, PipCache, CleanupFileKind.Cache, @"pip\cache");
        Add(local, UvCache, CleanupFileKind.Cache, @"uv\cache");
        Add(local, JsPackageCache, CleanupFileKind.Cache, @"Yarn\Cache", @"pnpm\store", "pnpm-cache");
        Add(profile, GradleCache, CleanupFileKind.Cache, @".gradle\caches");
        Add(profile, NuGetCache, CleanupFileKind.Cache, @".nuget\packages");
        Add(profile, MavenCache, CleanupFileKind.Cache, @".m2\repository");
        Add(profile, HuggingFaceCache, CleanupFileKind.Cache, @".cache\huggingface");
        Add(profile, CargoCache, CleanupFileKind.Cache, @".cargo\registry");

        foreach (var updater in Children(local, token).Where(path => Name(path).EndsWith("-updater", StringComparison.OrdinalIgnoreCase)))
            Add(updater, Updaters, UpdatePackage, string.Empty);
        Add(local, PlaywrightBrowsers, CleanupFileKind.Cache, "ms-playwright", "ms-playwright-go", "ms-playwright-mcp");
        AddVersions(local, "JetBrains", IsJetBrainsProduct, JetBrainsCache, CleanupFileKind.Cache, "index", "caches");
        AddReview(local, JetBrainsCache, "JetBrains");
        Add(local, JianyingCache, CleanupFileKind.Cache, @"JianyingPro\User Data\Cache");
        Add(local, DirectXCache, Original, "D3DSCache");
        Add(local, DirectXCache, Gpu, @"NVIDIA\DXCache", @"NVIDIA\GLCache", @"AMD\DxCache", @"AMD\DxcCache", @"AMD\GLCache",
            @"AMD\Radeonsoftware\cache", @"AMD\AMDRSSrcExt\cache", @"AMD\PPC\temp", @"Steam\htmlcache\ShaderCache");
        Add(local, ForzaCache, Chromium, @"ForzaHorizon4\cef\cache");
        Add(local, DoubaoShaders, Gpu, @"Doubao\User Data\ShaderCache");

        AddBrowser(local, @"Microsoft\Edge\User Data\Default", "msedge");
        AddBrowser(local, @"Google\Chrome\User Data\Default", "chrome");
        AddBrowser(local, @"360Chrome\Chrome\User Data\Default", "360chrome");
        AddBrowser(local, @"360ChromeX\Chrome\User Data\Default", "360chromex", "360chrome");
        AddBrowser(local, @"CentBrowser\User Data\Default", "chrome", "centbrowser");
        AddBrowser(local, @"Quark\User Data\Default", "Quark", "quark-browser");
        AddBrowser(roaming, @"360se6\User Data\Default", "360se");
        AddVersions(local, string.Empty, name => name.StartsWith("DingTalk", StringComparison.OrdinalIgnoreCase),
            DingtalkCache, Chromium, @"Default\Cache", @"Default\Code Cache", @"Default\GPUCache");
        Add(roaming, VsCodeCache, Chromium, @"Code\Cache", @"Code\Code Cache");
        Add(roaming, VsCodeCache, Gpu, @"Code\GPUCache");
        Add(roaming, VsCodeCache, CleanupFileKind.Cache, @"Code\CachedData");

        AddVersions(local, "Google", name => name.StartsWith("AndroidStudio", StringComparison.OrdinalIgnoreCase),
            AndroidStudioLogs, Logs, "log");
        AddVersions(local, "Google", name => name.StartsWith("AndroidStudio", StringComparison.OrdinalIgnoreCase),
            AndroidStudioLogs, CleanupFileKind.Temp, "tmp");
        Add(local, SynologyLogs, Logs, @"SynologyDrive\log");
        Add(local, SynologyLogs, CleanupFileKind.Temp, @"SynologyDrive\temp", @"SynologyDrive\data\tmp");
        Add(local, OneDriveLogs, Logs, @"Microsoft\OneDrive\logs");
        Add(local, SogouPdfLogs, Logs, @"sogoupdf\log");
        Add(local, MeituCache, CleanupFileKind.Cache, @"Meitu\MTXXAgent\Cache", @"Meitu\MTXXPCL\Cache", @"Meitu\XiuXiu\Cache");
        Add(local, MeituCache, CleanupFileKind.Temp, @"Meitu\XiuXiu\Temp");
        AddVersions(roaming, "Wondershare", IsWondershareProduct, WondershareLogs, Logs, "Log");
        AddVersions(roaming, "Wondershare", IsWondershareProduct, WondershareLogs, CleanupFileKind.Temp, "Temp");
        Add(local, MiktexCache, CleanupFileKind.Cache, @"MiKTeX\fontconfig\cache", @"MiKTeX\miktex\cache");
        Add(local, MiktexCache, Logs, @"MiKTeX\miktex\log");
        AddVersions(local, "OriginLab", _ => true, OriginLabTemp, CleanupFileKind.Temp, "TMP");
        Add(local, TeamViewerLogs, Logs, @"TeamViewer\Logs");
        Add(local, OfficePlusTemp, CleanupFileKind.Temp, @"OfficePLUS\Temp");
        Add(roaming, ISlideLogs, Logs, @"iSlide\iSlide Tools\Logs");
        Add(roaming, IdmDownloads, CleanupFileKind.Cache, @"IDM\DwnlData");
        Add(roaming, NeatDownloads, CleanupFileKind.Cache, "NeatDM");

        Add(roaming, AdobeMediaCache, CleanupFileKind.Cache, @"Adobe\Common\Media Cache Files", @"Adobe\Common\Media Cache");
        Add(local, AdobeCameraRawCache, CleanupFileKind.Cache, @"Adobe\CameraRaw\Cache2", @"Adobe\CameraRaw\Cache");
        Add(local, AdobeAppCache, CleanupFileKind.Cache, @"Adobe\Lightroom\Caches");
        AddVersions(roaming, "Adobe", IsPhotoshop, AdobeAppCache, CleanupFileKind.Cache, "CT Font Cache");
        AddVersions(roaming, "Adobe", IsPhotoshop, AdobeAppCache, Logs, "Logs");
        foreach (var photoshop in Children(Combine(roaming, "Adobe"), token).Where(path => IsPhotoshop(Name(path))))
            foreach (var settings in Children(photoshop, token).Where(path => Name(path).EndsWith(" Settings", StringComparison.OrdinalIgnoreCase)))
                Add(settings, AdobeAppCache, Chromium, "web-cache-temp");

        Add(roaming, WpsCache, CleanupFileKind.Cache, @"kingsoft\office6\cache", @"kingsoft\PDF\Cache", @"kingsoft\wpsphoto+\cache");
        Add(roaming, WpsCache, Logs, @"kingsoft\office6\log");
        Add(local, WpsCache, CleanupFileKind.Cache, @"Kingsoft\kupdateUI\cache", @"Kingsoft\wpsoffice\cache");
        AddWpsOldVersions(local, locations, token);

        Add(local, GameLogs, Logs, @"Firaxis Games\Sid Meier's Civilization VI\Logs",
            @"Firaxis Games\Sid Meier's Civilization VI\dumps", @"Paradox Interactive\launcher-v2\logs");
        Add(local, GameLogs, CleanupFileKind.Cache, @"Firaxis Games\Sid Meier's Civilization VI\Cache",
            @"Daedalic Entertainment GmbH\ShadowTacticsBladesoftheShogun\Cache");
        foreach (var game in new[] { "SpiritCity", "Pal", "ManorLords", "TslGame", "NRC", "EpicGamesLauncher" })
            Add(local, GameLogs, Logs, Path.Combine(game, "Saved", "Logs"));
        Add(roaming, GameLogs, Logs, @"SlayTheSpire2\logs");
        Add(roaming, GameLogs, CleanupFileKind.Cache, @"Paradox Interactive\launcher-v2\cache");

        AddElectron(local);
        AddElectron(roaming);
        return locations.DistinctBy(location => (location.Rule.Category, location.Directory), new LocationComparer()).ToArray();

        void Add(string? root, CleanupCategory category, CleanupFileKind kind, params string[] relativePaths)
        {
            if (root is null) return;
            foreach (var relative in relativePaths) locations.Add(new(ByCategory[category], Path.Combine(root, relative), kind));
        }

        void AddReview(string? root, CleanupCategory category, string relative)
        {
            if (root is not null)
                locations.Add(new(ByCategory[category], Path.Combine(root, relative), CleanupFileKind.Cache, ReviewOnly: true));
        }

        void AddBrowser(string? root, string relative, params string[] applications)
        {
            if (root is null) return;
            foreach (var folder in new[] { "Cache", "Code Cache", "GPUCache", @"Service Worker\CacheStorage", @"Service Worker\ScriptCache" })
            {
                var offlineData = folder == @"Service Worker\CacheStorage";
                var kind = folder == "GPUCache" ? Gpu : Chromium;
                var location = new CleanupLocation(ByCategory[EdgeCache], Path.Combine(root, relative, folder), kind,
                    ReviewOnly: offlineData, Applications: applications);
                locations.Add(location);
            }
        }

        void AddVersions(string? root, string parent, Predicate<string> match, CleanupCategory category,
            CleanupFileKind kind, params string[] subs)
        {
            foreach (var path in Children(Combine(root, parent), token))
                if (match(Name(path))) Add(path, category, kind, subs);
        }

        void AddElectron(string? root)
        {
            foreach (var app in Children(root, token))
            {
                if (IsExcludedElectronApp(Name(app))) continue;
                AddChromiumCaches(app);
                foreach (var profilePath in Children(app, token))
                    if (!IsExcludedElectronApp(Name(profilePath))) AddChromiumCaches(profilePath);
            }
        }

        void AddChromiumCaches(string path)
        {
            var directories = Children(path, token).Select(Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!directories.Contains("Cache") || !(directories.Contains("Code Cache") || directories.Contains("GPUCache"))) return;
            foreach (var folder in new[] { "Cache", "Code Cache", "GPUCache", "DawnCache", "ShaderCache" })
                if (directories.Contains(folder)) Add(path, ElectronCache, folder == "Code Cache" || folder == "Cache" ? Chromium : Gpu, folder);
        }
    }
}
