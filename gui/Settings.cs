using System;
using System.Drawing;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Diagnostics;
using D=System.Collections.Generic.Dictionary<string,object>;
partial class App {
 static string preferences {get{return Path.Combine(home,"GalleryWatch.settings.json");}}
 static string Roaming {get{return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);}}
 static Options config=new Options();
 static string dbPath {get{return Path.Combine(config.Emm,"database.sqlite");}}
 public class Options {
  public string Downloads="",Library="",Emm=Path.Combine(Roaming,"exhentai-manga-manager"),Torrents=Path.Combine(Roaming,"BitComet","archive"),User="admin";
  public int Strategy=0,Port=0,ApiTimeout=25,WebTimeout=12,TorrentTimeout=30,Batch=25,Gap=350,RestEvery=4,Rest=5200,Dispatch=1800;
  public bool Cleanup=false,Review=false,ArchiveFolder=true,DeleteBad=false,PreserveCover=true,ConfirmBT=true;
  public string LogPath(){return Path.Combine(home,"logs");}
  public string WorkPath(){return Path.Combine(home,"cache","import");}
  public void Bounds(){
   if(Strategy<0||Strategy>2||Port<0||Port>65535||ApiTimeout<5||ApiTimeout>180||WebTimeout<5||WebTimeout>180||TorrentTimeout<10||TorrentTimeout>300||Batch<1||Batch>25||Gap<350||Gap>30000||RestEvery<1||RestEvery>4||Rest<5200||Rest>120000||Dispatch<1800||Dispatch>60000)throw new Exception("参数超出设置范围，请重新配置。");
  }
  public void Paths(){
   ValidateFolder(Downloads,"下载目录");ValidateFolder(Library,"漫画库");ValidateFolder(Emm,"EMM 数据目录");
   if(Overlap(Downloads,Library)||Overlap(Downloads,Emm)||Overlap(Library,Emm))throw new Exception("下载目录、漫画库和 EMM 数据目录不能相同或互相包含。");
   if(Overlap(WorkPath(),Downloads)||Overlap(WorkPath(),Library)||Overlap(WorkPath(),Emm))throw new Exception("入库暂存目录请独立存放。");
   foreach(string n in new[]{"database.sqlite","metadata.sqlite","collectionList.json"})if(!File.Exists(Path.Combine(Emm,n)))throw new Exception("EMM 数据目录缺少 "+n);
  }
 }
 static bool Overlap(string a,string b){
  a=Path.GetFullPath(a).TrimEnd('\\')+"\\";b=Path.GetFullPath(b).TrimEnd('\\')+"\\";
  return a.StartsWith(b,StringComparison.OrdinalIgnoreCase)||b.StartsWith(a,StringComparison.OrdinalIgnoreCase);
 }
 static void ValidateFolder(string path,string title){
  if(String.IsNullOrWhiteSpace(path)||!System.Text.RegularExpressions.Regex.IsMatch(path,@"^[a-zA-Z]:\\")||!Directory.Exists(path)||Path.GetFullPath(path).TrimEnd('\\').Length<3)throw new Exception("请选择存在的本地"+title+"，不能使用磁盘根目录。");
 }
 static void StoreOptions(Options o,string path){
  string tmp=path+".tmp";File.WriteAllText(tmp,JS().Serialize(o),new UTF8Encoding(false));
  if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
 }
 static Options LoadOptions(string path){
  var o=JS().Deserialize<Options>(File.ReadAllText(path));o.Bounds();return o;
 }
 static string ZipTarget(string root,string suggested){
  ValidateFolder(root,"下载目录");
  string name=Path.GetFileNameWithoutExtension(suggested);
  if(String.IsNullOrWhiteSpace(name)||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)throw new Exception("Archive 文件名异常。");
  for(int i=0;i<9999;i++){
   var target=Path.Combine(root,name+(i==0?"":" ("+i+")")+".zip");
   if(!File.Exists(target)&&!Directory.Exists(target)&&!File.Exists(Path.ChangeExtension(target,".cbz"))&&!File.Exists(target+".crdownload"))return target;
  }
  throw new Exception("同名文件过多。");
 }
 class Preferences:Form {
  TabControl tabs=new TabControl();
  Dictionary<string,Control> fields=new Dictionary<string,Control>();
  TabPage page;int y;
  void Page(string name,string heading,string help){
   page=new TabPage(name){BackColor=Color.White,AutoScroll=true};tabs.TabPages.Add(page);
   page.Controls.Add(new Label{Text=heading,Font=F(14,true),ForeColor=accent,Left=20,Top=16,Width=695,Height=32});
   page.Controls.Add(new Label{Text=help,ForeColor=Color.SlateGray,Left=22,Top=54,Width=684,Height=48});y=108;
  }
  void Field(string key,string label,Control c){
   fields.Add(key,c);page.Controls.Add(new Label{Text=label,Left=22,Top=y+4,Width=174,Height=26});
   c.Left=200;c.Top=y;page.Controls.Add(c);y+=42;
  }
  void Folder(string key,string label){
   var box=new TextBox{Width=407};
   var pick=Btn("浏览…",80,()=>{using(var dlg=new FolderBrowserDialog{Description=label,SelectedPath=box.Text,ShowNewFolderButton=true})if(dlg.ShowDialog(this)==DialogResult.OK)box.Text=dlg.SelectedPath;});
   pick.SetBounds(619,y-3,82,32);page.Controls.Add(pick);Field(key,label,box);
  }
  void Number(string key,string label,int lo,int hi,string note){
   page.Controls.Add(new Label{Text=note,ForeColor=Color.SlateGray,Left=370,Top=y+4,Width=330,Height=28});
   Field(key,label,new NumericUpDown{Width=125,Minimum=lo,Maximum=hi,ThousandsSeparator=key!="Port"});
  }
  void Toggle(string key,string label){
   var c=new CheckBox{Text=label,Width=674,Height=35,Left=22,Top=y};
   fields.Add(key,c);page.Controls.Add(c);y+=42;
  }
  public void Fill(Options o){
   foreach(var pair in fields){
    var v=typeof(Options).GetField(pair.Key).GetValue(o);var c=pair.Value;
    if(pair.Key=="Port")c.Text=(int)v==0?"":v.ToString();else if(c is ComboBox)((ComboBox)c).SelectedIndex=(int)v;else if(c is CheckBox)((CheckBox)c).Checked=(bool)v;else if(c is NumericUpDown)((NumericUpDown)c).Value=(int)v;else c.Text=(string)v;
   }
  }
  public Options Collect(){
   var o=new Options();
   foreach(var pair in fields){
    var c=pair.Value;object value;
    if(pair.Key=="Port"){
     string port=c.Text.Trim();int number=0;
     if(port!=""&&(!int.TryParse(port,out number)||number<1||number>65535))throw new Exception("WebUI 端口应为 1 到 65535 的整数，未使用 BT 时可留空。");
     value=number;
    }else if(c is ComboBox)value=((ComboBox)c).SelectedIndex;else if(c is CheckBox)value=((CheckBox)c).Checked;else if(c is NumericUpDown)value=(int)((NumericUpDown)c).Value;
    else {var s=c.Text.Trim().Trim('"');if(pair.Key=="User"||s=="")value=s;
     else{
      s=Environment.ExpandEnvironmentVariables(s).Replace('/','\\');
      if(!System.Text.RegularExpressions.Regex.IsMatch(s,@"^[a-zA-Z]:\\"))throw new Exception("目录请填写本地完整路径。");
      value=Path.GetFullPath(s).TrimEnd('\\');
     }}
    typeof(Options).GetField(pair.Key).SetValue(o,value);
   }
   return o;
  }
  void SaveForm(){
   try{
    var o=Collect();o.Bounds();o.Paths();
    if(Directory.Exists(o.Torrents))ValidateFolder(o.Torrents,"种子缓存目录");
    if(o.Strategy!=2&&(o.Torrents==""||!Directory.Exists(o.Torrents))){
     if(MessageBox.Show(this,"未找到 BitComet 种子缓存，BT 分块核验将不可用。仍保存吗？","路径提示",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
    }
    if(o.User.Contains(":")||o.User.Contains("\n")||o.User.Contains("\r"))throw new Exception("WebUI 用户名格式不正确。");
    if(config.Library!=""&&(config.Library!=o.Library||config.WorkPath()!=o.WorkPath()||config.Emm!=o.Emm||config.Downloads!=o.Downloads)){
     if(Directory.Exists(config.WorkPath()))foreach(string file in Directory.EnumerateDirectories(config.WorkPath()).Select(dir=>Path.Combine(dir,"plan.json")).Where(File.Exists)){
      string state=S(JS().Deserialize<D>(File.ReadAllText(file)),"state");
      if(state=="applying"||state=="restoring")throw new Exception("旧目录有中断批次，先恢复后再切换目录。");
     }
     if(MessageBox.Show(this,"更换目录不会搬移旧文件或现有任务。新目录从下一次操作开始使用。继续？","更换目录",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
    }
    StoreOptions(o,preferences);config=o;DialogResult=DialogResult.OK;
   }catch(Exception e){MessageBox.Show(this,e.Message,"无法保存设置");}
  }
  public Preferences(){
   Text="Gallery Watch  ·  "+(File.Exists(preferences)?"偏好设置":"首次配置");Font=F(10);ForeColor=ink;
   ClientSize=new Size(760,545);FormBorderStyle=FormBorderStyle.FixedDialog;StartPosition=FormStartPosition.CenterParent;MaximizeBox=false;MinimizeBox=false;
   tabs.SetBounds(14,14,732,460);tabs.ItemSize=new Size(134,34);tabs.SizeMode=TabSizeMode.Fixed;Controls.Add(tabs);
   Page("目录","文件与数据库","下载目录供 BT、Archive 和核验共用。漫画库请选择现有漫画根目录。修改路径不会搬移文件。");
   Folder("Downloads","下载目录");Folder("Library","漫画库根目录");Folder("Emm","EMM 数据目录");Folder("Torrents","BitComet 种子缓存");
   page.Controls.Add(new Label{Text="程序目录下的 cache 存放缓存和入库暂存文件，logs 存放运行日志。\n入库成功后自动清理临时副本。中断时请保留缓存并恢复批次。",Left=22,Top=y,Width=676,Height=49,ForeColor=Color.SlateGray});
   Page("下载","BitComet 与 Archive","仅连接本机 127.0.0.1。密码仅在提交任务时输入，不写入设置。Archive 的 GP 支付始终由你确认。");
   var strategy=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=365};
   strategy.Items.AddRange(new[]{"优先 BT，无有效种子时转 Archive","仅 BT，无有效种子时暂停","直接打开 Archive 报价"});
   Field("Strategy","普通下载策略",strategy);
   page.Controls.Add(new Label{Text="使用 BT 时填写 BitComet 中的实际端口",ForeColor=Color.SlateGray,Left=365,Top=y+4,Width=335,Height=28});
   Field("Port","WebUI 端口",new TextBox{Width=125,MaxLength=5});Field("User","WebUI 默认用户名",new TextBox{Width=230});
   Number("WebTimeout","WebUI 超时（秒）",5,180,"连接及读取超时");Number("TorrentTimeout","种子请求超时（秒）",10,300,"等待站点返回种子文件");
   Toggle("ConfirmBT","提交每批 BT 任务前确认保存目录");Toggle("ArchiveFolder","Archive ZIP 直接保存至下载目录，遇同名文件自动编号");
   Page("检查与节奏","扫描范围和请求间隔","所有操作仍手动触发。批量查询串行执行，范围限制用于防止设置过快。数值越大，等待时间越长。");
   Toggle("Review","启动时默认勾选「仅检查已有更新」");
   Number("Batch","每批 Gallery 数",1,25,"每批最多 25 个");Number("ApiTimeout","API 超时（秒）",5,180,"默认 25 秒");
   Number("Gap","批次间隔（毫秒）",350,30000,"普通批次结束后等待");Number("RestEvery","每隔几批长暂停",1,4,"最多连续 4 批");
   Number("Rest","长暂停（毫秒）",5200,120000,"代替该次普通间隔");Number("Dispatch","BT 提交间隔（毫秒）",1800,60000,"两个成功提交的任务之间");
   Page("入库与清理","文件处理偏好","旧漫画直接覆盖，成功后不留旧档。仅在写入期间暂存数据库和合集。所有入库仍需手动确认。");
   Toggle("Cleanup","入库成功后自动删除与库内完全一致的下载 CBZ，可能影响做种");
   Toggle("DeleteBad","补下 Archive 前删除已核实有问题的 BT 下载包");
   Toggle("PreserveCover","保留 EMM 已设置的自选封面");
   page.Controls.Add(new Label{Text="完整性检查、避免重复入库、版本链核对与中断保护始终开启。\\n设置保存在程序目录，仅本机生效。分享程序时请分发原始 ZIP。".Replace("\\n","\n"),Left=24,Top=y+12,Width=664,Height=66,ForeColor=Color.SlateGray});
   var reset=Btn("恢复默认参数",152,()=>{var o=new Options();var v=Collect();o.Port=v.Port;o.Downloads=v.Downloads;o.Library=v.Library;o.Emm=v.Emm;o.Torrents=v.Torrents;Fill(o);});
   var cancel=Btn("取消",96,()=>DialogResult=DialogResult.Cancel);
   var save=Btn("保存设置",120,SaveForm,true);
   reset.Location=new Point(15,490);cancel.Location=new Point(516,490);save.Location=new Point(624,490);
   Controls.AddRange(new Control[]{reset,cancel,save});CancelButton=cancel;Fill(config);
  }
 }
 void ShowSettings(){
  using(var dialog=new Preferences())if(dialog.ShowDialog(this)==DialogResult.OK){
   localRows.Clear();items.Clear();grid.Rows.Clear();review.Checked=config.Review;Init();Log("设置已保存，下载目录  "+config.Downloads);
  }
 }
}
