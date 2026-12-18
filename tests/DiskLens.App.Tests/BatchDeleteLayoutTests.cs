using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DiskLens.App.Controls;
using DiskLens.App.Localization;
using DiskLens.App.Models;
using DiskLens.App.Services.SafeCleanup;
using DiskLens.Core.Models;

namespace DiskLens.App.Tests;

public sealed partial class WindowLayoutRegressionTests
{
    private static T Named<T>(SafeCleanupWindow window, string name) where T : FrameworkElement => (T)window.FindName(name);

    [Fact]
    public void Batch_delete_uses_the_space_map_and_only_recycles_confirmed_unchanged_items() => OnSta(() =>
    {
        var lang = L.Current.Language;
        var fixture = Directory.CreateTempSubdirectory("disklens-batch-delete-");
        try
        {
            L.SetLanguage("zh");
            using var scene = new Scene(AppSettings.Default() with { ThemeId = "03" });
            var vm = scene.Workspace.ActiveViewModel;
            var folder = fixture.CreateSubdirectory("sample-folder").FullName;
            var child = Path.Combine(folder, "nested.txt");
            var good = Path.Combine(fixture.FullName, "selected-good.txt");
            var changing = Path.Combine(fixture.FullName, "changed-after-preview.txt");
            var untouched = Path.Combine(fixture.FullName, "not-selected.txt");
            var missing = Path.Combine(fixture.FullName, "missing.txt");
            foreach (var path in new[] { child, good, changing, untouched }) File.WriteAllBytes(path, [1, 2, 3, 4]);
            FileSystemNode FileNode(string path) => new(path, Path.GetFileName(path), ".txt", 4, FileAttributes.Normal,
                null, null, false, false, [], []);
            var group = Tree(folder) with { Children = [FileNode(child)], SizeBytes = 4 };
            var nodes = new[] { group, FileNode(good), FileNode(changing), FileNode(untouched), FileNode(missing) };
            ApplySnapshot(vm, Tree(fixture.FullName) with { Children = nodes, SizeBytes = 20 });
            var content = Layout(scene.Window, 1280, 800);
            var add = Named<Button>(scene.Window, "WorkbenchCleanupSelectionButton");
            var batch = Named<Button>(scene.Window, "WorkbenchBatchDeleteButton");
            var review = Named<Button>(scene.Window, "ReviewBatchDeleteButton");
            Assert.True(Fits(add, content) && Fits(batch, content));
            Assert.Equal("批量删除", batch.Content);
            Assert.Equal(Visibility.Collapsed, review.Visibility);
            Assert.Null(scene.Window.CreateBatchDeleteDialog());
            Execute(batch);
            Pump();
            Assert.True(vm.IsBatchDeleteSelectionMode);
            Assert.False(review.IsEnabled);
            var map = Named<TreemapControl>(scene.Window, "TreemapView");
            var toggle = map.ToggleCustomCleanupSelectionCommand!;
            foreach (var path in new[] { folder, child, good, changing, missing })
            {
                Assert.True(toggle.CanExecute(path), path);
                toggle.Execute(path);
            }
            // Toggling twice must not duplicate an item.
            toggle.Execute(good); toggle.Execute(good);
            Pump();
            Assert.Equal(5, map.CustomCleanupSelectedPaths!.Count);
            Assert.True(review.IsEnabled);
            Assert.False(vm.SaveCustomCleanupSelectionCommand.CanExecute(null));
            Assert.False(toggle.CanExecute(@"C:\"));
            Assert.False(toggle.CanExecute(fixture.FullName + DisplayNodeMetadata.AggregatePathMarker));
            // The production review factory and actual WPF confirmation button; no window is shown on the desktop.
            var cancelled = scene.Window.CreateBatchDeleteDialog()!;
            cancelled.Close();
            Assert.True(File.Exists(good));
            var dialog = scene.Window.CreateBatchDeleteDialog()!;
            try
            {
                Complete((Task)typeof(SafeCleanupWindow).GetMethod("ScanAsync", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .Invoke(dialog, null)!);
                Assert.Equal(5, Named<ItemsControl>(dialog, "CustomItems").Items.Count);
                Assert.Empty(Named<ItemsControl>(dialog, "RecommendedItems").Items);
                var selected = Named<TextBlock>(dialog, "SelectionText").Text;
                Assert.Contains("3 项", selected); // nested path is already covered by its folder
                Assert.Contains("12 B", selected);
                var button = Named<Button>(dialog, "CleanButton");
                Assert.Equal("确认移入回收站", button.Content);
                Assert.True(button.IsEnabled);
                // Make one approved entry change after the preview. Other approved entries should still succeed.
                File.AppendAllText(changing, "keep-this-new-content");
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                var result = Named<StackPanel>(dialog, "ResultPanel");
                var deadline = DateTime.UtcNow.AddSeconds(30);
                while (result.Visibility != Visibility.Visible && DateTime.UtcNow < deadline) { Pump(); Thread.Sleep(5); }
                Assert.Equal(Visibility.Visible, result.Visibility);
                var issues = Named<ListBox>(dialog, "IssueItems").Items.Cast<string>().ToArray();
                Assert.False(File.Exists(good), string.Join("; ", issues));
                Assert.False(Directory.Exists(folder), string.Join("; ", issues));
                Assert.True(File.Exists(changing) && File.Exists(untouched));
                Assert.Contains(issues, issue => issue.Contains(changing));
                Assert.Contains(issues, issue => issue.Contains(missing));
                Assert.Equal(2, issues.Length);
                Assert.Contains("已移入回收站 2 项", Named<TextBlock>(dialog, "ProcessedText").Text);
                Assert.Empty(new CustomCleanupStore().Load());
            }
            finally { dialog.Close(); }
        }
        finally
        {
            L.SetLanguage(lang);
            fixture.Delete(recursive: true); // only this test's private, randomly named fixture
        }
    });
}
