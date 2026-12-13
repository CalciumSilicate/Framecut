using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Interop;
using System.Runtime.InteropServices;

namespace Framecut;
public partial class MainWindow
{
    [DllImport("user32.dll", EntryPoint="PostMessageW")]
    static extern bool PostTestMessage(nint window, int message, nint vk, nint data);
    async Task PostKey(Key key)
    {
        for(int n=0;Keyboard.Modifiers!=ModifierKeys.None && n<40;n++)await Task.Delay(50);
        var hwnd=new WindowInteropHelper(this).Handle;
        int vk=KeyInterop.VirtualKeyFromKey(key);
        if(!PostTestMessage(hwnd,0x100,vk,1) || !PostTestMessage(hwnd,0x101,vk,unchecked((int)0xC0000001)))
            throw new Exception("Failed to queue keyboard input to test window");
        await Task.Delay(120);
        Log($"key={key} active={IsActive} focus={Keyboard.FocusedElement?.GetType().Name ?? "none"} speed={speed}");
    }
    static T? Child<T>(DependencyObject parent) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
        {
            var d=VisualTreeHelper.GetChild(parent,i);
            if(d is T t)return t;
            if(Child<T>(d) is {} nested)return nested;
        }
        return null;
    }
    async Task TestLevels()
    {
        var media=await Engine.Probe(Path.GetFullPath(".build/levels.wav"),default);
        var waveform=await Spectrum.Analyze(media,default);
        var silence=waveform.Volume(.1,.7);
        var quiet=waveform.Volume(1.1,1.7);
        var loud=waveform.Volume(2.1,2.7);
        var click=waveform.Volume(3.1,3.9);
        Check(silence.Rms==0 && silence.Peak==0,"silence stays flat");
        Check(quiet.Rms>.01 && Math.Abs(loud.Rms/quiet.Rms-10)<.02,"20 dB contrast even with opposite-polarity channels");
        Check(click.Rms<loud.Rms*.3 && click.Peak>loud.Peak,"transient survives zoom out without filling average");
        Check(waveform.Volume(2.1,2.7,0)==default && Math.Abs(waveform.Volume(2.1,2.7,.5).Rms*2-loud.Rms)<1e-6,"envelope follows gain");
    }
    async Task TestMarkers()
    {
        double X(double seconds)=>seconds*Track.ActualWidth/Track.Duration;
        void Drag(double from,double to,int index,int side)
        {
            Point start=new(X(from),10);
            Check(Track.Hit(start)==(index,side),$"hit target {index} / {side}");
            Check(Track.BeginPointer(start,MouseButton.Left),"pointer capture");
            Track.MovePointer(new(X(to),10));
            Track.ReleaseMouseCapture();
        }
        Check(!Track.Frequency,"volume view is the default");
        Seek(6);await PostKey(Key.I);
        Check(pending!=null && InButton.Label=="取消","cancel control on pending I");
        Drag(6,6.5,-2,-1);
        Check(Math.Abs(pending!.Value-6.5)<.001,"pending I draggable");
        Snapshot(Track,"pending");
        await PostKey(Key.I);
        Check(pending==null && edit!.Cuts.Length==3 && InButton.Label=="入点","second I cancels without editing cuts");
        await PostKey(Key.I);await PostKey(Key.Escape);
        Check(pending==null,"Esc cancels pending I");
        await PostKey(Key.I);InButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(pending==null,"button cancels pending I");
        Check(Track.Hit(new(X(1.5),Track.ActualHeight-2))==(0,-1),"unzoomed waveform draggable to bottom edge");
        Drag(1.5,2,0,-1);
        Drag(5.5,5,0,1);
        Check(Math.Abs(edit!.Cuts[0].Start-2)<.001 && Math.Abs(edit.Cuts[0].End-5)<.001,"drag both I/O labels");
        Undo(null,null);Check(edit.Cuts[0].End==5.5,"undo only O drag");
        Undo(null,null);Check(edit.Cuts[0].Start==1.5,"undo only I drag");
        Seek(8);await Task.Delay(250);
    }
    static void Log(string s)=>File.AppendAllText(".build/report.txt",s+Environment.NewLine);
    void CheckCompactDeck()
    {
        var left=LeftTools.TransformToAncestor(Transport).TransformBounds(new Rect(LeftTools.RenderSize));
        var right=RightTools.TransformToAncestor(Transport).TransformBounds(new Rect(RightTools.RenderSize));
        var play=Playback.TransformToAncestor(Transport).TransformBounds(new Rect(Playback.RenderSize));
        Check(Transport.ActualHeight+Deck.ActualHeight<=113 && left.Right<play.Left && right.Left>play.Right &&
            left.Left>=-1 && right.Right<=Transport.ActualWidth+1 && right.Height>=24 && left.Height>=24,
            $"compact deck width {ActualWidth} height {Transport.ActualHeight+Deck.ActualHeight}, groups {left.Width:0} / {play.Width:0} / {right.Width:0}");
    }
    static void Check(bool test,string msg)
    {
        if(!test)throw new Exception(msg);
        Log("PASS  "+msg);
    }
    void SnapDeck(string path)
    {
        var area=new Rect(0,Transport.TranslatePoint(new(),Root).Y,Root.ActualWidth,Transport.ActualHeight+Deck.ActualHeight);
        Snapshot(Root,path,area);
    }
    static void Snapshot(FrameworkElement target,string path,Rect? region=null)
    {
        var scale=VisualTreeHelper.GetDpi(target);
        var area=region??new Rect(target.RenderSize);
        var frame=new RenderTargetBitmap((int)Math.Round(area.Width*scale.DpiScaleX),(int)Math.Round(area.Height*scale.DpiScaleY),
            scale.PixelsPerInchX,scale.PixelsPerInchY,PixelFormats.Pbgra32);
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen())
            dc.DrawRectangle(new VisualBrush(target){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=area},null,new Rect(area.Size));
        frame.Render(visual);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(frame));
        using var f=File.Create(".build/"+path+".png");png.Save(f);
    }
    static void VerifyFonts()
    {
        var drawing=new DrawingGroup();
        var face=new Typeface(App.UiFont,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
        using(var dc=drawing.Open())
            dc.DrawText(new FormattedText("Framecut 0123剪辑",InvariantCulture,FlowDirection.LeftToRight,face,14,Brushes.White,1),new(0,0));
        static IEnumerable<string> FontUris(Drawing item)
        {
            if(item is GlyphRunDrawing text)yield return text.GlyphRun.GlyphTypeface.FontUri.ToString();
            if(item is DrawingGroup group)
                foreach(var uri in group.Children.SelectMany(FontUris))yield return uri;
        }
        var runs=FontUris(drawing).ToArray();
        Log(string.Join(" | ",runs));
        Check(runs.Length>=2 && runs[0].Contains("/Fonts/Lexend",StringComparison.OrdinalIgnoreCase)
            && runs[^1].Contains("/Fonts/NotoSansSC",StringComparison.OrdinalIgnoreCase),"WPF resolves bundled Lexend before Noto Sans SC");
    }
    async Task SnapEditor(string label)
    {
        // HWNDs don't appear in RenderTargetBitmap. Capture mpv's own displayed image
        // and use it only for the WPF layout snapshot.
        var path=Path.GetFullPath(".build/"+Guid.NewGuid()+".png");
        video!.Do("screenshot-to-file",path,"window");
        BitmapFrame? shot=null;
        for(int i=0;i<100 && shot==null;i++)
        {
            await Task.Delay(50);
            try
            {
                using var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.None);
                shot=BitmapFrame.Create(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
            }
            catch(IOException){}
        }
        if(shot==null)throw new IOException("mpv capture timed out");
        File.Delete(path);
        var grid=(Grid)Screen.Parent;
        var image=new Image{Source=shot,Stretch=Stretch.Fill};
        grid.Children.Add(image);
        await Task.Delay(100);
        Snapshot(Root,label);
        grid.Children.Remove(image);
    }
    async void StartTests()
    {
        ShowActivated=false;
        File.WriteAllText(".build/report.txt","Testing editor\n");
        await Task.Delay(1800);
        for(int i=0;i<100 && (Track.Original==null || Math.Abs(pos-8)>.07);i++)await Task.Delay(50);
        Log($"handle {Screen.Handle} visible={Screen.IsVisible}, loaded {video?.Loaded} time={pos} speed={video?.Get("speed")} {Track.Status} {Track.ToolTip}");
        Check(edit!=null && video!.Loaded && Track.Original!=null && Math.Abs(pos-8)<.07,"mpv loaded the demo and decoded FFT");
        if(Environment.GetEnvironmentVariable("FRAMECUT_VERIFY_PROJECT") is {} projectFile)
        {
            await TestRecoveredProject(projectFile);
            Log("ALL PASSED");
            Close();return;
        }
        await SnapEditor("editor");
        CheckCompactDeck();
        double originalWidth=Width;
        Width=2010;await Task.Delay(220);
        CheckCompactDeck();
        SnapDeck("compact-wide");
        await SnapEditor("wide");
        Width=originalWidth;await Task.Delay(220);
        VerifyFonts();
        await PostKey(Key.C);
        Check(speed==4,"first Windows shortcut at launch handled once");
        await PostKey(Key.Z);
        Check(speed==3,"Windows speed reset");
        ScreenClick(Screen,new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left));
        Pause();await PostKey(Key.C);
        Check(speed==4,"Windows key after clicking the player");
        await PostKey(Key.Z);
        Track.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left)
            {RoutedEvent=Mouse.MouseDownEvent});
        Track.ReleaseMouseCapture();
        await PostKey(Key.X);
        Check(speed==2,"Windows shortcut after timeline seek");
        await PostKey(Key.Z);
        Seek(8);await Task.Delay(300);
        await TestMarkers();await TestLevels();
        double before=pos;
        await PostKey(Key.F);await Task.Delay(350);
        Check(Math.Abs(pos-before-1.0/30)<.003,$"next frame {pos}");
        await PostKey(Key.D);await Task.Delay(420);
        Check(Math.Abs(pos-before)<.003,$"previous frame {pos}");
        await PostKey(Key.Right);await Task.Delay(350);Check(Math.Abs(pos-before-5)<.05,$"skip right {pos}");
        await PostKey(Key.Left);await Task.Delay(350);Check(Math.Abs(pos-before)<.05,"skip left");
        await PostKey(Key.C);Check(video!.Get("speed")==1.25,"accelerate");
        await PostKey(Key.X);await PostKey(Key.X);Check(video.Get("speed")==.75,"slow");
        await PostKey(Key.Z);Check(video.Get("speed")==1,"reset speed");
        await PostKey(Key.F11);await Task.Delay(250);
        Check(Header.Visibility==Visibility.Collapsed && WindowState==WindowState.Maximized &&
            !EditTools.IsVisible && !ViewTools.IsVisible && Play.IsVisible,"focus mode");
        await PostKey(Key.Escape);await Task.Delay(250);
        Check(Header.Visibility==Visibility.Visible,"exit focus mode");
        Track.Scale(4);OpenPanel("list");
        await Task.Delay(500);
        Check(Math.Abs(Track.Zoom-4)<.001,"4x zoom");
        Check(Track.BeginPointer(new(Track.ActualWidth/2,Track.ActualHeight-5),MouseButton.Left),"compact scroll thumb captures pointer");
        Track.MovePointer(new(Track.ActualWidth*.55,Track.ActualHeight-5));
        Track.ReleaseMouseCapture();
        Check(Math.Abs(pos-8)<.07,"panning does not seek");
        await SnapEditor("segments");
        var field=Child<TextBox>(PanelBody)!;
        field.Focus();
        Check(field.IsKeyboardFocused,"clip text box receives focus");
        await PostKey(Key.C);Check(speed==3,"time entry does not alter playback");
        await PostKey(Key.Escape);await PostKey(Key.C);
        Check(speed==4,"shortcut after leaving time entry");
        await PostKey(Key.Z);
        Width=940;Height=600;Track.Frequency=false;Track.ClearCache();Refresh();
        await Task.Delay(550);
        await SnapEditor("small");
        CheckCompactDeck();
        var dialog=new ExportWindow(edit!){Owner=this,ShowActivated=false};
        dialog.Show();await EncoderSupport.Current;await Task.Delay(260);Snapshot(dialog,"export");
        await TestEncoderPicker(dialog);
        Check((dialog.LaunchHint.Visibility==Visibility.Visible)==LocalFiles.RestrictedLaunch,
            "export warning follows the real Windows launch context");
        var names=Path.GetFullPath(".build/test-user/names");
        Directory.CreateDirectory(names);
        File.WriteAllText(Path.Combine(names,"电影_剪辑.mp4"),"existing");
        File.WriteAllText(Path.Combine(names,"电影_剪辑 (2).mp4"),"existing");
        Check(LocalFiles.ExportName(names,"电影.mkv")=="电影_剪辑 (3).mp4" &&
            LocalFiles.ExportName(names,"片头.mp4")=="片头_剪辑.mp4","suggest a free filename and preserve earlier renders");
        var completed=Path.GetFullPath(".build/silent.mp4");
        dialog.ShowSaved(completed);
        dialog.RevealSaved(_=>throw new System.ComponentModel.Win32Exception(5));
        await Task.Delay(120);
        Check(dialog.IsVisible && dialog.FolderStatus.Text.Contains("已经保存") && dialog.FolderPath.Text==Path.GetDirectoryName(completed),
            "Explorer access denied keeps export result open and shows path");
        Snapshot(dialog,"export-recovery");
        Check(LocalFiles.Reveal(completed,_=>throw new IOException(),dir=>Directory.Exists(dir)),"directory fallback after shell failure");
        Check(!LocalFiles.Reveal(completed,_=>false,_=>throw new UnauthorizedAccessException()),"blocked folder does not throw");
        Check(!LocalFiles.Writable(completed) && LocalFiles.Writable(LocalFiles.ExportFolder()),"default export folder is writable");
        dialog.Close();
        FocusEditor();
        OpenPanel("");Track.Scale(1);
        await PostKey(Key.I);
        Check(pending!=null,"I after dismissing export result");
        Seek(10);await PostKey(Key.O);
        Check(edit!.Cuts.Length==4,"I/O add range");
        Undo(null,null);Check(edit.Cuts.Length==3,"undo");
        Redo(null,null);Check(edit.Cuts.Length==4,"redo");
        Move(3,-1);Check(edit.Cuts[2].End==10,"reorder");
        Delete(2);Check(edit.Cuts.Length==3,"remove");
        Trim(0,new(2,4),false);Trim(0,new(2,4),true);Check(edit.Cuts[0]==new Cut(2,4),"trim handles");
        Undo(null,null);Check(edit.Cuts[0]==new Cut(1.5,5.5),"undo trim");
        Commit([new(1,1.4),new(4,4.5)],0);
        Volume.Value=0;PlayCuts(null,null);
        await Task.Delay(1500);
        Check(video.Paused && playingIndex==-1 && Math.Abs(pos-4.5)<.07,$"concatenated preview ends paused {pos} {playingIndex} {video.Paused}");
        await Load(".build/tone.wav",true);
        await Task.Delay(900);
        Check(edit.Sound!=null && music!.Loaded && Track.External!=null,"external audio decode");
        await SnapEditor("audio");
        var audioOptions=PanelBody.Children.OfType<ComboBox>().ToArray();
        audioOptions[0].SelectedIndex=1;audioOptions[1].SelectedIndex=1;
        Check(edit.Sound is {Replace:true,Continuous:true} && !edit.UseOriginal,"audio panel switch");
        audioOptions[0].SelectedIndex=0;audioOptions[1].SelectedIndex=0;
        Check(edit.Sound is {Replace:false,Continuous:false} && edit.UseOriginal,"audio panel reset");
        Seek(1);await Task.Delay(330);
        await PostKey(Key.Space);await Task.Delay(520);
        Check(!music!.Paused && Math.Abs(music.Position-pos)<.15,$"synchronized preview {music.Position} {pos}");Pause();
        var p=edit with {Cuts=[new(2.25,3.25),new(.25,1.25)]};
        var preset=new EncodingOptions(Height:360,Speed:EncodingSpeed.Fastest);
        async Task Output(string name,Project project,EncodingOptions options)
        {
            string dest=Path.GetFullPath(".build/"+name+".mp4");
            await Export.Render(project,options,dest,new Progress<double>(),default);
            var info=await Engine.Probe(dest,default);
            Check(Math.Abs(info.Duration-project.Duration)<.08 && info.Audio==project.HasAudio && info.Height==(options.Height==0?project.Video.Height:options.Height),
                $"{name} duration={info.Duration} audio={info.Audio} width={info.Width}");
        }
        await Output("mix",p,preset);
        await Output("replace",p with {Sound=p.Sound! with {Replace=true}},preset with {Codec=VideoFormat.Hevc,Bitrate=1400,Fps=25});
        await Output("continuous",p with {Sound=p.Sound! with {Replace=true,Continuous=true}},preset);
        await Output("original",p with {Sound=null},preset);
        var silent=await Engine.Probe(Path.GetFullPath(".build/silent.mp4"),default);
        await Output("silent-out",new(silent,[],null),preset);
        await Output("short-track",new(silent,[new(4,5)],p.Sound),preset);
        await Output("overrun",new(silent,[new(3,4.5)],p.Sound),preset);
        await Output("continuous-mix",p with {Sound=p.Sound! with {Continuous=true}},preset);
        await Output("推荐设置",p,new EncodingOptions());
        await TestHardware(p);
        var draft=ProjectFile.Capture(p,1.25,.25);
        Check(LocalFiles.Write("roundtrip.framecut",draft.Encode()),"draft saved");
        var read=ProjectFile.Parse(LocalFiles.Read("roundtrip.framecut")!);
        var fromDisk=await read.Restore(default);
        Check(fromDisk.Cuts.SequenceEqual(p.Cuts) && fromDisk.Sound==p.Sound && read.Pending==.25 && read.Position==1.25,
            "project reopens ordered cuts, external sound, position and pending marker");
        using var cancel=new CancellationTokenSource();
        cancel.CancelAfter(120);
        try {await Export.Render(p with {Cuts=[]},new(),Path.GetFullPath(".build/cancel.mp4"),new Progress<double>(),cancel.Token);}
        catch(OperationCanceledException){}
        Check(!File.Exists(".build/cancel.mp4")&&!Directory.GetFiles(".build","*.partial.mp4").Any(),"export cancellation cleanup");
        await Load(silent.Path);
        await Task.Delay(650);
        Check(edit.Video.Path==silent.Path && edit.Cuts.Length==0 && edit.Sound==null && Track.Original==null,"new import clears demo");
        Seek(4);await PostKey(Key.I);await PostKey(Key.End);await Task.Delay(550);
        Check(pos==edit.Duration,$"exclusive end of file {pos}");
        await PostKey(Key.O);
        Check(edit.Cuts.Single().End==edit.Video.Duration && edit.Duration==1,"out point includes final frame");
        await Task.Delay(550);
        Check(ProjectFile.Parse(LocalFiles.Read(ProjectFile.RecoveryName)!).Cuts.SequenceEqual(edit.Cuts),"edits persist automatically");
        await Output("last-second",edit,preset);
        await PostKey(Key.D);await Task.Delay(400);
        Check(pos<5 && pos>=4.85,$"step back from end {pos}");
        await PostKey(Key.Home);await Task.Delay(350);
        Check(pos==0,"seek home");
        Log("ALL PASSED");
        Close();
    }
    static async Task TestEncoderPicker(ExportWindow dialog)
    {
        var detected=await EncoderSupport.Current;
        Check(dialog.ReadSettings()?.Encoder==detected.Preferred,"preferred available encoder at launch");
        dialog.ApplySupport(new([]));
        Check(!dialog.Intel.IsEnabled && !dialog.Nvidia.IsEnabled && dialog.ReadSettings()?.EncoderId=="libx264","no GPU enables software only");
        dialog.ApplySupport(new([(VideoEncoder.QuickSync,VideoFormat.H264)]));
        Check(dialog.ReadSettings()?.EncoderId=="h264_qsv" && dialog.QualityLabel.Text.Contains("ICQ"),"Intel-only default");
        dialog.ApplySupport(new([(VideoEncoder.QuickSync,VideoFormat.H264),(VideoEncoder.Nvenc,VideoFormat.H264),(VideoEncoder.Nvenc,VideoFormat.Av1)]));
        dialog.Codec.SelectedIndex=(int)VideoFormat.Av1;
        dialog.Preset.SelectedIndex=1;
        Check(dialog.ReadSettings() is { EncoderId:"av1_nvenc",SpeedName:"p7" } && dialog.QualityLabel.Text.StartsWith("CQ"),"NVIDIA AV1 survives preset changes");
        dialog.Quality.Text="63";Check(dialog.ReadSettings()?.Quality==63,"AV1 CQ upper bound");
        dialog.Quality.Text="64";Check(dialog.ReadSettings()==null,"out-of-range CQ blocked");
        dialog.Mode.SelectedIndex=1;
        dialog.Quality.Text="7300";
        dialog.Intel.IsChecked=true;
        Check(dialog.ReadSettings() is { EncoderId:"h264_qsv",Bitrate:7300 } && !((ComboBoxItem)dialog.Codec.Items[2]).IsEnabled,
            "Intel without AV1 selects a supported format and preserves kbps");
        dialog.Cpu.IsChecked=true;dialog.Mode.SelectedIndex=0;dialog.Codec.SelectedIndex=1;
        Check(dialog.ReadSettings() is { EncoderId:"libx265",QualityMode:"CRF" },"CPU HEVC CRF");
    }
    static async Task TestHardware(Project project)
    {
        var support=await EncoderSupport.Current;
        foreach(var encoder in new[]{VideoEncoder.Nvenc,VideoEncoder.QuickSync})
        foreach(var codec in EncoderSupport.Formats)
        {
            var settings=new EncodingOptions(Encoder:encoder,Codec:codec,Height:720);
            if(!support.Has(encoder,codec)){Log("Unavailable  "+settings.EncoderId);continue;}
            foreach(int bitrate in new[]{0,4500})
            {
                var destination=Path.GetFullPath($".build/{settings.EncoderId}-{bitrate}.mp4");
                var options=settings with {Bitrate=bitrate};
                var args=Export.Arguments(project,options,destination);
                Check(args.Contains(settings.EncoderId) && !args.Contains("-crf") &&
                    (bitrate==0?args.Contains(encoder==VideoEncoder.Nvenc?"-cq":"-global_quality"):args.Contains("4500k")),
                    $"{settings.EncoderId} {(bitrate==0?settings.QualityMode:"kbps")} options");
                await Export.Render(project,options,destination,new Progress<double>(),default);
                var info=await Engine.Probe(destination,default);
                var actual="";
                await Engine.Run("ffprobe",["-v","error","-select_streams","v:0","-show_entries","stream=codec_name","-of","csv=p=0",destination],
                    async stream=>actual=(await new StreamReader(stream).ReadToEndAsync()).Trim(),default);
                Check(info.Audio==project.HasAudio && Math.Abs(info.Duration-project.Duration)<.08 && info.Height==720 &&
                    actual==codec.ToString().ToLowerInvariant(),$"{settings.EncoderId} {bitrate} output {actual} audio={info.Audio} duration={info.Duration}");
            }
        }
    }
    async Task TestRecoveredProject(string path)
    {
        var file=ProjectFile.Parse(File.ReadAllText(path));
        Check(await Load(path),"project opened");
        for(int i=0;i<140 && (video?.Loaded!=true || music?.Loaded!=true ||
            Math.Abs(pos-file.Position)>.1 || Track.External==null);i++)await Task.Delay(120);
        Check(edit!=null && video!.Loaded && music!.Loaded && Math.Abs(pos-file.Position)<.1 &&
            file.Cuts.SequenceEqual(edit.Cuts),"video, audio, cut positions restored");
        if(Environment.GetEnvironmentVariable("FRAMECUT_VERIFY_DECK")=="1")
        {
            Width=2010;Track.Scale(1,null,false);
            for(int i=0;i<300 && Track.Status!="";i++)await Task.Delay(100);
            await Task.Delay(350);
            CheckCompactDeck();
            Check(Track.External!=null && Track.Status=="","full external waveform rendered");
            SnapDeck("compact-project");
            return;
        }
        var dir=Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        Check(!LocalFiles.RestrictedLaunch,"launched in normal Windows user context");
        Check(LocalFiles.ExportFolder()==dir,"fresh export defaults to Windows Videos");
        Check(LocalFiles.Writable(dir),"normal Windows Videos folder is writable");
        var dialogTest=new ExportWindow(edit!){Owner=this,ShowActivated=false};
        dialogTest.Show();await EncoderSupport.Current;await Task.Delay(300);
        Snapshot(dialogTest,"installed-export");
        var recommended=dialogTest.ReadSettings()!;
        Log("Recommended encoder "+recommended.EncoderId);
        if(dialogTest.Nvidia.IsEnabled && ((ComboBoxItem)dialogTest.Codec.Items[2]).IsEnabled)
        {
            dialogTest.Codec.SelectedIndex=2;
            await Task.Delay(180);Snapshot(dialogTest,"installed-av1");
        }
        dialogTest.Close();
        await TestHardware(edit! with {Cuts=edit!.Cuts.Take(2).Select(c=>new Cut(c.Start,c.Start+.8)).ToArray()});
        var target=Path.Combine(dir,$"Framecut-{Guid.NewGuid():N}.mp4");
        try
        {
            await Export.Render(edit!,recommended,target,new Progress<double>(),default);
            var output=await Engine.Probe(target,default);
            Check(output.Audio && Math.Abs(output.Duration-edit!.Duration)<.05,$"new render duration {output.Duration}");
            File.Copy(target,".build/recovered-check.mp4",true);
        }
        finally {if(File.Exists(target))File.Delete(target);}
        SaveRecovery();
        var restored=await ProjectFile.Parse(LocalFiles.Read(ProjectFile.RecoveryName)!).Restore(default);
        Check(restored.Cuts.SequenceEqual(edit!.Cuts) && restored.Sound==edit.Sound,"autosave matches restored edit");
        if(Environment.GetEnvironmentVariable("FRAMECUT_VERIFY_REVEAL") is {} result)
        {
            var dialog=new ExportWindow(edit){Owner=this,ShowActivated=false};
            dialog.Show();dialog.ShowSaved(result);
            dialog.Submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(400);
            Check(dialog.FolderStatus.Text.Contains("已请求") && IsVisible && dialog.IsVisible,"Explorer accepted location and editor stayed open");
            dialog.Close();
        }
    }
}
