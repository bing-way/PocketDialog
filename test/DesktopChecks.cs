#if TESTING
// Compiled only into the QA app. The public binary does not include this file.
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Drawing.Imaging;
using Drawing=System.Drawing;

namespace PocketDialog
{
    internal sealed partial class Shell
    {
        [DllImport("user32.dll")] static extern IntPtr GetDlgItem(IntPtr h,int id);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h,uint msg,IntPtr w,IntPtr l);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out RectWin result);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h,IntPtr dc,uint flags);
        [StructLayout(LayoutKind.Sequential)] private struct RectWin {public int l,t,r,b;}
        private bool testing;
        private int stage,iteration;
        private string previous="";
        private DispatcherTimer stepper;
        private void LogQA(string msg){File.AppendAllText(Path.Combine(Root,"desktop.txt"),DateTime.Now.ToString("HH:mm:ss.fff")+"  "+msg+Environment.NewLine,Encoding.UTF8);}
        private void Snap(string name)
        {
            window.UpdateLayout();
            var v=window.Content as FrameworkElement;
            var bmp=new RenderTargetBitmap((int)Math.Ceiling(v.ActualWidth),(int)Math.Ceiling(v.ActualHeight),96,96,PixelFormats.Pbgra32);
            bmp.Render(v);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
            using(var stream=File.Create(Path.Combine(Root,name+".png")))png.Save(stream);
        }
        private void CaptureNameRow(DialogTarget d,string name)
        {
            // Only the filename strip from this QA application's own synthetic dialog.
            RectWin full,edit,ok;
            if(!GetWindowRect(d.Window,out full)||!GetWindowRect(d.Edit,out edit)||!GetWindowRect(GetDlgItem(d.Window,1),out ok))return;
            int width=full.r-full.l,height=full.b-full.t;
            if(width<=0||height<=0||width>4096||height>4096)return;
            using(var shot=new Drawing.Bitmap(width,height)){
                using(var g=Drawing.Graphics.FromImage(shot)){
                    var dc=g.GetHdc();bool printed=PrintWindow(d.Window,dc,2);g.ReleaseHdc(dc);if(!printed)return;
                }
                int x=Math.Max(0,edit.l-full.l-95),y=Math.Max(0,edit.t-full.t-9),right=Math.Min(width,Math.Max(ok.r,edit.r)-full.l+10),bottom=Math.Min(height,Math.Max(edit.b,ok.b)-full.t+9);
                if(right<=x||bottom<=y)return;
                using(var detail=shot.Clone(new Drawing.Rectangle(x,y,right-x,bottom-y),shot.PixelFormat))
                    detail.Save(Path.Combine(Root,name+".png"),ImageFormat.Png);
            }
        }
        private void ConfirmOwn(string path,string shot)
        {
            if(practice==null || practice.Exited || target==null || !path.StartsWith(Root+Path.DirectorySeparatorChar))throw new Exception("Not a practice target");
            var d=practice.FindDialog();
            if(d==null || d.Window!=target.Window || d.Edit!=target.Edit || d.ProcessId!=target.ProcessId || d.Original!=path ||
                d.Caption!=(practice.Save?Practice.SaveCaption:Practice.OpenCaption))throw new Exception("Failed to verify test edit before OK");
            LogQA("Verified "+d.Kind+" / "+d.Layout+" / "+Path.GetFileName(d.Original));
            CaptureNameRow(d,shot);
            if(!PostMessage(GetDlgItem(d.Window,1),0x00F5,IntPtr.Zero,IntPtr.Zero))throw new Exception("Could not click own OK");
        }
        internal void TestOnStartup()
        {
            if(testing)return;testing=true;
            Directory.CreateDirectory(Root);
            stepper=new DispatcherTimer(){Interval=TimeSpan.FromMilliseconds(260)};
            stepper.Tick+=delegate{
                try{QaStep();}
                catch(Exception e){LogQA("FAIL "+e);stepper.Stop();window.Close();}
            };
            stepper.Start();
        }
        private void Press(string name)
        {
            if(!Btn(name).IsVisible || !Btn(name).IsEnabled)throw new Exception("Button not present: "+name);
            Btn(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        private void QaStep()
        {
            var title=Get<TextBlock>("Heading").Text;
            var phase=lastEvent==null?"":lastEvent.Phase;
            var key=stage+" "+title+" / "+phase+" / "+Get<TextBlock>("NoticeText").Text;
            if(previous!=key){LogQA(key);previous=key;}
            if(++iteration>155 || File.Exists(Path.Combine(Root,"failure.txt"))){
                Snap("failure");throw new Exception("Desktop flow stopped: "+key);
            }
            switch(stage){
                case 0:
                    Snap("01-home");stage++;
                    Press("PracticeButton");break;
                case 1:
                    if(phase=="waiting"){Snap("02-pairing");return;}
                    if(phase=="paired"){Snap("03-connected");stage++;}
                    else if(phase=="offered")stage++;
                    break;
                case 2:
                    if(phase=="offered"){
                        Snap("04-offer");LogQA("Approval requested for "+lastEvent.Name);
                        BringForward();stage++;
                    }break;
                case 3:
                    Press("Primary");stage++;break;
                case 4:
                    if(phase=="done"){
                        if(title=="文件已收，未改动窗口"){BringForward();Press("Primary");return;}
                        Snap("05-received");
                        File.Copy(attachedPath,Path.Combine(Root,"final.pdf"),true);
                        ConfirmOwn(attachedPath,"06-name-open");
                        stage++;
                    }break;
                case 5:
                    if(title=="报名表已拿到这份文件"){
                        Snap("07-confirmed");LogQA("PASS real open / actual filename matched");
                        Press("Primary");stage++;
                    }break;
                case 6:
                    if(title=="先保存到本机中转目录"){
                        Snap("08-save");Press("Primary");stage++;
                    }break;
                case 7:
                    if(waitingSave){
                        Snap("09-saving");ConfirmOwn(slot.Expected,"10-name-save");stage++;
                    }break;
                case 8:
                    if(title=="将这一份交给手机"){
                        Snap("11-staged");
                        var f=File.ReadAllText(lastSaved);
                        if(!f.Contains("春日读书会"))throw new Exception("Missing synthetic receipt");
                        File.Copy(lastSaved,Path.Combine(Root,"receipt.txt"),true);
                        LogQA("PASS real save / expected bytes on disk");
                        Press("Primary");stage++;
                    }break;
                case 9:
                    if(phase=="request"){
                        Snap("12-request");Press("Primary");stage++;
                    }break;
                case 10:
                    if(phase=="available")Snap("13-allow");
                    if(phase=="done" && lastEvent.Mode=="send"){Snap("14-sent");stage++;}
                    break;
                case 11:
                    if(File.Exists(Path.Combine(Root,"browser-done.txt"))){
                        LogQA("PASS full desktop practice");
                        stepper.Stop();window.Close();
                    }break;
            }
        }
    }
}
#endif
