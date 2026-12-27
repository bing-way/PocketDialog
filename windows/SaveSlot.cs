using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Globalization;

namespace PocketDialog
{
    // Outgoing files are always staged in one fresh directory. No Downloads/Desktop watcher.
    internal sealed class SaveSlot
    {
        internal readonly string Folder,Expected,Name;
        private DateTime stamp;
        private long length;
        private int reads;
        private string last;
        internal static bool GoodLeaf(string name)
        {
            if(string.IsNullOrWhiteSpace(name) || name.Length>92 || name.Trim(' ','.')!=name ||
                    name.IndexOfAny(Path.GetInvalidFileNameChars())>=0 ||
                    name.Any(c=>char.IsControl(c) || CharUnicodeInfo.GetUnicodeCategory(c)==UnicodeCategory.Format) ||
                    Regex.IsMatch(name,@"^(CON|AUX|PRN|NUL|CONIN\$|CONOUT\$|CLOCK\$|COM[0-9¹²³]|LPT[0-9¹²³]) *(\.|$)",RegexOptions.IgnoreCase))return false;
            return !name.Contains("/") && !name.Contains("\\");
        }
        internal static string Suggested(string input)
        {
            try{
                string file=Path.GetFileName((input??"").Trim().Trim('"'));
                return GoodLeaf(file)?file:"";
            }catch(ArgumentException){return "";}
        }
        internal SaveSlot(string root,string filename)
        {
            if(!GoodLeaf(filename))throw new ArgumentException("请输入单个文件名，保留软件里的文件后缀。");
            Name=filename;
            Folder=Path.Combine(root,"Outbox",DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,10));
            Expected=Path.Combine(Folder,filename);
            if(Expected.Length>240)throw new ArgumentException("文件路径太长，请缩短名称。");
            if(Directory.Exists(Folder))throw new IOException("未能分配新的保存位置。");
            Directory.CreateDirectory(Folder);
        }
        internal void RemoveIfEmpty()
        {
            try{Directory.Delete(Folder,false);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        internal string StableFile()
        {
            try{
                if(!Directory.Exists(Folder) || (File.GetAttributes(Folder)&FileAttributes.ReparsePoint)!=0)return null;
                var options=Directory.EnumerateFiles(Folder).Take(8).Where(file=>{
                    var leaf=Path.GetFileName(file);
                    var ext=Path.GetExtension(file);
                    if(!GoodLeaf(leaf) || Regex.IsMatch(ext,@"^\.(tmp|temp|bak|part|partial|crdownload|download|lnk|url|lock)$",RegexOptions.IgnoreCase))return false;
                    return string.Equals(leaf,Name,StringComparison.OrdinalIgnoreCase) ||
                        (ext.Length>1 && ext.Length<=12 && string.Equals(Path.GetFileNameWithoutExtension(file),Name,StringComparison.OrdinalIgnoreCase));
                }).ToList();
                if(options.Count!=1){reads=0;return null;}
                var candidate=new FileInfo(options[0]);
                if(candidate.Length==0 || (candidate.Attributes & (FileAttributes.ReparsePoint|FileAttributes.Hidden|FileAttributes.System))!=0){reads=0;return null;}
                if(last==candidate.FullName && stamp==candidate.LastWriteTimeUtc && length==candidate.Length)reads++;
                else{
                    stamp=candidate.LastWriteTimeUtc;last=candidate.FullName;length=candidate.Length;reads=1;
                }
                if(reads>=3){
                    using(var f=new FileStream(last,FileMode.Open,FileAccess.Read,FileShare.Read)){
                        if(f.Length!=length){reads=0;return null;}
                    }
                    return last;
                }
            }
            catch(IOException){reads=0;}
            catch(UnauthorizedAccessException){reads=0;}
            return null;
        }
    }
}
