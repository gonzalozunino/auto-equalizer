using System.IO; using System.Reflection; using System.Windows.Threading; using AutoEqualizer.Core; using AutoEqualizer.Services;
public static class P {
 const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
 [STAThread] public static int Main(string[] a){
  var file=Path.Combine(a[0],"AutoEqualizer.txt"); int bad=0;
  void Set(object o,string f,object v)=>o.GetType().GetField(f,F)!.SetValue(o,v);
  void Call(object o,string m)=>o.GetType().GetMethod(m,F)!.Invoke(o,null);
  void Check(string n,bool ok){Console.WriteLine((ok?"ok   ":"FAIL ")+n+" | "+File.ReadAllText(file).Replace("\r\n"," / "));if(!ok)bad++;}
  string Plain()=>ApoConfig.RenderPreset(DefaultPresets.For(Genre.Electronic),"Electronic");
  foreach(var locked in new[]{false,true}){
   var st=new AppState{AutoMode=false,LowVolumeBoost=true,Genre=Genre.Electronic};var c=new AutoEqController(st,Dispatcher.CurrentDispatcher,new Settings());
   c.CheckApo();Console.WriteLine("apo "+st.ApoState);Check("plain at start",File.ReadAllText(file)==Plain());
   Set(c,"_boost",1.0);Call(c,"ApplyToApo");Check("boosted",File.ReadAllText(file)!=Plain());
   if(locked){var h=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.None);new Thread(()=>{Thread.Sleep(200);h.Dispose();}).Start();}
   c.Dispose();Check("plain after exit, file busy="+locked,File.ReadAllText(file)==Plain());
  }
  Console.WriteLine("failures "+bad);return bad;}}
