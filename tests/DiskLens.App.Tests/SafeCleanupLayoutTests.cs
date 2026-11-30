using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DiskLens.App.Controls;
using DiskLens.App.Localization;
using DiskLens.App.Models;
using DiskLens.App.Services.SafeCleanup;
using DiskLens.Core.Layout;
using DiskLens.Core.Models;

namespace DiskLens.App.Tests;

public sealed partial class WindowLayoutRegressionTests
{
    [Fact]
    public void Custom_cleanup_actions_save_a_batch_and_reopen_with_only_matched_paths_checked() => OnSta(() =>
    {
        var originalLanguage = L.Current.Language;
        var fixture = Directory.CreateTempSubdirectory("disklens-cleanup-layout-").FullName;
        try
        {
            L.SetLanguage("zh");
            using var scene = new Scene(AppSettings.Default() with { ThemeId = "03" });
            var vm = scene.Workspace.ActiveViewModel;
            var rootPath = Path.Combine(fixture, "演示磁盘");
            var sample = Tree(rootPath);
            Directory.CreateDirectory(sample.Children[0].Path);
            var missingFolder = Path.Combine(rootPath, "待生成");
            var filePath = Path.Combine(rootPath, "旧日志.log");
            File.WriteAllText(filePath, "Disposable cleanup fixture");
            var file = new FileSystemNode(filePath, Path.GetFileName(filePath), ".log", 128 * 1024 * 1024,
                FileAttributes.Normal, null, null, false, false, [], []);
            var missing = sample.Children[0] with { Path = missingFolder, Name = "待生成", Children = [], SizeBytes = 400 * 1024 * 1024 };
            var root = sample with { Children = [sample.Children[0], file, missing], SizeBytes = sample.SizeBytes + file.SizeBytes + missing.SizeBytes };
            ApplySnapshot(vm, root);

            var content = Layout(scene.Window, 1280, 800);
            var entry = Named<Button>(scene.Window, "WorkbenchCleanupSelectionButton");
            var toolbar = Named<WrapPanel>(scene.Window, "CleanupSelectionBar");
            var treemap = Named<TreemapControl>(scene.Window, "TreemapView");
            Assert.True(Fits(entry, content));
            Assert.Equal(Visibility.Collapsed, toolbar.Visibility);
            Execute(entry);
            foreach (var item in root.Children)
            {
                Assert.True(treemap.ToggleCustomCleanupSelectionCommand!.CanExecute(item.Path));
                treemap.ToggleCustomCleanupSelectionCommand.Execute(item.Path);
            }
            Assert.False(treemap.ToggleCustomCleanupSelectionCommand!.CanExecute(root.Path + DisplayNodeMetadata.AggregatePathMarker));
            Assert.Equal(3, treemap.CustomCleanupSelectedPaths!.Count);
            content = Layout(scene.Window, 1280, 800);
            Assert.True(Fits(toolbar, content));
            Assert.Equal("已选 3 项", Assert.Single(Descendants<TextBlock>(toolbar), text => text.Text == "已选 3 项").Text);
            _ = Render(content);
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (((IReadOnlyList<TreemapRectangle>)Field(treemap, "_rectangles")!).Count < 3)
            {
                Assert.True(DateTime.UtcNow < deadline, "Treemap layout did not complete.");
                Pump();
                Thread.Sleep(5);
            }
            Save(Render(content), "批量加入清理清单.png");
            Complete(vm.SaveCustomCleanupSelectionCommand.ExecuteAsync(null));
            Assert.False(vm.IsCustomCleanupSelectionMode);
            Assert.True(File.Exists(filePath));

            var local = Path.Combine(fixture, "AppData", "Local");
            var service = new SafeCleanupService(fixture, local, TimeProvider.System, customList: new CustomCleanupStore());
            var window = new SafeCleanupWindow(service, "03");
            try
            {
                Complete((Task)typeof(SafeCleanupWindow).GetMethod("ScanAsync", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .Invoke(window, null)!);
                var rootElement = (FrameworkElement)window.Content;
                var list = Assert.IsType<ItemsControl>(window.FindName("CustomItems"));
                var selectAll = Assert.IsType<CheckBox>(window.FindName("SelectAllCheckBox"));
                Assert.Equal(3, list.Items.Count);
                window.Content = null;
                var host = new Grid();
                host.Resources.MergedDictionaries.Add(window.Resources);
                host.Children.Add(rootElement);
                host.Measure(new Size(820, 640));
                host.Arrange(new Rect(0, 0, 820, 640));
                host.UpdateLayout();
                var selected = Descendants<CheckBox>(list).ToArray();
                Assert.Equal(2, selected.Length);
                Assert.All(selected, box => Assert.True(box.IsChecked == true));
                Assert.True(selectAll.IsChecked == true);
                Assert.Contains(Descendants<TextBlock>(list), text => text.Text == "暂未找到");
                Save(Render(host), "我的清理清单与全选.png");
                selectAll.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Assert.All(selected, box => Assert.True(box.IsChecked == false));
                Assert.Equal(3, new CustomCleanupStore().Load().Count);
                var fileRow = Assert.IsAssignableFrom<FrameworkElement>(list.Items[1]);
                Complete((Task)typeof(SafeCleanupWindow).GetMethod("RemoveCustomItemAsync", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .Invoke(window, [new CustomCleanupEntry(filePath, false), fileRow])!);
                Assert.Equal(2, list.Items.Count);
                Assert.DoesNotContain(new CustomCleanupStore().Load(), item => item.Path == filePath);
                Assert.True(File.Exists(filePath));
            }
            finally { window.Close(); }
        }
        finally
        {
            L.SetLanguage(originalLanguage);
            var temp = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
            var resolved = Path.GetFullPath(fixture);
            if (Path.GetDirectoryName(resolved) == temp
                && Path.GetFileName(resolved).StartsWith("disklens-cleanup-layout-", StringComparison.Ordinal))
                Directory.Delete(resolved, recursive: true);
        }
    });

    [Theory]
    [InlineData("03", "zh")]
    [InlineData("01", "en")]
    [InlineData("02", "zh")]
    public void Home_cleanup_entry_and_result_list_fit_the_existing_themes(string theme, string language) => OnSta(() =>
    {
        var originalLanguage = L.Current.Language;
        var fixture = Directory.CreateTempSubdirectory("disklens-cleanup-layout-").FullName;
        try
        {
            L.SetLanguage(language);
            using var scene = new Scene(AppSettings.Default() with { ThemeId = theme });
            var home = Layout(scene.Window, 920, 560);
            var landing = Named<HomeLandingControl>(scene.Window, "HomeLanding");
            var entry = Assert.Single(Descendants<Button>(landing), candidate =>
                System.Windows.Automation.AutomationProperties.GetName(candidate) == L.T("一键安全清理"));
            Assert.True(Fits(entry, home));
            Assert.True(entry.IsEnabled);
            var motionMethods = BindingFlags.NonPublic | BindingFlags.Instance;
            var setTargets = typeof(HomeLandingControl).GetMethod("SetPointerTargets", motionMethods)!;
            var advance = typeof(HomeLandingControl).GetMethod("AdvancePointerMotion", motionMethods)!;
            var leave = typeof(HomeLandingControl).GetMethod("OnPointerLeftControl", motionMethods)!;
            landing.ApplyMotionPreference(false);
            foreach (var button in new[] { landing.PrimaryButton!, landing.FolderButton!, entry })
            {
                var offset = Assert.IsType<TranslateTransform>(button.RenderTransform);
                setTargets.Invoke(landing, [PointerAboveCenter(button)]);
                advance.Invoke(landing, [1d / 60]);
                Assert.InRange(offset.Y, -5.59, -.01);
                advance.Invoke(landing, [1d]);
                Assert.Equal(-5.6, offset.Y, 2);
                leave.Invoke(landing, [landing, null]);
                advance.Invoke(landing, [1d]);
                Assert.Equal(0, offset.Y);
            }
            landing.ApplyMotionPreference(true);
            setTargets.Invoke(landing, [PointerAboveCenter(entry)]);
            advance.Invoke(landing, [1d / 60]);
            Assert.Equal(-5.6, ((TranslateTransform)entry.RenderTransform).Y, 2);
            leave.Invoke(landing, [landing, null]);
            Assert.Equal(0, ((TranslateTransform)entry.RenderTransform).Y);

            Point PointerAboveCenter(Button button)
            {
                var bounds = button.TransformToAncestor(landing).TransformBounds(new Rect(button.RenderSize));
                return new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2 - 8);
            }

            var local = Path.Combine(fixture, "AppData", "Local");
            Write(@"Temp\tmpCC20.tmp", 9);
            Write(@"CrashDumps\test-app.exe.512.dmp", 20);
            Write(@"D3DSCache\abc123fed0123456\3d8e37b2-7dd5-47bc-a7ff-14b6fa151be4.val", 1);
            Write(Path.Combine(fixture, @".m2\repository\test\locally-installed.jar"), 10);
            var window = new SafeCleanupWindow(new SafeCleanupService(fixture, local, TimeProvider.System,
                readRecycleBin: () => new CleanupRecycleBinSummary(2, 1024)), theme);
            try
            {
                Complete((Task)typeof(SafeCleanupWindow).GetMethod("ScanAsync", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .Invoke(window, null)!);
                var root = (FrameworkElement)window.Content;
                var clean = Assert.IsType<Button>(window.FindName("CleanButton"));
                var summary = Assert.IsType<TextBlock>(window.FindName("SelectionText"));
                var refresh = Assert.IsType<Button>(window.FindName("RefreshButton"));
                var review = Assert.IsType<ItemsControl>(window.FindName("ReviewItems"));
                Assert.Equal(2, review.Items.Count);
                window.Content = null;
                var host = new Grid();
                host.Resources.MergedDictionaries.Add(window.Resources);
                host.Children.Add(root);
                const int width = 510, height = 410;
                host.Measure(new Size(width, height));
                host.Arrange(new Rect(0, 0, width, height));
                host.UpdateLayout();
                var selectAll = Assert.IsType<CheckBox>(window.FindName("SelectAllCheckBox"));
                var selected = Descendants<CheckBox>(root).Where(box => box != selectAll).ToArray();
                Assert.Equal(3, selected.Length);
                Assert.Equal(2, selected.Count(checkBox => checkBox.IsChecked == true));
                Assert.Null(selectAll.IsChecked);
                Assert.True(Fits(selectAll, host));
                selectAll.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Assert.True(selectAll.IsChecked == true);
                Assert.All(selected, box => Assert.True(box.IsChecked == true));
                selectAll.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Assert.True(selectAll.IsChecked == false);
                Assert.All(selected, box => Assert.True(box.IsChecked == false));
                Assert.False(clean.IsEnabled);
                selected[0].IsChecked = selected[1].IsChecked = true;
                Assert.True(Fits(clean, host));
                Assert.True(Fits(refresh, host));
                Assert.True(Fits(summary, host));
                Assert.Equal(window.FindResource("PrimaryTextBrush"), summary.Foreground);
                Assert.True(clean.IsEnabled);
                Assert.Equal(L.T("清理选中项"), clean.Content);
                Assert.StartsWith(language == "en" ? "2 categories" : "已选 2 类", summary.Text);
                selected.Last().IsChecked = true;
                Assert.StartsWith(language == "en" ? "3 categories" : "已选 3 类", summary.Text);
                Directory.CreateDirectory(OutputDirectory);
                Save(Render(host), $"safe-cleanup-{theme}-{language}-510x410.png");
                selected.Last().IsChecked = false;
                host.Width = 820;
                host.Height = 700;
                host.Measure(new Size(820, 700));
                host.Arrange(new Rect(0, 0, 820, 700));
                host.UpdateLayout();
                Save(Render(host), $"safe-cleanup-{theme}-{language}-820x700.png");
            }
            finally { window.Close(); }

            void Write(string name, int age)
            {
                var path = Path.Combine(local, name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, new byte[524288]);
                File.SetCreationTimeUtc(path, DateTime.UtcNow.AddDays(-age));
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-age));
            }
        }
        finally
        {
            L.SetLanguage(originalLanguage);
            var temp = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
            var resolved = Path.GetFullPath(fixture);
            if (Path.GetDirectoryName(resolved) == temp
                && Path.GetFileName(resolved).StartsWith("disklens-cleanup-layout-", StringComparison.Ordinal))
                Directory.Delete(resolved, recursive: true);
        }
    });
}
