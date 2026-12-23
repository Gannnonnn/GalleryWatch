using Microsoft.Web.WebView2.Core;
namespace GalleryWatch;

internal interface IDownloadDialogs
{
    Task<bool> Ask(string title, string text); Task<WebLogin> Credentials(bool rejected);
    void Remember(WebLogin login);
}
internal sealed class DownloadSession
{
    readonly IDownloadDialogs owner;
    readonly WebView2 web;
    readonly Action<string, string> display;
    readonly Action<bool> disable;
    readonly TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    bool IsDisposed;
    string heading = "", status = "";
    string Heading
    {
        set
        {
            heading = value;
            display(heading, status);
        }
    }
    string Status
    {
        set
        {
            status = value;
            display(heading, status);
        }
    }
    internal DownloadSession(IDownloadDialogs owner, WebView2 browser, List<Item> jobs, bool only, Action<string, string> display, Action<bool> disable)
    {
        this.owner = owner;
        web = browser;
        this.jobs = jobs;
        archiveOnly = only;
        this.display = display;
        this.disable = disable;
        if (File.Exists(ledger))
            sent.UnionWith(File.ReadAllLines(ledger));
    }
    internal void Close()
    {
        IsDisposed = true;
        epoch++;
        mode = "stop";
        done.TrySetResult();
    }
    internal void Next() => Advance();
    internal void Retry()
    {
        if (!busy && pos >= 0)
            StartItem();
    }
    internal async void SignIn()
    {
        try
        {
            Lock(true);
            epoch++;
            await EnsureBrowser();
            if (IsDisposed)
                return;
            mode = "manual";
            web.Source = new Uri("https://forums.e-hentai.org/index.php?act=Login");
            Status = "登录后请点重试本条。";
        }
        catch (Exception e) { Halt(e.Message); }
        finally { Lock(false); }
    }
    internal Task Begin()
    {
        Advance();
        return done.Task;
    }
    bool connected;
    internal async Task EnsureBrowser()
    {
        if (connected)
            return;
        Status = "正在启动下载浏览器…";
        var folder = Directory.CreateDirectory(Path.Combine(home, "cache", "Browser")).FullName;
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", folder);
        Exception failure = null;
        web.CoreWebView2Initialized += (_, e) => failure = e.Exception;
        try
        {
            await web.EnsureCoreWebView2Async();
        }
        catch (Exception ex) { failure = ex; }
        if (IsDisposed)
            return;
        if (web.CoreWebView2 == null)
            throw new InvalidOperationException("下载浏览器初始化失败，请检查 WebView2 运行时和 cache 目录写入权限。" + failure?.Message + " " + failure?.HResult.ToString("X8"), failure);
        useEx = await ApplyCookies(web);
        if (IsDisposed)
            return;
        web.CoreWebView2.NewWindowRequested += (s, a) => { a.Handled = true; Uri u; if (mode == "archive" && Uri.TryCreate(a.Uri, UriKind.Absolute, out u) && u.Scheme == "https" && u.Host == site && u.AbsolutePath == "/archiver.php" && Regex.IsMatch(u.Query, @"[?&]gid=" + gid + @"(&|$)")) { mode = "pay"; web.Source = u; } };
        web.CoreWebView2.DownloadStarting += OnFile;
        web.CoreWebView2.NavigationCompleted += Loaded;
        connected = true;
    }
    void Lock(bool b)
    {
        busy = b;
        disable(b);
    }
    readonly List<Item> jobs; int pos = -1;
    string gid, key, site, mode = "idle", hash, ledger = Path.Combine(home, "GalleryWatch.sent");
    HashSet<string> sent = new HashSet<string>(); D raw; int epoch; bool busy, useEx;
    public static string script = @"(()=>{
    if(!/^Torrents for /i.test(document.title))return 'unknown';
    let out=false,old=0,c=[],walk=document.createTreeWalker(document.body,NodeFilter.SHOW_TEXT|NodeFilter.SHOW_ELEMENT);
    while(walk.nextNode()){
     let n=walk.currentNode;
     if(n.nodeType===3&&/^Outdated Torrents\s*:?$/i.test(n.textContent.trim()))out=true;
     if(n.tagName!=='A'||!(n.hostname==='ehtracker.org'||(n.hostname==='exhentai.org'&&n.pathname.startsWith('/torrent/')))||!n.pathname.endsWith('.torrent'))continue;
     if(out){old++;continue}
     let s=n.closest('table')?.innerText.match(/Seeds:\s*(\d+)/i);
     c.push([n.href,s?Number(s[1]):0])
    }
    if(!c.length)return old?'old':'unknown';
    return c.sort((a,b)=>b[1]-a[1])[0][0]
  })()";
    string panel = "http://127.0.0.1:" + config.Port + "/panel/";
    string auth, folder;
    System.Net.HttpWebRequest Request(string page)
    {
        var r = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(panel + page);
        r.Proxy = null;
        r.AllowAutoRedirect = false;
        r.Timeout = config.WebTimeout * 1000;
        r.ReadWriteTimeout = r.Timeout;
        r.Headers["Authorization"] = auth;
        return r;
    }
    void Connect()
    {
        using (var resp = Request("task_add_bt").GetResponse())
        using (var rd = new StreamReader(resp.GetResponseStream()))
        {
            var page = rd.ReadToEnd();
            var match = Regex.Match(page, @"name='save_path' value='([^']+)'");
            if (!match.Success || !page.Contains("task_add_bt_result"))
                throw new Exception("BitComet 添加任务表单无法识别");
            ValidateFolder(config.Downloads, "下载目录");
            folder = config.Downloads;
        }
    }
    static int End(byte[] b, int i, int depth)
    {
        if (depth > 60 || i >= b.Length)
            throw new InvalidDataException();
        int c = b[i];
        if (c == 'i')
        {
            int n = Array.IndexOf(b, (byte)'e', i + 1);
            if (n < 0)
                throw new InvalidDataException();
            return n + 1;
        }
        if (c == 'd' || c == 'l')
        {
            i++;
            while (b[i] != 'e')
                i = End(b, i, depth + 1);
            return i + 1;
        }
        int len = 0;
        if (c < '0' || c > '9')
            throw new InvalidDataException();
        while (b[i] != ':')
        {
            if (b[i] < '0' || b[i] > '9')
                throw new InvalidDataException();
            len = checked(len * 10 + b[i++] - 48);
        }
        return checked(i + 1 + len);
    }
    static string InfoHash(byte[] b)
    {
        if (b[0] != 'd')
            throw new InvalidDataException();
        string h = null;
        int i = 1;
        while (b[i] != 'e')
        {
            int k = i;
            i = End(b, i, 0);
            int end = End(b, i, 0);
            if (i - k == 6 && System.Text.Encoding.ASCII.GetString(b, k, 6) == "4:info")
            {
                if (h != null || b[i] != 'd')
                    throw new InvalidDataException();
                using (var sha = System.Security.Cryptography.SHA1.Create())
                    h = BitConverter.ToString(sha.ComputeHash(b, i, end - i)).Replace("-", "").ToLowerInvariant();
            }
            i = end;
        }
        if (i + 1 != b.Length || h == null)
            throw new InvalidDataException();
        return h;
    }
    static byte[] Multi(string boundary, string path, string id, byte[] data)
    {
        var enc = System.Text.Encoding.UTF8;
        return enc.GetBytes("--" + boundary + "\r\nContent-Disposition: form-data; name=\"save_path\"\r\n\r\n" + path + "\r\n--" + boundary + "\r\nContent-Disposition: form-data; name=\"torrent_file\"; filename=\"" + id + ".torrent\"\r\nContent-Type: application/x-bittorrent\r\n\r\n").Concat(data).Concat(enc.GetBytes("\r\n--" + boundary + "--\r\n")).ToArray();
    }
    void Submit(byte[] data, string id)
    {
        var r = Request("task_add_bt_result");
        string boundary = "----GalleryWatch" + Guid.NewGuid().ToString("N");
        var buf = Multi(boundary, folder, id, data);
        r.Method = "POST";
        r.ContentType = "multipart/form-data; boundary=" + boundary;
        r.ContentLength = buf.Length;
        using (var w = r.GetRequestStream())
            w.Write(buf, 0, buf.Length);
        using (var resp = (System.Net.HttpWebResponse)r.GetResponse())
        using (var reader = new StreamReader(resp.GetResponseStream()))
        {
            string html = reader.ReadToEnd();
            if (Regex.IsMatch(html, "already exists|duplicate|failed|failure|error:|invalid", RegexOptions.IgnoreCase))
                throw new Exception("BitComet 提示重复或添加失败，请检查 WebUI。");
            if ((int)resp.StatusCode != 200 && !((int)resp.StatusCode == 302 && (resp.Headers["Location"] ?? "").StartsWith("/panel/task_list")))
                throw new Exception("请在 WebUI 核对提交结果。");
        }
    }

    readonly bool archiveOnly;
    static async Task<bool> ApplyCookies(WebView2 w)
    {
        if (!File.Exists(vault))
            return false;
        var rows = Cookies();
        var cm = w.CoreWebView2.CookieManager;
        foreach (var a in rows)
        {
            var c = cm.CreateCookie(a[5], a[6], a[0], "/");
            c.IsSecure = true;
            c.IsHttpOnly = true;
            cm.AddOrUpdateCookie(c);
        }
        var found = await cm.GetCookiesAsync("https://exhentai.org/");
        if (!rows.All(a => found.Any(c => c.Name == a[5] && c.Value == a[6])))
            throw new Exception("浏览器未接受全部登录项，请重新导入。");
        return true;
    }
    void Halt(string s)
    {
        mode = "idle";
        Status = s;
        Lock(false);
    }
    void Advance()
    {
        if (busy)
            return;
        if (++pos >= jobs.Count)
        {
            Close();
            return;
        }
        StartItem();
    }
    async void StartItem()
    {
        int run = ++epoch;
        Lock(true);
        mode = "check";
        var x = jobs[pos];
        gid = x.next;
        key = new Uri(x.url).Segments[3].Trim('/');
        Heading = (pos + 1) + " / " + jobs.Count + "    " + x.b.title;
        Status = "核对当前版本与本地记录…";
        try
        {
            if (File.Exists(ledger + "." + gid + ".pending") && !await owner.Ask("避免重复提交", "上次提交结果不明，已在 BitComet 中确认任务不存在并重新提交吗？"))
            {
                Halt("已暂停重复提交。");
                return;
            }
            bool repair = ArchiveRetries().Contains(gid);
            if (archiveOnly && !repair)
            {
                Halt("补下状态已变化，请重新核验。");
                return;
            }
            if (File.Exists(archiveLog) && File.ReadAllLines(archiveLog).Contains(gid))
            {
                Halt("Archive 已下载，请整理为 CBZ 后核验。");
                return;
            }
            if (!repair && sent.Contains(gid))
            {
                Halt("此 GID 已交给 BitComet，跳过重复提交。");
                return;
            }
            var local = Read();
            if (local.Any(b => b.id == gid) || !local.Any(b => b.id == x.b.id && b.key == x.b.key))
            {
                Halt("EMM 记录已改变，请重新检查更新。");
                return;
            }
            var data = await Task.Run(() => Post(new[] { new KeyValuePair<string, string>(gid, key), new KeyValuePair<string, string>(x.b.id, x.b.key) }));
            if (IsDisposed || epoch != run)
                return;
            raw = Find(data, gid);
            var orig = Find(data, x.b.id);
            string current = S(raw, "current_gid");
            if (raw == null || S(raw, "error") != "" || Dead(raw) || S(orig, "current_gid") != gid || S(orig, "current_key") != key || (current != "" && current != "0" && current != gid) || S(raw, "token") != key)
            {
                Halt("版本信息已变化或不可用，请重新检查更新。");
                return;
            }
            await EnsureBrowser();
            if (IsDisposed || run != epoch)
                return;
            if (repair)
            {
                Status = "正在确认新包并复核原 BT 下载文件…";
                var start = new ProcessStartInfo(Path.Combine(home, "runtime", "pythonw.exe"), "-I -B library_update.py --prepare-retry " + gid) { WorkingDirectory = home, UseShellExecute = false, CreateNoWindow = true };
                int code = await Task.Run(() => { using (var worker = Process.Start(start)) { worker.WaitForExit(); return worker.ExitCode; } });
                if (IsDisposed || epoch != run)
                    return;
                if (code == 3)
                {
                    Halt("已找到通过校验的原图包，无需再次支付，请重新核验。");
                    return;
                }
                if (code != 0)
                {
                    Halt("原文件被占用、已变化或未确认损坏，未继续补下。请重新核验并检查 BitComet 占用。");
                    return;
                }
                site = useEx ? "exhentai.org" : "e-hentai.org";
                Archive();
                return;
            }
            if (config.Strategy == 2)
            {
                site = useEx ? "exhentai.org" : "e-hentai.org";
                Archive();
                return;
            }
            int count;
            if (!int.TryParse(S(raw, "torrentcount"), out count) || count < 0)
            {
                Halt("缺少种子信息，请重试。");
                return;
            }
            site = useEx ? "exhentai.org" : "e-hentai.org";
            if (count == 0)
                Archive();
            else
                Torrents();
        }
        catch (Exception ex) { if (!IsDisposed) Halt(ex.Message); }
    }
    void Go(string url)
    {
        web.CoreWebView2.Navigate(url);
    }
    void Torrents()
    {
        mode = "list";
        Status = "核对站点的过期标记和做种人数…";
        Go("https://" + site + "/gallerytorrents.php?gid=" + gid + "&t=" + key);
    }
    void Archive()
    {
        if (config.Strategy == 1 && !archiveOnly && !ArchiveRetries().Contains(gid))
        {
            Halt("没有有效种子。当前为仅 BT 模式，请点击下一条。");
            return;
        }
        mode = "archive";
        Status = "正在打开 Archive Download，请选择原图包。请在站点核对 GP 价格。";
        Go("https://" + site + "/g/" + gid + "/" + key + "/");
    }
    void Missing()
    {
        if (site == "e-hentai.org")
        {
            site = "exhentai.org";
            if (mode == "list")
                Torrents();
            else
                Archive();
        }
        else
            Halt("无法确认页面内容。请先登录站点再重试，或跳过此条。");
    }
    async void Loaded(object sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (mode != "list" && mode != "archive")
            return;
        int run = epoch;
        try
        {
            if (!e.IsSuccess)
            {
                Halt("网页加载失败，请重试。");
                return;
            }
            Uri addr = web.Source;
            if (addr.Host != site || addr.Scheme != "https")
            {
                Halt("站点发生跳转，请核实登录状态。");
                return;
            }
            if (mode == "archive")
            {
                if (addr.AbsolutePath != "/g/" + gid + "/" + key + "/")
                {
                    Halt("Gallery 地址不匹配，请重新检查。");
                    return;
                }
                var result = await web.ExecuteScriptAsync(@"(()=>{const a=[...document.links].find(a=>a.innerText.trim()==='Archive Download');if(!a)return false;a.click();return true})()");
                if (IsDisposed || epoch != run)
                    return;
                if (result != "true")
                {
                    Missing();
                    return;
                }
                Lock(false);
                Status = "请核对原图、价格和 GP 支付方式。下载完成后点下一条。程序不会自动付款。";
                return;
            }
            if (addr.AbsolutePath != "/gallerytorrents.php" || !addr.Query.Contains("gid=" + gid + "&"))
            {
                Halt("种子列表地址不匹配。");
                return;
            }
            var value = JS().Deserialize<string>(await web.ExecuteScriptAsync(script));
            if (IsDisposed || epoch != run)
                return;
            if (value == "old")
            {
                Archive();
                return;
            }
            if (value == "unknown")
            {
                Missing();
                return;
            }
            var u = new Uri(value);
            hash = Path.GetFileNameWithoutExtension(u.AbsolutePath).ToLowerInvariant();
            if (u.Scheme != "https" || !TorrentHost(u) || !Regex.IsMatch(hash, "^[a-f0-9]{40}$") || !((System.Collections.IEnumerable)raw["torrents"]).Cast<D>().Any(t => S(t, "hash").ToLowerInvariant() == hash))
            {
                Halt("站点种子与 API 不匹配，已暂停。");
                return;
            }
            if (sent.Contains(hash))
            {
                Halt("相同种子已提交过。");
                return;
            }
            if (config.Port == 0)
            {
                Halt("未配置 WebUI 端口，请在偏好设置的下载页填写后重试。");
                return;
            }
            if (folder == null)
            {
                var saved = WebLogin.ReadSaved(config);
                var login = saved ?? await owner.Credentials(!string.IsNullOrEmpty(config.WebUISecret));
                for (;;)
                {
                    if (login == null || IsDisposed || run != epoch)
                    {
                        Halt("已取消连接，尚未提交。");
                        return;
                    }
                    auth = login.Authorization;
                    try
                    {
                        await Task.Run((Action)Connect);
                        break;
                    }
                    catch (System.Net.WebException error) when
                        (error.Response is System.Net.HttpWebResponse response && (int)response.StatusCode is 401 or 403)
                    {
                        error.Response.Dispose();
                        if (IsDisposed || run != epoch) return;
                        login = await owner.Credentials(true);
                    }
                }
                if (IsDisposed || run != epoch) return;
                if (login.Encrypted != null)
                {
                    try { owner.Remember(login); }
                    catch { folder=null; throw; }
                }
                if (config.ConfirmBT && !await owner.Ask("确认下载位置", "BitComet 保存目录为 " + folder + "。继续提交本批种子？"))
                {
                    folder = null;
                    Halt("已暂停。");
                    return;
                }
            }
            mode = "torrent";
            Status = "正在获取种子文件…";
            Go(value);
            await Task.Delay(config.TorrentTimeout * 1000);
            if (!IsDisposed && run == epoch && mode == "torrent")
                Halt("种子请求超时，请重试。");
        }
        catch (Exception ex) { if (!IsDisposed) Halt(ex.Message); }
    }
    public static bool TorrentHost(Uri u)
    {
        return u.Scheme == "https" && u.IsDefaultPort && ((u.Host == "ehtracker.org" && u.AbsolutePath.StartsWith("/get/")) || (u.Host == "exhentai.org" && u.AbsolutePath.StartsWith("/torrent/")));
    }
    void OnFile(object sender, CoreWebView2DownloadStartingEventArgs a)
    {
        if (mode == "pay" || mode == "archive")
        {
            if (!a.ResultFilePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                a.Cancel = true;
                return;
            }
            if (config.ArchiveFolder)
            {
                try
                {
                    a.ResultFilePath = ZipTarget(config.Downloads, a.ResultFilePath);
                    a.Handled = true;
                    Status = "正在保存到 " + a.ResultFilePath + "，请等待下载完成。";
                }
                catch (Exception e) { Status = "请在浏览器中选择保存位置。" + e.Message; }
            }
            string target = gid;
            var transfer = a.DownloadOperation;
            transfer.StateChanged += (s, e) =>
            {
                if (transfer.State != CoreWebView2DownloadState.Completed)
                    return;
                try
                {
                    File.AppendAllText(archiveLog, target + Environment.NewLine);
                    if (!IsDisposed && gid == target)
                        Status = "Archive 下载完成，请整理为 CBZ。";
                }
                catch (IOException) { Status = ("Archive 完成记录保存失败，请勿重复支付。"); }
                catch (UnauthorizedAccessException) { Status = ("无法保存 Archive 完成记录，请勿重复支付。"); }
            };
            return;
        }
        if (mode != "torrent")
        {
            a.Cancel = true;
            return;
        }
        var op = a.DownloadOperation;
        var u = new Uri(op.Uri);
        if (!TorrentHost(u) || u.Scheme != "https" || !u.AbsolutePath.EndsWith("/" + hash + ".torrent", StringComparison.OrdinalIgnoreCase))
        {
            a.Cancel = true;
            Halt("下载地址不匹配。");
            return;
        }
        var dir = Directory.CreateDirectory(Path.Combine(home, "cache", "torrents")).FullName;
        string file = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".torrent");
        a.ResultFilePath = file;
        a.Handled = true;
        mode = "saving";
        int run = epoch;
        op.StateChanged += async (o, e) =>
        {
            if (IsDisposed || run != epoch || mode != "saving")
                return;
            if (op.State == CoreWebView2DownloadState.Interrupted)
            {
                Halt("种子下载中断。");
                return;
            }
            if (op.State != CoreWebView2DownloadState.Completed)
                return;
            mode = "dispatch";
            try
            {
                using (var f = File.OpenRead(file))
                if (f.ReadByte() != 100 || f.Length < 30)
                    throw new Exception("种子文件格式不符。");
                var bytes = File.ReadAllBytes(file);
                File.Delete(file);
                if (InfoHash(bytes) != hash)
                    throw new Exception("种子内容与 Gallery 的 InfoHash 不符。");
                string pending = ledger + "." + gid + ".pending";
                File.WriteAllText(pending, hash);
                await Task.Run(() => Submit(bytes, hash));
                sent.Add(gid);
                sent.Add(hash);
                File.WriteAllLines(ledger, sent);
                File.Delete(pending);
                if (IsDisposed)
                    return;
                Status = "已向 WebUI 提交种子，正在继续…";
                await Task.Delay(config.Dispatch);
                if (!IsDisposed && run == epoch)
                {
                    Lock(false);
                    if (pos + 1 < jobs.Count)
                        Advance();
                    else
                        Halt("已向 WebUI 提交，请在 BitComet 核实任务和进度。");
                }
            }
            catch (Exception ex) { Halt(ex.Message); }
        };
    }
}
