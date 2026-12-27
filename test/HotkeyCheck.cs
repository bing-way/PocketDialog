using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Runtime.InteropServices;
using PocketDialog;

// Smoke test for a fresh release directory. No keystrokes are simulated.
class HotkeyCheck {
    private delegate bool Each(IntPtr h,IntPtr arg);
    [DllImport("user32.dll")] static extern bool EnumWindows(Each p,IntPtr unused);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint id);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder s,int n);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h,uint what,IntPtr w,IntPtr l);
    static bool Free(){
        if(!DialogTarget.RegisterHotKey(IntPtr.Zero,DialogTarget.HotkeyId,0x4003,0x4a))return false;
        if(!DialogTarget.UnregisterHotKey(IntPtr.Zero,DialogTarget.HotkeyId))throw new Exception("Test hotkey was not released");
        return true;
    }
    static int Main(string[] args){
        if(args.Length!=1 || !File.Exists(Path.Combine(args[0],"PocketDialog.exe")))return 10;
        if(!Free()){Console.WriteLine("Skipped: shortcut already occupied");return 11;}
        string exe=Path.GetFullPath(Path.Combine(args[0],"PocketDialog.exe"));
        if(FileVersionInfo.GetVersionInfo(exe).ProductName!="PocketDialog")return 12;
        var si=new ProcessStartInfo(exe){WorkingDirectory=Path.GetDirectoryName(exe),UseShellExecute=false,WindowStyle=ProcessWindowStyle.Hidden};
        using(var child=Process.Start(si)){
            for(int i=0;i<100 && !child.HasExited;i++){
                IntPtr found=IntPtr.Zero;
                EnumWindows(delegate(IntPtr h,IntPtr u){
                    uint pid;GetWindowThreadProcessId(h,out pid);
                    if(pid!=(uint)child.Id)return true;
                    var s=new StringBuilder(260);GetWindowText(h,s,s.Capacity);
                    if(s.ToString()=="PocketDialog  ·  随身文件窗"){found=h;return false;}
                    return true;
                },IntPtr.Zero);
                if(found!=IntPtr.Zero){
                    Thread.Sleep(500);
                    bool during=Free();
                    PostMessage(found,0x0010,IntPtr.Zero,IntPtr.Zero);
                    if(!child.WaitForExit(8000))return 14;
                    bool after=Free();
                    Console.WriteLine("Ctrl+Alt+J availability before=True during="+during+" after="+after+" exit="+child.ExitCode);
                    return !during && after && child.ExitCode==0?0:13;
                }
                Thread.Sleep(120);
            }
        }
        return 15;
    }
}
