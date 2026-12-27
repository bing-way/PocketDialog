using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Microsoft.Win32;

namespace PocketDialog
{
    internal sealed partial class Shell
    {
        [DllImport("user32.dll")] private static extern bool FlashWindow(IntPtr h,bool invert);
        private void ChooseFile()
        {
            var picker=new OpenFileDialog{Title="选择要交给手机的文件",CheckFileExists=true,Multiselect=false,Filter="所有文件|*.*"};
            if(picker.ShowDialog(window)==true)PrepareFile(picker.FileName);
        }
        private void PrepareFile(string file)
        {
            if(string.IsNullOrEmpty(file) || file.StartsWith(@"\\") || !Path.IsPathRooted(file)){
                Warn("只支持这台电脑上的普通文件。");return;
            }
            var info=new FileInfo(file);
            if(!info.Exists || info.Length==0 || info.Length>134217728 || (info.Attributes&FileAttributes.ReparsePoint)!=0){
                if(slot!=null){
                    Page("另存为  ·  已保留原件","此文件无法发送","只支持非空的普通文件，单件不能超过 128 MiB。原件保留在本次中转目录。");
                    Buttons("定位本次文件",delegate{Reveal(file);},null,null,readyForNext);
                    locked=false;
                }else Warn("只支持非空的普通文件，单件不能超过 128 MiB。");
                return;
            }
            lastSaved=file;
            Page("发件  ·  电脑 → 手机","将这一份交给手机","只提供下面这份文件。配对后还需你确认取件。");
            Card(info.Name,info.Length,"仅此文件");
            ShowNetwork(true);
            Buttons(link==null?"开始连接":"发给当前设备",delegate{Begin("send",file);},null,null,readyForNext);
            Btn("Back").Content="取消并返回";
        }
        private void Begin(string mode,string path)
        {
            bool start=link==null;
            if(!start && !readyForNext){Warn("本次传输尚未完成。");return;}
            Directory.CreateDirectory(Inbox);
            Page(mode=="receive"?"手机 → 电脑":"电脑 → 手机","准备连接","正在启动本次传输…");
            if(start){
                endAt=DateTime.UtcNow.AddMinutes(10);
                link=new Link(Network.Address,window.Dispatcher,delegate(Packet packet){Safe(delegate{Handle(packet);});});
            }
            readyForNext=false;
            link.Command(new{Action=start?"start":"new",Mode=mode,Bind=link.Bind,Dir=Inbox,Path=path});
            UpdateStatus();
        }
        private void Approve()
        {
            if(link==null || lastEvent==null || (lastEvent.Phase!="request" && lastEvent.Phase!="offered"))return;
            link.Command(new{Action="allow",Turn=lastEvent.Turn});
            Show("Primary",false);
            Text("Info","已确认。请在手机浏览器中继续。");
        }
        private void Handle(Packet e)
        {
            if(link==null)return;
            if(e.Phase=="error" || e.Phase=="expired"){
                if(e.Phase=="expired" && (readyForNext || waitingSave)){
                    StopLink();Warn("本次连接已到期。已保存的文件仍在电脑上。");ShowNetwork(home);
                    if(home)Show("PracticeButton",true);else Btn("Back").Content="返回首页";
                }else Fail(e.Message);
                return;
            }
            bool repeated=lastEvent!=null && lastEvent.Phase==e.Phase && lastEvent.Turn==e.Turn;
            lastEvent=e;
            if(!string.IsNullOrEmpty(e.Code))code=e.Code;
            bool receive=e.Mode=="receive",local=link.Bind=="127.0.0.1";
            string tag=receive?(target!=null?"打开  ·  手机 → 电脑":"收件  ·  手机 → 电脑"):
                (slot!=null?"另存为  ·  电脑 → 手机":"发件  ·  电脑 → 手机");
            string device=local?"浏览器":"手机";
            UpdateStatus();
            switch(e.Phase){
                case "waiting":
                    url=e.URL;
                    Page(tag,local?"在本机模拟手机":"用手机相机扫码",local?
                        "已打开本机网页。若没有自动打开，可以点下方按钮。":"两台设备需在同一可信局域网。用系统浏览器打开，核对配对码后再传文件。");
                    if(local){
                        Buttons("重新打开体验页",OpenPage,null,null,false);
                        OpenPage();
                    }else{
                        DisplayQR(e);
                        Buttons("扫码打不开？",delegate{Warn("检查是否在同一网段、是否允许此程序访问专用网络。访客 Wi-Fi 可能隔离设备。也可返回使用本机体验。");},null,null,false);
                    }
                    break;
                case "paired":
                    Page(tag,practice!=null?"在网页里合成申请材料":"等待"+device+"选文件",practice!=null?
                        "在刚打开的网页点“多张照片合成 PDF”，选择三张示例材料，合成后点“发给电脑确认”。":
                        "在"+device+"里拍摄、选文件，或把照片排成一份 PDF。核对两边配对码，确定来自你的设备。");
                    Pair();
                    break;
                case "offered":
                    Page(tag,"接收这份文件？",target==null?"请核对配对码和文件名。只接收你信任的文件。":
                        "请核对配对码。接收后只填入文件路径，由你点“打开”。");
                    Pair();Card(e.Name,e.Size,"等待你确认");
                    Buttons(target==null?"确认接收":"接收并填入",Approve,null,null,false);
                    if(!window.IsActive)FlashWindow(hwnd,true);
                    break;
                case "request":
                    Page(tag,"允许这台设备取件？","请核对配对码和文件名。允许后，这台设备可以接收下面这一个文件。");
                    Pair();Card(e.Name,e.Size,"尚未放行");
                    Buttons("允许取件",Approve,null,null,false);
                    if(!window.IsActive)FlashWindow(hwnd,true);
                    break;
                case "available":
                case "ready":
                    Page(tag,receive?"等待文件传入":"请到"+device+"点接收",receive?"请保持页面打开。":
                        "接收完成后，在"+device+"页面点“保存到本机”。");
                    Card(e.Name,e.Size,"已放行");
                    break;
                case "uploading":
                case "downloading":
                    if(!repeated){
                        Page(tag,receive?"正在接收":"正在交给"+device,"正在传输这一份文件。");
                        Card(e.Name,e.Size,"传输中");Show("Bar",true);
                    }
                    Get<ProgressBar>("Bar").Value=e.Size>0?100.0*e.Bytes/e.Size:0;
                    break;
                case "delivered":
                    Page(tag,"等待浏览器校验","文件已经发出，正在等浏览器核对完整性。请保持接收页开启。");
                    Card(e.Name,e.Size,"等待回执");break;
                case "done":
                    readyForNext=true;
                    if(receive){
                        attachedPath=e.LocalPath;
                        if(string.IsNullOrEmpty(attachedPath) || !File.Exists(attachedPath))throw new IOException("收到的文件已不可用。");
                        bool filled=false;
                        IntPtr current=DialogTarget.GetForegroundWindow();
                        if(target!=null && (current==hwnd || current==target.Window))
                            filled=target.Fill(attachedPath,"open");
                        Received(filled,false);
                    }else{
                        Page(tag,"浏览器已确认接收","请先在接收页点“保存到本机”，再开始下一次传输。");
                        Card(e.Name,e.Size,"本次取件已用完");
                        Buttons("继续收发",delegate{Reset(true);},lastSaved!=null?"在电脑上定位原件":null,
                            lastSaved==null?(Action)null:delegate{Reveal(lastSaved);},true);
                        goBack=delegate{Reset(false);};Btn("Back").Content="断开并返回";
                        locked=false;
                    }
                    break;
                case "failed":Fail(e.Message);break;
            }
        }
        private void Received(bool filled,bool retry)
        {
            var file=new FileInfo(attachedPath);
            bool has=target!=null,canTry=has && !filled && !retry && target.StillOpen();
            Page(has?"打开  ·  手机 → 电脑":"收件  ·  手机 → 电脑",
                filled?"路径已填好":has?"文件已收，未改动窗口":"已收进电脑",
                filled?"回到刚才的文件窗口，检查后点“打开”。":has?
                "窗口、焦点或文件名可能已改变。可以把下方文件拖到支持拖放的软件，或在文件夹中查看。":
                "文件保留在本机收件夹。可直接拖动下方卡片，或在文件夹中查看。");
            dragSource=attachedPath;
            Card(file.Name,file.Length,filled?"等待你点“打开”":"可从这里拖出");
            if(filled){
                Buttons("回到原文件窗口",delegate{if(target!=null && target.StillOpen())DialogTarget.SetForegroundWindow(target.Window);else Warn("文件窗口已关闭，文件仍保留在本机。");},
                    "在文件夹中查看",delegate{Reveal(attachedPath);},true);
                DialogTarget.SetForegroundWindow(target.Window);
            }else if(canTry){
                Buttons("尝试填回原窗口",delegate{Received(target.Fill(attachedPath,"open"),true);},
                    "在文件夹中查看",delegate{Reveal(attachedPath);},true);
            }else{
                Buttons("在文件夹中查看",delegate{Reveal(attachedPath);},"复制完整路径",delegate{Clipboard.SetText(attachedPath);Btn("Secondary").Content="已复制路径";},true);
            }
            locked=practice!=null;
        }
        private void SaveSetup()
        {
            Page("另存为  ·  电脑 → 手机","先保存到本机中转目录","请检查文件名和后缀。原窗口保存完成后，你再决定是否发送。");
            Show("SaveName",true);
            var box=Get<TextBox>("SaveName");
            box.Text=SaveSlot.Suggested(target.Original);
            box.IsReadOnly=practice!=null;
            box.ToolTip="文件会保存在 "+Path.Combine(Root,"Outbox");
            ShowNetwork(true);
            Buttons("填入保存路径",PlaceSavePath,null,null,readyForNext);
            Btn("Back").Content="取消并返回";
        }
        private void PlaceSavePath()
        {
            var name=Get<TextBox>("SaveName").Text;
            if(!SaveSlot.GoodLeaf(name)){Warn("请输入合法文件名，例如 活动回执.pdf。不要输入路径。");return;}
            slot=new SaveSlot(Root,name);
            if(!target.Fill(slot.Expected,"save")){
                slot.RemoveIfEmpty();
                Fail("文件窗口或名称已改变，未能填入。可重新按快捷键，或保存后把文件拖入本工具。");return;
            }
            waitingSave=true;ticks=closedTicks=0;
            Page("另存为  ·  电脑 → 手机","现在请点原窗口的“保存”","只等待本次新建目录中的成品。不会读取其他目录，也不会自动发送。");
            Card(slot.Name,0,"等待软件完成写入");
            Buttons("回到另存为窗口",delegate{if(target.StillOpen())DialogTarget.SetForegroundWindow(target.Window);else Warn("保存窗口已关闭，正在检查写入结果。");},null,null,false);
            DialogTarget.SetForegroundWindow(target.Window);
        }
        private void StartPractice(bool save)
        {
            if(!save){Reset(false);selected=0;}
            EndPractice();
            Page("本机演练  ·  "+(save?"领取回执":"提交报名材料"),"正在打开系统文件窗口","这一步会新建一个练习窗口。你决定是否点击打开或保存。");
            practice=new Practice(save);target=null;
            ticks=0;lookingForDemo=true;
        }
        private void Tick()
        {
            if(link!=null)UpdateStatus();
            if(lookingForDemo && practice!=null){
                if(practice.Exited || ++ticks>35){Fail("演练窗口已关闭或无法识别。可返回试用独立收发。");return;}
                var d=practice.FindDialog();
                if(d==null)return;
                if(d.Kind!=(practice.Save?"save":"open")){Fail("本机语言的文件按钮尚未支持。");return;}
                lookingForDemo=false;target=d;BringForward();
                if(practice.Save)SaveSetup();else Begin("receive","");
                return;
            }
            if(practice!=null && practice.Exited){
                bool save=practice.Save;
                string selectedFile=practice.Result();
                int resultCode=practice.ResultCode;
                EndPractice();
                if(resultCode==1){Reset(false);Warn("演练已取消。已接收的文件仍留在原处。");return;}
                if(resultCode==2){Fail("演练只会在本次指定的中转目录生成练习回执。");return;}
                if(resultCode!=0 || string.IsNullOrEmpty(selectedFile)){Fail("演练程序未返回文件路径，代码 "+resultCode+"。");return;}
                if(!save){
                    if(!string.Equals(attachedPath,selectedFile,StringComparison.OrdinalIgnoreCase)){
                        Fail("练习窗口选择了其他文件，本工具没有读取它。");return;
                    }
                    Page("本机演练  ·  第一步完成","报名表已拿到这份文件","真正的 Windows 文件窗口已返回刚才的路径。可以接着试“另存为”，把一张模拟回执送回原网页。");
                    var file=new FileInfo(attachedPath);
                    dragSource=attachedPath;Card(file.Name,file.Length,"窗口返回的路径一致");
                    target=null;locked=false;
                    Buttons("接着试另存为",delegate{StartPractice(true);},"查看刚才的文件",delegate{Reveal(attachedPath);},true);
                    BringForward();
                    return;
                }else if(slot==null || !string.Equals(selectedFile,slot.Expected,StringComparison.OrdinalIgnoreCase)){
                    Fail("回执没有写入本次目录。");return;
                }
            }
            if(!waitingSave || slot==null || target==null)return;
            if(++ticks>450){Fail("未检测到保存结果。已停止等待，已保存的文件不会被删除。");return;}
            if(target.StillOpen())return;
            closedTicks++;
            string saved=slot.StableFile();
            if(saved!=null){
                waitingSave=false;
                target=null;
                PrepareFile(saved);
                if(link==null || new FileInfo(saved).Length>134217728)ShowNetwork(true);
                BringForward();return;
            }
            if(closedTicks==15){
                Text("Heading","还没找到成品");
                Text("Info","可能已取消、改名或还在写入。可继续等候，或回首页手动选择文件。");
                Show("Primary",false);
            }
        }
    }
}
