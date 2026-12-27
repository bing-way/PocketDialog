// Build as a separate test executable. The target must be the private, uniquely titled
// Chromium test instance started by chromium.cjs. No general desktop automation.
using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Diagnostics;
using PocketDialog;

internal class CheckBrowser {
    private delegate bool Each(IntPtr h,IntPtr arg);
    [DllImport("user32.dll")] static extern bool EnumWindows(Each action,IntPtr unused);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h,uint cmd);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder s,int n);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder s,int n);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h,uint msg,IntPtr w,IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr GetDlgItem(IntPtr h,int id);
    static string Title(IntPtr h){var s=new StringBuilder(300);GetWindowText(h,s,s.Capacity);return s.ToString();}
    static string Class(IntPtr h){var s=new StringBuilder(100);GetClassName(h,s,s.Capacity);return s.ToString();}
    static bool IsOwnedBy(IntPtr dialog,uint pid,string name){
        var owner=GetWindow(dialog,4);
        uint actual;GetWindowThreadProcessId(owner,out actual);
        return actual==pid && Class(owner).StartsWith("Chrome_WidgetWin") && Title(owner).StartsWith(name);
    }
    public static int Main(string[] args){
        if(args.Length!=3 || !System.Text.RegularExpressions.Regex.IsMatch(args[1],"^[a-f0-9]{20}$"))return 4;
        var pid=uint.Parse(args[0]);
        string title="PocketDialog QA "+args[1];
        var root=Path.GetFullPath(args[2]);
        if(Path.GetFileName(root)!="chromium-"+args[1])return 5;
        var path=Path.Combine(root,"申请材料.pdf");
        if(!File.Exists(path) || !File.Exists(Path.Combine(root,"test-only")))return 6;
        string status="waiting";
        int result=7,observations=0;
        var until=Stopwatch.StartNew();
        while(until.ElapsedMilliseconds<12000){
            bool found=false;
            EnumWindows(delegate(IntPtr h,IntPtr ignored){
                if(Class(h)!="#32770" || !IsOwnedBy(h,pid,title))return true;
                status="identified QA browser window";
                var d=DialogTarget.Identify(h);
                if(d==null)return true;
                status=d.Kind+" / "+d.Layout+" / "+d.Button;
                if(d.Kind!="open" || !string.IsNullOrEmpty(d.Original))return true;
                if(++observations<6)return true; // let the browser finish creating the dialog before attachment
                found=true;
                if(!d.Fill(path,"open")){
                    var after=DialogTarget.Identify(h);
                    status+=after==null?" / no longer recognized":
                        " / sameEdit="+(after.Edit==d.Edit)+" sameButton="+(after.Button==d.Button)+" sameTitle="+(after.Caption==d.Caption)+
                        " nameUnchanged="+(after.Original==d.Original)+" newLayout="+after.Layout+" winErr="+Marshal.GetLastWin32Error();
                    result=8;return false;
                }
                var check=DialogTarget.Identify(h);
                if(check==null || check.Original!=path || !IsOwnedBy(h,pid,title)){result=9;return false;}
                status+=" / verified filename";
                result=PostMessage(GetDlgItem(h,1),0x00F5,IntPtr.Zero,IntPtr.Zero)?0:10;
                return false;
            },IntPtr.Zero);
            if(found)break;
            System.Threading.Thread.Sleep(150);
        }
        using(var output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)))output.WriteLine(status);
        return result;
    }
}
