#if GUI_QA
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Storage.Streams;
namespace GalleryWatch;
public sealed partial class MainWindow {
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
 }
 async Task Shot(string key){
 await Task.Delay(460);
 var bmp=new RenderTargetBitmap();
 await bmp.RenderAsync(Shell);
 var pixels=(await bmp.GetPixelsAsync()).ToArray();
 using var stream=new InMemoryRandomAccessStream();
 var enc=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,stream);
 enc.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied,(uint)bmp.PixelWidth,(uint)bmp.PixelHeight,96,96,pixels);
 await enc.FlushAsync();stream.Seek(0);
 using var file=File.Create(Path.Combine(home,key+".png"));await stream.AsStreamForRead().CopyToAsync(file);
 }
 async void QualityCheck(){
 void log(string msg)=>File.AppendAllText(Path.Combine(home,"qa.log"),msg+"\n");
 try{
 await Task.Delay(800);
 log($"Start {Shell.ActualWidth}x{Shell.ActualHeight}, scale {Shell.XamlRoot.RasterizationScale}");
 await Shot("start");
 if(!File.Exists(preferences))return;
 var fake=Guid.NewGuid().ToString();
 var temp=Path.Combine(home,"qa-credentials.json");
 try {
 var o=new Options{User="test-user",Port=12345};
 o.WebUISecret=WebLogin.Protect(o.User,o.Port,fake);
 StoreOptions(o,temp);
 var loaded=LoadOptions(temp);
 if(File.ReadAllText(temp).Contains(fake)||WebLogin.ReadSaved(loaded)?.Authorization!=WebLogin.FromInput(o.User,o.Port,fake,false).Authorization)throw new Exception("DPAPI roundtrip");
 loaded.Port++;
 if(WebLogin.ReadSaved(loaded)!=null)throw new Exception("port");
 loaded.Port--;loaded.User="different";
 if(WebLogin.ReadSaved(loaded)!=null)throw new Exception("account");
 loaded.WebUISecret="";StoreOptions(loaded,temp);
 if(WebLogin.ReadSaved(LoadOptions(temp))!=null)throw new Exception("forget");
 log("DPAPI PASS");
 }finally{File.Delete(temp);}
 TestReviewScope();log("scope PASS");await VM.Reload();
 if(VM.Rows.Count!=9)throw new Exception("Rows "+VM.Rows.Count);
 Query.Text="120001";await Task.Delay(200);if(VM.Rows.Count!=1)throw new Exception("search");
 Query.Text="";await Task.Delay(200);Books.SelectedItems.Add(VM.Rows[0]);Books.SelectedItems.Add(VM.Rows[1]);log("Selection "+Books.SelectedItems.Count);
 await Shot("selected");
 VM.SetBusy(true);try{log(await VM.RunWorker("verify"));}finally{VM.SetBusy(false);}
 ApplyTheme(2);await Shot("verified");
 AppWindow.Resize(new(810,900));await Shot("narrow");
 Nav.SelectedItem=Nav.MenuItems[1];Theme.SelectedIndex=2;await Shot("settings");
 AppWindow.Resize(new(1420,1160));
 foreach(var ex in PreferenceGroups.Children.OfType<Expander>()){
 ex.IsExpanded=true;await Task.Delay(360);ex.StartBringIntoView(new BringIntoViewOptions{AnimationDesired=false});await Task.Delay(500);await Shot(((StackPanel)ex.Content).Name);ex.IsExpanded=false;await Task.Delay(280);
 }
 var opt=Collect();opt.Paths();opt.Bounds();
 if(opt.Port!=config.Port||!opt.PreserveCover)throw new Exception("options");
 Nav.SelectedItem=Nav.MenuItems[0];ApplyTheme(1);
 LogPane.IsExpanded=true;await Shot("log");
 var ledger=Path.Combine(home,"GalleryWatch.sent");
 if(File.Exists(ledger))throw new Exception("Use an isolated QA profile.");
 var item=VM.Items.First(x=>x.status=="有更新");
 File.WriteAllLines(ledger,new[]{item.next,new string('d',40)});
 try{
 if(MissingDownloads(VM.Items).Count!=8)throw new Exception("ledger");
 VM.SetBusy(true);var pending=Queue(new(){item},false);
 await Task.WhenAny(pending,Task.Delay(650));if(!pending.IsCompleted)await Shot("queue");
 try{
  if(session==null)throw new Exception("no queue");
  log("queue PASS");if(args.Contains("--browser-test")){await session.EnsureBrowser();log("WebView2 PASS");}
 }finally{session?.Close();await pending;}
 }finally{File.Delete(ledger);VM.SetBusy(false);}
 log("PASS");
 }catch(Exception ex){log(ex.ToString());}
 finally{Close();}
 }
}
#endif