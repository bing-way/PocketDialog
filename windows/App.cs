using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Markup;
using System.Threading;

[assembly:AssemblyTitle("PocketDialog")]
[assembly:AssemblyProduct("PocketDialog")]
[assembly:AssemblyDescription("随身文件窗 · Windows dialogs and a phone browser")]
[assembly:AssemblyVersion("0.2.0.0")]
[assembly:AssemblyFileVersion("0.2.0.0")]

namespace PocketDialog
{
    internal static class Entry
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if(args.Length==1 && (args[0]=="--practice-open" || args[0]=="--practice-save"))
                return Practice.Run(args[0]=="--practice-save");
            try{
                bool first;
                using(var one=new Mutex(true,
#if TESTING
                    @"Local\PocketDialog.QA.02",
#else
                    @"Local\PocketDialog.Desktop.02",
#endif
                    out first)){
                    if(!first){MessageBox.Show("PocketDialog 已在运行。请从任务栏切换回窗口，或在文件窗口按 Ctrl + Alt + J。","PocketDialog");return 0;}
                    var app=new Application();
                    using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("PocketDialog.Main.xaml")){
                        var window=(Window)XamlReader.Load(stream);
                        var ui=new Shell(window);
                        app.DispatcherUnhandledException+=delegate(object sender,System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e){
                            e.Handled=true;
                            ui.Fail("此操作未完成。"+e.Exception.Message);
                        };
#if TESTING
                        window.ContentRendered+=delegate{ui.TestOnStartup();};
#endif
                        app.Run(window);
                        GC.KeepAlive(ui);
                    }
                    one.ReleaseMutex();
                }
                return 0;
            }catch(Exception e){
#if TESTING
                File.WriteAllText(Path.Combine(Practice.DataRoot,"app-error.txt"),e.ToString());
#else
                MessageBox.Show("启动失败。请从完整解压后的文件夹启动。\n"+e.Message,"PocketDialog");
#endif
                return 1;
            }
        }
    }
}
