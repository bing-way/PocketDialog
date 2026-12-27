using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace PocketDialog
{
    internal sealed partial class Shell
    {
        private readonly Window window;
        private readonly DispatcherTimer timer;
        private IntPtr hwnd;
        private bool hotkey;
        private Action doPrimary,doSecondary,goBack;
        private Link link;
        private Packet lastEvent;
        private string url,code,attachedPath,dragSource;
        private Point mouseStart;
        private DateTime endAt;
        private List<NetworkChoice> choices;
        private int selected;
        private NetworkChoice Network {get{return choices[selected];}}
        private string Root {get{return Practice.DataRoot;}}
        private string Inbox {get{return Path.Combine(Root,"Inbox");}}
        private DialogTarget target;
        private Practice practice;
        private SaveSlot slot;
        private bool waitingSave,lookingForDemo,locked,home,readyForNext;
        private int ticks,closedTicks;
        private string lastSaved;
        private T Get<T>(string name) where T:FrameworkElement{return (T)window.FindName(name);}
        private void Show(string name,bool yes){Get<FrameworkElement>(name).Visibility=yes?Visibility.Visible:Visibility.Collapsed;}
        private void Text(string name,string value){Get<TextBlock>(name).Text=value??"";}
        private Button Btn(string name){return Get<Button>(name);}
        private void Click(string name,Action operation){Btn(name).Click+=delegate{Safe(operation);};}
        private void Safe(Action operation)
        {
            try{if(operation!=null)operation();}
            catch(Exception e){Fail("操作未完成。"+e.Message);}
        }
        private void Warn(string why)
        {
            Show("NoticeBox",!string.IsNullOrEmpty(why));Text("NoticeText",why);
        }
        internal void Fail(string why)
        {
#if TESTING
            File.AppendAllText(Path.Combine(Root,"failure.txt"),why+Environment.NewLine);
#endif
            Reset(false);Warn(why);BringForward();
        }
        private void BringForward()
        {
            if(window.WindowState==WindowState.Minimized)window.WindowState=WindowState.Normal;
            window.Show();window.Activate();DialogTarget.SetForegroundWindow(hwnd);
        }
        internal Shell(Window w)
        {
            window=w;
            window.MaxHeight=Math.Max(350,SystemParameters.WorkArea.Height-16);
            window.MaxWidth=Math.Max(335,SystemParameters.WorkArea.Width-12);
            choices=NetworkChoice.Choices();
            window.SourceInitialized+=delegate{
                hwnd=new WindowInteropHelper(window).Handle;
                HwndSource.FromHwnd(hwnd).AddHook(Messages);
#if TESTING
                hotkey=true;
#else
                hotkey=DialogTarget.RegisterHotKey(hwnd,DialogTarget.HotkeyId,0x4003,0x4A);
#endif
                UpdateStatus();
                if(!hotkey){
                    Text("Keycap","快捷键占用");
                    Text("HomeHelp","Ctrl + Alt + J 正被占用。仍可用下方独立收发与演练。关闭冲突应用后重新启动即可重试。");
                }
            };
            Click("SwitchNetwork",SwitchNetwork);
            Click("ReceiveButton",delegate{target=null;Begin("receive","");});
            Click("SendButton",ChooseFile);
            Click("PracticeButton",delegate{StartPractice(false);});
            Click("Primary",delegate{if(doPrimary!=null)doPrimary();});
            Click("Secondary",delegate{if(doSecondary!=null)doSecondary();});
            Click("Back",delegate{if(goBack!=null)goBack();});
            Click("Disconnect",delegate{Reset(false);});
            Click("OpenFolder",delegate{
                Directory.CreateDirectory(Root);
                Process.Start(new ProcessStartInfo(Root){UseShellExecute=true,Verb="open"});
            });
            window.PreviewDragOver+=delegate(object s,DragEventArgs e){
                e.Effects=home&&!locked&&e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;
                e.Handled=true;
            };
            window.Drop+=delegate(object s,DragEventArgs e){
                if(!home || locked || !e.Data.GetDataPresent(DataFormats.FileDrop))return;
                var files=e.Data.GetData(DataFormats.FileDrop) as string[];
                if(files==null || files.Length!=1){Warn("一次请拖入一个文件。");return;}
                Safe(delegate{PrepareFile(files[0]);});
            };
            var card=Get<Border>("FileCard");
            card.PreviewMouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e){mouseStart=e.GetPosition(card);};
            card.MouseMove+=delegate(object s,MouseEventArgs e){
                if(e.LeftButton!=MouseButtonState.Pressed || string.IsNullOrEmpty(dragSource) || !File.Exists(dragSource))return;
                if((e.GetPosition(card)-mouseStart).Length>8)DragDrop.DoDragDrop(card,new DataObject(DataFormats.FileDrop,new[]{dragSource}),DragDropEffects.Copy);
            };
            window.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.Key==Key.Escape && !home){e.Handled=true;Safe(goBack);}
            };
            timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(400)};
            timer.Tick+=delegate{Safe(Tick);};timer.Start();
            window.Closed+=delegate{
                timer.Stop();
#if !TESTING
                if(hotkey)DialogTarget.UnregisterHotKey(hwnd,DialogTarget.HotkeyId);
#endif
                StopLink();
                EndPractice();
            };
            window.SizeChanged+=delegate{
                if(window.WindowState!=WindowState.Normal || !window.IsLoaded)return;
                var screen=SystemParameters.WorkArea;
                if(window.Top>=screen.Top && window.Top<screen.Bottom && window.Top+window.ActualHeight>screen.Bottom)
                    window.Top=Math.Max(screen.Top,screen.Bottom-window.ActualHeight-5);
            };
            Reset(false);
        }
        private IntPtr Messages(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled)
        {
            if(msg==DialogTarget.WmHotkey && w.ToInt32()==DialogTarget.HotkeyId && hotkey){
                handled=true;
                var active=DialogTarget.GetForegroundWindow();
                Safe(delegate{OnHotkey(active);});
            }
            return IntPtr.Zero;
        }
        private void OnHotkey(IntPtr active)
        {
            if(locked){BringForward();Warn("上一项还在进行。先处理或取消，再接入新的文件窗口。");return;}
            var next=DialogTarget.Identify(active);
            if(!home)Reset(readyForNext);
            BringForward();
            if(next==null || next.Kind=="unknown"){
                Warn("没有识别到支持的文件窗口。请在系统“打开”或“另存为”窗口按快捷键，也可以直接收发文件。");
                return;
            }
            target=next;
            if(next.Kind=="open"){
                if(link!=null && readyForNext){Begin("receive","");return;}
                Page("打开  ·  手机 → 电脑","从手机填入文件","已找到文件名栏。确认接收后，只填入此窗口，最后的“打开”由你点。");
                ShowNetwork(true);
                Buttons("开始接收",delegate{Begin("receive","");},null,null,false);
            }else SaveSetup();
        }
        private void SwitchNetwork()
        {
            if(link!=null)return;
            var existing=Network.Address;
            choices=NetworkChoice.Choices();
            selected=(choices.FindIndex(n=>n.Address==existing)+1)%choices.Count;
            if(choices.Count==1)Warn("找不到带网关的私有 IPv4 网卡。连好家庭 Wi-Fi 后再点切换，仍可先用本机体验。");
            else Warn(null);
            ShowNetwork(true);
        }
        private void ShowNetwork(bool visible)
        {
            Show("NetworkBox",visible && link==null);
            if(!visible || link!=null)return;
            Text("NetworkName",Network.Label);
            Text("NetworkHint",Network.IsLocal?"电脑浏览器模拟手机，仅本机可用。":"网页通过 HTTP 加载。仅限可信网络，勿传敏感资料。");
            Btn("SwitchNetwork").Content=Network.IsLocal?"连接手机":"切换网卡";
            Btn("SwitchNetwork").ToolTip=Network.IsLocal?"切换到同一 Wi-Fi 或有线局域网":"切换网卡或返回本机体验";
        }
        private void StopLink()
        {
            var old=link;link=null;
            if(old!=null)old.Dispose();
            url=code=null;lastEvent=null;readyForNext=false;
            Show("Disconnect",false);
            Get<Image>("QR").Source=null;
            UpdateStatus();
        }
        private void EndPractice()
        {
            lookingForDemo=false;
            var old=practice;practice=null;
            if(old!=null)old.Dispose();
        }
        private void Reset(bool keepSession)
        {
            EndPractice();
            if(!keepSession || !readyForNext)StopLink();
            target=null;slot=null;dragSource=null;attachedPath=null;lastSaved=null;
            locked=false;waitingSave=false;home=true;
            Warn(null);Show("Home",true);Show("HomeActions",true);Show("Commands",false);Show("Work",false);
            ShowNetwork(true);Show("PracticeButton",link==null);
            UpdateStatus();
            Get<ScrollViewer>("Scroller").ScrollToTop();
        }
        private void UpdateStatus()
        {
            bool alive=link!=null,paired=!string.IsNullOrEmpty(code);
            var due=endAt-DateTime.UtcNow;
            string left=due.TotalSeconds<=0?"00:00":due.ToString(@"mm\:ss",CultureInfo.InvariantCulture);
            Text("Connection",!alive?(hotkey?"快捷键就绪":"待机"):(paired?"已连接  ":"待连接  ")+left);
            Get<Border>("Pill").Background=new SolidColorBrush(paired?Color.FromRgb(218,246,233):Color.FromRgb(229,235,245));
            Get<TextBlock>("Connection").Foreground=new SolidColorBrush(paired?Color.FromRgb(16,103,76):Color.FromRgb(77,97,126));
            Show("Disconnect",alive);Show("OpenFolder",!alive);
            Text("Footer",alive?(link.Bind=="127.0.0.1"?"本机体验  ·  仅当前浏览器  ·  连接限时 10 分钟":"文件内容已加密  ·  页面使用 HTTP  ·  仅限可信网络"):
                "拖入文件即可发送  ·  单件上限 128 MiB");
        }
        private void Page(string tag,string title,string info)
        {
            home=false;locked=true;dragSource=null;
            Show("Home",false);Show("HomeActions",false);Show("NetworkBox",false);
            Show("Work",true);Show("Commands",true);
            foreach(string name in new[]{"QRBox","PairBox","FileCard","Bar","SaveName"})Show(name,false);
            Text("Direction",tag);Text("Heading",title);Text("Info",info);Warn(null);
            Buttons(null,null,null,null,false);
            Get<ScrollViewer>("Scroller").ScrollToTop();
        }
        private void Buttons(string primary,Action main,string other,Action secondary,bool keep)
        {
            doPrimary=main;doSecondary=secondary;goBack=delegate{Reset(keep);};
            Show("Primary",main!=null);Show("Secondary",secondary!=null);
            Btn("Primary").Content=primary??"";
            Btn("Secondary").Content=other??"";
            Btn("Back").Content=keep?"继续使用此连接":"取消并返回";
        }
        private void Pair()
        {
            if(string.IsNullOrEmpty(code) || code.Length!=6)return;
            Show("PairBox",true);Text("PairCode",code.Substring(0,3)+" "+code.Substring(3));
        }
        private static string FormatSize(long n)
        {
            return n<1024?n+" B":n<1048576?(n/1024.0).ToString("0.0")+" KiB":(n/1048576.0).ToString("0.00")+" MiB";
        }
        private void Card(string name,long size,string extra)
        {
            Show("FileCard",true);Text("FileLabel",name);
            string ext=Path.GetExtension(name).TrimStart('.').ToUpperInvariant();
            Text("FileTag",ext.Length==0||ext.Length>5?"FILE":ext);
            Text("FileHint",(size>0?FormatSize(size):"")+(string.IsNullOrEmpty(extra)?"":(size>0?"   ·   ":"")+extra));
            var card=Get<Border>("FileCard");
            card.ToolTip=dragSource??name;card.Cursor=dragSource==null?Cursors.Arrow:Cursors.Hand;
        }
        private void DisplayQR(Packet e)
        {
            var image=new BitmapImage();
            using(var bytes=new MemoryStream(Convert.FromBase64String(e.QR))){
                image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=bytes;image.EndInit();image.Freeze();
            }
            Get<Image>("QR").Source=image;Text("Endpoint",new Uri(e.URL).Authority+"  ·  仅本次有效");
            Show("QRBox",true);
        }
        private void OpenPage()
        {
            Uri dest;
            if(link==null || link.Bind!="127.0.0.1" || !Uri.TryCreate(url,UriKind.Absolute,out dest) ||
               dest.Scheme!=Uri.UriSchemeHttp || dest.Host!="127.0.0.1" || dest.UserInfo!="" || dest.AbsolutePath!="/" || dest.Fragment.Length!=44)return;
#if TESTING
            File.WriteAllText(Path.Combine(Root,"demo-url.txt"),dest.AbsoluteUri);
#else
            try{Process.Start(new ProcessStartInfo(dest.AbsoluteUri){UseShellExecute=true});}
            catch(Exception){Warn("无法启动默认浏览器。请检查系统的 HTTP 打开方式。");}
#endif
        }
        private void Reveal(string path)
        {
            if(string.IsNullOrEmpty(path)|| !File.Exists(path)){Warn("文件已移动，无法定位。");return;}
            var exe=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
            Process.Start(new ProcessStartInfo(exe,"/select,\""+path+"\""){UseShellExecute=false});
        }
    }
}
