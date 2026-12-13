using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Framecut;
public partial class ExportWindow : Window
{
    readonly Project project;
    readonly ComboBoxItem[] formats=EncoderSupport.Formats.Select(_=>new ComboBoxItem()).ToArray();
    readonly ComboBoxItem qualityItem=new();
    EncoderSupport support=new([]);
    VideoEncoder encoder=VideoEncoder.Software;
    VideoFormat Format=>Codec.SelectedIndex<0?VideoFormat.H264:(VideoFormat)Codec.SelectedIndex;
    EncodingOptions Profile=>new(Codec:Format,Encoder:encoder);
    bool refreshing,explicitFormat;
    CancellationTokenSource? task;
    string? result;
    public ExportWindow(Project p)
    {
        InitializeComponent();
        project=p;
        if(LocalFiles.RestrictedLaunch)Height+=52;
        MaxHeight=SystemParameters.WorkArea.Height-12;
        Summary.Text=(p.Cuts.Length==0?"完整视频":$"{p.Cuts.Length} 个片段")+"    ·    "+Clock.Stamp(p.Duration)
            +"    ·    "+(p.Sound==null?(p.Video.Audio?"原声":"无音频"):p.Sound.Replace?"覆盖原声":"叠加音频");
        Codec.ItemsSource=formats;
        Resolution.ItemsSource=new[]{$"原始   {p.Video.Width} × {p.Video.Height}","720p","1080p","1440p","2160p"};
        Rate.ItemsSource=new[]{$"原始   {p.Video.Fps:0.##} fps","24 fps","25 fps","30 fps","50 fps","60 fps"};
        Mode.Items.Add(qualityItem);
        Mode.Items.Add("目标码率   ·   kbps");
        Audio.ItemsSource=p.HasAudio?new[]{"AAC   ·   128 kbps","AAC   ·   192 kbps","AAC   ·   256 kbps","AAC   ·   320 kbps"}:new[]{"无音轨"};
        Audio.IsEnabled=p.HasAudio;
        Preset.ItemsSource=new[]{"推荐   ·   清晰与兼容性优先","高画质   ·   保留更多细节","小文件   ·   适合分享","快速预览   ·   缩短等待"};
        Form.IsEnabled=Submit.IsEnabled=false;
        Loaded+=PrepareEncoders;
        if(LocalFiles.RestrictedLaunch)
        {
            LaunchHint.Text="Windows 限制了此副本写入常用目录和打开资源管理器。请从开始菜单启动已安装的 Framecut，或将便携版解压到普通用户目录。";
            LaunchHint.Visibility=Visibility.Visible;
        }
        PreviewKeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape && !new[]{Preset,Codec,Speed,Resolution,Rate,Mode,Audio}.Any(b=>b.IsDropDownOpen))CancelClick(this,new());};
    }
    async void PrepareEncoders(object sender,RoutedEventArgs e)
    {
        Loaded-=PrepareEncoders;
        var detected=await EncoderSupport.Current;
        if(!IsLoaded || result!=null)return;
        ApplySupport(detected);
    }
    internal void ApplySupport(EncoderSupport detected)
    {
        support=detected;
        Form.IsEnabled=true;
        Nvidia.IsEnabled=support.Has(VideoEncoder.Nvenc);
        Intel.IsEnabled=support.Has(VideoEncoder.QuickSync);
        Nvidia.ToolTip=Nvidia.IsEnabled?"使用 NVIDIA 显卡硬件编码":"当前设备或驱动未通过 NVENC 试编码";
        Intel.ToolTip=Intel.IsEnabled?"使用 Intel 显卡硬件编码":"当前设备或驱动未通过 Quick Sync 试编码";
        Cpu.ToolTip="使用 x264 或 x265 软件编码";
        var preferred=support.Preferred switch
        {
            VideoEncoder.Nvenc=>Nvidia, VideoEncoder.QuickSync=>Intel, _=>Cpu
        };
        if(preferred.IsChecked==true)EncoderChanged(preferred,new());
        else preferred.IsChecked=true;
        Preset.SelectedIndex=0;
        Submit.IsEnabled=true;
    }
    void EncoderChanged(object sender,RoutedEventArgs e)
    {
        encoder=sender==Nvidia?VideoEncoder.Nvenc:sender==Intel?VideoEncoder.QuickSync:VideoEncoder.Software;
        refreshing=true;
        var old=Format;
        string[] names=["H.264  /  AVC","H.265  /  HEVC","AV1"];
        foreach(var codec in EncoderSupport.Formats)
        {
            var item=formats[(int)codec];
            item.IsEnabled=support.Has(encoder,codec);
            item.Opacity=item.IsEnabled?1:.5;
            var requirement=support.Has(VideoEncoder.Nvenc,codec)?"需 NVENC":
                support.Has(VideoEncoder.QuickSync,codec)?"需 Quick Sync":"不可用";
            item.Content=names[(int)codec]+(item.IsEnabled?"":"  ·  "+requirement);
        }
        if(!support.Has(encoder,old))explicitFormat=false;
        Codec.SelectedIndex=(int)(support.Has(encoder,old)?old:EncoderSupport.Formats.First(c=>support.Has(encoder,c)));
        string[] labels=["极速","快速","均衡","精细"];
        int speed=Math.Max(0,Speed.SelectedIndex);
        var profile=Profile;
        Speed.ItemsSource=Enum.GetValues<EncodingSpeed>().Select(s=>$"{labels[(int)s]}   ·   {(profile with {Speed=s}).SpeedName}").ToArray();
        Speed.SelectedIndex=speed;
        qualityItem.Content="恒定质量   ·   "+profile.QualityMode;
        DeviceHint.Text=encoder==VideoEncoder.Software?"CPU  ·  x264 / x265":
            support.Has(encoder,VideoFormat.Av1)?"硬件加速  ·  支持 AV1":"硬件加速";
        refreshing=false;
        if(Preset.SelectedIndex>=0)RefreshQuality();
    }
    void CodecChanged(object sender,SelectionChangedEventArgs e)
    {
        if(refreshing || Codec.SelectedIndex<0)return;
        explicitFormat=true;
        RefreshQuality();
    }
    void PresetChanged(object sender,SelectionChangedEventArgs e)
    {
        int i=Preset.SelectedIndex;
        if(i<0)return;
        refreshing=true;
        var suggested=i==2?VideoFormat.Hevc:VideoFormat.H264;
        if(!explicitFormat && support.Has(encoder,suggested))Codec.SelectedIndex=(int)suggested;
        Speed.SelectedIndex=new[]{1,3,2,0}[i];
        Resolution.SelectedIndex=i>=2 && project.Video.Height>720?1:0;
        Rate.SelectedIndex=i>=2 && project.Video.Fps>30?3:0;
        Mode.SelectedIndex=0;
        Audio.SelectedIndex=project.HasAudio?new[]{1,3,0,0}[i]:0;
        refreshing=false;
        RefreshQuality();
    }
    void ModeChanged(object sender,SelectionChangedEventArgs e)
    {
        if(refreshing)return;
        if(Mode.SelectedIndex==1)Quality.Text=project.Video.Height>1080?"25000":"8000";
        RefreshQuality();
    }
    void RefreshQuality()
    {
        if(Mode.SelectedIndex==0)
        {
            QualityLabel.Text=Profile.QualityMode+"  ·  数值越低越清晰";
            int basis=Format switch {VideoFormat.Av1=>24,VideoFormat.Hevc=>22,_=>encoder==VideoEncoder.Software?19:20};
            Quality.Text=(basis+new[]{0,-3,4,6}[Preset.SelectedIndex]).ToString(InvariantCulture);
        }
        else QualityLabel.Text="视频码率  ·  kbps";
        Status.Text="MP4  ·  "+(encoder switch {VideoEncoder.Nvenc=>"NVENC",VideoEncoder.QuickSync=>"Quick Sync",_=>"CPU"})
            +"  ·  "+(Format switch {VideoFormat.Av1=>"AV1",VideoFormat.Hevc=>"H.265",_=>"H.264"});
    }
    internal EncodingOptions? ReadSettings()
    {
        bool constant=Mode.SelectedIndex==0;
        var profile=Profile;
        if(!support.Has(encoder,Format) || Codec.SelectedIndex<0)return null;
        if(!int.TryParse(Quality.Text,out var q)||(constant?q<1||q>profile.MaxQuality:q<50||q>500000))
        {
            Status.Text=constant?$"{profile.QualityMode} 请输入 1 到 {profile.MaxQuality}":"请输入 50 到 500000 kbps";
            Quality.Focus();return null;
        }
        return profile with
        {
            Bitrate=constant?0:q, Quality=constant?q:19, Speed=(EncodingSpeed)Speed.SelectedIndex,
            Height=new[]{0,720,1080,1440,2160}[Resolution.SelectedIndex],
            Fps=new[]{0,24,25,30,50,60}[Rate.SelectedIndex],
            AudioKbps=new[]{128,192,256,320}[Audio.SelectedIndex]
        };
    }
    void CancelClick(object s,RoutedEventArgs e)
    {
        if(task!=null){Status.Text="正在取消…";task.Cancel();}else Close();
    }
    void OnClosing(object? s,CancelEventArgs e){if(task!=null){e.Cancel=true;task.Cancel();}}
    void CopyFolder(object sender,RoutedEventArgs e)
    {
        try { Clipboard.SetText(FolderPath.Text);FolderStatus.Text="已复制，可粘贴到资源管理器地址栏。"; }
        catch(Exception) {SelectPath("剪贴板不可用，请按 Ctrl + C 复制选中的目录。");}
    }
    void SelectPath(string note)
    {
        FolderStatus.Text=note;
        FolderPath.Focus();FolderPath.SelectAll();
    }
    internal void ShowSaved(string file)
    {
        result=file;
        Form.Visibility=Visibility.Collapsed;
        Saved.Visibility=Visibility.Visible;
        ResultName.Text=Path.GetFileName(file);
        ResultName.ToolTip=file;
        FolderPath.Text=Path.GetDirectoryName(file)??"";
        FolderPath.ToolTip=FolderPath.Text;
        Progress.Value=1;Status.Text="导出完成";
        Submit.Symbol="file";Submit.Label="打开所在文件夹";Cancel.Content="完成";
    }
    internal void RevealSaved(Func<string,bool> reveal)
    {
        if(result==null)return;
        try
        {
            if(reveal(result)){FolderStatus.Text="已请求资源管理器打开目录。";return;}
        }
        catch(Exception) { /* A failed shell command must never escape the WPF event handler. */ }
        SelectPath(LocalFiles.RestrictedLaunch
            ?"视频已经保存。当前副本受 Windows 限制，请复制目录到资源管理器。下次请从开始菜单启动安装版。"
            :"未能打开资源管理器。视频已经保存，请复制上方目录，在资源管理器中打开。");
    }
    string? ChoosePath()
    {
        var folder=LocalFiles.ExportFolder();
        var save=new SaveFileDialog{Title="导出 MP4",DefaultExt=".mp4",Filter="MP4 视频|*.mp4",
            FileName=LocalFiles.ExportName(folder,project.Video.Name),
            OverwritePrompt=true,RestoreDirectory=true,CreateTestFile=false,CheckPathExists=true};
        if(folder!=null)save.InitialDirectory=save.DefaultDirectory=folder;
        while(save.ShowDialog(this)==true)
        {
            var selected=save.FileName;
            if(LocalFiles.Writable(Path.GetDirectoryName(selected)))return selected;
            if(folder!=null && LocalFiles.Writable(folder))
            {
                save.InitialDirectory=folder;
                save.FileName=Path.GetFileName(selected);
                if(MessageBox.Show(this,$"当前目录无法写入。改到以下目录重新选择文件名吗？\n\n{folder}",
                    "选择可写目录",MessageBoxButton.OKCancel,MessageBoxImage.Warning)!=MessageBoxResult.OK)return null;
            }
            else
            {
                MessageBox.Show(this,"当前目录无法写入，请另选一个有写入权限的目录。","无法保存");
            }
        }
        return null;
    }
    async void Go(object s,RoutedEventArgs e)
    {
        if(result!=null)
        {
            RevealSaved(file=>LocalFiles.Reveal(file));
            return;
        }
        if(ReadSettings() is not {} settings)return;
        string? destination;
        try{destination=ChoosePath();}
        catch(Exception ex){MessageBox.Show(this,ex.Message,"无法选择保存位置");return;}
        if(destination==null)return;
        task=new();Form.IsEnabled=false;Submit.IsEnabled=false;
        Progress.Visibility=Visibility.Visible;Progress.Value=0;
        Status.Text="正在准备…";
        var progress=new Progress<double>(v=>{if(task==null)return;Progress.Value=v;Status.Text=$"正在导出   {v:P0}";});
        try
        {
            await Export.Render(project,settings,destination,progress,task.Token);
            ShowSaved(destination);
            LocalFiles.Write("export-directory.txt",FolderPath.Text);
        }
        catch(OperationCanceledException){Status.Text="已取消导出";}
        catch(Exception ex){Status.Text="导出失败";MessageBox.Show(this,ex.Message,"导出失败",MessageBoxButton.OK,MessageBoxImage.Error);}
        finally
        {
            task.Dispose();task=null;Submit.IsEnabled=true;
            if(result==null){Form.IsEnabled=true;Progress.Visibility=Visibility.Collapsed;}
        }
    }
}
