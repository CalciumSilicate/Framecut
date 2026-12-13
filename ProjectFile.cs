using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Framecut;

// Only store editing decisions. Files are probed again on load, never treat a
// saved project as a source of decoder settings, executable paths or arguments.
internal record ProjectFile(int Version,string Video,Cut[] Cuts,string? Audio=null,bool Replace=false,
    bool Continuous=false,double Gain=.8,double OriginalGain=1,double Position=0,double? Pending=null)
{
    public const string RecoveryName="recovery.framecut";
    static readonly JsonSerializerOptions Options=new(){WriteIndented=true};
    public static ProjectFile Capture(Project project,double position,double? pending)=>
        new(1,project.Video.Path,project.Cuts,project.Sound?.Track.Path,project.Sound?.Replace??false,
            project.Sound?.Continuous??false,project.Sound?.Gain??.8,project.OriginalGain,position,pending);
    public string Encode()=>JsonSerializer.Serialize(this,Options);
    public static ProjectFile Parse(string data)
    {
        var state=JsonSerializer.Deserialize<ProjectFile>(data,Options);
        if(state==null || state.Version!=1 || state.Cuts==null || state.Cuts.Length>10000
            || state.Cuts.Any(c=>c==null || c.Start<0 || c.End<=c.Start)
            || state.Gain is <0 or >1 || state.OriginalGain is <0 or >1
            || state.Position<0 || state.Pending<0)
            throw new InvalidDataException("工程文件无效或版本不受支持。");
        return state;
    }
    static async Task<Media> ProbeLocal(string path,CancellationToken token)
    {
        if(string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)
            || path.StartsWith(@"\\") || path.StartsWith("//") || !File.Exists(path))
            throw new IOException("找不到工程所用的本地素材。\n"+path);
        return await Engine.Probe(path,token);
    }
    public async Task<Project> Restore(CancellationToken token)
    {
        var video=await ProbeLocal(Video,token);
        if(!video.Video || Cuts.Any(c=>c.End>video.Duration+.0005) || Pending>=video.Duration)
            throw new IOException("原视频已变化，无法匹配保存的切点。");
        Sound? sound=null;
        if(Audio!=null)
        {
            var track=await ProbeLocal(Audio,token);
            if(!track.Audio)throw new IOException("保存的外部音轨无法读取。");
            sound=new(track,Replace,Continuous,Gain);
        }
        return new(video,Cuts,sound,OriginalGain);
    }
}

public partial class MainWindow
{
    readonly DispatcherTimer saveTimer=new(){Interval=TimeSpan.FromMilliseconds(350)};
    double? resumePosition;
    bool recoveryWarning;
    void ScheduleSave()
    {
        if(edit==null || demo || loading)return;
        saveTimer.Stop();saveTimer.Start();
    }
    void SaveRecovery()
    {
        saveTimer.Stop();
        if(edit==null || demo)return;
        var data=ProjectFile.Capture(edit,resumePosition??pos,pending).Encode();
        if(!LocalFiles.Write(ProjectFile.RecoveryName,data) && !recoveryWarning)
        {
            recoveryWarning=true;
            Notify("自动保存不可用，请按 Ctrl + S 另存工程");
        }
    }
    void SaveProject(object? sender,RoutedEventArgs? e)
    {
        if(edit==null || loading)return;
        try
        {
            var folder=LocalFiles.ExportFolder();
            var picker=new SaveFileDialog{Title="保存剪辑工程",DefaultExt=".framecut",Filter="Framecut 工程|*.framecut",
                FileName=Path.GetFileNameWithoutExtension(edit.Video.Name)+".framecut",OverwritePrompt=true,
                RestoreDirectory=true,CreateTestFile=false};
            if(folder!=null)picker.InitialDirectory=picker.DefaultDirectory=folder;
            if(picker.ShowDialog(this)!=true)return;
            var path=picker.FileName;
            if(!Path.GetExtension(path).Equals(".framecut",StringComparison.OrdinalIgnoreCase))
                throw new IOException("工程文件须使用 .framecut 扩展名。");
            if(!LocalFiles.Writable(Path.GetDirectoryName(path)))throw new IOException("所选目录不可写，请选择其他目录。");
            var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                File.WriteAllText(temp,ProjectFile.Capture(edit,pos,pending).Encode());
                File.Move(temp,path,true);
            }
            finally {if(File.Exists(temp))File.Delete(temp);}
            Notify("工程已保存");
        }
        catch(Exception ex){Report("无法保存工程。\n"+ex.Message);}
        finally{FocusEditor();}
    }
}
