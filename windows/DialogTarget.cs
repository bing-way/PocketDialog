using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace PocketDialog
{
    // A capability for ONE native file-name edit. No keyboard hooks, key simulation or auto-OK.
    internal sealed class DialogTarget
    {
        public readonly IntPtr Window, Edit;
        public readonly uint ProcessId, ThreadId;
        public readonly string Caption, Original, Kind, Layout, Button;
        internal const int HotkeyId = 0x34aa;
        internal const int WmHotkey = 0x0312;
        private const uint WM_GETTEXT = 0x000D, WM_SETTEXT = 0x000C, AbortHung = 0x0002;
        private delegate bool Enumerate(IntPtr child, IntPtr p);
        [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, Enumerate cb, IntPtr param);
        [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr h);
        [DllImport("user32.dll")] private static extern int GetDlgCtrlID(IntPtr h);
        [DllImport("user32.dll")] private static extern IntPtr GetDlgItem(IntPtr h, int id);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr h);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] internal static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint key);
        [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder s, int len);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder s, int len);
        [DllImport("user32.dll", EntryPoint="SendMessageTimeoutW", CharSet=CharSet.Unicode, SetLastError=true)]
        private static extern IntPtr ReadText(IntPtr h, uint msg, IntPtr w, [Out] StringBuilder buf, uint flags, uint millis, out IntPtr result);
        [DllImport("user32.dll", EntryPoint="SendMessageTimeoutW", CharSet=CharSet.Unicode, SetLastError=true)]
        private static extern IntPtr WriteText(IntPtr h, uint msg, IntPtr w, string buf, uint flags, uint millis, out IntPtr result);
        [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW",SetLastError=true)]
        private static extern IntPtr EditMessage(IntPtr h,uint msg,IntPtr w,IntPtr l,uint flags,uint millis,out IntPtr result);

        private static string Class(IntPtr h)
        {
            var s=new StringBuilder(128); GetClassName(h,s,s.Capacity); return s.ToString();
        }
        private static string Title(IntPtr h)
        {
            var s=new StringBuilder(500); GetWindowText(h,s,s.Capacity); return s.ToString();
        }
        private static string TextOf(IntPtr h)
        {
            var s=new StringBuilder(2048); IntPtr n;
            if (ReadText(h, WM_GETTEXT, (IntPtr)s.Capacity, s, AbortHung, 650, out n)==IntPtr.Zero ||
                n.ToInt64()>=s.Capacity-1) return null;
            return s.ToString();
        }
        private DialogTarget(IntPtr window, IntPtr edit, uint pid, uint thread, string old, string layout, string button)
        {
            Window=window; Edit=edit; ProcessId=pid; ThreadId=thread; Caption=Title(window);
            Original=old; Layout=layout; Button=button;
            var b=Regex.Replace(button,@"\s|\(&?.\)|&|…|\.$","").ToLowerInvariant();
            if(Regex.IsMatch(b,@"^(save|saveas|保存|另存为|儲存|存檔|speichern|enregistrer|guardar|salva|保存する|저장)$")) Kind="save";
            else if(Regex.IsMatch(b,@"^(open|insert|打开|開啟|插入|选择|选择文件|选取|upload|import|导入|öffnen|ouvrir|abrir|apri|開く|열기)$")) Kind="open";
            else Kind="unknown";
        }
        internal static DialogTarget Identify(IntPtr h)
        {
            if(h==IntPtr.Zero || Class(h)!="#32770" || !IsWindow(h) || !IsWindowVisible(h) || !IsWindowEnabled(h))return null;
            uint pid; uint tid=GetWindowThreadProcessId(h,out pid);
            IntPtr ok=GetDlgItem(h,1), cancel=GetDlgItem(h,2);
            if(tid==0 || pid==0 || Class(ok)!="Button" || Class(cancel)!="Button" || !IsWindowVisible(ok))return null;
            var candidates=new List<IntPtr>();bool shell=false;string layout="";
            EnumChildWindows(h,delegate(IntPtr v, IntPtr unused){
                var cls=Class(v);
                if(cls=="SHELLDLL_DefView")shell=true;
                if(cls!="Edit" || !IsWindowVisible(v) || !IsWindowEnabled(v))return true;
                var combo=GetParent(v);var host=GetParent(combo);int id=GetDlgCtrlID(v);
                if(Class(combo)!="ComboBox")return true;
                if(id==1001 && GetDlgCtrlID(combo)==0 && Class(host)=="FloatNotifySink")layout="Common Item Dialog";
                else if((id==1148 || id==1001) && GetDlgCtrlID(combo)==1148 && Class(host)=="ComboBoxEx32" &&
                    GetDlgCtrlID(host)==1148 && GetParent(host)==h)layout="Explorer-style Dialog";
                else return true;
                uint childPid;
                if(GetWindowThreadProcessId(v,out childPid)==tid && childPid==pid)candidates.Add(v);
                return true;
            },IntPtr.Zero);
            if(!shell || candidates.Count!=1)return null;
            string button=TextOf(ok), text=TextOf(candidates[0]);
            if(string.IsNullOrWhiteSpace(button) || text==null)return null;
            return new DialogTarget(h,candidates[0],pid,tid,text,layout,button);
        }
        internal bool StillOpen()
        {
            uint p;
            return IsWindow(Window) && GetWindowThreadProcessId(Window,out p)==ThreadId && p==ProcessId && IsWindowVisible(Window);
        }
        internal bool Fill(string fullPath, string operation)
        {
            if(!System.IO.Path.IsPathRooted(fullPath) || fullPath.Length>250 ||
               fullPath.IndexOfAny(new char[]{'\n','\r','"','\0'})>=0) return false;
            if(Kind!=operation || (operation!="open" && operation!="save"))return false;
            var now=Identify(Window);
            if(now==null || now.ProcessId!=ProcessId || now.ThreadId!=ThreadId || now.Edit!=Edit ||
               now.Caption!=Caption || now.Kind!=Kind || now.Button!=Button || now.Original!=Original ||
               now.Layout!=Layout)return false;
            IntPtr result;
            if(WriteText(Edit,WM_SETTEXT,IntPtr.Zero,fullPath,AbortHung,700,out result)==IntPtr.Zero ||
               result==IntPtr.Zero)return false;
            if(!string.Equals(TextOf(Edit),fullPath,StringComparison.Ordinal))return false;
            // Keep the actual file name visible when the private path is longer than the edit.
            const uint EM_SETSEL=0x00B1,EM_SCROLLCARET=0x00B7;
            EditMessage(Edit,EM_SETSEL,(IntPtr)fullPath.Length,(IntPtr)fullPath.Length,AbortHung,300,out result);
            EditMessage(Edit,EM_SCROLLCARET,IntPtr.Zero,IntPtr.Zero,AbortHung,300,out result);
            return string.Equals(TextOf(Edit),fullPath,StringComparison.Ordinal);
        }
    }
}
