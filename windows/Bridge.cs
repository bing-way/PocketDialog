using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Threading;

namespace PocketDialog
{
    internal class Packet
    {
        public string Phase {get;set;}
        public string Mode {get;set;}
        public string Code {get;set;}
        public string Name {get;set;}
        public string Message {get;set;}
        public long Size {get;set;}
        public long Bytes {get;set;}
        public int Turn {get;set;}
        public int Seconds {get;set;}
        public string LocalPath {get;set;}
        public string Digest {get;set;}
        public string URL {get;set;}
        public string QR {get;set;}
    }

    internal sealed class Link : IDisposable
    {
        private readonly Dispatcher ui;
        private readonly Action<Packet> receive;
        private readonly Process child;
        private StreamWriter stream;
        private volatile bool closed;
        public string Bind { get;private set; }
        public Link(string bind,Dispatcher dispatcher,Action<Packet> callback)
        {
            Bind=bind;
            ui=dispatcher;
            receive=callback;
            var exe=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"engine\pocket-core.exe");
            if(!File.Exists(exe))throw new IOException("请先将整个压缩包解压，保留 engine 文件夹。");
            var si=new ProcessStartInfo(exe);
            si.UseShellExecute=false;
            si.CreateNoWindow=true;
            si.StandardOutputEncoding=new UTF8Encoding(false);
            si.RedirectStandardInput=si.RedirectStandardOutput=true;
            si.WorkingDirectory=Path.GetDirectoryName(exe);
            child=Process.Start(si);
            stream=new StreamWriter(child.StandardInput.BaseStream,new UTF8Encoding(false)){ AutoFlush=true };
            var reader=new Thread(Read){IsBackground=true,Name="PocketDialog transfer"};
            reader.Start();
        }
        private void Queue(Packet packet)
        {
            if(!closed && !ui.HasShutdownStarted) ui.BeginInvoke(new Action(delegate{if(!closed)receive(packet);}));
        }
        private void Read()
        {
            try
            {
                var json=new JavaScriptSerializer();
                string line;
                while(!closed && (line=child.StandardOutput.ReadLine())!=null)
                {
                    var packet=json.Deserialize<Packet>(line);
                    if(packet==null)break;
                    Queue(packet);
                    if(packet.Phase=="expired" || packet.Phase=="error")return;
                }
            }
            catch(Exception){}
            if(!closed)Queue(new Packet{Phase="error",Message="传输进程已退出，请重新连接。"});
        }
        public void Command(object command)
        {
            if(closed)throw new IOException("连接已关闭。");
            stream.WriteLine(new JavaScriptSerializer().Serialize(command));
        }
        public void Dispose()
        {
            if(closed)return;
            closed=true;
            try{stream.WriteLine("{\"Action\":\"stop\"}");}catch(Exception){}
            try{stream.Dispose();}catch(Exception){}
            if(!child.HasExited)child.WaitForExit(300);
            child.Dispose();
        }
    }

    internal class NetworkChoice
    {
        public readonly string Address,Label;
        public bool IsLocal {get{return Address=="127.0.0.1";}}
        public NetworkChoice(string addr,string label){Address=addr;Label=label;}
        internal static List<NetworkChoice> Choices()
        {
            var list=new List<NetworkChoice>{new NetworkChoice("127.0.0.1","本机体验")};
            try{
                var adapters=NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n=>n.OperationalStatus==OperationalStatus.Up &&
                         (n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211 || n.NetworkInterfaceType==NetworkInterfaceType.Ethernet))
                    .OrderByDescending(n=>n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211);
                foreach(var net in adapters){
                    var props=net.GetIPProperties();
                    if(!props.GatewayAddresses.Any(p=>p.Address.AddressFamily==AddressFamily.InterNetwork && !p.Address.Equals(IPAddress.Any)))continue;
                    foreach(var entry in props.UnicastAddresses){
                        if(entry.Address.AddressFamily!=AddressFamily.InterNetwork)continue;
                        var b=entry.Address.GetAddressBytes();
                        if(b[0]!=10 && !(b[0]==192 && b[1]==168) && !(b[0]==172 && b[1]>=16 && b[1]<32))continue;
                        string key=entry.Address.ToString();
                        if(!list.Any(n=>n.Address==key))list.Add(new NetworkChoice(key,(net.NetworkInterfaceType==NetworkInterfaceType.Wireless80211?"Wi-Fi":"局域网")+"  ·  "+key));
                    }
                }
            }catch(NetworkInformationException){}
            return list;
        }
    }
}
