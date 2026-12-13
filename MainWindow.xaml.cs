using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using static Framecut.Clock;

namespace Framecut;
public partial class MainWindow : Window
{
    readonly DispatcherTimer timer=new(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(16)};
    readonly DispatcherTimer noticeTimer=new(){Interval=TimeSpan.FromMilliseconds(1360)};
    readonly List<Cut[]> undo=[], redo=[];
    static readonly double[] Speeds=[.25,.5,.75,1,1.25,1.5,1.75,2,2.5,3,4];
    readonly CancellationTokenSource lifetime=new();
    CancellationTokenSource? readVideo, readAudio;
    Player? video,music;
    Project? edit;
    double? pending;
    double pos, lastVolume=80;
    int speed=3, playingIndex=-1;
    int selected=-1;
    string panel="";
    bool zoomChanging, focused, demo, loading, endBoundary;
    WindowState oldState;
    long lastSeek, lastCorrection;
    Cut[]? dragHistory;
    static long Now=>Environment.TickCount64;
    public MainWindow()
    {
        InitializeComponent();
        Width=Math.Min(Width,SystemParameters.WorkArea.Width*.94);
        Height=Math.Min(Height,SystemParameters.WorkArea.Height*.94);
        StateChanged+=(_,_)=>{Root.Margin=WindowState==WindowState.Maximized?new Thickness(8):new Thickness(0);
            MaxButton.Symbol=WindowState==WindowState.Maximized?"restore":"max";};
        timer.Tick+=(_,_)=>Tick();
        saveTimer.Tick+=(_,_)=>SaveRecovery();
        noticeTimer.Tick+=(_,_)=>{noticeTimer.Stop(); Fade(Notice,0,110);Fade(FileInfo,1,180);};
        Track.ZoomChanged+=z=>{zoomChanging=true;ZoomBar.Value=Math.Log2(z);ZoomBar.ToolTip=$"{z:0.##}×";zoomChanging=false;};
        Track.Scrub+=Seek;
        Track.Pick+=i=>{selected=i;Track.Selected=i;RefreshDrawer();};
        Track.Trim+=Trim;
        Track.MoveMark+=t=>{pending=t;ScheduleSave();};
        Track.Frequency=false;
        Activated+=(_,_)=>QueueEditorFocus();
        if(SystemParameters.ClientAreaAnimation)Deck.Opacity=.35;
        Refresh();
    }
    nint editorHandle;
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        editorHandle=new WindowInteropHelper(this).Handle;
        ComponentDispatcher.ThreadFilterMessage+=EditorKeyMessage;
    }
    void FocusEditor()
    {
        if(IsActive && IsEnabled && Root.IsVisible)Keyboard.Focus(Root);
    }
    void QueueEditorFocus()
    {
        Dispatcher.InvokeAsync(()=>
        {
            if(!IsKeyboardFocusWithin || Keyboard.FocusedElement is Preview)FocusEditor();
        },DispatcherPriority.Input);
    }
    // Only messages addressed to this editor HWND, never a filter on other applications.
    // A native video child or a just-removed panel can leave WPF with no focused element.
    void EditorKeyMessage(ref MSG msg,ref bool handled)
    {
        const int WM_KEYDOWN=0x0100;
        if(handled || msg.hwnd!=editorHandle || msg.message!=WM_KEYDOWN || !IsEnabled)return;
        var key=KeyInterop.KeyFromVirtualKey((int)msg.wParam);
        handled=TryShortcut(key,Keyboard.Modifiers,(msg.lParam.ToInt64() & (1L<<30))!=0);
    }
    static Brush B(string key)=>(Brush)Application.Current.FindResource(key);
    static void Accent(Tool tool,bool active)
    {
        tool.Background=active ? new SolidColorBrush(Color.FromRgb(35,65,63)):Brushes.Transparent;
        tool.Foreground=active?B("Mint"):B("Ink");
    }
    static void Fade(UIElement target,double opacity,int ms)
    {
        target.BeginAnimation(OpacityProperty,new DoubleAnimation(opacity,TimeSpan.FromMilliseconds(
            SystemParameters.ClientAreaAnimation ? ms:0)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}});
    }
    void Notify(string text)
    {
        NoticeText.Text=text;
        noticeTimer.Stop();Fade(FileInfo,0,75);Fade(Notice,1,145);noticeTimer.Start();
    }
    void Report(string message)
    {
#if SMOKE
        throw new InvalidOperationException(message);
#else
        MessageBox.Show(this,message,"Framecut",MessageBoxButton.OK,MessageBoxImage.Warning);
#endif
    }
    async void Start(object sender,RoutedEventArgs e)
    {
#if SMOKE
        StartTests();
#endif
        try
        {
            if(Screen.Handle==0) throw new IOException("无法创建视频预览窗口。");
            video=new(Screen.Handle);
            video.Error+=s=>{StopSequence();Report("视频预览失败。"+s);};
            video.Ready+=()=>
            {
                ApplyVolume(); video.Set("speed",F(Speeds[speed]));
                if(resumePosition is double target)
                {
                    resumePosition=null;
                    Seek(target);
                    if(edit?.Cuts.Length>0 && edit.Video.Duration>120)
                        Track.Scale(edit.Video.Duration/Math.Max(45,edit.Cuts[0].Length*1.6),null,false);
                }
                else if(demo)Seek(8);
                QueueEditorFocus();
            };
            Screen.Visibility=Visibility.Collapsed;
            timer.Start();
            var args=Environment.GetCommandLineArgs();
            var source=args.Length>1?args[1]:Path.Combine(AppContext.BaseDirectory,"Tides.mp4");
            bool restored=false;
#if !SMOKE
            if(args.Length==1 && LocalFiles.Read(ProjectFile.RecoveryName) is {} data)
            {
                try
                {
                    restored=await Load(source,saved:ProjectFile.Parse(data));
                    if(restored)Notify("已恢复上次剪辑");
                }
                catch(Exception){Notify("暂时无法读取上次工程");}
            }
#endif
            if(!restored && File.Exists(source))await Load(source,false,args.Length==1);
            _=EncoderSupport.Current;
            Fade(Deck,1,360);
            if(SystemParameters.ClientAreaAnimation)
            {
                Deck.RenderTransform=new TranslateTransform();
                Deck.RenderTransform.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(13,0,TimeSpan.FromMilliseconds(400))
                    {EasingFunction=new QuarticEase{EasingMode=EasingMode.EaseOut}});
            }
        }
        catch(Exception err){Report("启动失败，请检查 engine 目录。\n"+err.Message);}
    }
    void Finish(object? sender,EventArgs e)
    {
        SaveRecovery();
        ComponentDispatcher.ThreadFilterMessage-=EditorKeyMessage;
        timer.Stop();noticeTimer.Stop();lifetime.Cancel();readVideo?.Cancel();readAudio?.Cancel();
        music?.Dispose();video?.Dispose();
    }
    void Minimize(object s,RoutedEventArgs e)=>WindowState=WindowState.Minimized;
    void Maximize(object s,RoutedEventArgs e)=>WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;
    void Quit(object s,RoutedEventArgs e)=>Close();
    void ArrangeTransport(object sender,SizeChangedEventArgs e)
    {
        // Keep the player centered until the two timecodes need to stack.
        double width=e.NewSize.Width;
        bool small=width<1120, narrow=width<1010;
        LeftSpace.Width=new GridLength(narrow?.85:1,GridUnitType.Star);
        RightSpace.Width=new GridLength(narrow?1.15:1,GridUnitType.Star);
        Clocks.Orientation=width<1190?Orientation.Vertical:Orientation.Horizontal;
        ClockSlash.Visibility=width<1190?Visibility.Collapsed:Visibility.Visible;
        InButton.Shortcut=width>=1540?"I":"";
        OutButton.Shortcut=width>=1540?"O":"";
        InButton.IconOnly=OutButton.IconOnly=small;
        ListButton.IconOnly=narrow;
        SequenceButton.IconOnly=width<1400;
        WaveButton.IconOnly=SpecButton.IconOnly=width<1370;
        Volume.Width=small?44:width<1340?58:74;
        ZoomBar.Width=small?54:width<1340?72:96;
    }
    void Full(object? s,RoutedEventArgs? e)
    {
        focused=!focused;
        if(focused){oldState=WindowState; OpenPanel("");}
        Header.Visibility=Deck.Visibility=EditTools.Visibility=ViewTools.Visibility=
            focused?Visibility.Collapsed:Visibility.Visible;
        WindowState=focused?WindowState.Maximized:oldState;
        System.Windows.Shell.WindowChrome.GetWindowChrome(this).CaptionHeight=focused?0:54;
    }
    void ScreenClick(object s,MouseButtonEventArgs e)
    {
        if(e.OriginalSource is Button || edit==null)return;
        FocusEditor();
        if(e.ClickCount==2)Full(null,null);else Toggle();
    }
    async void ImportVideo(object? sender,RoutedEventArgs? e)
    {
        var file=new OpenFileDialog{Title="打开视频或工程",Filter="视频和工程|*.framecut;*.mp4;*.mov;*.mkv;*.m4v;*.avi;*.ts;*.webm;*.flv;*.mpg;*.mpeg;*.wmv;*.m2ts;*.mts|Framecut 工程|*.framecut|所有文件|*.*"};
        if(file.ShowDialog(this)==true)await Load(file.FileName);
        FocusEditor();
    }
    async void AudioClick(object? sender,RoutedEventArgs? e)
    {
        if(edit==null){Notify("请先导入视频");return;}
        if(edit.Sound!=null && sender==AudioButton){TogglePanel("audio");return;}
        var file=new OpenFileDialog{Title="导入音频",Filter="音频文件|*.mp3;*.wav;*.m4a;*.flac;*.aac;*.ogg;*.opus;*.wma;*.aiff;*.ac3|所有文件|*.*"};
        if(file.ShowDialog(this)==true)await Load(file.FileName,true);
        FocusEditor();
    }
    async void FilesDropped(object sender,DragEventArgs e)
    {
        if(e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length>0)
        {
            if(files.Length>2){Notify("一次可导入一个视频和一个音频");return;}
            if(files.Length==2 && IsAudioFile(files[0])==IsAudioFile(files[1]))
            {Notify("请选择一个视频和一个音频");return;}
            var ordered=files.OrderBy(x=>IsAudioFile(x)).ToArray();
            for(int i=0;i<ordered.Length;i++)
                if(!await Load(ordered[i],i==1)) break;
        }
    }
    static bool IsAudioFile(string path)=>new[]{".wav",".mp3",".aac",".flac",".ogg",".m4a",".opus",".wma",".aiff",".ac3"}.Contains(Path.GetExtension(path).ToLowerInvariant());
    async Task<bool> Load(string path,bool audioOnly=false,bool example=false,ProjectFile? saved=null)
    {
        if(loading || video==null) return false;
        loading=true;
        try
        {
            if(saved==null && !audioOnly && Path.GetExtension(path).Equals(".framecut",StringComparison.OrdinalIgnoreCase))
            {
                if(new FileInfo(path).Length>4*1024*1024)throw new IOException("工程文件过大。");
                saved=ProjectFile.Parse(await File.ReadAllTextAsync(path,lifetime.Token));
            }
            var restored=saved==null?null:await saved.Restore(lifetime.Token);
            var source=restored?.Video ?? await Engine.Probe(Path.GetFullPath(path),lifetime.Token);
            if(audioOnly || !source.Video)
            {
                if(edit==null){Notify("请先导入视频");return false;}
                if(!source.Audio)throw new IOException("所选文件没有音轨。");
                Pause();
                music??=CreateMusic();
                music.Open(source.Path);
                edit=edit with {Sound=new Sound(source)};
                Track.External=null;
                OpenPanel("audio");
                Analyze(source,true);
            }
            else
            {
                if(edit!=null && !demo && (edit.Cuts.Length>0 || edit.Sound!=null || pending!=null) &&
                    MessageBox.Show(this,"打开其他素材会替换当前自动存档。请先按 Ctrl + S 保存需要保留的工程。继续打开吗？","切换视频",MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK)
                    return false;
                Pause();StopSequence();OpenPanel("");
                music?.Dispose();music=null;
                readAudio?.Cancel();
                demo=example;
                saveTimer.Stop();
                pos=0;pending=saved?.Pending;resumePosition=saved?.Position;speed=3;endBoundary=false;
                undo.Clear();redo.Clear();
                edit=restored??new(source,example?[new(1.5,5.5),new(7,12.2),new(15,21.5)]:[],null);
                selected=example?1:edit.Cuts.Length>0?0:-1;
                Track.Project=edit;Track.Original=Track.External=null;Track.Position=0;
                ZoomBar.Maximum=Math.Log2(Track.MaxZoom);Track.Scale(1,null,false);
                PositionText.Text=Stamp(0);DurationText.Text=Stamp(source.Duration);
                FileTitle.Text=(demo?"示例  ·  ":"")+source.Name;
                FileTitle.ToolTip=source.Path;
                Details.Text=$"{source.Width} × {source.Height}    ·    {source.Fps:0.##} fps";
                Title=source.Name+"  –  Framecut "+typeof(App).Assembly.GetName().Version!.ToString(3)
                    +(LocalFiles.RestrictedLaunch?"（受限运行）":"");
                Empty.Visibility=Visibility.Collapsed;Screen.Visibility=Visibility.Visible;
                video.Open(source.Path);
                Analyze(source,false);
                if(edit.Sound is {} audio)
                {
                    music=CreateMusic();music.Open(audio.Track.Path);
                    Analyze(audio.Track,true);
                }
            }
            Refresh();ApplyVolume();FocusEditor();
            return true;
        }
        catch(OperationCanceledException){return false;}
        catch(Exception ex){Report("无法打开素材。\n"+ex.Message);return false;}
        finally {loading=false;ScheduleSave();}
    }
    Player CreateMusic()
    {
        var p=new Player(0);
        p.Error+=s=>Notify("外部音频预览失败  ·  "+s);
        p.Ready+=()=>{p.Set("speed",F(Speeds[speed]));ApplyVolume();Sync(true);};
        return p;
    }
    async void Analyze(Media source,bool external)
    {
        var token=new CancellationTokenSource();
        if(external){readAudio?.Cancel();readAudio=token;}
        else {readVideo?.Cancel();readVideo=token;}
        Track.Status=source.Audio?"正在分析音频…":"视频没有音轨";
        Track.ClearCache();
        if(!source.Audio)return;
        try
        {
            var updates=new Progress<(Spectrum Audio,double Progress)>(item=>
            {
                if(token.IsCancellationRequested)return;
                if(external)Track.External=item.Audio;else Track.Original=item.Audio;
                Track.Status=$"音频分析  {item.Progress:P0}";Track.ClearCache();
            });
            var wave=await Spectrum.Analyze(source,token.Token,updates);
            if(token.IsCancellationRequested)return;
            if(external)Track.External=wave;else Track.Original=wave;
            Track.Status="";Track.ClearCache();
        }
        catch(OperationCanceledException){}
        catch(Exception err){if(!token.IsCancellationRequested){Track.Status="音频分析失败";Track.ToolTip=err.Message;Track.ClearCache();}}
    }
    void Tick()
    {
        video?.Poll();music?.Poll();
        if(video is not {Loaded:true} || edit==null)return;
        var paused=video.Paused;
        if(!video.Seeking && Now-lastSeek>65 && !Track.IsMouseCaptured)
        {
            double next=video.Position;
            if(playingIndex>=0 && (next>=edit.Cuts[playingIndex].End-.002 || video.Ended))
            {
                if(++playingIndex>=edit.Cuts.Length)
                {
                    Pause();StopSequence();Notify("拼接预览结束");
                    Jump(edit.Cuts[^1].End);return;
                }
                Jump(edit.Cuts[playingIndex].Start);
                video.Paused=false;
                return;
            }
            // The final decoded frame starts before the exclusive end of the clip.
            // Preserve the exact end point when the user seeks there to mark an out.
            if(video.Ended || endBoundary)next=edit.Video.Duration;
            Display(next);
            if(!paused && !video.Ended) Sync(false);
            else if(music is {Loaded:true} && !music.Paused)music.Paused=true;
        }
        var symbol=paused||video.Ended?"play":"pause";
        if(PlayGlyph.NameId!=symbol)
        {
            PlayGlyph.NameId=symbol;
            Pop(PlayGlyph);
        }
    }
    void Sync(bool force)
    {
        if(music is not {Loaded:true} || edit?.Sound is not {} audio || video==null)return;
        var at=edit.SoundPosition(pos,playingIndex);
        if(at<0||at>=audio.Track.Duration)
        {
            if(!music.Paused)music.Paused=true;
            return;
        }
        bool shouldPlay=!video.Paused && !video.Ended;
        if(force || (shouldPlay && (music.Paused || (Now-lastCorrection>400 && Math.Abs(at-music.Position)>.084))))
        {
            music.Seek(at);
            lastCorrection=Now;
        }
        if(music.Paused==shouldPlay)music.Paused=!shouldPlay;
    }
    void Display(double time)
    {
        if(edit==null)return;
        time=Math.Clamp(time,0,edit.Video.Duration);
        if(Math.Abs(pos-time)<.00001)return;
        pos=time; Track.Position=pos;PositionText.Text=Stamp(pos);
    }
    void Jump(double time)
    {
        if(video is not {Loaded:true} || edit==null)return;
        endBoundary=time>=edit.Video.Duration;
        Display(time);
        lastSeek=Now;
        video.Seek(pos);
        if(!Track.IsMouseCaptured)Sync(true);
    }
    void Seek(double time){StopSequence();Pause();Jump(time);}
    void Pause()
    {
        if(video!=null && !video.Paused)video.Paused=true;
        if(music!=null && !music.Paused)music.Paused=true;
    }
    void Toggle()
    {
        if(video is not {Loaded:true} || edit==null)return;
        if(video.Ended || pos>=edit.Video.Duration){Jump(0);video.Paused=false;}
        else video.Paused=!video.Paused;
        Sync(true);
    }
    void Step(int delta)
    {
        if(video is not {Loaded:true} || edit==null)return;
        StopSequence();Pause();
        if(delta<0 && pos<=.00001)return;
        endBoundary=false;
        video.Do(delta<0?"frame-back-step":"frame-step");
        lastSeek=Now-40;
    }
    void Skip(int delta)
    {
        StopSequence();Jump(pos+delta);
    }
    void ChangeSpeed(int by)
    {
        if(video==null)return;
        speed=by==0?3:Math.Clamp(speed+by,0,Speeds.Length-1);
        video.Set("speed",F(Speeds[speed]));music?.Set("speed",F(Speeds[speed]));
        Rate.Label=F(Speeds[speed])+"×";
        Sync(true);
        Pop(Rate);
    }
    static void Pop(UIElement element)
    {
        if(!SystemParameters.ClientAreaAnimation)return;
        element.RenderTransformOrigin=new(.5,.5);
        var scale=new ScaleTransform();
        element.RenderTransform=scale;
        var pulse=new DoubleAnimation(.78,1,TimeSpan.FromMilliseconds(255))
            {EasingFunction=new BackEase{EasingMode=EasingMode.EaseOut,Amplitude=.75}};
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,pulse);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,pulse);
    }
    void ApplyVolume()
    {
        if(edit==null||video==null)return;
        // mpv maps its volume control cubically. Track gains use linear amplitude like FFmpeg.
        video.Set("volume",F(edit.UseOriginal?Volume.Value*Math.Cbrt(edit.OriginalGain):0));
        music?.Set("volume",F(Volume.Value*Math.Cbrt(edit.Sound?.Gain??0)));
        Speaker.Symbol=Volume.Value==0?"mute":"sound";
        Volume.ToolTip=$"{Volume.Value:0}%";
    }
    void VolumeChanged(object s,RoutedPropertyChangedEventArgs<double> e)=>ApplyVolume();
    void Mute(object? s,RoutedEventArgs? e){if(Volume.Value>0){lastVolume=Volume.Value; Volume.Value=0;}else Volume.Value=lastVolume;}
    void PlayClick(object s,RoutedEventArgs e)=>Toggle();
    void Previous(object s,RoutedEventArgs e)=>Step(-1);
    void Next(object s,RoutedEventArgs e)=>Step(1);
    void Reverse(object s,RoutedEventArgs e)=>Skip(-5);
    void Forward(object s,RoutedEventArgs e)=>Skip(5);
    void ResetSpeed(object s,RoutedEventArgs e)=>ChangeSpeed(0);
    void Slower(object s,RoutedEventArgs e)=>ChangeSpeed(-1);
    void Faster(object s,RoutedEventArgs e)=>ChangeSpeed(1);
    void Fit(object s,RoutedEventArgs e)=>Track.Scale(1);
    void ZoomIn(object s,RoutedEventArgs e)=>Track.Scale(Track.Zoom*1.75);
    void ZoomOut(object s,RoutedEventArgs e)=>Track.Scale(Track.Zoom/1.75);
    void ZoomSlide(object s,RoutedPropertyChangedEventArgs<double> e){if(!zoomChanging)Track.Scale(Math.Pow(2,e.NewValue),null,false);}
    void SpecClick(object s,RoutedEventArgs e){Track.Frequency=true;Refresh();}
    void WaveClick(object s,RoutedEventArgs e){Track.Frequency=false;Refresh();}
    void Keys(object s,KeyEventArgs e)
    {
        if(!e.Handled)e.Handled=TryShortcut(e.Key==Key.ImeProcessed?e.ImeProcessedKey:e.Key,Keyboard.Modifiers,e.IsRepeat);
    }
    bool TryShortcut(Key key,ModifierKeys modifiers,bool repeat)
    {
        if(Track.IsMouseCaptured && key is Key.I or Key.O or Key.Delete or Key.Z or Key.Y)return true;
        if(Keyboard.FocusedElement is TextBox text && Window.GetWindow(text)==this)
        {
            if(key!=Key.Escape)return false;
            FocusEditor();RefreshDrawer();return true;
        }
        if(Keyboard.FocusedElement is ComboBox { IsDropDownOpen:true } box && Window.GetWindow(box)==this)return false;
        if(modifiers==ModifierKeys.Control)
        {
            switch(key)
            {
                case Key.Z:Undo(null,null);break;
                case Key.Y:Redo(null,null);break;
                case Key.O:ImportVideo(null,null);break;
                case Key.S:if(!repeat)SaveProject(null,null);break;
                case Key.E:ExportClick(null,null);break;
                default:return false;
            }
            return true;
        }
        if(modifiers!=ModifierKeys.None && !(modifiers==ModifierKeys.Shift && key==Key.OemQuestion))return false;
        if(repeat && key is Key.Space or Key.I or Key.O or Key.M or Key.F11 or Key.OemQuestion)return true;
        switch(key)
        {
            case Key.Space:Toggle();break;
            case Key.D:Step(-1);break;
            case Key.F:Step(1);break;
            case Key.Z:ChangeSpeed(0);break;
            case Key.X:ChangeSpeed(-1);break;
            case Key.C:ChangeSpeed(1);break;
            case Key.Left:Skip(-5);break;
            case Key.Right:Skip(5);break;
            case Key.Home:Seek(0);break;
            case Key.End:Seek(Track.Duration);break;
            case Key.I:MarkIn(null,null);break;
            case Key.O:MarkOut(null,null);break;
            case Key.M:Mute(null,null);break;
            case Key.Delete:Delete(selected);break;
            case Key.F11:Full(null,null);break;
            case Key.OemQuestion:Help(null,null);break;
            case Key.Escape:
                if(pending!=null)CancelMark();
                else if(focused)Full(null,null);
                else if(playingIndex>=0){Pause();StopSequence();}
                else OpenPanel("");
                break;
            default:return false;
        }
        return true;
    }
}
