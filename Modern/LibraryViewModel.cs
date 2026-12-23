using System.ComponentModel;
namespace GalleryWatch;

public sealed class Row
{
    internal Item Source;
    internal D Check;
    public string Title => (Flag(Check, "archive") ? "【Archive】" : Flag(Check, "multi") ? "【多文件】" : "") + Source.b.title;
    public string State => Source.status;
    public string Result => Check == null ? (State == "有更新" ? "待核验" : "") : S(Check, "status");
    public string Ids => Source.b.id + (Source.next == "" ? "" : " → " + Source.next);
    public string Metadata => Ids + (Date == "" ? "" : "    ·    " + Date);
    public string Online => Source.pages;
    public string LocalPages => Pages(Check);
    public string BookId => Identity(Check);
    public string Date => Source.date;
    public string Detail => $"{Title}\n{State}  {Ids}\n线上页数  {Online}    本地页数  {LocalPages}\n{Result}  {BookId}  {S(Check, "detail")}\n{Source.detail}\n库内  {Source.b.path}\n下载  {S(Check, "src")}\n{(Flag(Check, "keep_cover") ? "保留自选封面" : "")}\n{Date}";
    public override string ToString() => Detail;
    internal bool Match(string f, string q)
    {
        if (q.Length > 0 && !($"{Title} {Ids} {Source.b.path}").Contains(q, StringComparison.OrdinalIgnoreCase))
            return false;
        if (f == "全部" || f == State)
            return true;
        if (State != "有更新")
            return false;
        return f switch
        {
            "可入库" => Ready(Check),
            "待补下" => Flag(Check, "fallback"),
            "需复核" => Check != null && !Ready(Check) && !Flag(Check, "fallback") && Result != "BT 下载未完成",
            _ => Result == f
        };
    }
}
internal sealed class LibraryViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler PropertyChanged;
    void Notify(string property) => PropertyChanged?.Invoke(this, new(property));
    internal readonly string[] Filters = { "有更新", "待核验", "可入库", "仅同步数据库", "BT 下载未完成", "待补下", "需复核", "全部", "无更新", "新版已入库", "已下架", "无来源", "查询失败", "待核实", "未检查" };
    internal List<Item> Items = new();
    D checks = new();
    public List<Row> Rows { get; private set; } = new();
    public string Summary
    {
        get; private set;
    }
    public string Totals
    {
        get; private set;
    }
    public string Status { get; private set; } = "就绪";
    public string History { get; private set; } = "";
    public double Percent
    {
        get; private set;
    }
    public bool Busy
    {
        get; private set;
    }
    public bool Idle => !Busy;
    public bool Scanning => cancel != null;
    CancellationTokenSource cancel;
    internal string Filter = "有更新", Query = "";
    internal void SetBusy(bool b)
    {
        Busy = b;
        Notify(nameof(Busy));
        Notify(nameof(Idle));
        Notify(nameof(Scanning));
        if (b)
            Report("处理中…", 0, false);
    }
    internal void Report(string text, double? value = null, bool log = true)
    {
        Status = text;
        Notify(nameof(Status));
        if (value != null)
        {
            Percent = Math.Clamp(value.Value, 0, 100);
            Notify(nameof(Percent));
        }
        if (log)
        {
            History = DateTime.Now.ToString("HH:mm:ss") + "  " + text + "\n" + History;
            if (History.Length > 60000)
                History = History[..60000];
            Notify(nameof(History));
        }
    }
    internal void Refresh()
    {
        Rows = Items.Select(x => new Row { Source = x, Check = x.status == "有更新" ? Find(checks, x.next) : null }).Where(x => x.Match(Filter, Query)).ToList();
        var all = Items.Where(x => x.status == "有更新").DistinctBy(x => x.next).Select(x => Find(checks, x.next)).ToList();
        Summary = $"{all.Count} 个新版   ·   库内 {Items.Count} 条   ·   无来源 {Items.Count(x => x.status == "无来源")}   ·   待核实或失败 {Items.Count(x => x.status is "待核实" or "查询失败")}";
        Totals = $"待核验 {all.Count(x => x == null)}    可覆盖 {all.Count(x => S(x, "status") == "可更新")}    仅同步 {all.Count(x => S(x, "status") == "仅同步数据库")}    BT 未完成 {all.Count(x => S(x, "status") == "BT 下载未完成")}    待补下 {all.Count(x => Flag(x, "fallback"))}    其他 {all.Count(x => x != null && !Ready(x) && !Flag(x, "fallback") && S(x, "status") != "BT 下载未完成")}";
        Notify(nameof(Rows));
        Notify(nameof(Summary));
        Notify(nameof(Totals));
    }
    internal List<Row> Pick(List<Row> selected, bool retry) =>
    (retry && selected.Count == 0 ? Rows : selected).Where(r => r.State == "有更新").DistinctBy(r => r.Source.next).ToList();
    internal (string message, Dictionary<string, string> tokens) Plan(List<Row> jobs)
    {
        var valid = jobs.Where(r => Ready(r.Check)).ToList();
        if (valid.Count == 0)
            throw new Exception("请先核验，再选择可入库条目。");
        int sync = valid.Count(r => r.Result == "仅同步数据库");
        return ($"覆盖 {valid.Count - sync} 个文件，仅同步数据库 {sync} 条，合并元数据 {valid.Count(r => S(r.Check, "merge_gid") != "")} 条，页数减少 {valid.Count(r => Convert.ToInt32(r.Check["pages"]) < Convert.ToInt32(r.Check["oldpages"]))} 条。\n\n操作无法撤销。{(config.Cleanup ? "成功后清理下载副本，可能影响做种。" : "保留下载副本。")}请完全退出 EMM，完成前不要重新启动。", valid.ToDictionary(r => S(r.Check, "gid"), r => S(r.Check, "token")));
    }
    internal void Invalidate(IEnumerable<Item> jobs)
    {
        foreach (var item in jobs)
            checks.Remove(item.next);
        Refresh();
    }
    internal async Task Reload(bool clear = false)
    {
        var items = await Task.Run(() => Evaluate(Read(), (D)LoadCache()["meta"]));
        if (clear)
            checks.Clear();
        Items = items;
        Refresh();
    }
    internal void Cancel() => cancel?.Cancel();
    internal async Task Check(bool partialScan)
    {
        using var token = new CancellationTokenSource();
        cancel = token;
        SetBusy(true);
        try
        {
            var prev = LoadCache();
            var books = Read();
            if (partialScan)
            {
                Items = Evaluate(books, (D)prev["meta"]);
                Refresh();
                books = PendingBooks(books, prev);
            }
            if (books.Count == 0)
            {
                Report("没有可检查的条目，未联网。", 100);
                return;
            }
            IProgress<(string, int)> p = new Progress<(string, int)>(v => Report(v.Item1, v.Item2));
            var result = await Task.Run(() => Scan(books, (s, i) => p.Report((s, i)), token.Token));
            token.Token.ThrowIfCancellationRequested();
            var current = Read();
            int retained = 0;
            if (partialScan)
                result = MergeReview(prev, result, books, out retained);
            token.Token.ThrowIfCancellationRequested();
            Save(result);
            checks.Clear();
            Items = Evaluate(current, (D)result["meta"]);
            Refresh();
            Report(partialScan ? $"已复查 {books.Count} 个来源，保留 {retained} 个未核实结果。" : "全库检查完成。", 100);
        }
        catch (OperationCanceledException) { Report("已取消，保留上次结果。"); }
        finally { cancel = null; SetBusy(false); }
    }
    internal async Task<string> RunWorker(string action, Dictionary<string, string> request = null)
    {
        config.Paths();
        var progress = new Progress<D>(e => Report(S(e, "text"), S(e, "kind") == "line" && Convert.ToInt32(e["total"]) > 0 ? 100d * Convert.ToInt32(e["n"]) / Convert.ToInt32(e["total"]) : null, S(e, "kind") != "pulse"));
        var output = await Task.Run(() => Worker(action, JS().Serialize((object)request ?? new D()), progress));
        string msg = S(output, "text");
        if (action == "verify")
        {
            checks = Find(output, "rows") ?? new();
            msg += $"    待整理 {S(output, "other")} 项    临时文件 {S(output, "temp")} 个";
        }
        if (action == "other")
            msg += "\n" + string.Join("\n", ((object[])output["paths"]).Cast<string>());
        if (action == "commit")
        foreach (var key in request.Keys)
            checks.Remove(key);
        if (action is "commit" or "resume" or "verify")
            await Reload(action == "resume");
        Report(msg, 100);
        return msg;
    }
}