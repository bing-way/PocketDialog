using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using Forms=System.Windows.Forms;

namespace PocketDialog
{
    // A tiny independent application for the optional on-device walkthrough.
    // It uses real system dialogs. No input injection or synthetic OK in the shipping build.
    internal class Practice : IDisposable
    {
        internal const string OpenCaption="PocketDialog 演练 · 选择申请材料";
        internal const string SaveCaption="PocketDialog 演练 · 另存活动回执";
        internal const string ReceiptName="活动回执.txt";
        internal static string DataRoot {
            get {
#if TESTING
                string location=Environment.GetEnvironmentVariable("PD_QA_ROOT");
                if(!string.IsNullOrEmpty(location))return location;
#endif
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PocketDialog");
            }
        }
        internal static int Run(bool save)
        {
            try{
                Forms.Application.EnableVisualStyles();
                var folder=Path.Combine(DataRoot,"Practice");
                Directory.CreateDirectory(folder);
                using(Forms.FileDialog picker=save?(Forms.FileDialog)new Forms.SaveFileDialog():new Forms.OpenFileDialog()){
                    picker.AutoUpgradeEnabled=true;
                    picker.AddExtension=true;
                    picker.RestoreDirectory=true;
                    picker.Title=save?SaveCaption:OpenCaption;
                    picker.InitialDirectory=folder;
                    picker.Filter=save?"练习回执 (*.txt)|*.txt":"申请材料 (*.pdf)|*.pdf|所有文件 (*.*)|*.*";
                    picker.FileName=save?ReceiptName:"";
                    if(picker.ShowDialog()!=Forms.DialogResult.OK)return 1;
                    string path=Path.GetFullPath(picker.FileName);
                    string dir=Path.GetDirectoryName(path);
                    if(save){
                        if(!string.Equals(Path.GetDirectoryName(dir),Path.Combine(DataRoot,"Outbox"),StringComparison.OrdinalIgnoreCase)
                            || !Regex.IsMatch(Path.GetFileName(dir),@"^\d{8}-\d{6}-[0-9a-f]{10}$")
                            || !string.Equals(Path.GetFileName(path),ReceiptName,StringComparison.OrdinalIgnoreCase)
                            || (File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)return 2;
                        using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                        using(var w=new StreamWriter(f,new UTF8Encoding(true))){
                            w.WriteLine("春日读书会  /  报名回执");
                            w.WriteLine();
                            w.WriteLine("已完成演练，感谢体验 PocketDialog。");
                            w.WriteLine("这是一份本机示例，不代表任何实际报名。");
                        }
                    }
                    using(var reply=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false))){
                        reply.WriteLine(path);
                    }
                    return 0;
                }
            }catch(Exception err){
#if TESTING
                File.WriteAllText(Path.Combine(DataRoot,"child-failure.txt"),err.ToString());
#else
                System.Diagnostics.Debug.WriteLine(err.Message);
#endif
                return 3;
            }
        }
        private delegate bool EnumProc(IntPtr h,IntPtr param);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc p,IntPtr param);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h,uint msg,IntPtr w,IntPtr l);
        private Process child;
        internal readonly bool Save;
        internal Practice(bool save)
        {
            Save=save;
            var si=new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,
                save?"--practice-save":"--practice-open");
            si.UseShellExecute=false;
            si.RedirectStandardOutput=true;
            si.StandardOutputEncoding=new UTF8Encoding(false);
            child=Process.Start(si);
        }
        internal bool Exited {get{return child==null || child.HasExited;}}
        internal int ResultCode {get{return Exited && child!=null?child.ExitCode:-1;}}
        internal string Result(){
            if(!Exited || child==null || child.ExitCode!=0)return "";
            return child.StandardOutput.ReadToEnd().TrimEnd('\r','\n');
        }
        internal DialogTarget FindDialog()
        {
            if(Exited)return null;
            DialogTarget candidate=null;
            EnumWindows(delegate(IntPtr h,IntPtr ignored){
                uint pid;GetWindowThreadProcessId(h,out pid);
                if(pid==(uint)child.Id){
                    var d=DialogTarget.Identify(h);
                    if(d!=null && d.Caption==(Save?SaveCaption:OpenCaption)){candidate=d;return false;}
                }
                return true;
            },IntPtr.Zero);
            return candidate;
        }
        public void Dispose(){
            if(child==null)return;
            // Only close the optional practice dialog that this object created.
            if(!child.HasExited){
                var d=FindDialog();
                if(d!=null)PostMessage(d.Window,0x0010,IntPtr.Zero,IntPtr.Zero);
            }
            child.Dispose();child=null;
        }
    }
}
