using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace Framecut;

internal static class LocalFiles
{
    // Low-integrity launches cannot write to ordinary user folders or reliably
    // talk to the desktop shell. Never infer this from a folder name alone.
    internal static readonly bool RestrictedLaunch=IsLowIntegrity();

    [DllImport("advapi32.dll",SetLastError=true)]
    static extern bool GetTokenInformation(Microsoft.Win32.SafeHandles.SafeAccessTokenHandle token,
        int kind,nint buffer,int size,out int needed);

    static bool IsLowIntegrity()
    {
        const int TokenIntegrityLevel=25;
        using var identity=WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
        var buffer=Marshal.AllocHGlobal(128);
        try
        {
            if(!GetTokenInformation(identity.AccessToken,TokenIntegrityLevel,buffer,128,out _))return false;
            var label=new SecurityIdentifier(Marshal.ReadIntPtr(buffer));
            return label.Value is "S-1-16-0" or "S-1-16-4096";
        }
        finally {Marshal.FreeHGlobal(buffer);}
    }

    // Keep ordinary user data outside the installation. A portable low-integrity
    // launch may be able to write only beside the executable or to LocalLow.
    public static readonly string? StateDirectory=FindStateDirectory();

    static string? FindStateDirectory()
    {
#if SMOKE
        return Ensure(Path.GetFullPath(".build/test-user"));
#else
        return Ensure(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Framecut")) ??
            Ensure(Path.Combine(AppContext.BaseDirectory,"FramecutData")) ??
            Ensure(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"AppData","LocalLow","Framecut"));
#endif
    }

    static bool Expected(Exception error) => error is IOException or UnauthorizedAccessException
        or NotSupportedException or ArgumentException or System.Security.SecurityException;

    internal static bool Writable(string? folder)
    {
        if(string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder) || !Directory.Exists(folder))return false;
        try
        {
            var path=Path.Combine(folder,$".framecut-{Guid.NewGuid():N}.probe.mp4");
            using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose);
            stream.WriteByte(0);
            stream.Flush();
            return true;
        }
        catch(Exception error) when(Expected(error)){return false;}
    }

    static string? Ensure(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            return Writable(folder)?folder:null;
        }
        catch(Exception error) when(Expected(error)){return null;}
    }

    public static string? Read(string name)
    {
        if(StateDirectory==null)return null;
        try
        {
            var file=Path.Combine(StateDirectory,name);
            var info=new FileInfo(file);
            return info.Exists && info.Length<=4*1024*1024?File.ReadAllText(file):null;
        }
        catch(Exception error) when(Expected(error)){return null;}
    }

    public static bool Write(string name,string content)
    {
        if(StateDirectory==null)return false;
        string path=Path.Combine(StateDirectory,name),temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllText(temp,content);
            File.Move(temp,path,true);
            return true;
        }
        catch(Exception error) when(Expected(error)){return false;}
        finally
        {
            try{File.Delete(temp);}
            catch(Exception error) when(Expected(error)){}
        }
    }

    internal static string? ExportFolder()
    {
        string? last=Read("export-directory.txt")?.Trim();
        if(Writable(last))return last;
        var videos=Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        if(Writable(videos))return videos;
        return Ensure(Path.Combine(AppContext.BaseDirectory,"Exports")) ??
            (StateDirectory==null ? null : Ensure(Path.Combine(StateDirectory,"Exports")));
    }

    internal static string ExportName(string? folder,string source)
    {
        var stem=Path.GetFileNameWithoutExtension(source)+"_剪辑";
        var name=stem+".mp4";
        if(folder==null)return name;
        for(int i=2;File.Exists(Path.Combine(folder,name));i++)name=$"{stem} ({i}).mp4";
        return name;
    }

    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int SHParseDisplayName(string name,nint context,out nint idList,uint attributes,out uint result);
    [DllImport("shell32.dll",ExactSpelling=true)]
    static extern int SHOpenFolderAndSelectItems(nint item,uint count,nint children,uint flags);

    static bool SelectInExplorer(string path)
    {
        if(SHParseDisplayName(path,0,out var pidl,0,out _) < 0 || pidl==0)return false;
        try {return SHOpenFolderAndSelectItems(pidl,0,0,0)==0;}
        finally {Marshal.FreeCoTaskMem(pidl);}
    }

    static bool OpenFolder(string folder)
    {
        using var process=Process.Start(new ProcessStartInfo(folder){UseShellExecute=true,Verb="open"});
        return true; // The shell can reuse an existing Explorer window and return no process.
    }

    internal static bool Reveal(string file,Func<string,bool>? select=null,Func<string,bool>? open=null)
    {
        var folder=Path.GetDirectoryName(file);
        if(!Directory.Exists(folder))return false;
        try {if(File.Exists(file) && (select??SelectInExplorer)(file))return true;}
        catch(Exception) { /* The shell may reject file selection but allow the directory. */ }
        try {return (open??OpenFolder)(folder);}
        catch(Exception) {return false;}
    }
}
