using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using DiskLens.App.Services.SafeCleanup;

namespace DiskLens.App.Tests;

public sealed class SafeCleanupTests
{
    [Fact]
    public async Task Scan_lists_only_expected_files_and_never_mutates_the_preview()
    {
        using var data = new Fixture();
        var temp = data.File(@"Temp\tmp1234.tmp", 8);
        var recentTemp = data.File(@"Temp\tmp1235.tmp", 6);
        var dump = data.File(@"CrashDumps\app.exe.1234.dmp", 15);
        var recentDump = data.File(@"CrashDumps\app.exe.1235.dmp", 13);
        var manualDump = data.File(@"CrashDumps\debug-backup.dmp", 30);
        var invalidDump = data.File(@"CrashDumps\app.exe.dmp", 30);
        var document = data.File(@"Temp\notes.tmp", 30);
        var copied = data.File(@"Temp\tmp1236.tmp", 30);
        System.IO.File.SetCreationTimeUtc(copied, data.Today);
        var nested = data.File(@"Temp\my-project\tmpABCD.tmp", 30);
        var hardLink = data.File(@"Temp\tmp9922.tmp", 30);
        Assert.True(CreateHardLink(Path.Combine(data.DirectoryPath, "second-name.tmp"), hardLink, IntPtr.Zero));
        var edge = data.File(@"Microsoft\Edge\User Data\Default\Cache\Cache_Data\1234567890abcdef_0");
        var cookie = data.File(@"Microsoft\Edge\User Data\Default\Network\Cookies", 30);
        var fabricatedCache = data.File(@"Microsoft\Edge\User Data\Default\Cache\Cache_Data\other\1234567890abcdef_0");
        var directX = data.File(@"D3DSCache\abc123fed0123456\3d8e37b2-7dd5-47bc-a7ff-14b6fa151be4.val");
        var lockFile = data.File(@"D3DSCache\abc123fed0123456\3d8e37b2-7dd5-47bc-a7ff-14b6fa151be4.lock");

        var scan = await data.ScanAsync();

        Assert.Equal(new[] { temp, dump, edge, directX }, scan.Groups.SelectMany(group => group.Files).Select(file => file.Path));
        Assert.Equal(new[] { CleanupCategory.Temp, CleanupCategory.CrashDumps },
            scan.Groups.Where(group => group.Rule.Recommended).Select(group => group.Rule.Category));
        Assert.All(new[] { temp, recentTemp, dump, recentDump, manualDump, invalidDump, document, copied, nested, hardLink, edge, cookie,
            fabricatedCache, directX, lockFile }, path => Assert.True(System.IO.File.Exists(path), path));
    }

    [Fact]
    public async Task Imported_cache_and_log_rules_exclude_user_data_and_keep_review_only_locations()
    {
        using var data = new Fixture();
        var chromium = data.File(@"Google\Chrome\User Data\Default\Code Cache\js\aa0123456789abcd_0");
        var offlinePage = data.File(@"Google\Chrome\User Data\Default\Service Worker\CacheStorage\cache-key\response");
        var registration = data.File(@"Google\Chrome\User Data\Default\Service Worker\Database\MANIFEST-000001");
        var log = data.File(@"Microsoft\OneDrive\logs\Personal\sync.log", 8);
        var recentLog = data.File(@"Microsoft\OneDrive\logs\Personal\recent.log", 2);
        var downloaded = data.File(@"Microsoft\OneDrive\logs\Downloads\keep.log", 8);
        var ownArtifact = data.File(@"..\..\.m2\repository\com\local\tool.jar", 30);
        var editor = data.File(@"..\Roaming\Code\Cache\Cache_Data\f_001abc");
        var electron = data.File(@"Example Electron\Cache\Cache_Data\data_0");
        data.File(@"Example Electron\Code Cache\js\aa0123456789abcd_0");
        var electronConfig = data.File(@"Example Electron\Local Storage\data_0", 30);
        var unrelated = data.File(@"Example Download\Cache\Cache_Data\data_0");
        data.File(@"Example Download\GPUCache\data_0");

        var scan = await data.ScanAsync();

        var browser = scan.Groups.Single(group => group.Rule.Category == CleanupCategory.EdgeCache);
        Assert.Equal(chromium, Assert.Single(browser.Files).Path);
        Assert.Equal(new FileInfo(offlinePage).Length, browser.MeasuredBytes);
        var maven = scan.Groups.Single(group => group.Rule.Category == CleanupCategory.MavenCache);
        Assert.False(maven.Available);
        Assert.Empty(maven.Files);
        Assert.Equal(new FileInfo(ownArtifact).Length, maven.MeasuredBytes);
        var paths = scan.Groups.SelectMany(group => group.Files).Select(file => file.Path).ToArray();
        Assert.Contains(editor, paths);
        Assert.Contains(electron, paths);
        Assert.Contains(log, paths);
        Assert.Empty(paths.Intersect(new[] { offlinePage, registration, recentLog, downloaded, ownArtifact, electronConfig, unrelated }));

        var result = await data.Service.ExecuteAsync(scan,
            new HashSet<CleanupCategory> { CleanupCategory.EdgeCache, CleanupCategory.MavenCache, CleanupCategory.OneDriveLogs },
            CleanupMode.DeletePermanently, null, CancellationToken.None);

        Assert.Equal(new[] { chromium, log }, result.ProcessedPaths);
        Assert.All(new[] { offlinePage, registration, recentLog, downloaded, ownArtifact, editor, electron,
            electronConfig, unrelated }, path => Assert.True(System.IO.File.Exists(path), path));
    }

    [Fact]
    public async Task Browser_started_after_check_prevents_removing_its_cache()
    {
        var running = false;
        using var data = new Fixture(name => running && name == "msedge");
        var edge = data.File(@"Microsoft\Edge\User Data\Default\Cache\Cache_Data\data_0");
        var scan = await data.ScanAsync();
        Assert.Equal(edge, Assert.Single(Assert.Single(scan.Groups).Files).Path);
        running = true;

        var result = await data.ExecuteAsync(scan, CleanupMode.DeletePermanently, CleanupCategory.EdgeCache);
        Assert.Equal(CleanupOutcome.InUse, Assert.Single(result.Issues).Reason);
        Assert.True(System.IO.File.Exists(edge));
        var group = Assert.Single((await data.ScanAsync()).Groups);
        Assert.False(group.Available);
        Assert.Equal(new FileInfo(edge).Length, group.MeasuredBytes);
    }

    [Fact]
    public async Task Custom_list_persists_paths_and_matches_only_the_expected_path_and_type()
    {
        using var data = new Fixture();
        var file = data.File(@"project\readme.txt");
        var folder = Path.GetDirectoryName(data.File(@"project\reports\sample.txt"))!;
        var missing = Path.Combine(folder, "next.txt");
        var unrelated = data.File(@"another\next.txt");
        var store = data.Service.CustomList;
        Assert.Equal(3, await store.AddAsync([new(file, false), new(folder, true), new(missing, false)]));
        Assert.Equal(0, await store.AddAsync([new(file, false)]));
        Assert.False(store.CanSave(Path.GetPathRoot(file)!));
        Assert.False(store.CanSave(@"\\server\share\file.txt"));

        var reopened = NewService(data);
        Assert.Equal(3, reopened.CustomList.Load().Count);
        var first = (await reopened.ScanAsync(CancellationToken.None)).CustomItems.ToDictionary(item => item.Path);
        Assert.Equal(CustomCleanupStatus.Ready, first[file].Status);
        Assert.Equal(CustomCleanupStatus.Ready, first[folder].Status);
        Assert.Equal(CustomCleanupStatus.Missing, first[missing].Status);
        Assert.DoesNotContain(unrelated, first.Keys);

        Directory.CreateDirectory(missing);
        var mismatch = (await reopened.ScanAsync(CancellationToken.None)).CustomItems.Single(item => item.Path == missing);
        Assert.Equal(CustomCleanupStatus.TypeChanged, mismatch.Status);
        Directory.Delete(missing);
        System.IO.File.WriteAllText(missing, "Regenerated at the saved path");
        var matched = (await NewService(data).ScanAsync(CancellationToken.None)).CustomItems.Single(item => item.Path == missing);
        Assert.Equal(CustomCleanupStatus.Ready, matched.Status);
        Assert.Equal(1, await reopened.CustomList.RemoveAsync(matched.Entry));
        Assert.True(System.IO.File.Exists(missing));
        Assert.Equal(2, NewService(data).CustomList.Load().Count);
    }

    [Fact]
    public async Task Concurrent_edits_keep_both_paths_when_saved_by_different_instances()
    {
        using var data = new Fixture();
        var other = NewService(data).CustomList;
        var first = new CustomCleanupEntry(data.File(@"preview\one.txt"), false);
        var second = new CustomCleanupEntry(data.File(@"preview\two.txt"), false);
        Assert.Equal(new[] { 1, 1 }, await Task.WhenAll(data.Service.CustomList.AddAsync([first]), other.AddAsync([second])));
        Assert.Equal(new[] { first.Path, second.Path }, NewService(data).CustomList.Load().Select(item => item.Path).Order());
    }

    [Fact]
    public async Task Custom_folder_and_overlapping_file_are_cleaned_once_and_the_rule_remains_saved()
    {
        using var data = new Fixture();
        var known = data.File(@"Temp\tmp1234.tmp", 8);
        var contained = data.File(@"Temp\nested\notes.txt");
        var folder = Path.GetDirectoryName(known)!;
        var manual = data.File(@"project\final.txt");
        await data.Service.CustomList.AddAsync([new(folder, true), new(contained, false), new(manual, false)]);
        var scan = await data.ScanAsync();
        var categories = new HashSet<CleanupCategory> { CleanupCategory.Temp };
        var custom = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { folder, contained, manual };
        var plan = CleanupPlan.Create(scan, categories, custom);
        var expectedBytes = new FileInfo(known).Length + new FileInfo(contained).Length + new FileInfo(manual).Length;
        Assert.Equal(2, plan.Count);
        Assert.Empty(plan.Groups);
        Assert.Equal(expectedBytes, plan.Bytes);

        var result = await data.Service.ExecuteAsync(scan, categories, CleanupMode.DeletePermanently, null, CancellationToken.None, custom);

        Assert.Empty(result.Issues);
        Assert.Equal(new[] { folder, manual }.Order(), result.ProcessedPaths.Order());
        Assert.Equal(expectedBytes, result.ProcessedBytes);
        Assert.False(Directory.Exists(folder));
        Assert.False(System.IO.File.Exists(manual));
        Assert.All((await NewService(data).ScanAsync(CancellationToken.None)).CustomItems,
            item => Assert.Equal(CustomCleanupStatus.Missing, item.Status));
    }

    [Fact]
    public async Task Permanent_delete_keeps_new_changed_busy_and_unselected_files()
    {
        using var data = new Fixture();
        var old = data.File(@"Temp\tmp0001.tmp", 9);
        var changed = data.File(@"Temp\tmp0002.tmp", 9);
        var busy = data.File(@"Temp\tmp0003.tmp", 9);
        var modified = data.File(@"Temp\tmp0006.tmp", 9);
        var unselected = data.File(@"CrashDumps\app.exe.1234.dmp", 20);
        var scan = await data.ScanAsync();
        // Same name, size and times, different file identity.
        var alternate = data.File(@"Temp\tmp0004.tmp", 9);
        System.IO.File.Move(changed, changed + ".kept");
        System.IO.File.Move(alternate, changed);
        using (var edit = new FileStream(modified, FileMode.Open, FileAccess.Write)) edit.WriteByte(0x41);
        System.IO.File.SetLastWriteTimeUtc(modified, data.Today.AddDays(-9));
        var late = data.File(@"Temp\tmp0005.tmp", 20);
        using var reader = new FileStream(busy, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        var result = await data.ExecuteAsync(scan, CleanupMode.DeletePermanently, CleanupCategory.Temp);

        Assert.Equal(old, Assert.Single(result.ProcessedPaths));
        Assert.Equal(scan.Groups.Single(group => group.Rule.Category == CleanupCategory.Temp).Files.Single(file => file.Path == old).Bytes,
            result.ProcessedBytes);
        Assert.Contains(result.Issues, item => item.Path == changed && item.Reason == CleanupOutcome.Changed);
        Assert.Contains(result.Issues, item => item.Path == modified && item.Reason == CleanupOutcome.Changed);
        Assert.Contains(result.Issues, item => item.Path == busy && item.Reason == CleanupOutcome.InUse);
        Assert.False(System.IO.File.Exists(old));
        Assert.All(new[] { changed, modified, busy, unselected, late }, path => Assert.True(System.IO.File.Exists(path), path));
        Assert.True(Directory.Exists(Path.GetDirectoryName(old)));
    }

    [Fact]
    public async Task Junction_in_the_confirmed_path_is_rejected_even_if_it_resolves_to_the_same_file()
    {
        using var data = new Fixture();
        var old = data.File(@"Temp\tmp0001.tmp", 20);
        var scan = await data.ScanAsync();
        var temp = Path.GetDirectoryName(old)!;
        var moved = Path.Combine(data.DirectoryPath, "redirect-target");
        Directory.Move(temp, moved);
        using var junction = await Junction.CreateAsync(temp, moved);

        var result = await data.ExecuteAsync(scan, CleanupMode.DeletePermanently, CleanupCategory.Temp);

        Assert.Empty(result.ProcessedPaths);
        Assert.Equal(CleanupOutcome.Unavailable, Assert.Single(result.Issues).Reason);
        Assert.True(System.IO.File.Exists(Path.Combine(moved, Path.GetFileName(old))));
        Assert.Empty((await data.ScanAsync()).Groups);
    }

    [Fact]
    public async Task Recycle_confirms_a_real_recycle_and_keeps_a_busy_file()
    {
        using var data = new Fixture();
        var old = data.File(@"Temp\tmpAA01.tmp", 20);
        var busy = data.File(@"Temp\tmpAA02.tmp", 20);
        var scan = await data.ScanAsync();
        using var reader = new FileStream(busy, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        var result = await data.ExecuteAsync(scan, CleanupMode.Recycle, CleanupCategory.Temp);

        // The operating system can disable recycling for a volume. In that case
        // the same test verifies that a recycle request leaves the source intact.
        if (result.ProcessedPaths.Count > 0)
        {
            Assert.Equal(old, Assert.Single(result.ProcessedPaths));
            Assert.False(System.IO.File.Exists(old));
        }
        else
        {
            Assert.Contains(result.Issues, issue => issue.Path == old);
            Assert.True(System.IO.File.Exists(old));
        }
        Assert.Equal(CleanupOutcome.InUse, result.Issues.Single(issue => issue.Path == busy).Reason);
        Assert.True(System.IO.File.Exists(busy));
    }

    [Fact]
    public async Task Cancellation_leaves_unstarted_items_and_counts_confirmed_successes()
    {
        using var data = new Fixture();
        var paths = Enumerable.Range(1, 25).Select(number => data.File($@"Temp\tmp{number:X4}.tmp", 20)).ToArray();
        var scan = await data.ScanAsync();
        using var cancellation = new CancellationTokenSource();
        var result = await data.Service.ExecuteAsync(scan, new HashSet<CleanupCategory> { CleanupCategory.Temp },
            CleanupMode.DeletePermanently, new CancelOnProgress(cancellation), cancellation.Token);

        Assert.True(result.Stopped);
        Assert.Equal(24, result.ProcessedPaths.Count);
        Assert.Equal(1, result.UnstartedCount);
        Assert.Single(paths, System.IO.File.Exists);
    }

    [Fact]
    public async Task Custom_folder_recycle_moves_a_disposable_nonempty_folder_when_the_drive_supports_recycling()
    {
        using var data = new Fixture();
        var file = data.File(@"set-aside\reports\archive.txt");
        var folder = Path.GetDirectoryName(Path.GetDirectoryName(file))!;
        await data.Service.CustomList.AddAsync([new(folder, true)]);
        var scan = await data.ScanAsync();
        var result = await data.Service.ExecuteAsync(scan, new HashSet<CleanupCategory>(), CleanupMode.Recycle,
            null, CancellationToken.None, new HashSet<string> { folder });

        // The source must survive a recycle request on a volume where the
        // operating system cannot recycle the directory.
        if (result.ProcessedPaths.Count == 0)
        {
            var issue = Assert.Single(result.Issues);
            Assert.Equal(CleanupOutcome.CannotRecycle, issue.Reason);
            Assert.True(System.IO.File.Exists(file));
        }
        else
        {
            Assert.Equal(folder, Assert.Single(result.ProcessedPaths));
            Assert.False(Directory.Exists(folder));
        }
    }

    [Fact]
    public async Task Custom_folder_skips_nested_reparse_points_and_files_added_after_preview()
    {
        using var data = new Fixture();
        var content = data.File(@"worktree\child\before.txt");
        var protectedContent = data.File(@"outside\keep.txt");
        var folder = Path.GetDirectoryName(Path.GetDirectoryName(content))!;
        await data.Service.CustomList.AddAsync([new(folder, true)]);
        var scan = await data.ScanAsync();
        var added = data.File(@"worktree\child\after.txt");
        var result = await data.Service.ExecuteAsync(scan, new HashSet<CleanupCategory>(), CleanupMode.DeletePermanently,
            null, CancellationToken.None, new HashSet<string> { folder });

        Assert.Equal(CleanupOutcome.Changed, Assert.Single(result.Issues).Reason);
        Assert.True(File.Exists(content) && File.Exists(added));

        using var junction = await Junction.CreateAsync(Path.Combine(folder, "junction"), Path.GetDirectoryName(protectedContent)!);
        var nextScan = await data.ScanAsync();
        Assert.Equal(CustomCleanupStatus.Unavailable, Assert.Single(nextScan.CustomItems).Status);
        Assert.True(File.Exists(protectedContent));
    }

    private static SafeCleanupService NewService(Fixture data) => new(data.DirectoryPath,
        Path.Combine(data.DirectoryPath, "AppData", "Local"), new FixedClock(data.Today), isProcessRunning: _ => false);

    private sealed class CancelOnProgress(CancellationTokenSource cancellation) : IProgress<CleanupProgress>
    {
        public void Report(CleanupProgress value) => cancellation.Cancel();
    }

    private sealed class Fixture : IDisposable
    {
        public string DirectoryPath { get; } = Directory.CreateTempSubdirectory("disklens-safe-cleanup-").FullName;
        public DateTime Today { get; } = new(2026, 11, 29, 4, 0, 0, DateTimeKind.Utc);
        public SafeCleanupService Service { get; }
        private readonly string _local;

        public Fixture(Func<string, bool>? isProcessRunning = null)
        {
            _local = Directory.CreateDirectory(Path.Combine(DirectoryPath, "AppData", "Local")).FullName;
            Service = new SafeCleanupService(DirectoryPath, _local, new FixedClock(Today),
                isProcessRunning: isProcessRunning ?? (_ => false));
        }

        public string File(string relativePath, int age = 0)
        {
            var path = Path.GetFullPath(Path.Combine(_local, relativePath));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            System.IO.File.WriteAllText(path, "Disposable DiskLens cleanup test file");
            System.IO.File.SetCreationTimeUtc(path, Today.AddDays(-age));
            System.IO.File.SetLastWriteTimeUtc(path, Today.AddDays(-age));
            return path;
        }

        public Task<CleanupScan> ScanAsync() => Service.ScanAsync(CancellationToken.None);

        public Task<CleanupResult> ExecuteAsync(CleanupScan scan, CleanupMode mode, CleanupCategory category) =>
            Service.ExecuteAsync(scan, new HashSet<CleanupCategory> { category }, mode, null, CancellationToken.None);

        public void Dispose()
        {
            var resolved = Path.GetFullPath(DirectoryPath);
            var temp = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
            if (Path.GetDirectoryName(resolved) == temp
                && Path.GetFileName(resolved).StartsWith("disklens-safe-cleanup-", StringComparison.Ordinal))
                Directory.Delete(resolved, recursive: true);
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class Junction(string path) : IDisposable
    {
        public static async Task<Junction> CreateAsync(string path, string target)
        {
            var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true };
            start.Arguments = $"/d /c mklink /J \"{path}\" \"{target}\"";
            using var process = Process.Start(start)!;
            await process.WaitForExitAsync();
            Assert.Equal(0, process.ExitCode);
            return new Junction(path);
        }

        public void Dispose() => Directory.Delete(path);
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string newName, string existingName, IntPtr security);
}
