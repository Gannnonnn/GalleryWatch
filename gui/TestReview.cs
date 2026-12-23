using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;
using D=System.Collections.Generic.Dictionary<string,object>;
class TestReview {
 [STAThread] static void Main(){App.TestReviewScope();}
}
partial class App {
 static D Sample(string id,string next){
  return new D{{"token","abc"},{"first_gid","1"},{"current_gid",next},{"current_key","abc"},{"filecount","10"}};
 }
 public static void TestReviewScope(){
  var book=new Book{id="1",key="abc"};
  var books=new List<Book>{book,book,new Book{id="3",key="abc"}};
  var m=new D{{"1",Sample("1","2")},{"2",Sample("2","2")},{"3",Sample("3","3")}};
  var old=new D{{"meta",m},{"last_complete","old"}};
  var scope=PendingBooks(books,old);
  if(scope.Count!=1||scope[0]!=book)throw new Exception("scope");
  int kept;
  var delta=new D{{"1",Sample("1","4")}};
  var fresh=new D{{"meta",delta}};
  var r=MergeReview(old,fresh,scope,out kept);
  if(kept!=1||PendingBooks(books,r).Count!=1)throw new Exception("failed target");
  delta["4"]=Sample("4","4");
  r=MergeReview(old,fresh,scope,out kept);
  if(kept!=0||S(r,"last_complete")!="old"||((D)r["meta"])["3"]!=m["3"]||Evaluate(books,(D)r["meta"])[0].next!="4"||m.ContainsKey("4"))throw new Exception("merge");
  books.Add(new Book{id="4",key="abc"});
  if(PendingBooks(books,r).Count!=0)throw new Exception("already imported");
  delta["1"]=Sample("1","1");
  if(PendingBooks(books,MergeReview(old,fresh,scope,out kept)).Count!=0)throw new Exception("no update");
  config=LoadOptions(preferences);
  config.Paths();
  using(var dlg=new Preferences()){
   dlg.ShowInTaskbar=false;dlg.Opacity=0;dlg.Show();Application.DoEvents();
   dlg.Fill(new Options());
   if(dlg.Collect().Port!=0)throw new Exception("fresh port");
   var tabs=dlg.Controls.OfType<TabControl>().Single();
   for(int i=0;i<tabs.TabPages.Count;i++){
    tabs.SelectedIndex=i;Application.DoEvents();if(tabs.SelectedTab.VerticalScroll.Visible||tabs.SelectedTab.HorizontalScroll.Visible)throw new Exception("settings overflow "+i);
    using(var bmp=new System.Drawing.Bitmap(dlg.Width,dlg.Height)){
     dlg.DrawToBitmap(bmp,new System.Drawing.Rectangle(0,0,bmp.Width,bmp.Height));
     bmp.Save("config"+i+".png");
    }
   }
   dlg.Fill(config);var v=dlg.Collect();if(v.Port!=config.Port)throw new Exception("saved port");v.Paths();v.Bounds();
   string name=System.IO.Path.GetTempFileName();
   try{
    v.Port=16431;v.Cleanup=false;v.Review=true;v.Downloads=System.IO.Path.GetTempPath().TrimEnd('\\');
    StoreOptions(v,name);
    var prefs=LoadOptions(name);
    if(prefs.Port!=16431||prefs.Cleanup||!prefs.Review||prefs.Downloads!=v.Downloads)throw new Exception("round trip");
    prefs.Library=v.Downloads;
    try{prefs.Paths();throw new InvalidOperationException("overlap");}catch(InvalidOperationException){throw;}catch(Exception){}
   }finally{System.IO.File.Delete(name);}
   Console.WriteLine("PASS settings, overlap, load/save");
  }
  using(var a=new App()){
   a.ShowInTaskbar=false;a.Opacity=0;a.Show();Application.DoEvents();
   foreach(var size in new[]{a.MinimumSize,new System.Drawing.Size(1440,920)}){
    a.Size=size;Application.DoEvents();
    if(!a.review.Visible||a.review.Checked||a.review.Bottom>a.workflow.Height||a.review.Top<a.scan.Bottom||a.choose.Left<200)throw new Exception("layout");
    using(var bmp=new System.Drawing.Bitmap(a.Width,a.Height)){
     a.DrawToBitmap(bmp,new System.Drawing.Rectangle(0,0,a.Width,a.Height));
     using(var top=bmp.Clone(new System.Drawing.Rectangle(0,0,bmp.Width,287),bmp.PixelFormat))top.Save("flow"+size.Width+".png");
    }
    a.SetSteps(false);if(!a.scan.Enabled||a.download.Enabled||a.workflow.GetControlFromPosition(6,0).Enabled)throw new Exception("scan lock");
    a.SetSteps(true);
   }
   a.Work("verify");
   for(int i=0;i<2500&&a.working;i++){Application.DoEvents();System.Threading.Thread.Sleep(10);}
   if(a.working||a.localRows.Count!=a.items.Where(x=>x.status=="有更新").Select(x=>x.next).Distinct().Count())throw new Exception("worker");
   Console.WriteLine(a.totals.Text+" "+a.foot.Text);
   if(a.localRows.Count>0){
    var id=a.localRows.Keys.First();
    a.localRows[id]=new D{{"token","test"},{"status","仅同步数据库"}};
    a.Render();a.ChooseReady(true);
    if(a.Pick(false).Count!=1||a.Pick(false)[0].next!=id)throw new Exception("selection");
   }
   Console.WriteLine("PASS scope, merge, retained failures, already imported, layout. Pending sources: "+PendingBooks(Read(),LoadCache()).Count);
  }
 }
}
