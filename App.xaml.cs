using System.Windows;
namespace Framecut;
public partial class App : Application
{
    public static System.Windows.Media.FontFamily UiFont {get;} =
        new(new Uri("pack://application:,,,/"), "./Fonts/#Lexend, ./Fonts/#Noto Sans SC");
#if SMOKE
    public App()
    {
        Environment.CurrentDirectory=Environment.GetEnvironmentVariable("FRAMECUT_TEST")!;
        File.WriteAllText(".build/report.txt","App initializing\n");
        AppDomain.CurrentDomain.UnhandledException+=(_,args)=>File.AppendAllText(".build/report.txt",args.ExceptionObject+"\n");
        DispatcherUnhandledException+=(_,args)=>{File.AppendAllText(".build/report.txt",args.Exception+"\n");Environment.Exit(2);};
    }
#endif
}
