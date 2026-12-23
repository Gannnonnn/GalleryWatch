using Windows.Storage.Pickers;
namespace GalleryWatch;

public sealed partial class MainWindow
{
    readonly Dictionary<string, Control> fields = new();
    void ApplyTheme(int theme) => Shell.RequestedTheme = theme switch { 1 => ElementTheme.Light, 2 => ElementTheme.Dark, _ => ElementTheme.Default };
    void Preview(object sender, SelectionChangedEventArgs e) => ApplyTheme(Theme.SelectedIndex);
    void BuildSettings()
    {
        void Field(StackPanel group, string key, Control c)
        {
            fields[key] = c;
            group.Children.Add(c);
        }
        void Help(StackPanel group, string text) => group.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"] });
        void Toggle(StackPanel g, string k, string title) => Field(g, k, new CheckBox { Content = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap }, HorizontalAlignment = HorizontalAlignment.Stretch });
        void Number(StackPanel g, string k, string title, int lo, int hi) => Field(g, k, new NumberBox { Header = title, Minimum = lo, Maximum = hi, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline, Width = 260, HorizontalAlignment = HorizontalAlignment.Left });
        void ButtonFor(StackPanel g, string title, string tag)
        {
            var b = new Button { Content = title, Tag = tag };
            b.Click += Act;
            g.Children.Add(b);
        }
        void PathBox(string k, string title)
        {
            var box = new TextBox { Header = title };
            fields[k] = box;
            var b = new Button { Content = "浏览", VerticalAlignment = VerticalAlignment.Bottom };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, "选择" + title);
            b.Click += async (_, _) => { try { var p = new FolderPicker(); WinRT.Interop.InitializeWithWindow.Initialize(p, WinRT.Interop.WindowNative.GetWindowHandle(this)); p.FileTypeFilter.Add("*"); var f = await p.PickSingleFolderAsync(); if (f != null) box.Text = f.Path; } catch (Exception ex) { VM.Report(ex.Message); } };
            var grid = new Grid { ColumnSpacing = 8 };
            grid.ColumnDefinitions.Add(new());
            grid.ColumnDefinitions.Add(new()
            {
                Width = GridLength.Auto
            });
            grid.Children.Add(box);
            Grid.SetColumn(b, 1);
            grid.Children.Add(b);
            Group0.Children.Add(grid);
        }
        PathBox("Downloads", "下载目录");
        PathBox("Library", "漫画库根目录");
        PathBox("Emm", "EMM 数据目录");
        PathBox("Torrents", "BitComet 种子缓存");
        Help(Group0, "程序目录中的 cache 用于浏览器和入库暂存，logs 存放日志。中断时请保留缓存。");
        Field(Group1, "Strategy", new ComboBox { Header = "普通下载策略", ItemsSource = new[] { "优先 BT，无有效种子时转 Archive", "仅 BT，无有效种子时暂停", "直接打开 Archive 报价" } });
        Help(Group1, "仅连接本机。密码由当前 Windows 用户加密保存，Archive 报价需手动确认。");
        Field(Group1, "Port", new TextBox { Header = "BitComet WebUI 端口", MaxLength = 5, PlaceholderText = "使用 BT 时填写" });
        Field(Group1, "User", new TextBox { Header = "WebUI 默认用户名" });
        var passLine=new Grid{ColumnSpacing=8};
        passLine.ColumnDefinitions.Add(new());
        passLine.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        passLine.Children.Add(webPassword);
        Grid.SetColumn(forgetPassword,1);
        passLine.Children.Add(forgetPassword);
        Group1.Children.Add(passLine);
        forgetPassword.Click+=(_,_)=>{
            webPassword.Password="";
            forgetPending=true;
            webPassword.PlaceholderText="保存设置后清除";
            forgetPassword.IsEnabled=false;
        };
        Number(Group1, "WebTimeout", "WebUI 超时（秒）", 5, 180);
        Number(Group1, "TorrentTimeout", "种子请求超时（秒）", 10, 300);
        Toggle(Group1, "ConfirmBT", "提交每批 BT 任务前确认保存目录");
        Toggle(Group1, "ArchiveFolder", "Archive ZIP 直接保存至下载目录，同名自动编号");
        ButtonFor(Group1, "导入 Cookie", "cookie");
        Toggle(Group2, "Review", "启动时默认仅检查已有更新");
        Number(Group2, "Batch", "每批 Gallery 数", 1, 25);
        Number(Group2, "ApiTimeout", "API 超时（秒）", 5, 180);
        Number(Group2, "Gap", "批次间隔（毫秒）", 350, 30000);
        Number(Group2, "RestEvery", "每隔几批长暂停", 1, 4);
        Number(Group2, "Rest", "长暂停（毫秒）", 5200, 120000);
        Number(Group2, "Dispatch", "BT 提交间隔（毫秒）", 1800, 60000);
        Help(Group3, "旧漫画将被直接覆盖。入库成功后清除临时副本，仅保留批次记录。");
        Toggle(Group3, "Cleanup", "成功后删除与库内一致的下载 CBZ，可能影响做种");
        Toggle(Group3, "DeleteBad", "补下 Archive 前删除已核实异常的 BT 下载包");
        Toggle(Group3, "PreserveCover", "保留自选封面");
        Help(Group4, "维护操作使用已保存的目录。");
        ButtonFor(Group4, "打开下载目录", "downloads");
        ButtonFor(Group4, "打开日志目录", "logs");
        ButtonFor(Group4, "清理已入库副本", "cleanup");
        ButtonFor(Group4, "恢复中断批次", "resume");
    }
    async Task PickCookie()
    {
        var picker = new FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        picker.FileTypeFilter.Add(".txt");
        var f = await picker.PickSingleFileAsync();
        if (f == null)
            return;
        ImportFile(f.Path);
        VM.Report("Cookie 已加密保存，下次打开下载队列生效。");
    }
    readonly PasswordBox webPassword = new(){Header="WebUI 密码"};
    readonly Button forgetPassword = new(){Content="清除密码",VerticalAlignment=VerticalAlignment.Bottom};
    bool forgetPending;
    void ResetPasswordField(Options o)
    {
        webPassword.Password="";
        forgetPending=false;
        forgetPassword.IsEnabled=!string.IsNullOrEmpty(o.WebUISecret);
        webPassword.PlaceholderText=forgetPassword.IsEnabled?"已保存，留空保留原密码":"可留空，连接时再输入";
    }
    void Fill(Options o)
    {
        ResetPasswordField(o);
        Theme.SelectedIndex = o.Theme;
        foreach (var (k, c) in fields)
        {
            var v = typeof(Options).GetField(k).GetValue(o);
            switch (c)
            {
                case NumberBox n:
                    n.Value = (int)v;
                    break;
                case ComboBox b:
                    b.SelectedIndex = (int)v;
                    break;
                case CheckBox t:
                    t.IsChecked = (bool)v;
                    break;
                case TextBox x:
                    x.Text = k == "Port" && o.Port == 0 ? "" : v?.ToString() ?? "";
                    break;
            }
        }
    }
    Options Collect()
    {
        var o = new Options { Theme = Theme.SelectedIndex };
        foreach (var (k, c) in fields)
        {
            object v;
            if (c is NumberBox n)
            {
                if (!double.IsInteger(n.Value))
                    throw new Exception(n.Header + " 必须为整数。");
                v = checked((int)n.Value);
            }
            else if (c is ComboBox b)
                v = b.SelectedIndex;
            else if (c is CheckBox t)
                v = t.IsChecked == true;
            else
            {
                var s = ((TextBox)c).Text.Trim().Trim('"');
                if (k == "Port")
                    v = s == "" ? 0 : int.TryParse(s, out int port) && port is > 0 and <= 65535 ? port : throw new Exception("端口范围为 1 至 65535。");
                else if (k == "User" || s == "")
                    v = s;
                else
                {
                    s = Environment.ExpandEnvironmentVariables(s).Replace('/', '\\');
                    if (!Regex.IsMatch(s, @"^[a-zA-Z]:\\"))
                        throw new Exception("请填写完整本地目录。");
                    v = Path.GetFullPath(s).TrimEnd('\\');
                }
            }
            typeof(Options).GetField(k).SetValue(o, v);
        }
        return o;
    }
    void ResetForm(object s, RoutedEventArgs e)
    {
        Fill(config);
        if (File.Exists(preferences))
            Nav.SelectedItem = Nav.MenuItems[0];
    }
    void Defaults(object s, RoutedEventArgs e)
    {
        var o = new Options();
        foreach (var key in new[] { "Downloads", "Library", "Emm", "Torrents" })
            typeof(Options).GetField(key).SetValue(o, ((TextBox)fields[key]).Text);
        var port = ((TextBox)fields["Port"]).Text;
        o.User=((TextBox)fields["User"]).Text;
        o.WebUISecret=config.WebUISecret;
        Fill(o);
        ((TextBox)fields["Port"]).Text = port;
    }
    async void SaveSettings(object s, RoutedEventArgs e)
    {
        try
        {
            var o = Collect();
            o.Bounds();
            o.Paths();
            if (Directory.Exists(o.Torrents))
                ValidateFolder(o.Torrents, "种子缓存目录");
            else if (o.Strategy != 2 && !await Ask("缺少种子缓存", "BT 分块核验将不可用，仍要保存吗？"))
                return;
            if (o.User.IndexOfAny(new[] { ':', '\r', '\n' }) >= 0)
                throw new Exception("用户名格式不正确。");
            if (config.Library != "" && (config.Library != o.Library || config.Emm != o.Emm || config.Downloads != o.Downloads))
            {
                if (Directory.Exists(config.WorkPath()))
                foreach (var dir in Directory.EnumerateDirectories(config.WorkPath()))
                {
                    var p = Path.Combine(dir, "plan.json");
                    if (File.Exists(p) && S(JS().Deserialize<D>(File.ReadAllText(p)), "state") is "applying" or "restoring")
                        throw new Exception("请先恢复中断批次。");
                }
                if (!await Ask("确认切换目录", "现有文件与任务不会搬迁。"))
                    return;
            }
            if(webPassword.Password.Length>0)
                o.WebUISecret=WebLogin.Protect(o.User,o.Port,webPassword.Password);
            else if(!forgetPending && o.User==config.User && o.Port==config.Port)
                o.WebUISecret=config.WebUISecret;
            else if(!forgetPending && !string.IsNullOrEmpty(config.WebUISecret) &&
                !await Ask("清除原密码","用户名或端口已更改。保存后将清除旧密码，下一次连接时重新输入。")) return;
            StoreOptions(o, preferences);
            ResetPasswordField(o);
            config = o;
            Review.IsChecked = o.Review;
            Nav.SelectedItem = Nav.MenuItems[0];
            await VM.Reload(true);
            VM.Report("设置已保存。");
        }
        catch (Exception ex) { await Dialog("请检查设置", ex.Message); }
    }
}