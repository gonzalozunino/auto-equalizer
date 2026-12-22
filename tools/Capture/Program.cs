using System.IO; using System.Reflection; using System.Windows; using System.Windows.Controls; using System.Windows.Controls.Primitives;
using System.Windows.Media; using System.Windows.Media.Imaging; using System.Windows.Threading;
using AutoEqualizer.Core; using AutoEqualizer.Services;
public static class P {
  const BindingFlags F = BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
  static object? Call(object o,string m,params object?[] a)=>o.GetType().GetMethod(m,F)!.Invoke(o,a);
  static T Get<T>(object o,string f)=>(T)o.GetType().GetField(f,F)!.GetValue(o)!;
  static void Pump(int ms){var fr=new DispatcherFrame();var t=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};t.Tick+=(_,_)=>{t.Stop();fr.Continue=false;};t.Start();Dispatcher.PushFrame(fr);}
  static void Save(FrameworkElement e,string n,double w=0,double h=0){ if(w==0){w=e.ActualWidth;h=e.ActualHeight;}
    var v=new DrawingVisual();using(var d=v.RenderOpen()){d.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x20,0x1a,0x26)),null,new Rect(0,0,w,h));d.DrawRectangle(new VisualBrush(e){Stretch=Stretch.None,AlignmentX=AlignmentX.Left,AlignmentY=AlignmentY.Top},null,new Rect(0,0,w,h));}
    var r=new RenderTargetBitmap((int)w,(int)h,96,96,PixelFormats.Pbgra32);r.Render(v);var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(r));using var f=File.Create("shots/"+n+".png");enc.Save(f);}
  static byte[] Cover(){var v=new DrawingVisual();using(var d=v.RenderOpen()){d.DrawRectangle(Brushes.OrangeRed,null,new Rect(33,0,234,234));d.DrawEllipse(Brushes.Gold,null,new Point(180,80),50,50);d.DrawRectangle(Brushes.LimeGreen,null,new Rect(100,255,100,30));}
    var r=new RenderTargetBitmap(300,300,96,96,PixelFormats.Pbgra32);r.Render(v);var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(r));var m=new MemoryStream();enc.Save(m);return m.ToArray();}
  [STAThread] public static int Main(){ try{return Run();}catch(Exception e){Console.WriteLine(e);return 1;} }
  static int Run(){
    Directory.CreateDirectory("shots");
    var dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"AutoEqualizer"); if(Directory.Exists(dir))Directory.Delete(dir,true);
    var app=new AutoEqualizer.App();app.InitializeComponent();app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
    SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));var bad=0; void Check(string n,bool ok,AppState s){Console.WriteLine($"{(ok?"ok  ":"FAIL")} {n} | auto={s.AutoMode} genre={s.GenreName} undo={s.CanUndo} status={s.Status}");if(!ok)bad++;}
    var st=new AppState{OnlineLookup=true};var set=new Settings();var c=new AutoEqController(st,Dispatcher.CurrentDispatcher,set);var w=new AutoEqualizer.MainWindow(st,c);
    w.Show();Pump(600);
    var sv=typeof(AutoEqController).Assembly.GetType("AutoEqualizer.Services.SystemVolume")!.GetMethod("Read",F|BindingFlags.Static)!;Console.WriteLine("volume "+(sv.Invoke(null,null)??"null"));
    double Boost()=>Get<double>(c,"_boost");
    Check("off by default",!st.LowVolumeBoost&&!Get<DispatcherTimer>(c,"_volumeTimer").IsEnabled,st);
    st.LowVolumeBoost=true;Pump(2500);Console.WriteLine("boost "+Boost());Check("timer on",Get<DispatcherTimer>(c,"_volumeTimer").IsEnabled,st);
    var root=(FrameworkElement)w.Content;var scroll=(ScrollViewer)w.FindName("SettingsScroll");
    void Shot(string n){Pump(700);Console.WriteLine($"{n} window {w.ActualWidth}x{w.ActualHeight} scrollable {scroll.ScrollableHeight} max {scroll.MaxHeight}");Save(root,n);}
    Call(w,"OnSettings",w,new RoutedEventArgs());Shot("s1-banner");
    ((FrameworkElement)w.FindName("ApoBanner")).Visibility=Visibility.Collapsed;Pump(200);w.Height=801;Shot("s2-default");
    w.Width=680;w.Height=640;Shot("s3-min");
    w.WindowState=WindowState.Maximized;Shot("s4-wide");
    st.LowVolumeBoost=false;Pump(200);Check("timer off",!Get<DispatcherTimer>(c,"_volumeTimer").IsEnabled&&Boost()==0,st);
    foreach(var f in Directory.GetFiles("shots")){var b=Convert.ToBase64String(File.ReadAllBytes(f));for(int i=0;i<b.Length;i+=4000)Console.WriteLine("@@"+Path.GetFileName(f)+"@@"+b.Substring(i,Math.Min(4000,b.Length-i)));}
    Console.WriteLine("failures "+bad);return bad;
  }
}
