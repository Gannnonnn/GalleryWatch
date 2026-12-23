global using D = System.Collections.Generic.Dictionary<string, object>;
global using static GalleryWatch.Services;
global using System.Diagnostics;
global using System.Text;
global using System.Text.RegularExpressions;
global using System.Runtime.InteropServices;
global using System.Security.Cryptography;
global using Microsoft.UI.Xaml;
global using Microsoft.UI.Xaml.Controls;
using System.Net;
using System.Text.Json;
namespace GalleryWatch;

internal sealed class Codec
{
    static readonly JsonSerializerOptions options = new() { IncludeFields = true };
    public string Serialize(object value) => JsonSerializer.Serialize(value, options);
    static object ConvertValue(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Object => v.EnumerateObject().ToDictionary(p => p.Name, p => ConvertValue(p.Value)),
        JsonValueKind.Array => v.EnumerateArray().Select(ConvertValue).ToArray(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Null => null,
        JsonValueKind.Number when v.TryGetInt64(out long n) => n,
        JsonValueKind.Number => v.GetDouble(),
        _ => v.GetString()
    };
    public T Deserialize<T>(string text)
    {
        if (typeof(T) != typeof(D))
            return JsonSerializer.Deserialize<T>(text, options);
        using var doc = JsonDocument.Parse(text);
        return (T)ConvertValue(doc.RootElement);
    }
}
internal static class Services
{
    [DllImport("winsqlite3")] static extern int sqlite3_open_v2(byte[] p, out IntPtr db, int flags, IntPtr v);
    [DllImport("winsqlite3")] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int len, out IntPtr st, IntPtr tail);
    [DllImport("winsqlite3")] static extern int sqlite3_step(IntPtr st);
    [DllImport("winsqlite3")] static extern IntPtr sqlite3_column_text16(IntPtr st, int i);
    [DllImport("winsqlite3")] static extern int sqlite3_finalize(IntPtr st);
    [DllImport("winsqlite3")] static extern int sqlite3_close(IntPtr db);

    internal static string Col(IntPtr st, int i)
    {
        return Marshal.PtrToStringUni(sqlite3_column_text16(st, i)) ?? "";
    }
    internal static string home = AppDomain.CurrentDomain.BaseDirectory, cache = Path.Combine(home, "GalleryWatch.json");

    internal static Codec JS() => new();
    internal static string S(D d, string k)
    {
        return d != null && d.ContainsKey(k) ? Convert.ToString(d[k]) : "";
    }
    internal static string stamp()
    {
        return DateTime.Now.ToString("yyyy-MM-dd HH:mm");
    }
    public class Book
    {
        public string title, id, key, path;
    }
    public class Item
    {
        public Book b; public string status, next = "", url = "", pages = "", date = "", detail = "";
    }
    internal static List<Book> Read()
    {
        var list = new List<Book>();
        IntPtr db = IntPtr.Zero, st = IntPtr.Zero;
        try
        {
            if (sqlite3_open_v2(Encoding.UTF8.GetBytes(dbPath + "\0"), out db, 1, IntPtr.Zero) != 0)
                throw new Exception("无法只读打开 EMM 数据库。请用“偏好设置”指定 database.sqlite。");
            if (sqlite3_prepare_v2(db, Encoding.UTF8.GetBytes("SELECT title,url,filepath FROM Mangas WHERE exist=1 ORDER BY title\0"), -1, out st, IntPtr.Zero) != 0)
                throw new Exception("未找到 EMM 的 Mangas 表或数据库正忙。");
            int rc;
            while ((rc = sqlite3_step(st)) == 100)
            {
                var m = Regex.Match(Col(st, 1), @"^https?://(?:www\.)?(?:exhentai|e-hentai)\.org/g/([0-9]{1,10})/([a-zA-Z0-9]+)(?:/|$)", RegexOptions.IgnoreCase);
                var b = new Book { title = Col(st, 0), path = Col(st, 2), id = m.Groups[1].Value, key = m.Groups[2].Value };
                if (b.title == "")
                    b.title = b.path;
                list.Add(b);
            }
            if (rc != 101)
                throw new Exception("EMM 数据库读取中断。");
        }
        finally { if (st != IntPtr.Zero) sqlite3_finalize(st); if (db != IntPtr.Zero) sqlite3_close(db); }
        return list;
    }
    internal static D LoadCache()
    {
        foreach (var p in new[] { cache, Path.Combine(home, "data", "state.json") })
        {
            if (File.Exists(p))
            {
                var root = JS().Deserialize<D>(File.ReadAllText(p));
                if (root.ContainsKey("meta"))
                    return root;
            }
        }
        return new D { { "meta", new D() } };
    }
    internal static void Save(D root)
    {
        string tmp = cache + ".tmp";
        File.WriteAllText(tmp, JS().Serialize(root), new UTF8Encoding(false));
        if (File.Exists(cache))
            File.Replace(tmp, cache, null);
        else
            File.Move(tmp, cache);
    }
    internal static bool Dead(D d)
    {
        return S(d, "expunged") == "1" || S(d, "expunged").ToLowerInvariant() == "true";
    }
    internal static D Find(D m, string id)
    {
        return m.ContainsKey(id) ? m[id] as D : null;
    }
    internal static string Url(string id, string key)
    {
        return Regex.IsMatch(id, @"^[0-9]+$") && Regex.IsMatch(key, @"^[a-zA-Z0-9]+$") ? "https://exhentai.org/g/" + id + "/" + key + "/" : "";
    }
    internal static List<Item> Evaluate(List<Book> books, D m)
    {
        var ids = new HashSet<string>(books.Select(b => b.id));
        var list = new List<Item>();
        foreach (var b in books)
        {
            var a = Find(m, b.id);
            var x = new Item { b = b, status = "未检查", url = Url(b.id, b.key) };
            list.Add(x);
            if (b.id == "")
            {
                x.status = "无来源";
                continue;
            }
            if (a == null || S(a, "token") != b.key)
                continue;
            x.date = S(a, "checked").Replace("T", " ");
            if (x.date.Length > 16)
                x.date = x.date.Substring(0, 16);
            if (S(a, "error") != "")
            {
                x.status = "查询失败";
                x.detail = S(a, "error");
                continue;
            }
            var n = S(a, "current_gid");
            x.pages = S(a, "filecount");
            if (n == "" || n == "0" || n == b.id)
            {
                x.status = Dead(a) ? "已下架" : "无更新";
                continue;
            }
            x.next = n;
            var t = Find(m, n);
            string k = S(a, "current_key");
            if (t == null || S(t, "token") != k || S(t, "error") != "" || Url(n, k) == "" || S(a, "first_gid") == "" || S(t, "first_gid") != S(a, "first_gid") || S(t, "current_gid") != n)
            {
                x.status = "待核实";
                x.detail = "新版信息不完整或版本链未通过核对。" + S(t, "error");
                continue;
            }
            x.pages += " → " + S(t, "filecount");
            x.url = Url(n, k);
            x.status = Dead(t) ? "已下架" : ids.Contains(n) ? "新版已入库" : "有更新";
        }
        return list;
    }
    internal static D Post(KeyValuePair<string, string>[] refs)
    {
        var j = JS();
        var buf = Encoding.UTF8.GetBytes(j.Serialize(new
        {
            method = "gdata",
            gidlist = refs.Select(p => new object[] { long.Parse(p.Key), p.Value }).ToArray(),
            @namespace = 1
        }));
        var r = (HttpWebRequest)WebRequest.Create("https://api.e-hentai.org/api.php");
        r.Method = "POST";
        r.ContentType = "application/json";
        r.UserAgent = "GalleryWatch/2.0";
        r.Timeout = config.ApiTimeout * 1000;
        r.ReadWriteTimeout = r.Timeout;
        r.ContentLength = buf.Length;
        r.AllowAutoRedirect = false;
        using (var w = r.GetRequestStream())
            w.Write(buf, 0, buf.Length);
        using (var resp = r.GetResponse())
        using (var rd = new StreamReader(resp.GetResponseStream()))
        {
            var d = j.Deserialize<D>(rd.ReadToEnd());
            if (!d.ContainsKey("gmetadata"))
                throw new Exception("API 未返回 Gallery 元数据。");
            var result = new D();
            foreach (D raw in (System.Collections.IEnumerable)d["gmetadata"])
                result[S(raw, "gid")] = raw;
            return result;
        }
    }
    internal static void Fetch(Dictionary<string, string> refs, D m, string stage, Action<string, int> progress, CancellationToken ct, int start, int width)
    {
        var all = refs.ToArray();
        for (int i = 0; i < all.Length; i += config.Batch)
        {
            ct.ThrowIfCancellationRequested();
            var batch = all.Skip(i).Take(config.Batch).ToArray();
            var data = Post(batch);
            foreach (var p in batch)
            {
                var raw = Find(data, p.Key);
                var a = new D { { "gid", p.Key }, { "token", p.Value }, { "checked", stamp() } };
                if (raw == null || S(raw, "error") != "" || S(raw, "filecount") == "")
                    a["error"] = S(raw, "error") == "" ? "缺少返回数据" : S(raw, "error");
                else
                {
                    if (stage == "核对新版")
                    {
                        var detail = new D();
                        foreach (var field in new[] { "gid", "token", "title", "title_jpn", "posted", "filesize", "filecount", "category", "current_gid", "first_gid", "expunged", "torrents", "tags", "rating" })
                        if (raw.ContainsKey(field))
                            detail[field] = raw[field];
                        a["import"] = detail;
                    }
                    foreach (var f in new[] { "first_gid", "current_gid", "current_key", "expunged", "filecount" })
                        a[f] = S(raw, f);
                    foreach (var f in new[] { "first_gid", "current_gid" })
                    if (S(a, f) == "" || S(a, f) == "0")
                        a[f] = p.Key;
                }
                m[p.Key] = a;
            }
            int done = i + batch.Length;
            progress(stage + "  " + done + " / " + all.Length, start + width * done / all.Length);
            if (ct.WaitHandle.WaitOne((i / config.Batch + 1) % config.RestEvery == 0 ? Math.Max(config.Rest, config.Gap) : config.Gap))
                ct.ThrowIfCancellationRequested();
        }
    }
    internal static D Scan(List<Book> books, Action<string, int> progress, CancellationToken ct)
    {
        var refs = books.Where(b => b.id != "").GroupBy(b => b.id).ToDictionary(g => g.Key, g => g.First().key);
        if (refs.Count == 0)
            throw new Exception("当前库没有有效的 Gallery 链接。");
        var m = new D();
        Fetch(refs, m, "查询来源", progress, ct, 0, 90);
        var targets = new Dictionary<string, string>();
        foreach (var p in refs)
        {
            var a = Find(m, p.Key);
            string n = S(a, "current_gid"), k = S(a, "current_key");
            if (n != p.Key && Url(n, k) != "" && n.Length <= 10 && !refs.ContainsKey(n))
                targets[n] = k;
        }
        Fetch(targets, m, "核对新版", progress, ct, 90, 10);
        ct.ThrowIfCancellationRequested();
        if (m.Values.Cast<D>().All(a => S(a, "error") != ""))
            throw new Exception("全部请求均未取得有效元数据。");
        return new D { { "meta", m }, { "last_complete", stamp() } };
    }
    internal static List<Book> PendingBooks(List<Book> books, D previous)
    {
        return Evaluate(books, (D)previous["meta"]).Where(x => x.status == "有更新").GroupBy(x => x.b.id).Select(g => g.First().b).ToList();
    }
    internal static D MergeReview(D previous, D fresh, List<Book> checkedBooks, out int retained)
    {
        var merged = new D((D)previous["meta"]);
        var delta = (D)fresh["meta"];
        retained = 0;
        foreach (var x in Evaluate(checkedBooks, delta))
        {
            if (x.status == "查询失败" || x.status == "待核实" || x.status == "未检查")
            {
                retained++;
                continue;
            }
            merged[x.b.id] = delta[x.b.id];
            if (x.next != "")
                merged[x.next] = delta[x.next];
        }
        var result = new D(previous);
        result["meta"] = merged;
        result["last_review"] = stamp();
        return result;
    }
    internal static string preferences
    {
        get
        {
            return Path.Combine(home, "GalleryWatch.settings.json");
        }
    }
    internal static string Roaming
    {
        get
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        }
    }
    internal static Options config = new Options();
    internal static string dbPath
    {
        get
        {
            return Path.Combine(config.Emm, "database.sqlite");
        }
    }
    public class Options
    {
        public int Theme = 0;
        public string WebUISecret = "";
        public string Downloads = "", Library = "", Emm = Path.Combine(Roaming, "exhentai-manga-manager"), Torrents = Path.Combine(Roaming, "BitComet", "archive"), User = "admin";
        public int Strategy = 0, Port = 0, ApiTimeout = 25, WebTimeout = 12, TorrentTimeout = 30, Batch = 25, Gap = 350, RestEvery = 4, Rest = 5200, Dispatch = 1800;
        public bool Cleanup = false, Review = false, ArchiveFolder = true, DeleteBad = false, PreserveCover = true, ConfirmBT = true;
        public string LogPath()
        {
            return Path.Combine(home, "logs");
        }
        public string WorkPath()
        {
            return Path.Combine(home, "cache", "import");
        }
        public void Bounds()
        {
            if (Strategy < 0 || Strategy > 2 || Port < 0 || Port > 65535 || ApiTimeout < 5 || ApiTimeout > 180 || WebTimeout < 5 || WebTimeout > 180 || TorrentTimeout < 10 || TorrentTimeout > 300 || Batch < 1 || Batch > 25 || Gap < 350 || Gap > 30000 || RestEvery < 1 || RestEvery > 4 || Rest < 5200 || Rest > 120000 || Dispatch < 1800 || Dispatch > 60000)
                throw new Exception("参数超出设置范围，请重新配置。");
        }
        public void Paths()
        {
            ValidateFolder(Downloads, "下载目录");
            ValidateFolder(Library, "漫画库");
            ValidateFolder(Emm, "EMM 数据目录");
            if (Overlap(Downloads, Library) || Overlap(Downloads, Emm) || Overlap(Library, Emm))
                throw new Exception("下载目录、漫画库和 EMM 数据目录不能相同或互相包含。");
            if (Overlap(WorkPath(), Downloads) || Overlap(WorkPath(), Library) || Overlap(WorkPath(), Emm))
                throw new Exception("入库暂存目录请独立存放。");
            foreach (string n in new[] { "database.sqlite", "metadata.sqlite", "collectionList.json" })
            if (!File.Exists(Path.Combine(Emm, n)))
                throw new Exception("EMM 数据目录缺少 " + n);
        }
    }
    internal static bool Overlap(string a, string b)
    {
        a = Path.GetFullPath(a).TrimEnd('\\') + "\\";
        b = Path.GetFullPath(b).TrimEnd('\\') + "\\";
        return a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase);
    }
    internal static void ValidateFolder(string path, string title)
    {
        if (String.IsNullOrWhiteSpace(path) || !System.Text.RegularExpressions.Regex.IsMatch(path, @"^[a-zA-Z]:\\") || !Directory.Exists(path) || Path.GetFullPath(path).TrimEnd('\\').Length < 3)
            throw new Exception("请选择存在的本地" + title + "，不能使用磁盘根目录。");
    }
    internal static void StoreOptions(Options o, string path)
    {
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JS().Serialize(o), new UTF8Encoding(false));
        if (File.Exists(path))
            File.Replace(tmp, path, null);
        else
            File.Move(tmp, path);
    }
    internal static Options LoadOptions(string path)
    {
        var o = JS().Deserialize<Options>(File.ReadAllText(path));
        o.Bounds();
        return o;
    }
    internal static string ZipTarget(string root, string suggested)
    {
        ValidateFolder(root, "下载目录");
        string name = Path.GetFileNameWithoutExtension(suggested);
        if (String.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new Exception("Archive 文件名异常。");
        for (int i = 0; i < 9999; i++)
        {
            var target = Path.Combine(root, name + (i == 0 ? "" : " (" + i + ")") + ".zip");
            if (!File.Exists(target) && !Directory.Exists(target) && !File.Exists(Path.ChangeExtension(target, ".cbz")) && !File.Exists(target + ".crdownload"))
                return target;
        }
        throw new Exception("同名文件过多。");
    }
    internal static string StrategyLabel()
    {
        return new[] { "优先 BT，无有效种子时转 Archive", "仅 BT，无有效种子时暂停", "直接打开 Archive 报价" }[config.Strategy];
    }
    internal static string archiveLog = Path.Combine(home, "GalleryWatch.archive");
    internal static HashSet<string> ArchiveRetries()
    {
        var path = Path.Combine(home, "GalleryWatch.fallback");
        var ids = new HashSet<string>();
        if (File.Exists(path))
            ids.UnionWith(File.ReadAllLines(path));
        if (File.Exists(archiveLog))
            ids.ExceptWith(File.ReadAllLines(archiveLog));
        return ids;
    }
    internal static List<Item> MissingDownloads(IEnumerable<Item> updates)
    {
        var ledger = Path.Combine(home, "GalleryWatch.sent");
        var known = new HashSet<string>();
        if (File.Exists(ledger))
        {
            var lines = File.ReadAllLines(ledger);
            if (lines.Length % 2 != 0)
                throw new IOException("BT 提交记录不完整，请先核对。");
            for (int i = 0; i < lines.Length; i += 2)
            {
                if (!Regex.IsMatch(lines[i], @"^\d+$") || !Regex.IsMatch(lines[i + 1], "^[a-fA-F0-9]{40}$"))
                    throw new IOException("BT 提交记录格式异常。");
                known.Add(lines[i]);
            }
        }
        known.ExceptWith(ArchiveRetries());
        if (File.Exists(archiveLog))
            known.UnionWith(File.ReadAllLines(archiveLog));
        return updates.Where(x => x.status == "有更新" && !known.Contains(x.next) && !File.Exists(ledger + "." + x.next + ".pending")).GroupBy(x => x.next).Select(g => g.First()).ToList();
    }
    internal static string vault = Path.Combine(home, "GalleryWatch.cookies.local");
    internal static List<string[]> ParseCookies(string input)
    {
        var rows = new List<string[]>();
        foreach (string line in input.Split('\n'))
        {
            string t = line.TrimEnd('\r');
            if (t.StartsWith("#HttpOnly_"))
                t = t.Substring(10);
            if (t.StartsWith("#"))
                continue;
            string[] a = t.Split('\t');
            long exp;
            if (a.Length != 7 || !(a[0] == ".exhentai.org" || a[0] == "exhentai.org") || a[2] != "/" || !long.TryParse(a[4], out exp) || exp < 0 || exp > 253402300799 || a[6].Length == 0 || a[6].Any(c => c < 33 || c == ';' || c > 126))
                continue;
            if (!new[] { "ipb_member_id", "ipb_pass_hash", "igneous", "sl", "sk", "star", "hath_perks" }.Contains(a[5]))
                continue;
            if (exp != 0 && exp <= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                continue;
            rows.Add(a);
        }
        if (!new[] { "ipb_member_id", "ipb_pass_hash", "igneous" }.All(n => rows.Any(r => r[5] == n)))
            throw new InvalidDataException("缺少有效的 ExHentai 登录项，请重新导出。");
        return rows;
    }
    internal static void ImportFile(string path)
    {
        var rows = ParseCookies(File.ReadAllText(path));
        var bytes = Encoding.UTF8.GetBytes(string.Join("\n", rows.Select(a => string.Join("\t", a))));
        var enc = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
        string tmp = vault + ".tmp";
        File.WriteAllBytes(tmp, enc);
        if (File.Exists(vault))
            File.Replace(tmp, vault, null);
        else
            File.Move(tmp, vault);
    }
    internal static List<string[]> Cookies()
    {
        return ParseCookies(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(vault), null, DataProtectionScope.CurrentUser)));
    }
    internal static bool Flag(D d, string key)
    {
        return S(d, key) == "True";
    }
    internal static bool Ready(D d)
    {
        return S(d, "token") != "";
    }
    internal static string Pages(D d)
    {
        return d == null ? "" : (S(d, "oldpages") == "" ? "–" : S(d, "oldpages")) + " → " + (S(d, "pages") == "" ? "–" : S(d, "pages"));
    }
    internal static string Identity(D d)
    {
        return S(d, "merge_gid") != "" ? "合并元数据" : S(d, "changed") == "" ? "" : Flag(d, "changed") ? "迁移" : "保留";
    }
    internal static D Worker(string action, string request, IProgress<D> progress)
    {
        var start = new ProcessStartInfo(Path.Combine(home, "runtime", "python.exe"), "-I -B library_update.py --worker " + action) { WorkingDirectory = home, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8 };
        using (var p = Process.Start(start))
        {
            var errors = p.StandardError.ReadToEndAsync();
            p.StandardInput.WriteLine(request);
            p.StandardInput.Close();
            string line;
            D result = null;
            while ((line = p.StandardOutput.ReadLine()) != null)
            {
                var e = JS().Deserialize<D>(line);
                string kind = S(e, "kind"), msg = S(e, "text");
                if (kind == "err" || kind == "done")
                {
                    result = e;
                    continue;
                }
                progress.Report(e);
            }
            p.WaitForExit();
            if (result == null || p.ExitCode != 0)
                throw new Exception("后台任务未完成。" + errors.Result);
            if (S(result, "kind") == "err")
                throw new Exception(S(result, "text"));
            return result;
        }
    }
}
