using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Diagnostics;
using D=System.Collections.Generic.Dictionary<string,object>;
partial class App:Form {
 [DllImport("winsqlite3")] static extern int sqlite3_open_v2(byte[] p,out IntPtr db,int flags,IntPtr v);
 [DllImport("winsqlite3")] static extern int sqlite3_prepare_v2(IntPtr db,byte[] sql,int len,out IntPtr st,IntPtr tail);
 [DllImport("winsqlite3")] static extern int sqlite3_step(IntPtr st);
 [DllImport("winsqlite3")] static extern IntPtr sqlite3_column_text16(IntPtr st,int i);
 [DllImport("winsqlite3")] static extern int sqlite3_finalize(IntPtr st);
 [DllImport("winsqlite3")] static extern int sqlite3_close(IntPtr db);
 [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
 static string Col(IntPtr st,int i){return Marshal.PtrToStringUni(sqlite3_column_text16(st,i))??"";}
 static string home=AppDomain.CurrentDomain.BaseDirectory, cache=Path.Combine(home,"GalleryWatch.json");

 static JavaScriptSerializer JS(){return new JavaScriptSerializer{MaxJsonLength=50000000};}
 static string S(D d,string k){return d!=null&&d.ContainsKey(k)?Convert.ToString(d[k]):"";}
 static string stamp(){return DateTime.Now.ToString("yyyy-MM-dd HH:mm");}
 class Book {public string title,id,key,path;}
 class Item {public Book b;public string status,next="",url="",pages="",date="",detail="";}
 static List<Book> Read(){
  var list=new List<Book>();IntPtr db=IntPtr.Zero,st=IntPtr.Zero;
  try{
   if(sqlite3_open_v2(Encoding.UTF8.GetBytes(dbPath+"\0"),out db,1,IntPtr.Zero)!=0)throw new Exception("无法只读打开 EMM 数据库。请用“偏好设置”指定 database.sqlite。");
   if(sqlite3_prepare_v2(db,Encoding.UTF8.GetBytes("SELECT title,url,filepath FROM Mangas WHERE exist=1 ORDER BY title\0"),-1,out st,IntPtr.Zero)!=0)throw new Exception("未找到 EMM 的 Mangas 表或数据库正忙。");
   int rc;while((rc=sqlite3_step(st))==100){
    var m=Regex.Match(Col(st,1),@"^https?://(?:www\.)?(?:exhentai|e-hentai)\.org/g/([0-9]{1,10})/([a-zA-Z0-9]+)(?:/|$)",RegexOptions.IgnoreCase);
    var b=new Book{title=Col(st,0),path=Col(st,2),id=m.Groups[1].Value,key=m.Groups[2].Value};
    if(b.title=="")b.title=b.path;list.Add(b);
   }if(rc!=101)throw new Exception("EMM 数据库读取中断。");
  }finally{if(st!=IntPtr.Zero)sqlite3_finalize(st);if(db!=IntPtr.Zero)sqlite3_close(db);}
  return list;
 }
 static D LoadCache(){
  foreach(var p in new[]{cache,Path.Combine(home,"data","state.json")}){
   if(File.Exists(p)){var root=JS().Deserialize<D>(File.ReadAllText(p));if(root.ContainsKey("meta"))return root;}
  }return new D{{"meta",new D()}};
 }
 static void Save(D root){
  string tmp=cache+".tmp";File.WriteAllText(tmp,JS().Serialize(root),new UTF8Encoding(false));
  if(File.Exists(cache))File.Replace(tmp,cache,null);else File.Move(tmp,cache);
 }
 static bool Dead(D d){return S(d,"expunged")=="1"||S(d,"expunged").ToLowerInvariant()=="true";}
 static D Find(D m,string id){return m.ContainsKey(id)?m[id] as D:null;}
 static string Url(string id,string key){return Regex.IsMatch(id,@"^[0-9]+$")&&Regex.IsMatch(key,@"^[a-zA-Z0-9]+$")?"https://exhentai.org/g/"+id+"/"+key+"/":"";}
 static List<Item> Evaluate(List<Book> books,D m){
  var ids=new HashSet<string>(books.Select(b=>b.id));var list=new List<Item>();
  foreach(var b in books){
   var a=Find(m,b.id);var x=new Item{b=b,status="未检查",url=Url(b.id,b.key)};list.Add(x);
   if(b.id==""){x.status="无来源";continue;}
   if(a==null||S(a,"token")!=b.key)continue;
   x.date=S(a,"checked").Replace("T"," ");if(x.date.Length>16)x.date=x.date.Substring(0,16);
   if(S(a,"error")!=""){x.status="查询失败";x.detail=S(a,"error");continue;}
   var n=S(a,"current_gid");x.pages=S(a,"filecount");
   if(n==""||n=="0"||n==b.id){x.status=Dead(a)?"已下架":"无更新";continue;}
   x.next=n;var t=Find(m,n);string k=S(a,"current_key");
   if(t==null||S(t,"token")!=k||S(t,"error")!=""||Url(n,k)==""||S(a,"first_gid")==""||S(t,"first_gid")!=S(a,"first_gid")||S(t,"current_gid")!=n){
    x.status="待核实";x.detail="新版信息不完整或版本链未通过核对。"+S(t,"error");continue;}
   x.pages+=" → "+S(t,"filecount");x.url=Url(n,k);
   x.status=Dead(t)?"已下架":ids.Contains(n)?"新版已入库":"有更新";
  }return list;
 }
 static D Post(KeyValuePair<string,string>[] refs){
  var j=JS();var buf=Encoding.UTF8.GetBytes(j.Serialize(new {method="gdata",gidlist=refs.Select(p=>new object[]{long.Parse(p.Key),p.Value}).ToArray(),@namespace=1}));
  var r=(HttpWebRequest)WebRequest.Create("https://api.e-hentai.org/api.php");r.Method="POST";r.ContentType="application/json";r.UserAgent="GalleryWatch/1.9.1";r.Timeout=config.ApiTimeout*1000;r.ReadWriteTimeout=r.Timeout;r.ContentLength=buf.Length;r.AllowAutoRedirect=false;
  using(var w=r.GetRequestStream())w.Write(buf,0,buf.Length);
  using(var resp=r.GetResponse())using(var rd=new StreamReader(resp.GetResponseStream())){
   var d=j.Deserialize<D>(rd.ReadToEnd());if(!d.ContainsKey("gmetadata"))throw new Exception("API 未返回 Gallery 元数据。");
   var result=new D();foreach(D raw in (System.Collections.IEnumerable)d["gmetadata"])result[S(raw,"gid")]=raw;return result;
  }
 }
 static void Fetch(Dictionary<string,string> refs,D m,string stage,Action<string,int> progress,CancellationToken ct,int start,int width){
  var all=refs.ToArray();for(int i=0;i<all.Length;i+=config.Batch){
   ct.ThrowIfCancellationRequested();var batch=all.Skip(i).Take(config.Batch).ToArray();var data=Post(batch);
   foreach(var p in batch){
    var raw=Find(data,p.Key);var a=new D{{"gid",p.Key},{"token",p.Value},{"checked",stamp()}};
    if(raw==null||S(raw,"error")!=""||S(raw,"filecount")=="")a["error"]=S(raw,"error")==""?"缺少返回数据":S(raw,"error");
    else{
     if(stage=="核对新版"){
       var detail=new D();
       foreach(var field in new[]{"gid","token","title","title_jpn","posted","filesize","filecount","category","current_gid","first_gid","expunged","torrents","tags","rating"})if(raw.ContainsKey(field))detail[field]=raw[field];
       a["import"]=detail;
     }
     foreach(var f in new[]{"first_gid","current_gid","current_key","expunged","filecount"})a[f]=S(raw,f);
     foreach(var f in new[]{"first_gid","current_gid"})if(S(a,f)==""||S(a,f)=="0")a[f]=p.Key;
    }m[p.Key]=a;
   }
   int done=i+batch.Length;progress(stage+"  "+done+" / "+all.Length,start+width*done/all.Length);
   if(ct.WaitHandle.WaitOne((i/config.Batch+1)%config.RestEvery==0?Math.Max(config.Rest,config.Gap):config.Gap))ct.ThrowIfCancellationRequested();
  }
 }
 static D Scan(List<Book> books,Action<string,int> progress,CancellationToken ct){
  var refs=books.Where(b=>b.id!="").GroupBy(b=>b.id).ToDictionary(g=>g.Key,g=>g.First().key);
  if(refs.Count==0)throw new Exception("当前库没有有效的 Gallery 链接。");
  var m=new D();Fetch(refs,m,"查询来源",progress,ct,0,90);var targets=new Dictionary<string,string>();
  foreach(var p in refs){var a=Find(m,p.Key);string n=S(a,"current_gid"),k=S(a,"current_key");if(n!=p.Key&&Url(n,k)!=""&&n.Length<=10&&!refs.ContainsKey(n))targets[n]=k;}
  Fetch(targets,m,"核对新版",progress,ct,90,10);ct.ThrowIfCancellationRequested();
  if(m.Values.Cast<D>().All(a=>S(a,"error")!=""))throw new Exception("全部请求均未取得有效元数据。");
  return new D{{"meta",m},{"last_complete",stamp()}};
 }
 DataGridView grid=new DataGridView();TextBox search=new TextBox();ComboBox filter=new ComboBox();Label info=new Label(),foot=new Label(),summary=new Label();ProgressBar bar=new ProgressBar();
 static List<Book> PendingBooks(List<Book> books,D previous){
  return Evaluate(books,(D)previous["meta"]).Where(x=>x.status=="有更新").GroupBy(x=>x.b.id).Select(g=>g.First().b).ToList();
 }
 static D MergeReview(D previous,D fresh,List<Book> checkedBooks,out int retained){
  var merged=new D((D)previous["meta"]);var delta=(D)fresh["meta"];
  retained=0;
  foreach(var x in Evaluate(checkedBooks,delta)){
   if(x.status=="查询失败"||x.status=="待核实"||x.status=="未检查"){retained++;continue;}
   merged[x.b.id]=delta[x.b.id];
   if(x.next!="")merged[x.next]=delta[x.next];
  }
  var result=new D(previous);result["meta"]=merged;result["last_review"]=stamp();return result;
 }
 CheckBox review=new CheckBox{Text="仅检查已有更新",AutoSize=true,Margin=new Padding(6,8,8,0)};
 Button scan,choose;CancellationTokenSource cancel;List<Item> items=new List<Item>();D root;
 static Color ink=Color.FromArgb(27,42,61),accent=Color.FromArgb(0,112,105);
 static Font F(float n,bool bold=false){return new Font("Microsoft YaHei UI",n,bold?FontStyle.Bold:FontStyle.Regular);}
 static Button Btn(string name,int w,Action act,bool primary=false){
  var b=new Button{Text=name,Width=w,Height=36,FlatStyle=FlatStyle.Flat,BackColor=primary?accent:Color.White,ForeColor=primary?Color.White:ink,Cursor=Cursors.Hand,Margin=new Padding(4,0,4,0)};
  b.FlatAppearance.BorderColor=primary?accent:Color.FromArgb(209,217,226);b.Click+=(o,e)=>act();return b;
 }
 Item Selected(){return grid.CurrentRow==null?null:grid.CurrentRow.Tag as Item;}
 void Open(bool original){var x=Selected();if(x==null)return;var url=original?Url(x.b.id,x.b.key):x.url;if(url!="")try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}catch(Exception e){foot.Text=e.Message;}}
 void Render(){
  string q=search.Text.Trim(),status=filter.Text;grid.Rows.Clear();grid.SuspendLayout();
  foreach(var x in items.Where(t=>Matches(t,status)&&(t.b.title+" "+t.b.id+" "+t.next+" "+t.b.path).IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0)){
   var d=Local(x);string state=d==null?(x.status=="有更新"?"待核验":""):S(d,"status");
   string title=(Flag(d,"archive")?"【Archive】":Flag(d,"multi")?"【多文件】":"")+x.b.title;
   var row=grid.Rows[grid.Rows.Add(x.status,state,title,x.b.id,x.next,x.pages,Pages(d),Identity(d),x.date)];row.Tag=x;
   if(d!=null){row.Cells[1].Style.ForeColor=Ready(d)?accent:Flag(d,"fallback")?Color.Firebrick:Color.Sienna;row.Cells[1].ToolTipText=Detail(x);}
   row.Cells[0].Style.ForeColor=x.status=="有更新"?accent:x.status=="无更新"?Color.SlateGray:Color.Sienna;
   row.Cells[2].ToolTipText=x.b.title+"\n"+x.b.path+"\n"+x.detail;
  }grid.ResumeLayout();grid.ClearSelection();Totals();if(cancel==null&&!working)foot.Text="显示 "+grid.Rows.Count+" 条    ·    Ctrl / Shift 多选下载，双击核验列查看详情，其余列打开网页";
 }
 void RefreshList(List<Book> books){
  items=Evaluate(books,(D)root["meta"]);var count=items.Where(x=>x.status=="有更新").Select(x=>x.next).Distinct().Count();
  summary.Text=String.Format("{0} 个新版待查看     /     {1} 条库内记录     ·     {2} 无来源     ·     {3} 查询失败或待核实",count,books.Count,items.Count(x=>x.status=="无来源"),items.Count(x=>x.status=="查询失败"||x.status=="待核实"));
  string date=S(root,"last_complete").Replace("T"," ");info.Text=date==""?"尚未全库扫描":"全库  "+date.Substring(0,Math.Min(date.Length,16));
  if(S(root,"last_review")!="")info.Text+="    复查  "+S(root,"last_review");
  filter.SelectedItem=count>0||localRows.Count>0||working?"有更新":"全部";Render();
 }
 void Init(){
  try{root=LoadCache();RefreshList(Read());if(S(root,"last_complete")=="")foot.Text="点击第一步“检查更新”，仅发送 Gallery ID 和令牌。";}catch(Exception e){foot.Text=e.Message;}
 }
 async void Run(){
  if(cancel!=null){cancel.Cancel();foot.Text="正在取消，等待当前请求结束…";return;}
  bool partialScan=review.Checked;review.Enabled=false;SetSteps(false);
  cancel=new CancellationTokenSource();var ct=cancel.Token;scan.Text="01    取消扫描";missing.Enabled=download.Enabled=false;choose.Enabled=false;bar.Value=0;foot.Text="正在读取 EMM…";Log(review.Checked?"开始复查已有更新":"开始检查全库");
  try{
   var books=Read();
   if(partialScan){
    root=LoadCache();RefreshList(books);books=PendingBooks(books,root);
    if(books.Count==0){bar.Value=100;foot.Text="当前没有可复查的更新，未联网。取消勾选可检查全库。";return;}
   }
   var result=await Task.Run(()=>Scan(books,(s,i)=>BeginInvoke(new Action(()=>{foot.Text=(partialScan?"复查 · ":"")+s;bar.Value=i;Log(foot.Text);})),ct));
   ct.ThrowIfCancellationRequested();var current=Read();int retained=0;
   if(partialScan)result=MergeReview(root,result,books,out retained);
   ct.ThrowIfCancellationRequested();Save(result);localRows.Clear();root=result;RefreshList(current);bar.Value=100;
   foot.Text=partialScan?String.Format("复查 {0} 个来源，{1} 个未能核实并保留上次结果。其余库内记录未重新查询。",books.Count,retained):"扫描完成，已保存结果。双击条目打开 Gallery。";
  }catch(OperationCanceledException){foot.Text="扫描已取消，保留上次结果。";}catch(Exception e){foot.Text="扫描失败，保留上次结果。"+e.Message;}
  finally{Log(foot.Text);SetSteps(true);cancel.Dispose();cancel=null;review.Enabled=true;scan.Text="01    检查更新";missing.Enabled=download.Enabled=true;choose.Enabled=true;}
 }
 public App(){
  Text="Gallery Watch  ·  漫画库更新";Font=F(10);ForeColor=ink;BackColor=Color.FromArgb(245,248,250);MinimumSize=new Size(1160,680);Size=new Size(1440,920);StartPosition=FormStartPosition.CenterScreen;Padding=new Padding(20,15,20,12);
  var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=9};Controls.Add(layout);
  foreach(int h in new[]{48,31,90,44,0,40,100,10,32})layout.RowStyles.Add(h==0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,h));
  var head=new Panel{Dock=DockStyle.Fill};layout.Controls.Add(head,0,0);
  head.Controls.Add(new Label{Text="Gallery Watch",Font=F(19,true),AutoSize=true,Dock=DockStyle.Left});
  review.Checked=config.Review;SetupSteps(layout,head);
  var stats=new Panel{Dock=DockStyle.Fill};layout.Controls.Add(stats,0,1);
  info.Dock=DockStyle.Right;info.Width=388;info.Font=F(9);info.TextAlign=ContentAlignment.TopRight;
  summary.Dock=DockStyle.Fill;summary.Font=F(11,true);summary.ForeColor=accent;stats.Controls.AddRange(new Control[]{summary,info});
  var tools=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Padding=new Padding(0,4,0,0)};layout.Controls.Add(tools,0,3);
  filter.DropDownStyle=ComboBoxStyle.DropDownList;filter.Width=148;filter.Items.AddRange(new[]{"有更新","待核验","可入库","仅同步数据库","BT 下载未完成","待补下","需复核","全部","无更新","新版已入库","已下架","无来源","查询失败","待核实","未检查"});
  search.Width=236;
  tools.Controls.AddRange(new Control[]{Caption("筛选"),filter,Caption("搜索"),search,
   ActionLink("打开原版",()=>Open(true)),ActionLink("打开目标页",()=>Open(false)),ActionLink("复制链接",()=>{var x=Selected();if(x!=null&&x.url!=""){Clipboard.SetText(x.url);foot.Text="已复制 Gallery 链接";}}),selectedCount});
  grid.SelectionChanged+=(o,e)=>selectedCount.Text="已选 "+grid.SelectedRows.Count+" 条";
  filter.SelectedIndexChanged+=(o,e)=>Render();search.TextChanged+=(o,e)=>Render();
  grid.Dock=DockStyle.Fill;grid.ReadOnly=true;grid.AllowUserToAddRows=false;grid.AllowUserToDeleteRows=false;grid.RowHeadersVisible=false;grid.SelectionMode=DataGridViewSelectionMode.FullRowSelect;grid.MultiSelect=true;grid.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(248,250,252);grid.BackgroundColor=Color.White;grid.BorderStyle=BorderStyle.None;grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;grid.GridColor=BackColor;
  grid.EnableHeadersVisualStyles=false;grid.ColumnHeadersDefaultCellStyle.BackColor=Color.FromArgb(226,235,240);grid.ColumnHeadersDefaultCellStyle.ForeColor=ink;grid.ColumnHeadersHeight=38;grid.RowTemplate.Height=34;grid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(211,239,234);grid.DefaultCellStyle.SelectionForeColor=ink;
  int[] widths={94,155,0,84,84,105,105,105,155};int i=0;foreach(string h in new[]{"线上状态","下载核验","作品标题","原 GID","新 GID","线上页数","本地页数","书籍标识","检查时间"}){int c=grid.Columns.Add("c"+i,h);if(widths[i]>0)grid.Columns[c].Width=widths[i];else grid.Columns[c].AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;i++;}
  grid.CellDoubleClick+=(o,e)=>{if(e.RowIndex<0)return;var x=(Item)grid.Rows[e.RowIndex].Tag;if(e.ColumnIndex==1)MessageBox.Show(this,Detail(x),"核验详情");else Open(false);};
  SetupLibrary(layout);layout.Controls.Add(grid,0,4);bar.Dock=DockStyle.Fill;layout.Controls.Add(bar,0,7);foot.Dock=DockStyle.Fill;foot.TextAlign=ContentAlignment.MiddleLeft;layout.Controls.Add(foot,0,8);
  FormClosing+=(o,e)=>{if(working){e.Cancel=true;foot.Text="请等待当前任务结束再关闭。";return;}if(cancel!=null)cancel.Cancel();};Init();
 }
 [STAThread] static void Main(string[] args){
  bool setup=!File.Exists(preferences);
  if(!setup)try{config=LoadOptions(preferences);}catch(Exception ex){
   if(args.Length>0){Environment.ExitCode=1;return;}
   MessageBox.Show("请重新配置设置。"+ex.Message);setup=true;
  }
  if(args.Length==1&&(args[0]=="--pending-gids"||args[0]=="--missing-gids")){
   try{
    var all=Evaluate(Read(),(D)LoadCache()["meta"]);
    var pending=(args[0]=="--missing-gids"?MissingDownloads(all):all).Where(x=>x.status=="有更新").Select(x=>x.next).Distinct().ToArray();
    using(var output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)))output.Write(JS().Serialize(pending));
   }catch(Exception){Environment.ExitCode=1;}
   return;
  }
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
  if(args.Length>1&&args[0]=="--archive-retry"){
   try{
    var requested=new HashSet<string>(args.Skip(1));
    var allowed=ArchiveRetries();
    var jobs=Evaluate(Read(),(D)LoadCache()["meta"]).Where(x=>x.status=="有更新"&&requested.Contains(x.next)&&allowed.Contains(x.next)).GroupBy(x=>x.next).Select(g=>g.First()).ToList();
    if(jobs.Count!=requested.Count){Environment.ExitCode=2;return;}
    using(var q=new QueueWindow(jobs,true)){q.BeginQueue(null).GetAwaiter().GetResult();}
   }catch(Exception ex){MessageBox.Show(ex.Message,"Archive 补下");Environment.ExitCode=1;}
   return;
  }
  if(args.Length>=1&&args[0]=="--cookie-test"){CookieTest(args.Length>1?args[1]:"");return;}
  if(args.Length==1&&args[0]=="--test"){
   try{using(var a=new App()){
    var books=Read();var sample=books.Where(b=>b.id!="").Take(3).ToList();var change=a.items.FirstOrDefault(x=>x.status=="有更新");if(change!=null)sample.Add(change.b);
    a.ShowInTaskbar=false;a.Opacity=0;a.Show();Application.DoEvents();if(a.grid.Width<800||a.grid.Height<150)throw new Exception("Layout error");a.Hide();var check=Scan(sample,(s,i)=>{},CancellationToken.None);var test=Evaluate(sample,(D)check["meta"]);if(!File.Exists(Path.Combine(home,"data","state.json"))&&!File.Exists(cache)){Save(check);if(((D)LoadCache()["meta"]).Count<sample.Count)throw new Exception("Cache error");}
    File.WriteAllText(Path.Combine(home,"test.log"),"grid="+a.grid.Rows.Count+" books="+books.Count+" online="+String.Join(",",test.Select(x=>x.status))+" "+String.Join(" ",a.items.GroupBy(x=>x.status).Select(g=>g.Key+g.Count())));
   }}catch(Exception e){File.WriteAllText(Path.Combine(home,"test.log"),e.ToString());Environment.ExitCode=1;}return;
  }
  bool first;using(var mutex=new Mutex(true,@"Local\GalleryWatchEMM1",out first)){if(first){
   if(setup)using(var dlg=new Preferences()){dlg.StartPosition=FormStartPosition.CenterScreen;if(dlg.ShowDialog()!=DialogResult.OK)return;}
   Application.Run(new App());
  }else MessageBox.Show("Gallery Watch 已在运行。");}
 }
}




