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
    ((FrameworkElement)w.FindName("ApoBanner")).Visibility=Visibility.Collapsed;
    var stones=new TrackInfo("Angie","The Rolling Stones");var miles=new TrackInfo("So What","Miles Davis");var demo=new TrackInfo("Garage demo 3 zzqx","Home recording zzqx");
    void Play(TrackInfo t){Call(c,"OnMediaChanged",t,true,"Spotify");Pump(3500);}
    Check("idle",!((Button)w.FindName("GenrePill")).IsEnabled,st);
    Play(stones);st.Cover=CoverImage.Decode(Cover());Pump(500);Check("stones auto rock",st.AutoMode&&st.Genre==Genre.Rock,st);
    var root=(FrameworkElement)w.Content;Save(root,"1-default");
    Call(w,"OnGenrePill",w,new RoutedEventArgs());Pump(500);var pop=(Popup)w.FindName("GenreMenu");Save((FrameworkElement)pop.Child,"2-menu",((FrameworkElement)pop.Child).ActualWidth+40,((FrameworkElement)pop.Child).ActualHeight+40);
    try{var pill=(FrameworkElement)w.FindName("GenrePill");var a=pill.PointToScreen(new Point(pill.ActualWidth,pill.ActualHeight));var ch=(FrameworkElement)((Border)pop.Child);var b=ch.PointToScreen(new Point(ch.ActualWidth,0));Console.WriteLine($"pill right-bottom {a}, menu right-top {b}");}catch(Exception e){Console.WriteLine(e.Message);}
    pop.IsOpen=false;
    c.ChooseGenre(Genre.Metal,ChoiceScope.Artist);Pump(500);Check("pick metal -> auto off",!st.AutoMode&&st.Genre==Genre.Metal&&st.CanUndo,st);Save(root,"3-picked");
    c.Undo();Pump(1500);Check("undo -> auto rock",st.AutoMode&&st.Genre==Genre.Rock&&!st.CanUndo&&c.CurrentChoice is null,st);
    c.ChooseGenre(Genre.Metal,ChoiceScope.Artist);Play(miles);Check("next song stays metal, auto off",!st.AutoMode&&st.Genre==Genre.Metal&&!st.CanUndo,st);
    st.AutoMode=true;Pump(1500);Check("auto on by hand -> jazz",st.Genre==Genre.Jazz,st);
    Play(stones);Check("auto uses saved metal",st.AutoMode&&st.Genre==Genre.Metal,st);
    Call(w,"OnGenrePill",w,new RoutedEventArgs());Pump(300);Save((FrameworkElement)pop.Child,"4-menu-forget",((FrameworkElement)pop.Child).ActualWidth+40,((FrameworkElement)pop.Child).ActualHeight+40);pop.IsOpen=false;
    c.ForgetChoice();Pump(1500);Check("forget -> rock, auto on",st.AutoMode&&st.Genre==Genre.Rock&&st.CanUndo,st);
    Call(w,"OpenGenreEditor",Genre.Rock);Pump(300);Get<List<(Slider Slider,TextBlock Value)>>(w,"_sliders")[0].Slider.Value=11;Pump(600);Save(root,"5-editor");
    Call(w,"OnEditorSave",w,new RoutedEventArgs());Pump(300);Check("rock edited, auto stays",st.AutoMode&&st.Gains[0]==11&&new GenrePresets(Path.Combine(dir,"genre-presets.json")).IsEdited(Genre.Rock),st);
    Play(demo);for(int i=0;i<20&&st.Status.StartsWith("Finding");i++)Pump(1000);st.Cover=null;Pump(300);Check("not found -> default",st.ShowNotFound&&st.ActiveCustom?.IsDefault==true,st);Save(root,"6-notfound");
    c.ChooseGenre(Genre.Acoustic,ChoiceScope.Song);Pump(300);Check("not found then picked",!st.AutoMode&&st.ActiveCustom is null&&st.Genre==Genre.Acoustic,st);
    set.ManualGenre="Latin";var st2=new AppState{AutoMode=false};_=new AutoEqController(st2,Dispatcher.CurrentDispatcher,set);Check("manual pick restored",st2.Genre==Genre.Latin,st2);
    Play(stones);st.Cover=CoverImage.Decode(Cover());c.PickGenre(Genre.Electronic);Pump(600);Save(root,"7-electronic");
    w.WindowState=WindowState.Maximized;Pump(800);Console.WriteLine($"window {w.ActualWidth}x{w.ActualHeight}");Save(root,"8-wide");
    Call(w,"OnGenrePill",w,new RoutedEventArgs());Pump(400);{var pill=(FrameworkElement)w.FindName("GenrePill");var ch=(FrameworkElement)pop.Child;Console.WriteLine($"wide pill right-bottom {pill.PointToScreen(new Point(pill.ActualWidth,pill.ActualHeight))}, menu right-top {ch.PointToScreen(new Point(ch.ActualWidth,0))}");}pop.IsOpen=false;
    Call(w,"OpenGenreEditor",Genre.Rock);Pump(500);Save(root,"9-wide-editor");
    foreach(var f in Directory.GetFiles("shots")){var b=Convert.ToBase64String(File.ReadAllBytes(f));for(int i=0;i<b.Length;i+=4000)Console.WriteLine("@@"+Path.GetFileName(f)+"@@"+b.Substring(i,Math.Min(4000,b.Length-i)));}
    Console.WriteLine("failures "+bad);return bad;
  }
}
