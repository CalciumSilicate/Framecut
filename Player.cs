using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Framecut;

// D3D11 swapchain hosted by a child HWND. The owner handles mouse and keyboard.
public sealed class Preview : HwndHost
{
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    static extern IntPtr CreateWindowEx(int ex,string cls,string title,int style,int x,int y,int w,int h,
        IntPtr parent,IntPtr id,IntPtr instance,IntPtr param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        var h = CreateWindowEx(0,"static","",0x5E000000,0,0,1,1,parent.Handle,0,0,0);
        return new(this,h);
    }
    protected override void DestroyWindowCore(HandleRef hwnd) => DestroyWindow(hwnd.Handle);
}

internal sealed class Player : IDisposable
{
    const string Lib="libmpv-2.dll";
    [DllImport(Lib)] static extern nint mpv_create();
    [DllImport(Lib)] static extern int mpv_initialize(nint ctx);
    [DllImport(Lib)] static extern void mpv_terminate_destroy(nint ctx);
    [DllImport(Lib)] static extern int mpv_set_option_string(nint ctx,string name,string value);
    [DllImport(Lib)] static extern int mpv_set_property_string(nint ctx,string name,string value);
    [DllImport(Lib)] static extern int mpv_get_property(nint ctx,string name,int type,out double value);
    [DllImport(Lib,EntryPoint="mpv_get_property")] static extern int GetFlag(nint ctx,string name,int type,out int value);
    [DllImport(Lib)] static extern int mpv_command_async(nint ctx,ulong tag,nint[] args);
    [DllImport(Lib)] static extern nint mpv_wait_event(nint ctx,double timeout);
    [DllImport(Lib)] static extern nint mpv_error_string(int code);

    [StructLayout(LayoutKind.Sequential)]
    struct MpvEvent { public int Id,Error; public ulong User; public nint Data; }
    nint handle;
    public bool Loaded {get;private set;}
    public event Action<string>? Error;
    public event Action? Ready;
    static Player()
    {
        NativeLibrary.SetDllImportResolver(typeof(Player).Assembly,(name,_,_) =>
            name == Lib ? NativeLibrary.Load(Engine.Bin(Lib)) : IntPtr.Zero);
    }
    public Player(IntPtr window)
    {
        handle=mpv_create();
        if (handle==0) throw new IOException("播放器初始化失败");
        void Option(string key,string value) => Check(mpv_set_option_string(handle,key,value));
        Option("config","no");
        Option("load-scripts","no");
        Option("audio-file-auto","no");
        Option("sub-auto","no");
        Option("sid","no");
        Option("pause","yes");
        Option("keep-open","yes");
        Option("idle","yes");
        Option("osd-level","0");
        Option("input-default-bindings","no");
        Option("input-vo-keyboard","no");
        Option("osc","no");
        Option("audio-pitch-correction","yes");
        if (window != 0)
        {
            Option("wid",window.ToString());
            Option("vo","gpu");
            Option("gpu-api","d3d11");
            Option("hwdec","auto-safe");
            Option("background-color","#080a0d");
        }
        else Option("vid","no");
        Check(mpv_initialize(handle));
    }
    static void Check(int code)
    {
        if (code<0) throw new IOException(Marshal.PtrToStringUTF8(mpv_error_string(code)));
    }
    public void Poll()
    {
        if (handle==0) return;
        while(true)
        {
            var e=Marshal.PtrToStructure<MpvEvent>(mpv_wait_event(handle,0));
            if(e.Id==0) break;
            if(e.Id==8) { Loaded=true; Ready?.Invoke(); }
            if(e.Id==7 && e.Data!=0 && Marshal.ReadInt32(e.Data)==4)
            {
                Loaded=false;
                Error?.Invoke(Marshal.PtrToStringUTF8(mpv_error_string(Marshal.ReadInt32(e.Data,4))) ?? "播放失败");
            }
        }
    }
    public void Do(params string[] words)
    {
        var args=new nint[words.Length+1];
        try
        {
            for(int i=0;i<words.Length;i++) args[i]=Marshal.StringToCoTaskMemUTF8(words[i]);
            Check(mpv_command_async(handle,0,args));
        }
        finally { foreach (var p in args) Marshal.FreeCoTaskMem(p); }
    }
    public void Open(string path)
    {
        Loaded=false;
        Paused=true;
        Do("loadfile",path,"replace");
    }
    public void Set(string key,string value) => Check(mpv_set_property_string(handle,key,value));
    public double Get(string key,double fallback=0) =>
        mpv_get_property(handle,key,5,out var n)>=0 && double.IsFinite(n) ? n : fallback;
    bool Flag(string key)=>GetFlag(handle,key,3,out int value)>=0 && value!=0;
    public bool Paused { get=>Flag("pause"); set=>Set("pause",value?"yes":"no"); }
    public bool Ended => Flag("eof-reached");
    public bool Seeking => Flag("seeking");
    public double Position => Get("time-pos/full",Get("time-pos"));
    public void Seek(double pos) => Do("seek",Clock.F(pos),"absolute+exact");
    public void Dispose()
    {
        if(handle==0)return;
        mpv_terminate_destroy(handle);
        handle=0;
    }
}
