// Runs only when built separately. Test dialogs belong to this process and use only synthetic data.
using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Diagnostics;
using PocketDialog;

internal class NativeChecks {
 delegate bool EnumCB(IntPtr hwnd,IntPtr p);
 [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint tid,EnumCB cb,IntPtr arg);
 [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd,StringBuilder s,int n);
 [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h,uint msg,IntPtr w,IntPtr l);
 [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h,int show);
 static string title="PocketDialog · 本地测试";
 static string path=AppDomain.CurrentDomain.BaseDirectory;
 static string report=Path.Combine(path,"native-report.txt");
 static string folder=Path.Combine(path,"fixture");
 static int failures=0;
 static void Log(string line){File.AppendAllText(report,line+Environment.NewLine,Encoding.UTF8);}
 [STAThread] public static int Main(string[] args){
  if(args.Length==0)File.WriteAllText(report,"",Encoding.UTF8);
  try {
   if(args.Length==3 && args[0]=="--inspect"){
    IntPtr win=new IntPtr(long.Parse(args[1]));
    var d=DialogTarget.Identify(win);
    if(d==null || !d.Caption.StartsWith(title))return 21;
    var save=d.Kind=="save";string file=Path.GetFullPath(Path.Combine(folder,save?"导出 测试.txt":"手机 选择.txt"));
    if(d.Kind!=args[2])return 22;
    if(d.Fill(file,save?"open":"save"))return 23;
    if(!d.Fill(file,d.Kind))return 24;
    var verify=DialogTarget.Identify(win); if(verify==null || verify.Original!=file)return 25;
    if(d.Fill(file+".changed",d.Kind))return 26;
    return 0;
   }
   Application.EnableVisualStyles();
   Directory.CreateDirectory(folder);
   File.WriteAllText(Path.Combine(folder,"手机 选择.txt"),"PocketDialog local synthetic sample.",Encoding.UTF8);
   var tid=GetCurrentThreadId();
   foreach(bool modern in new[]{true,false}){
    foreach(bool save in new[]{true,false}){
     var timer=new Timer(){Interval=210};int ticks=0;string name=(save?"save":"open");
     bool tested=false;
     timer.Tick+=delegate{
      if(++ticks>=24){Log("TIMEOUT "+name);Environment.Exit(31);}
      EnumThreadWindows(tid,delegate(IntPtr h,IntPtr x){
       var s=new StringBuilder(250);GetWindowText(h,s,s.Capacity);
       if(!s.ToString().StartsWith(title))return true;
       if(!IsWindowVisible(h)){ShowWindow(h,4);return false;}
       timer.Stop();
       var target=DialogTarget.Identify(h);
       string msg=string.Format("{0} upgraded={1} found={2}",name,modern,target!=null);
       if(target!=null){
        msg+=" detected="+target.Kind+" layout="+target.Layout;
        var pi=new ProcessStartInfo(Application.ExecutablePath,"--inspect "+h.ToInt64()+" "+name);
        pi.UseShellExecute=false;pi.CreateNoWindow=true;pi.WindowStyle=ProcessWindowStyle.Hidden;
        using(var child=Process.Start(pi)){
         var clock=Stopwatch.StartNew();
         while(!child.HasExited && clock.ElapsedMilliseconds<5000){Application.DoEvents();System.Threading.Thread.Sleep(10);}
         bool exited=child.HasExited;
         var check=DialogTarget.Identify(h);
         tested=exited&&child.ExitCode==0&&check!=null&&check.Original.StartsWith(folder);
         msg+=" helperCode="+(exited?child.ExitCode:-1)+" text="+(check==null?"null":Path.GetFileName(check.Original));
        }
       }
       if(!tested)failures++;
       Log((tested?"OK ":"FAIL ")+msg);
       PostMessage(h,0x0010,IntPtr.Zero,IntPtr.Zero);return false;
      },IntPtr.Zero);
     };
     using(FileDialog f=save?(FileDialog)new SaveFileDialog():new OpenFileDialog()){
      f.AutoUpgradeEnabled=modern;f.Title=title+" · "+name;f.InitialDirectory=folder;f.Filter="Test|*.txt";f.FileName=save?"Example.txt":"";
      f.RestoreDirectory=true;timer.Start();f.ShowDialog();
     }
     timer.Stop();timer.Dispose();
    }
   }
   Log("Failures="+failures);return failures;
  }catch(Exception e){Log(e.ToString());return 51;}
 }
}
