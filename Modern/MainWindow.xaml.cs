using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
namespace GalleryWatch;

public sealed partial class MainWindow : Window, IDownloadDialogs
{
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
    readonly LibraryViewModel VM = new();
    readonly string[] args;
    readonly string loadError;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly Stopwatch clock = new();
    DownloadSession session;
    bool initialized;
    long lastAlert;
    public MainWindow(string[] args, string error)
    {
        this.args = args;
        loadError = error;
        InitializeComponent();
        var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Primary).WorkArea;
        double scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96d;
        int width = Math.Min(area.Width - 32, (int)(1180 * scale)), height = Math.Min(area.Height - 48, (int)(860 * scale));
        AppWindow.MoveAndResize(new(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
        AppWindow.Closing += (_, e) => { if (VM.Busy) { e.Cancel = true; VM.Cancel(); VM.Report("请等待任务结束，下载时可点停止队列。"); } };
        timer.Tick += (_, _) => Time.Text = clock.Elapsed.ToString(@"hh\:mm\:ss");
        VM.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == "Status" && (!VM.Busy || clock.ElapsedMilliseconds - lastAlert > 2000))
            {
                lastAlert = clock.ElapsedMilliseconds;
                var peer = Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.FromElement(Feedback) ?? Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(Feedback);
                peer?.RaiseAutomationEvent(Microsoft.UI.Xaml.Automation.Peers.AutomationEvents.LiveRegionChanged);
            }
            if (e.PropertyName == "Busy")
            {
                Filter.IsEnabled = Query.IsEnabled = Review.IsEnabled = !VM.Busy;
                lastAlert = 0;
                if (VM.Busy)
                {
                    clock.Restart();
                    timer.Start();
                    Time.Text = "00:00:00";
                }
                else
                {
                    clock.Stop();
                    timer.Stop();
                    Time.Text = $"耗时 {clock.Elapsed.TotalSeconds:F1} 秒";
                }
                Cancel.Visibility = VM.Scanning ? Visibility.Visible : Visibility.Collapsed;
                if (VM.Scanning)
                    Cancel.Focus(FocusState.Programmatic);
            }
            if (e.PropertyName == "Rows")
                UpdateCount();
        };
    }
    async void Start(object s, RoutedEventArgs e)
    {
        if (initialized)
            return;
        initialized = true;
        BuildSettings();
        Fill(config);
        PreferenceScroll.SizeChanged += (_, ev) => PreferenceGroups.Width = Math.Max(0, ev.NewSize.Width - 4);
#if GUI_QA
 if(args.Contains("--qa"))DispatcherQueue.TryEnqueue(QualityCheck);
#endif
        Filter.ItemsSource = VM.Filters;
        Filter.SelectedIndex = 0;
        Review.IsChecked = config.Review;
        if (!File.Exists(preferences) || loadError != null)
        {
            Nav.SelectedItem = Nav.MenuItems[1];
            VM.Report(loadError ?? "首次使用，请设置目录并保存。");
            return;
        }
        Nav.SelectedItem = Nav.MenuItems[0];
        try
        {
            await VM.Reload();
            if (args.FirstOrDefault() == "--archive-retry")
            {
                var ids = args.Skip(1).ToHashSet();
                var allowed = ArchiveRetries();
                var list = VM.Items.Where(x => x.status == "有更新" && ids.Contains(x.next) && allowed.Contains(x.next)).DistinctBy(x => x.next).ToList();
                if (ids.Count != list.Count || ids.Count == 0)
                {
                    Environment.ExitCode = 2;
                    Close();
                    return;
                }
                VM.SetBusy(true);
                try
                {
                    await Queue(list, true);
                }
                finally { VM.SetBusy(false); }
                Close();
            }
        }
        catch (Exception ex) { VM.Report(ex.Message); }
    }
    void Navigate(NavigationView sender, NavigationViewSelectionChangedEventArgs e)
    {
        bool settings = (e.SelectedItem as NavigationViewItem)?.Tag as string == "Settings";
        Settings.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
        Library.Visibility = settings ? Visibility.Collapsed : Visibility.Visible;
        if (!settings)
            ApplyTheme(config.Theme);
        else if (initialized)
            ApplyTheme(Theme.SelectedIndex);
    }
    void StepClick(SplitButton sender, SplitButtonClickEventArgs args) => _ = Execute((string)sender.Tag);
    void ArrangeFlow(object sender, SizeChangedEventArgs args)
    {
        bool wrap = args.NewSize.Width < 944;
        var buttons = new[]{ Step0,Step1,Step2,Step3 };
        var icons = new[]{StepIcon0,StepIcon1,StepIcon2,StepIcon3};
        Flow.RowSpacing=wrap?8:0;
        for(int i=0;i<4;i++)
        {
            Grid.SetRow(buttons[i],wrap?i/2:0);
            Grid.SetColumn(buttons[i],wrap?i%2*4:i*2);
            Grid.SetColumnSpan(buttons[i],wrap?3:1);
            icons[i].Visibility=wrap&&args.NewSize.Width<486?Visibility.Collapsed:Visibility.Visible;
        }
        Arrow1.Visibility=wrap?Visibility.Collapsed:Visibility.Visible;
        Grid.SetColumn(Arrow0,wrap?3:1);
        Grid.SetColumn(Arrow2,wrap?3:5);
        Grid.SetRow(Arrow2,wrap?1:0);
    }
    void ResizeList(object s, SizeChangedEventArgs e)
    {
        LogScroll.MaxHeight = Math.Clamp(Shell.ActualHeight * .22, 68, 168);
        bool small = e.NewSize.Width < 600;
        Review.Content = small ? "仅复查" : "仅检查已有更新";
        AutomationPropertiesForReview();
    }
    void AutomationPropertiesForReview() => Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Review, "仅检查已有更新");
    void FitRow(object sender, object e)
    {
        var g = (Grid)sender;
        bool slim = g.ActualWidth < 620;
        g.ColumnDefinitions[1].Width = new GridLength(g.ActualWidth < 400 ? 92 : 152);
        g.ColumnDefinitions[2].Width = new GridLength(slim ? 0 : 168);
        g.Children[2].Visibility = slim ? Visibility.Collapsed : Visibility.Visible;
    }
    void UpdateCount()
    {
        Count.Text = $"显示 {VM.Rows.Count}   已选 {Books.SelectedItems.Count}";
        Empty.Visibility = VM.Rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    void Selected(object s, SelectionChangedEventArgs e) => UpdateCount();
    void FilterChanged(object s, SelectionChangedEventArgs e)
    {
        if (Filter.SelectedItem is string f)
        {
            VM.Filter = f;
            VM.Refresh();
        }
    }
    void SearchChanged(object s, TextChangedEventArgs e)
    {
        VM.Query = Query.Text.Trim();
        VM.Refresh();
    }
    void CancelScan(object s, RoutedEventArgs e) => VM.Cancel();
    void SelectRight(object s, RightTappedRoutedEventArgs e)
    {
        for (var obj = e.OriginalSource as DependencyObject; obj != null; obj = VisualTreeHelper.GetParent(obj))
        {
            if (obj is ListViewItem li)
            {
                if (!li.IsSelected)
                    Books.SelectedItem = li.Content;
                break;
            }
        }
    }
    void Key(object s, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            _ = Execute("detail");
        }
    }
    void OpenRow(object s, DoubleTappedRoutedEventArgs e)
    {
        e.Handled = true;
        _ = Execute("target", (s as FrameworkElement)?.DataContext as Row);
    }
    void ShowDetail(object s, DoubleTappedRoutedEventArgs e)
    {
        e.Handled = true;
        _ = Execute("detail", (s as FrameworkElement)?.DataContext as Row);
    }
    void Act(object s, RoutedEventArgs e) => _ = Execute((string)((FrameworkElement)s).Tag);
    internal async Task<bool> Dialog(string title, object body, string button = null)
    {
        var d = new ContentDialog { XamlRoot = Shell.XamlRoot, RequestedTheme = Shell.RequestedTheme, Title = title, Content = body, PrimaryButtonText = button ?? "", CloseButtonText = button == null ? "关闭" : "取消", DefaultButton = ContentDialogButton.Close };
        return await d.ShowAsync() == ContentDialogResult.Primary;
    }
    public Task<bool> Ask(string title, string text) => Dialog(title, text, "继续");
    async Task<WebLogin> IDownloadDialogs.Credentials(bool rejected)
    {
        var user = new TextBox { Header = "WebUI 用户名", Text = config.User };
        var pw = new PasswordBox { Header = "WebUI 密码" };
        var remember = new CheckBox { Content = "记住密码（仅当前 Windows 用户）", IsChecked = true };
        var body = new StackPanel { Spacing = 12, Children = { user, pw, remember } };
        if (rejected) body.Children.Insert(0,new TextBlock { Text="保存的凭据不可用或验证失败，请重新输入。",TextWrapping=TextWrapping.Wrap });
        try
        {
            if (!await Dialog("连接 BitComet",body,"连接")) return null;
            return WebLogin.FromInput(user.Text.Trim(),config.Port,pw.Password,remember.IsChecked==true);
        }
        finally { pw.Password=""; }
    }
    void IDownloadDialogs.Remember(WebLogin login)
    {
        var updated = JS().Deserialize<Options>(JS().Serialize(config));
        updated.User=login.User;
        updated.WebUISecret=login.Encrypted;
        StoreOptions(updated,preferences);
        config=updated;
        ((TextBox)fields["User"]).Text=config.User;
        ResetPasswordField(config);
    }
    static void Open(string target)
    {
        if (!string.IsNullOrWhiteSpace(target))
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    }
    async Task Execute(string op, Row focus = null)
    {
        if (VM.Busy)
            return;
        bool locked = false;
        try
        {
            var selected = Books.SelectedItems.Cast<Row>().ToList();
            if (op == "check")
            {
                await VM.Check(Review.IsChecked == true);
                return;
            }
            if (op == "logs")
            {
                Open(Directory.CreateDirectory(config.LogPath()).FullName);
                return;
            }
            if (op == "downloads")
            {
                ValidateFolder(config.Downloads, "下载目录");
                Open(config.Downloads);
                return;
            }
            if (op == "cookie")
            {
                await PickCookie();
                return;
            }
            if (op is "detail" or "target" or "original" or "copy")
            {
                var r = focus ?? Books.SelectedItem as Row ?? throw new Exception("请先选择一条记录。");
                if (op == "detail")
                {
                    await Dialog("核验详情", new TextBlock { Text = r.Detail, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
                    return;
                }
                var link = op == "original" ? Url(r.Source.b.id, r.Source.b.key) : r.Source.url;
                if (link == "")
                    throw new Exception("此条目无有效链接。");
                if (op == "copy")
                {
                    var data = new DataPackage();
                    data.SetText(link);
                    Clipboard.SetContent(data);
                    VM.Report("已复制链接。");
                }
                else
                    Open(link);
                return;
            }
            if (op is "ready" or "sync" or "clear")
            {
                Books.SelectedItems.Clear();
                if (op != "clear")
                foreach (var r in VM.Rows.Where(r => Ready(r.Check) && (op == "ready" || r.Result == "仅同步数据库")))
                    Books.SelectedItems.Add(r);
                UpdateCount();
                return;
            }
            config.Paths();
            var jobs = VM.Pick(selected, op == "retry");
            Dictionary<string, string> request = null;
            if (op == "commit")
            {
                var plan = VM.Plan(jobs);
                if (!await Ask("原位更新所选", plan.message))
                    return;
                request = plan.tokens;
            }
            if (op == "cleanup" && !await Ask("清理副本", "删除已入库且内容一致的下载 CBZ，可能影响做种。"))
                return;
            if (op == "resume" && !await Ask("恢复中断批次", "请完全退出 EMM。继续中断写入，旧批次按原规则恢复。"))
                return;
            locked = true;
            VM.SetBusy(true);
            if (op is "download" or "missing" or "retry")
            {
                var retries = ArchiveRetries();
                if (op == "retry")
                    jobs = jobs.Where(r => Flag(r.Check, "fallback") && retries.Contains(r.Source.next)).ToList();
                var targets = jobs.Select(r => r.Source).ToList();
                if (op == "missing")
                {
                    await VM.Reload();
                    targets = MissingDownloads(VM.Items);
                }
                if (targets.Count == 0)
                    throw new Exception(op == "missing" ? "没有未下载的更新。" : op == "retry" ? "请核验后选择待补下条目。" : "请选择有更新的条目。");
                var tip = (config.DeleteBad ? "补下时删除核实异常的 BT 包。" : "保留 BT 包。") + "GP 支付需逐项确认。";
                if (op == "missing")
                {
                    var list = new ListView { SelectionMode = ListViewSelectionMode.Multiple, MaxHeight = 300, ItemsSource = targets.Select(x => (retries.Contains(x.next) ? "【补下】" : "") + x.next + "  " + x.b.title).ToArray() };
                    var all = new Button { Content = "全选 / 清空" };
                    all.Click += (_, _) => { if (list.SelectedItems.Count == targets.Count) list.SelectedItems.Clear(); else list.SelectAll(); };
                    list.Loaded += (_, _) => list.SelectAll();
                    if (!await Dialog("下载未下载更新", new StackPanel { Spacing = 8, Children = { new TextBlock { Text = tip + "请取消勾选已手动下载的条目。", TextWrapping = TextWrapping.Wrap }, all, list } }, "下载勾选项"))
                        return;
                    targets = targets.Where((x, i) => list.SelectedItems.Contains(list.Items[i])).ToList();
                    if (targets.Count == 0)
                        return;
                }
                else if (!await Ask(op == "retry" ? "补下 Archive" : "下载所选", $"{targets.Count} 个新版。{(op == "retry" ? "打开 Archive 报价。" : StrategyLabel())}\n{tip}"))
                    return;
                await Queue(targets, op == "retry");
                return;
            }
            var msg = await VM.RunWorker(op, request);
            if (op != "verify")
                await Dialog("操作完成", new ScrollViewer { MaxHeight = 380, Content = new TextBlock { Text = msg, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true } });
        }
        catch (Exception ex) { VM.Report(ex.Message); await Dialog("未完成", ex.Message); }
        finally { if (locked) VM.SetBusy(false); }
    }
    async Task Queue(List<Item> jobs, bool only)
    {
        config.Paths();
        var browser = new WebView2();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(browser, "下载站点");
        var grid = new Grid { Padding = new Thickness(16), RowSpacing = 8 };
        foreach (var h in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star) })
            grid.RowDefinitions.Add(new()
            {
                Height = h
            });
        var title = new TextBlock { Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], TextTrimming = TextTrimming.CharacterEllipsis };
        var status = new TextBlock { Text = "正在检查任务…", TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetLiveSetting(status, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(actions);
        void Add(StackPanel panel, string label, Action act)
        {
            var b = new Button { Content = label };
            b.Click += (_, _) => act();
            panel.Children.Add(b);
        }
        Add(actions, "重试本条", () => session.Retry());
        Add(actions, "下一条", () => session.Next());
        Add(actions, "站点登录", () => session.SignIn());
        Add(buttons, "停止队列", () => session.Close());
        foreach (var child in new FrameworkElement[] { title, status, buttons, browser })
        {
            Grid.SetRow(child, grid.Children.Count);
            grid.Children.Add(child);
        }
        QueueHost.Children.Add(grid);
        QueueHost.Visibility = Visibility.Visible;
        try
        {
            session = new DownloadSession(this, browser, jobs, only, (h, s) => { title.Text = h; status.Text = s; }, b => { foreach (Button button in actions.Children) button.IsEnabled = !b; });
            if (!browser.IsLoaded)
            {
                var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                browser.Loaded += (_, _) => loaded.TrySetResult();
                await loaded.Task.WaitAsync(TimeSpan.FromSeconds(6));
            }
            await session.Begin();
        }
        finally
        {
            session?.Close();
            session = null;
            browser.Close();
            QueueHost.Children.Clear();
            QueueHost.Visibility = Visibility.Collapsed;
            VM.Invalidate(jobs);
            VM.Report(status.Text);
            VM.Report("队列已关闭，整理为 CBZ 后请核验下载。");
        }
    }
}