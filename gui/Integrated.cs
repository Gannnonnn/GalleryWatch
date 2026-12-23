using System;
using System.IO;
using System.Drawing;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Collections.Generic;
using D=System.Collections.Generic.Dictionary<string,object>;
partial class App {
 D localRows=new D();
 bool working;
 bool Matches(Item x,string f){
  if(f=="全部"||x.status==f)return true;
  if(x.status!="有更新")return false;
  var d=Local(x);
  if(f=="待核验")return d==null;
  if(f=="可入库")return Ready(d);
  if(f=="待补下")return Flag(d,"fallback");
  if(f=="需复核")return d!=null&&!Ready(d)&&!Flag(d,"fallback")&&S(d,"status")!="BT 下载未完成";
  return S(d,"status")==f;
 }
 Label elapsed=new Label{Dock=DockStyle.Right,Width=116,TextAlign=ContentAlignment.MiddleCenter};
 Stopwatch timer=new Stopwatch();
 System.Windows.Forms.Timer ticker=new System.Windows.Forms.Timer{Interval=500};
 TableLayoutPanel workflow;
 Label selectedCount=Caption("已选 0 条");
 static Label Caption(string text){return new Label{Text=text,AutoSize=true,Margin=new Padding(7,7,7,0),ForeColor=Color.FromArgb(76,97,116)};}
 static Button ActionLink(string name,Action act){
  var b=Btn(name,96,act);
  b.FlatAppearance.BorderSize=0;b.BackColor=Color.Transparent;b.ForeColor=accent;b.Font=F(9.5f);b.Height=30;
  b.FlatAppearance.MouseOverBackColor=Color.FromArgb(217,237,236);
  b.FlatAppearance.MouseDownBackColor=Color.FromArgb(195,226,223);
  return b;
 }
 void SetSteps(bool enabled){
  foreach(Control c in workflow.Controls)if(c!=scan)c.Enabled=enabled;
 }
 void SetupSteps(TableLayoutPanel layout,Panel head){
  var menu=new ContextMenuStrip{Font=F(10),ShowImageMargin=false};
  menu.Items.Add("偏好设置…",null,(o,e)=>ShowSettings());
  menu.Items.Add("打开下载目录",null,(o,e)=>{if(Directory.Exists(config.Downloads))Process.Start("explorer.exe","\""+config.Downloads+"\"");else ShowSettings();});
  menu.Items.Add("导入 Cookie…",null,(o,e)=>ImportUI());
  menu.Items.Add(new ToolStripSeparator());
  menu.Items.Add("清理已入库副本…",null,(o,e)=>{if(Confirm("清理已完成批次中与库内一致的下载 CBZ，可能影响做种。"))Work("cleanup");});
  menu.Items.Add("恢复中断批次…",null,(o,e)=>{if(Confirm("请退出 EMM。继续完成中断的入库，旧批次按旧版逻辑恢复。"))Work("resume");});
  choose=Btn("设置与维护  ▾",142,()=>menu.Show(choose,0,choose.Height));
  choose.Anchor=AnchorStyles.Right|AnchorStyles.Top;choose.Location=new Point(head.ClientSize.Width-choose.Width,0);
  head.Controls.Add(choose);head.Resize+=(o,e)=>choose.Left=head.ClientSize.Width-choose.Width;
  workflow=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=7,RowCount=2,Margin=new Padding(3,2,3,6)};
  workflow.RowStyles.Add(new RowStyle(SizeType.Absolute,43));workflow.RowStyles.Add(new RowStyle(SizeType.Percent,100));
  for(int i=0;i<7;i++){
   workflow.ColumnStyles.Add(i%2==0?new ColumnStyle(SizeType.Percent,25):new ColumnStyle(SizeType.Absolute,34));
   if(i%2==1)workflow.Controls.Add(new Label{Text="→",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,Font=F(16,true),ForeColor=Color.FromArgb(86,127,138),Margin=Padding.Empty},i,0);
  }
  scan=Btn("01    检查更新",1,Run,true);
  download=Btn("02    下载所选",1,Download,true);
  var actions=new[]{scan,download,Btn("03    核验下载",1,()=>Work("verify"),true),Btn("04    原位更新所选",1,CommitSelection,true)};
  for(int i=0;i<actions.Length;i++){
   var b=actions[i];b.Dock=DockStyle.Fill;b.Margin=Padding.Empty;b.Font=F(11,true);b.FlatAppearance.BorderSize=0;
   workflow.Controls.Add(b,i*2,0);
  }
  review.Margin=Padding.Empty;review.Anchor=AnchorStyles.None;
  workflow.Controls.Add(review,0,1);
  missing=ActionLink("下载未下载更新",DownloadMissing);missing.Width=150;missing.Anchor=AnchorStyles.None;
  workflow.Controls.Add(missing,2,1);
  workflow.Controls.Add(Secondary("查看待整理",()=>Work("other"),"补下 Archive",RetryArchive),4,1);
  workflow.Controls.Add(Secondary("选中全部可更新",()=>ChooseReady(false),"仅选数据库同步",()=>ChooseReady(true)),6,1);
  layout.Controls.Add(workflow,0,2);
 }
 static Control Secondary(string first,Action a,string second,Action b){
  var group=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty};
  for(int i=0;i<2;i++){
   group.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
   var btn=ActionLink(i==0?first:second,i==0?a:b);btn.Dock=DockStyle.Fill;btn.Margin=Padding.Empty;
   group.Controls.Add(btn,i,0);
  }
  return group;
 }
 Label totals=new Label();
 TextBox history=new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Both,WordWrap=false,BackColor=Color.White,BorderStyle=BorderStyle.FixedSingle,Dock=DockStyle.Fill};
 D Local(Item x){return x.status=="有更新"?Find(localRows,x.next):null;}
 static bool Flag(D d,string key){return S(d,key)=="True";}
 static bool Ready(D d){return S(d,"token")!="";}
 static string Pages(D d){return d==null?"":(S(d,"oldpages")==""?"–":S(d,"oldpages"))+" → "+(S(d,"pages")==""?"–":S(d,"pages"));}
 static string Identity(D d){return S(d,"merge_gid")!=""?"合并元数据":S(d,"changed")==""?"":Flag(d,"changed")?"迁移":"保留";}
 string Detail(Item x){
  var d=Local(x);
  return x.b.title+"\r\n新版 GID "+x.next+"\r\n"+S(d,"status")+"  "+S(d,"detail")+"\r\n库内  "+x.b.path+"\r\n下载  "+S(d,"src")+(Flag(d,"keep_cover")?"\r\n保留自选封面":"");
 }
 void Totals(){
  var rows=items.Where(x=>x.status=="有更新").GroupBy(x=>x.next).Select(g=>Local(g.First())).ToList();
  totals.Text=String.Format("待核验 {0}    可覆盖 {1}    仅同步 {2}    BT 未完成 {3}    待补下 {4}    其他 {5}",rows.Count(x=>x==null),rows.Count(x=>S(x,"status")=="可更新"),rows.Count(x=>S(x,"status")=="仅同步数据库"),rows.Count(x=>S(x,"status")=="BT 下载未完成"),rows.Count(x=>Flag(x,"fallback")),rows.Count(x=>x!=null&&!Ready(x)&&!Flag(x,"fallback")&&S(x,"status")!="BT 下载未完成"));
 }
 void Log(string text){
  if(history.TextLength>60000)history.Text=history.Text.Substring(30000);
  history.AppendText(text+Environment.NewLine);
 }
 bool DefaultLibrary(){
  try{config.Paths();return true;}catch(Exception e){MessageBox.Show(this,e.Message+" 请检查偏好设置。");return false;}
 }
 void ChooseReady(bool sync){
  grid.ClearSelection();
  foreach(DataGridViewRow row in grid.Rows){
   var d=Local((Item)row.Tag);
   row.Selected=Ready(d)&&(!sync||S(d,"status")=="仅同步数据库");
  }
  foot.Text="已选 "+grid.SelectedRows.Count+" 条，仅选择当前列表中的核验通过项。";
 }
 List<Item> Pick(bool allIfEmpty){
  var rows=grid.SelectedRows.Cast<DataGridViewRow>();
  if(allIfEmpty&&grid.SelectedRows.Count==0)rows=grid.Rows.Cast<DataGridViewRow>();
  return rows.Select(r=>(Item)r.Tag).Where(x=>x.status=="有更新").GroupBy(x=>x.next).Select(g=>g.First()).ToList();
 }
 void CommitSelection(){
  var list=Pick(false).Select(Local).Where(Ready).ToList();
  if(list.Count==0){MessageBox.Show(this,"请先核验下载，再选择可更新的条目。");return;}
  int sync=list.Count(d=>S(d,"status")=="仅同步数据库");
  var msg=String.Format("覆盖 {0} 个文件，仅同步数据库 {1} 条，合并元数据 {2} 条，页数减少 {3} 条。\n\n直接覆盖原漫画，无法撤销。{4}\n请完全退出 EMM，完成前不要重新启动。",list.Count-sync,sync,list.Count(d=>S(d,"merge_gid")!=""),list.Count(d=>Convert.ToInt32(d["pages"])<Convert.ToInt32(d["oldpages"])),config.Cleanup?"成功后清理下载副本，可能影响做种。":"保留下载副本。");
  if(Confirm(msg))Work("commit",list.ToDictionary(d=>S(d,"gid"),d=>S(d,"token")));
 }
 bool Confirm(string msg){return MessageBox.Show(this,msg,"Gallery Watch",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes;}
 async void RetryArchive(){
  if(!DefaultLibrary())return;
  var ids=ArchiveRetries();
  var jobs=Pick(true).Where(x=>ids.Contains(x.next)&&Flag(Local(x),"fallback")).ToList();
  if(jobs.Count==0){MessageBox.Show(this,"请先核验下载，再选择待补下的项目。清空选择可补下当前列表全部待补项。");return;}
  if(!Confirm((config.DeleteBad?"复核并删除异常 BT 下载包，":"保留 BT 下载包，")+"打开 "+jobs.Count+" 个 Archive 报价，逐项确认支付。\n"+String.Join("\n",jobs.Take(6).Select(x=>x.next+"  "+x.b.title))))return;
  try{using(var q=new QueueWindow(jobs,true)){await q.BeginQueue(this);}}
  catch(Exception e){MessageBox.Show(this,e.Message);}
  AfterQueue(jobs);
 }
 void AfterQueue(List<Item> jobs){
  foreach(var x in jobs)localRows.Remove(x.next);
  Render();foot.Text="下载队列已关闭。整理为 CBZ 后点击“核验下载”。";
 }
 void SetWorking(bool value){
  if(value){timer.Restart();ticker.Start();elapsed.Text="处理中";}else{ticker.Stop();timer.Stop();elapsed.Text="耗时 "+timer.Elapsed.TotalSeconds.ToString("0.0")+" 秒";}
  working=value;SetSteps(!value);scan.Enabled=choose.Enabled=download.Enabled=missing.Enabled=review.Enabled=!value;
  grid.Enabled=filter.Enabled=search.Enabled=!value;
 }
 D Worker(string action,string request){
  var start=new ProcessStartInfo(Path.Combine(home,"runtime","python.exe"),"-I -B library_update.py --worker "+action){WorkingDirectory=home,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8};
  using(var p=Process.Start(start)){
   var errors=p.StandardError.ReadToEndAsync();
   p.StandardInput.WriteLine(request);p.StandardInput.Close();
   string line;D result=null;
   while((line=p.StandardOutput.ReadLine())!=null){
    var e=JS().Deserialize<D>(line);string kind=S(e,"kind"),msg=S(e,"text");
    if(kind=="err"||kind=="done"){result=e;continue;}
    BeginInvoke(new Action(()=>{
     if(kind!="pulse")Log(msg);
     foot.Text=msg;
     if(kind=="line"&&Convert.ToInt32(e["total"])>0)foot.Text=(100*Convert.ToInt32(e["n"])/Convert.ToInt32(e["total"]))+"%    "+msg;
     if(kind=="line"&&Convert.ToInt32(e["total"])>0)bar.Value=Math.Min(100,100*Convert.ToInt32(e["n"])/Convert.ToInt32(e["total"]));
    }));
   }
   p.WaitForExit();
   if(result==null||p.ExitCode!=0)throw new Exception("后台任务未完成。"+errors.Result);
   if(S(result,"kind")=="err")throw new Exception(S(result,"text"));
   return result;
  }
 }
 async void Work(string action,object request=null){
  if(working||cancel!=null||!DefaultLibrary())return;
  SetWorking(true);bar.Value=0;foot.Text="正在读取 EMM…";
  try{
   string input=JS().Serialize(request??new D());
   var result=await Task.Run(()=>Worker(action,input));
   string message=S(result,"text");
   if(action=="verify"){
    localRows=Find(result,"rows");RefreshList(Read());
    message+="    待整理 "+S(result,"other")+" 项    临时文件 "+S(result,"temp")+" 个    双击核验结果查看详情";
   }else if(action=="other"){
    var paths=((System.Collections.IEnumerable)result["paths"]).Cast<object>().Select(x=>x.ToString()).ToArray();
    foreach(string path in paths)Log(path);
    MessageBox.Show(this,message+"\n"+String.Join("\n",paths.Take(12))+(paths.Length>12?"\n全部路径见日志栏":""));
   }else{
    if(action=="commit"||action=="resume"){
     if(action=="resume")localRows.Clear();else foreach(var key in ((Dictionary<string,string>)request).Keys)localRows.Remove(key);
     RefreshList(Read());
    }
    MessageBox.Show(this,message,"操作完成");
   }
   bar.Value=100;foot.Text=message;Log(message);
  }catch(Exception ex){
   if(action=="commit"||action=="resume"||action=="verify"){localRows.Clear();Init();}
   foot.Text="操作中止，详情见日志";Log(ex.Message);MessageBox.Show(this,ex.Message,"未完成");
  }finally{SetWorking(false);}
 }
 void SetupLibrary(TableLayoutPanel layout){
  var line=new Panel{Dock=DockStyle.Fill};
  totals.Dock=DockStyle.Fill;totals.TextAlign=ContentAlignment.MiddleLeft;totals.ForeColor=accent;
  var logs=Btn("打开日志目录",132,()=>{var folder=config.LogPath();Directory.CreateDirectory(folder);Process.Start("explorer.exe","\""+folder+"\"");});
  logs.Dock=DockStyle.Right;line.Controls.AddRange(new Control[]{totals,elapsed,logs});
  ticker.Tick+=(s,e)=>elapsed.Text="已用 "+timer.Elapsed.ToString(@"hh\:mm\:ss");
  layout.Controls.Add(line,0,5);layout.Controls.Add(history,0,6);
 }
}
