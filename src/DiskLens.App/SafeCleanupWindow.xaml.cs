using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using DiskLens.App.Models;
using DiskLens.App.Services;
using DiskLens.App.Services.SafeCleanup;

namespace DiskLens.App;

public partial class SafeCleanupWindow : Window
{
    private readonly SafeCleanupService _service;
    private readonly IReadOnlyList<CustomCleanupEntry>? _batchEntries;
    private readonly ExplorerFileLocationService _locations = new();
    private readonly List<(CleanupGroup Group, CheckBox Selection)> _selections = [];
    private readonly Dictionary<CustomCleanupEntry, CheckBox> _customSelections = [];
    private CancellationTokenSource? _activity;
    private CleanupScan? _scan;
    private bool _executing;
    private bool _closed;
    private bool _updatingSelections;
    private bool _removingCustomItem;

    internal event Action<IReadOnlyList<string>>? FilesProcessed;

    internal SafeCleanupWindow(SafeCleanupService service, string theme, IReadOnlyList<CustomCleanupEntry>? batchEntries = null)
    {
        _service = service;
        _batchEntries = batchEntries?.ToArray();
        Resources.MergedDictionaries.Add(new ResourceDictionary
        { Source = new Uri($"pack://application:,,,/DiskLens.App;component/{ThemeCatalog.GetDictionaryPath(theme)}") });
        InitializeComponent();
        WindowLanguage.Attach(this);
        if (_batchEntries is not null)
        {
            Title = CleanupTitle.Text = L.T("批量删除");
            CustomHeading.Text = L.T("待确认的项目");
            CleanButton.Content = L.T("确认移入回收站");
            SystemStorageLink.Visibility = Visibility.Collapsed;
        }
        MaxHeight = SystemParameters.WorkArea.Height - 20;
        MaxWidth = SystemParameters.WorkArea.Width - 20;
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        await ScanAsync();
    }

    private async void Refresh_OnClick(object sender, RoutedEventArgs e) => await ScanAsync();

    private async Task ScanAsync()
    {
        if (_activity is not null || _removingCustomItem) return;
        using var activity = new CancellationTokenSource();
        _activity = activity;
        _scan = null;
        _selections.Clear();
        _customSelections.Clear();
        CustomItems.Items.Clear();
        RecommendedItems.Items.Clear();
        OptionalItems.Items.Clear();
        ReviewItems.Items.Clear();
        CustomHeading.Visibility = RecommendedHeading.Visibility = OptionalHeading.Visibility = ReviewHeading.Visibility = Visibility.Collapsed;
        GroupList.Visibility = Visibility.Visible;
        ResultPanel.Visibility = Visibility.Collapsed;
        ScopeText.Text = _batchEntries is null ? L.T("检查当前 Windows 用户的临时文件、应用缓存和下载残留。")
            : L.T("请核对勾选的路径、数量和大小。仅移入回收站，不能回收的项目将保留。");
        StatusText.Text = L.T("正在检查可清理文件…");
        UpdateSelection();
        SetBusy(true, indeterminate: true);
        try
        {
            var scan = _batchEntries is null ? await _service.ScanAsync(activity.Token)
                : await _service.InspectSelectionAsync(_batchEntries, activity.Token);
            if (_closed) return;
            _scan = scan;
            if (scan.Volume is { } volume)
                ScopeText.Text = L.F($"当前用户 · {volume} · 本地检查");
            foreach (var item in scan.CustomItems)
                CustomItems.Items.Add(CreateCustomRow(item));
            CustomHeading.Visibility = scan.CustomItems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var group in scan.Groups)
            {
                var control = CreateGroup(group);
                if (!group.Available)
                {
                    ReviewHeading.Visibility = Visibility.Visible;
                    ReviewItems.Items.Add(control);
                }
                else if (group.Rule.Recommended)
                {
                    RecommendedHeading.Visibility = Visibility.Visible;
                    RecommendedItems.Items.Add(control);
                }
                else
                {
                    OptionalHeading.Visibility = Visibility.Visible;
                    OptionalItems.Items.Add(control);
                }
            }
            if (scan.RecycleBin is { } bin)
            {
                ReviewHeading.Visibility = Visibility.Visible;
                ReviewItems.Items.Add(CreateRecycleBinRow(bin));
            }
            StatusText.Text = _batchEntries is not null ? string.Empty : scan.Volume is null
                ? L.T("此功能当前支持本机 NTFS 磁盘上的标准 Windows 用户目录。")
                : scan.SkippedLocations > 0
                ? L.F($"已检查。跳过 {scan.SkippedLocations:N0} 个无法安全读取的位置。")
                : scan.Groups.Count > 0 || scan.CustomItems.Count > 0 ? string.Empty : L.T("没有找到符合清理规则的文件。");
            if (scan.CustomListReadFailed)
            {
                var message = L.T("无法读取我的清理清单。请重新检查。");
                StatusText.Text = string.IsNullOrEmpty(StatusText.Text) ? message : StatusText.Text + Environment.NewLine + message;
            }
        }
        catch (OperationCanceledException)
        {
            if (!_closed) StatusText.Text = L.T("已停止检查。");
        }
        catch (Exception error) when (error is not OutOfMemoryException and not StackOverflowException)
        {
            if (!_closed) StatusText.Text = L.F($"检查未完成：{error.Message}");
        }
        finally
        {
            _activity = null;
            if (!_closed)
            {
                SetBusy(false);
                UpdateSelection();
            }
        }
    }

    private FrameworkElement CreateGroup(CleanupGroup group)
    {
        FrameworkElement title;
        if (group.Available)
        {
            var selection = new CheckBox
            {
                Content = Label(L.T(group.Rule.Title), "PrimaryTextBrush"),
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                IsChecked = group.Rule.Recommended,
            };
            selection.SetResourceReference(ForegroundProperty, "PrimaryTextBrush");
            selection.Checked += (_, _) => UpdateSelection();
            selection.Unchecked += (_, _) => UpdateSelection();
            _selections.Add((group, selection));
            title = selection;
        }
        else
        {
            title = Label(L.T(group.Rule.Title), "PrimaryTextBrush");
            ((TextBlock)title).FontWeight = FontWeights.SemiBold;
        }

        var line = new DockPanel();
        var size = Label(group.Available
            ? L.F($"{group.Files.Count:N0} 个文件 · {FormatBytes(group.SelectedBytes)}")
            : FormatBytes(group.MeasuredBytes), "PrimaryTextBrush");
        size.Margin = new Thickness(8, 0, 0, 0);
        size.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(size, Dock.Right);
        line.Children.Add(size);
        line.Children.Add(title);

        var content = new StackPanel();
        content.Children.Add(line);
        var explanation = Label(L.T(group.Rule.Impact));
        var indent = group.Available ? 22 : 0;
        explanation.Margin = new Thickness(indent, 4, 0, 4);
        content.Children.Add(explanation);
        if (group.Available && group.MeasuredBytes > 0)
        {
            var measured = Label(L.F($"另有 {FormatBytes(group.MeasuredBytes)} 仅供查看"));
            measured.Margin = new Thickness(indent, 0, 0, 4);
            content.Children.Add(measured);
        }
        var details = new Expander
        {
            Header = L.F($"查看位置（{group.Locations.Count:N0} 处）"),
            Margin = new Thickness(indent, 1, 0, 0),
        };
        details.SetResourceReference(ForegroundProperty, "SecondaryTextBrush");
        details.Expanded += (_, _) =>
        {
            if (details.Content is not null) return;
            var locations = new StackPanel();
            foreach (var location in group.Locations)
            {
                var folder = Label(location.Rule.ReviewOnly || location.ReviewOnly
                    ? L.F($"{location.Directory}（仅查看）") : location.Directory, "PrimaryTextBrush");
                folder.FontSize = 12;
                folder.Margin = new Thickness(4, 8, 0, 0);
                locations.Children.Add(folder);
                var open = new Button
                {
                    Content = L.T("打开所在位置"),
                    Style = (Style)FindResource("CleanupButton"),
                    FontSize = 12,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(4, 3, 0, 4),
                };
                open.Click += async (_, _) => await OpenDirectoryAsync(location.Directory);
                locations.Children.Add(open);
            }
            if (group.Available)
            {
                var filePaths = new Expander { Header = L.T("查看文件路径"), Margin = new Thickness(4, 7, 0, 3) };
                filePaths.SetResourceReference(ForegroundProperty, "SecondaryTextBrush");
                filePaths.Expanded += (_, _) =>
                {
                    if (filePaths.Content is not null) return;
                    var paths = new ListBox
                    {
                        ItemsSource = group.Files.Select(file => file.Path).ToArray(),
                        MaxHeight = 200,
                        Margin = new Thickness(0, 4, 0, 2),
                        BorderThickness = new Thickness(0),
                        FontSize = 12,
                    };
                    paths.SetResourceReference(ForegroundProperty, "PrimaryTextBrush");
                    paths.SetResourceReference(BackgroundProperty, "CardBackgroundBrush");
                    ScrollViewer.SetHorizontalScrollBarVisibility(paths, ScrollBarVisibility.Auto);
                    filePaths.Content = paths;
                };
                locations.Children.Add(filePaths);
            }
            details.Content = locations;
        };
        content.Children.Add(details);
        return CreateRow(content);
    }

    private FrameworkElement CreateRecycleBinRow(CleanupRecycleBinSummary bin)
    {
        var content = new StackPanel();
        var summary = Label(L.F($"回收站 · {bin.Files:N0} 项 · {FormatBytes(bin.Bytes)}"), "PrimaryTextBrush");
        summary.FontWeight = FontWeights.SemiBold;
        content.Children.Add(summary);
        var open = new Button
        {
            Content = L.T("打开回收站"),
            Style = (Style)FindResource("CleanupButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 8, 0, 2),
        };
        open.Click += OpenRecycleBin_OnClick;
        content.Children.Add(open);
        return CreateRow(content);
    }

    private FrameworkElement CreateCustomRow(CustomCleanupCheck item)
    {
        var name = Label(Path.GetFileName(item.Path), "PrimaryTextBrush");
        name.FontWeight = FontWeights.SemiBold;
        FrameworkElement title = name;
        if (item.Status == CustomCleanupStatus.Ready)
        {
            var check = new CheckBox { Content = name, IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(check, item.Path);
            check.Checked += (_, _) => UpdateSelection();
            check.Unchecked += (_, _) => UpdateSelection();
            _customSelections.Add(item.Entry, check);
            title = check;
        }

        var content = new StackPanel();
        var row = CreateRow(content);
        var remove = new Button
        {
            Content = L.T("移出清单"), Style = (Style)FindResource("CleanupButton"),
            Margin = new Thickness(8, 0, 0, 0), FontSize = 12,
        };
        remove.Click += async (_, _) => await RemoveCustomItemAsync(item.Entry, row);
        var header = new DockPanel();
        DockPanel.SetDock(remove, Dock.Right);
        if (_batchEntries is null) header.Children.Add(remove);
        header.Children.Add(title);
        content.Children.Add(header);
        content.Children.Add(Label(item.Path));
        var description = item.Status switch
        {
            CustomCleanupStatus.Missing => L.T("暂未找到"),
            CustomCleanupStatus.TypeChanged => L.T("文件或文件夹类型已变化"),
            CustomCleanupStatus.Unavailable => L.T("此路径或部分内容暂不可清理"),
            _ => L.F($"{CustomType(item)}（{FormatBytes(item.Bytes)}）"),
        };
        content.Children.Add(Label(description));
        return row;
    }

    private async Task RemoveCustomItemAsync(CustomCleanupEntry entry, FrameworkElement row)
    {
        if (_activity is not null || _removingCustomItem || _scan is not { } scan) return;
        _removingCustomItem = true;
        RefreshButton.IsEnabled = GroupList.IsEnabled = false;
        UpdateSelection();
        try
        {
            await _service.CustomList.RemoveAsync(entry);
            if (_closed) return;
            _scan = scan with { CustomItems = scan.CustomItems.Where(item => item.Entry != entry).ToArray() };
            _customSelections.Remove(entry);
            CustomItems.Items.Remove(row);
            if (CustomItems.Items.Count == 0) CustomHeading.Visibility = Visibility.Collapsed;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            if (!_closed) StatusText.Text = L.T("无法移出清理清单，请重试。");
        }
        finally
        {
            _removingCustomItem = false;
            if (!_closed)
            {
                RefreshButton.IsEnabled = GroupList.IsEnabled = true;
                UpdateSelection();
            }
        }
    }

    private static string CustomType(CustomCleanupCheck item) => L.T(item.Entry.IsDirectory ? "文件夹" : "文件");

    private static FrameworkElement CreateRow(FrameworkElement content)
    {
        var row = new Border
        {
            Padding = new Thickness(12, 10, 12, 8),
            Margin = new Thickness(0, 0, 0, 6),
            CornerRadius = new CornerRadius(7),
            BorderThickness = new Thickness(1),
            Child = content,
        };
        row.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        row.SetResourceReference(Border.BackgroundProperty, "CardSubtleBackgroundBrush");
        return row;
    }

    private CleanupGroup[] SelectedGroups() => _selections
        .Where(item => item.Selection.IsChecked == true && item.Group.Available)
        .Select(item => item.Group).ToArray();

    private HashSet<string> SelectedCustomPaths() => _customSelections.Where(item => item.Value.IsChecked == true)
        .Select(item => item.Key.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private void SelectAll_OnClick(object sender, RoutedEventArgs e)
    {
        if (_activity is not null || _removingCustomItem || _scan is null) return;
        var select = _selections.Any(item => item.Selection.IsChecked != true)
            || _customSelections.Values.Any(check => check.IsChecked != true);
        _updatingSelections = true;
        try
        {
            foreach (var item in _selections)
                item.Selection.IsChecked = select;
            foreach (var check in _customSelections.Values)
                check.IsChecked = select;
        }
        finally { _updatingSelections = false; }
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        if (_updatingSelections) return;
        var selected = SelectedGroups();
        var customPaths = SelectedCustomPaths();
        var total = _selections.Count + _customSelections.Count;
        var checkedCount = selected.Length + customPaths.Count;
        var ready = _activity is null && !_removingCustomItem && _scan is not null;
        SelectAllCheckBox.Visibility = _scan is null ? Visibility.Collapsed : Visibility.Visible;
        SelectAllCheckBox.IsEnabled = ready && total > 0;
        SelectAllCheckBox.IsChecked = checkedCount == 0 ? false : checkedCount == total ? true : null;
        CleanButton.IsEnabled = ready && checkedCount > 0;
        if (_scan is not { } scan)
        {
            SelectionText.Text = string.Empty;
            return;
        }
        if (customPaths.Count > 0 || _batchEntries is not null)
        {
            var plan = CleanupPlan.Create(scan, selected.Select(group => group.Rule.Category).ToHashSet(), customPaths);
            SelectionText.Text = L.F($"已选 {plan.Count:N0} 项，占用 {FormatBytes(plan.Bytes)}");
        }
        else
        {
            SelectionText.Text = L.F($"已选 {selected.Length} 类 · {selected.Sum(group => group.Files.Count):N0} 个文件 · {FormatBytes(selected.Sum(group => group.SelectedBytes))}");
        }
    }

    private async void Clean_OnClick(object sender, RoutedEventArgs e)
    {
        if (_activity is not null || _removingCustomItem || _scan is not { } scan) return;
        var categories = SelectedGroups().Select(group => group.Rule.Category).ToHashSet();
        var customPaths = SelectedCustomPaths();
        var plan = CleanupPlan.Create(scan, categories, customPaths);
        if (plan.Count == 0) return;
        // In batch mode this entire window is the confirmation, including every path and the total.
        // A deliberate click on “确认移入回收站” is the only destructive entry point.
        if ((_batchEntries is null ? Confirm(plan) : CleanupMode.Recycle) is not { } mode) return;

        using var activity = new CancellationTokenSource();
        _activity = activity;
        _executing = true;
        _scan = null; // A completed or interrupted operation always needs a new preview.
        UpdateSelection();
        GroupList.Visibility = Visibility.Collapsed;
        ResultPanel.Visibility = Visibility.Collapsed;
        SelectionText.Text = string.Empty;
        StatusText.Text = L.T("正在处理选中的文件…");
        OperationProgress.Maximum = plan.Count;
        SetBusy(true);
        try
        {
            var progress = new Progress<CleanupProgress>(value =>
            {
                if (!ReferenceEquals(_activity, activity) || activity.IsCancellationRequested) return;
                OperationProgress.Value = value.Handled;
                StatusText.Text = plan.CustomItems.Count > 0
                    ? L.F($"已处理 {value.Handled:N0} / {value.Total:N0} 项…")
                    : L.F($"已处理 {value.Handled:N0} / {value.Total:N0} 个文件…");
            });
            var result = await _service.ExecuteAsync(scan, categories, mode, progress, activity.Token, customPaths);
            if (_batchEntries is not null)
            {
                var preflightIssues = scan.CustomItems.Where(item => item.Status != CustomCleanupStatus.Ready)
                    .Select(item => new CleanupIssue(item.Path, item.Status == CustomCleanupStatus.Unavailable
                        ? CleanupOutcome.Unavailable : CleanupOutcome.Changed));
                result = result with { Issues = preflightIssues.Concat(result.Issues).ToArray() };
            }
            PresentResult(result);
            if (result.AffectedPaths.Count > 0) FilesProcessed?.Invoke(result.AffectedPaths);
        }
        catch (Exception error) when (error is not OutOfMemoryException and not StackOverflowException)
        {
            StatusText.Text = L.F($"清理未完成：{error.Message}");
        }
        finally
        {
            _executing = false;
            _activity = null;
            SetBusy(false);
            UpdateSelection();
        }
    }

    private CleanupMode? Confirm(CleanupPlan plan)
    {
        var dialog = new Window
        {
            Owner = this, Width = Math.Min(530, ActualWidth), SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, Title = L.T("确认清理选中项"), FontFamily = FontFamily, FontSize = FontSize,
            MaxHeight = SystemParameters.WorkArea.Height - 20,
        };
        dialog.Resources.MergedDictionaries.Add(Resources);
        dialog.SetResourceReference(BackgroundProperty, "CardBackgroundBrush");
        dialog.SetResourceReference(ForegroundProperty, "PrimaryTextBrush");
        WindowLanguage.Attach(dialog);

        var content = new StackPanel { Margin = new Thickness(20) };
        var title = Label(L.T("确认清理选中项"), "PrimaryTextBrush");
        title.FontSize = 20;
        title.FontWeight = FontWeights.SemiBold;
        content.Children.Add(title);
        var list = new StackPanel { Margin = new Thickness(0, 10, 0, 14) };
        foreach (var item in plan.Groups)
            list.Children.Add(Label(L.F($"{L.T(item.Rule.Title)} · {item.Files.Count:N0} 个文件 · {FormatBytes(item.SelectedBytes)}"), "PrimaryTextBrush"));
        foreach (var item in plan.CustomItems)
            list.Children.Add(Label(L.F($"{item.Path}（{CustomType(item)}，{FormatBytes(item.Bytes)}）"), "PrimaryTextBrush"));
        content.Children.Add(list);
        var recycle = AddMethod("移入回收站", "可从回收站还原。移入后仍占用本盘空间。", selected: true);
        var direct = AddMethod("直接清理", "永久删除选中的文件并释放空间，无法从回收站还原。", selected: false);
        var notice = Label(L.T("正在使用或确认后发生变化的文件将保留。"), "WarningTextBrush");
        notice.Margin = new Thickness(0, 4, 0, 12);
        content.Children.Add(notice);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = L.T("返回"), Style = (Style)FindResource("CleanupButton"), IsCancel = true, IsDefault = true };
        var confirm = new Button
        {
            Content = L.T("确认移入回收站"), Style = (Style)FindResource("CleanupPrimaryButton"),
            Margin = new Thickness(8, 0, 0, 0),
        };
        confirm.Click += (_, _) => dialog.DialogResult = true;
        direct.Checked += (_, _) => confirm.Content = L.T("确认永久删除");
        recycle.Checked += (_, _) => confirm.Content = L.T("确认移入回收站");
        buttons.Children.Add(cancel);
        buttons.Children.Add(confirm);
        content.Children.Add(buttons);
        dialog.Content = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        dialog.Loaded += (_, _) => cancel.Focus();
        if (dialog.ShowDialog() != true) return null;
        return direct.IsChecked == true ? CleanupMode.DeletePermanently : CleanupMode.Recycle;

        RadioButton AddMethod(string name, string description, bool selected)
        {
            var label = new StackPanel();
            var nameText = Label(L.T(name), "PrimaryTextBrush");
            nameText.FontWeight = FontWeights.SemiBold;
            label.Children.Add(nameText);
            label.Children.Add(Label(L.T(description)));
            var button = new RadioButton
            {
                Content = label, IsChecked = selected, GroupName = "cleanupMode",
                Margin = new Thickness(0, 0, 0, 8), VerticalContentAlignment = VerticalAlignment.Center,
            };
            System.Windows.Automation.AutomationProperties.SetName(button, L.T(name));
            content.Children.Add(button);
            return button;
        }
    }

    private void PresentResult(CleanupResult result)
    {
        StatusText.Text = result.Stopped ? L.T("已停止。未开始的文件已保留。") : L.T("处理完成");
        ProcessedText.Text = result.IncludesCustomItems
            ? result.Mode == CleanupMode.Recycle
                ? L.F($"已移入回收站 {result.ProcessedPaths.Count:N0} 项，处理 {FormatBytes(result.ProcessedBytes)}")
                : L.F($"已永久删除 {result.ProcessedPaths.Count:N0} 项，处理 {FormatBytes(result.ProcessedBytes)}")
            : result.Mode == CleanupMode.Recycle
                ? L.F($"已移入回收站 {result.ProcessedPaths.Count:N0} 个文件 · {FormatBytes(result.ProcessedBytes)}")
                : L.F($"已永久删除 {result.ProcessedPaths.Count:N0} 个文件 · {FormatBytes(result.ProcessedBytes)}");
        FreeSpaceText.Text = result.VolumeChanges.Count == 0
            ? L.T("暂时无法读取磁盘可用空间变化。")
            : string.Join(Environment.NewLine, result.VolumeChanges.Select(change =>
                L.F($"{change.Volume} 可用空间变化：{(change.Bytes > 0 ? "+" : change.Bytes < 0 ? "−" : "")}{FormatBytes(Math.Abs(change.Bytes))}")));
        if (result.Mode == CleanupMode.Recycle)
            FreeSpaceText.Text += Environment.NewLine + L.T("移入回收站的文件可还原，仍占用本盘空间。");
        SkippedText.Text = result.IncludesCustomItems ? L.F($"未完成 {result.Issues.Count:N0} 项，未开始 {result.UnstartedCount:N0} 项")
            : L.F($"跳过 {result.Issues.Count:N0} 个文件 · 未开始 {result.UnstartedCount:N0} 个文件");
        IssueItems.ItemsSource = result.Issues.Select(issue => $"{issue.Path}{Environment.NewLine}{IssueText(issue.Reason)}").ToArray();
        IssueList.Visibility = result.Issues.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        OpenRecycleBinButton.Visibility = result.Mode == CleanupMode.Recycle && result.ProcessedPaths.Count > 0
            ? Visibility.Visible : Visibility.Collapsed;
        ResultPanel.Visibility = Visibility.Visible;
    }

    private static string IssueText(CleanupOutcome outcome) => L.T(outcome switch
    {
        CleanupOutcome.Changed => "文件已变化或路径已不可用",
        CleanupOutcome.InUse => "文件正在使用",
        CleanupOutcome.Unavailable => "权限不足或当前方式不可用",
        CleanupOutcome.CannotRecycle => "回收站不可用或超过限制，文件已保留",
        CleanupOutcome.Cancelled => "操作已取消",
        _ => "Windows 未能完成文件操作。",
    });

    private void SetBusy(bool busy, bool indeterminate = false)
    {
        RefreshButton.IsEnabled = !busy;
        GroupList.IsEnabled = !busy;
        CleanButton.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        StopButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        StopButton.IsEnabled = busy;
        OperationProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        OperationProgress.IsIndeterminate = indeterminate;
        OperationProgress.Value = 0;
    }

    private void Stop_OnClick(object sender, RoutedEventArgs e) => RequestStop();

    private void RequestStop()
    {
        _activity?.Cancel();
        StopButton.IsEnabled = false;
        StatusText.Text = L.T("正在停止…");
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
        if (_executing)
        {
            e.Cancel = true;
            RequestStop();
            return;
        }
        _closed = true;
        _activity?.Cancel();
    }

    private void Close_OnClick(object sender, RoutedEventArgs e) => Close();

    private void OpenStorage_OnClick(object sender, RoutedEventArgs e) => OpenShell("ms-settings:storagesense");
    private void OpenRecycleBin_OnClick(object sender, RoutedEventArgs e) => OpenShell("shell:RecycleBinFolder");

    private async Task OpenDirectoryAsync(string path)
    {
        if (_scan?.Volume is not { } volume) return;
        using var lease = CleanupDirectoryLease.TryOpen(volume, path, out _);
        if (lease is not null)
        {
            try
            {
                await _locations.OpenLocationAsync(path, isDirectory: true);
                return;
            }
            catch (Exception error) when (error is Win32Exception or InvalidOperationException) { }
        }
        StatusText.Text = L.T("无法打开该位置，请重新检查。");
    }

    private void OpenShell(string address)
    {
        try { Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose(); }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            StatusText.Text = L.T("无法打开 Windows 对应页面。");
        }
    }

    private static TextBlock Label(string text, string brush = "SecondaryTextBrush")
    {
        var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        label.SetResourceReference(ForegroundProperty, brush);
        return label;
    }

    private static string FormatBytes(long bytes) =>
        bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.##} GB"
        : bytes >= 1L << 20 ? $"{bytes / (double)(1L << 20):0.##} MB"
        : bytes >= 1L << 10 ? $"{bytes / 1024d:0.##} KB" : $"{bytes:N0} B";
}
