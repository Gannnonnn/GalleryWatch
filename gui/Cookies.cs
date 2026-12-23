using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Windows.Forms;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Web.WebView2.Core;
partial class App {
 static string vault=Path.Combine(home,"GalleryWatch.cookies.local");
 static List<string[]> ParseCookies(string input){
  var rows=new List<string[]>();
  foreach(string line in input.Split('\n')){
   string t=line.TrimEnd('\r');if(t.StartsWith("#HttpOnly_"))t=t.Substring(10);
   if(t.StartsWith("#"))continue;
   string[] a=t.Split('\t');long exp;
   if(a.Length!=7||!(a[0]==".exhentai.org"||a[0]=="exhentai.org")||a[2]!="/"||!long.TryParse(a[4],out exp)||exp<0||exp>253402300799||a[6].Length==0||a[6].Any(c=>c<33||c==';'||c>126))continue;
   if(!new[]{"ipb_member_id","ipb_pass_hash","igneous","sl","sk","star","hath_perks"}.Contains(a[5]))continue;
   if(exp!=0&&exp<=DateTimeOffset.UtcNow.ToUnixTimeSeconds())continue;
   rows.Add(a);
  }
  if(!new[]{"ipb_member_id","ipb_pass_hash","igneous"}.All(n=>rows.Any(r=>r[5]==n)))throw new InvalidDataException("缺少有效的 ExHentai 登录项，请重新导出。");
  return rows;
 }
 static void ImportFile(string path){
  var rows=ParseCookies(File.ReadAllText(path));
  var bytes=Encoding.UTF8.GetBytes(string.Join("\n",rows.Select(a=>string.Join("\t",a))));
  var enc=ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser);
  string tmp=vault+".tmp";File.WriteAllBytes(tmp,enc);
  if(File.Exists(vault))File.Replace(tmp,vault,null);else File.Move(tmp,vault);
 }
 static List<string[]> Cookies(){
  return ParseCookies(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(vault),null,DataProtectionScope.CurrentUser)));
 }
 static async Task<bool> ApplyCookies(WebView2 w){
  if(!File.Exists(vault))return false;
  var rows=Cookies();var cm=w.CoreWebView2.CookieManager;
  foreach(var a in rows){
   var c=cm.CreateCookie(a[5],a[6],a[0],"/");c.IsSecure=true;c.IsHttpOnly=true;
   cm.AddOrUpdateCookie(c);
  }
  var found=await cm.GetCookiesAsync("https://exhentai.org/");
  if(!rows.All(a=>found.Any(c=>c.Name==a[5]&&c.Value==a[6])))throw new Exception("浏览器未接受全部登录项，请重新导入。");
  return true;
 }
 void ImportUI(){
  using(var d=new OpenFileDialog{Title="导入 ExHentai Cookie（Netscape）",Filter="Cookie 文件|*.txt|全部文件|*.*"}){
   if(d.ShowDialog(this)!=DialogResult.OK)return;
   try{ImportFile(d.FileName);foot.Text="已加密保存 ExHentai Cookie，下次打开下载队列时生效。";}
   catch{MessageBox.Show("无法导入，请检查 Netscape 文件格式、登录项有效期和目录写权限。");}
  }
 }
 static void CookieTest(string file){
  using(var f=new Form{Opacity=0,ShowInTaskbar=false})using(var w=new WebView2()){
   f.Controls.Add(w);var timer=new Timer{Interval=30000};timer.Tick+=(o,e)=>{Environment.ExitCode=9;f.Close();};
   f.Shown+=async(o,e)=>{try{
    timer.Start();if(file!="")ImportFile(file);
    Environment.ExitCode=2;var rows=Cookies();
    var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(home,"cache","GWCheck"));
    await w.EnsureCoreWebView2Async(env);Environment.ExitCode=3;
    await ApplyCookies(w);Environment.ExitCode=4;
    var data=(System.Collections.Generic.Dictionary<string,object>)LoadCache()["meta"];
    var x=Evaluate(Read(),data).First(i=>i.status=="有更新");
    w.NavigationCompleted+=async(a,b)=>{
     try{
      var value=JS().Deserialize<string>(await w.ExecuteScriptAsync(QueueWindow.script));
      Uri u;
      if(!Uri.TryCreate(value,UriKind.Absolute,out u)||!QueueWindow.TorrentHost(u)){Environment.ExitCode=5;}
      else{
       string hash=Path.GetFileNameWithoutExtension(u.AbsolutePath);
       var result=await Task.Run(()=>Post(new[]{new KeyValuePair<string,string>(x.next,new Uri(x.url).Segments[3].Trim('/'))}));
       var raw=Find(result,x.next);
       Environment.ExitCode=((System.Collections.IEnumerable)raw["torrents"]).Cast<Dictionary<string,object>>().Any(t=>S(t,"hash")==hash)?0:7;
      }
     }catch{Environment.ExitCode=6;}f.Close();
    };
    w.Source=new Uri("https://exhentai.org/gallerytorrents.php?gid="+x.next+"&t="+new Uri(x.url).Segments[3].Trim('/'));
   }catch(Exception ex){if(Environment.ExitCode==0)Environment.ExitCode=1;File.WriteAllText(Path.Combine(home,"cookie-test.log"),ex.GetType().Name);f.Close();}};
   Application.Run(f);timer.Dispose();
  }
 }
}


