using System;
using System.IO;
using PocketDialog;

class SlotChecks {
    static void Expect(bool ok,string msg){if(!ok)throw new Exception(msg);}
    static void Write(string f,string content){File.WriteAllText(f,content);}
    static void Never(SaveSlot s){
        for(int i=0;i<5;i++)Expect(s.StableFile()==null,"Unstable, unrelated or ambiguous output offered.");
    }
    static int Main(){
        foreach(string name in new[]{"..","NUL.txt","LPT1","..\\doc.txt","a:b.txt","a\nb.pdf","a\u202ez.jpg","x. ","","."})
            Expect(!SaveSlot.GoodLeaf(name),"Rejected leaf expected");
        Expect(SaveSlot.Suggested(@"C:\sub\报告.txt")=="报告.txt","Filename extraction");
        var root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"slot-"+Guid.NewGuid().ToString("N"));
        var s=new SaveSlot(root,"活动回执");
        Write(Path.Combine(s.Folder,"unrelated.pdf"),"1");
        Write(s.Expected+".tmp","2");
        Never(s);
        Write(s.Expected+".pdf","first");
        Expect(s.StableFile()==null && s.StableFile()==null,"First two readings");
        Write(s.Expected+".pdf","different length");
        Expect(s.StableFile()==null && s.StableFile()==null,"Changed file should reset counter");
        Expect(s.StableFile()==s.Expected+".pdf","Added extension not recognized");
        Write(s.Expected+".txt","second choice");Never(s);
        var second=new SaveSlot(root,"活动回执");
        Expect(second.Folder!=s.Folder,"Collision");
        Write(second.Expected,"");Never(second);
        Write(second.Expected,"hello");
        using(var held=new FileStream(second.Expected,FileMode.Open,FileAccess.Write,FileShare.None))Never(second);
        var empty=new SaveSlot(root,"test.txt");
        empty.RemoveIfEmpty();Expect(!Directory.Exists(empty.Folder),"Expected empty folder cleanup");
        second.RemoveIfEmpty();Expect(File.Exists(second.Expected),"Must preserve saved file");
        Console.WriteLine("PASS SaveSlot / isolated folder, changed length, locks, appended extension, ambiguity, non-empty contents");
        return 0;
    }
}
