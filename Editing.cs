using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using static Framecut.Clock;

namespace Framecut;
public partial class MainWindow
{
    void Refresh()
    {
        ScheduleSave();
        Track.Project=edit;Track.Mark=pending;Track.Selected=selected;
        Track.ClearCache();
        ExportButton.IsEnabled=edit!=null;
        UndoButton.IsEnabled=undo.Count>0 || pending!=null;RedoButton.IsEnabled=redo.Count>0;
        ListButton.Label=$"片段  {edit?.Cuts.Length??0}";
        ListButton.ToolTip=ListButton.Label+"  ·  编辑入点、出点和拼接顺序";
        AudioButton.Label=edit?.Sound==null?"导入音频":"音轨设置";
        AudioButton.Symbol=edit?.Sound==null?"music":"mix";
        Rate.Label=F(Speeds[speed])+"×";
        SequenceButton.IsEnabled=edit?.Cuts.Length>0;
        SequenceButton.Label=playingIndex<0?"预览拼接":"停止预览";
        SequenceButton.ToolTip=SequenceButton.Label;
        Accent(SequenceButton,playingIndex>=0);
        Accent(WaveButton,!Track.Frequency);Accent(SpecButton,Track.Frequency);
        Accent(ListButton,panel=="list");Accent(AudioButton,edit?.Sound!=null);
        InButton.Foreground=pending!=null?Brushes.Wheat:B("Ink");
        InButton.Symbol=pending!=null?"close":"in";
        InButton.Label=pending!=null?"取消":"入点";
        InButton.ToolTip=pending!=null?"取消入点  ·  I / Esc":"标记片段起始位置  ·  I";
        OutButton.Foreground=pending!=null?B("Mint"):B("Ink");
        OutButton.IsEnabled=pending!=null;
        if(panel=="list")RefreshDrawer();
    }
    void StopSequence()
    {
        if(playingIndex<0)return;
        playingIndex=-1;Refresh();
    }
    void PlayCuts(object? s,RoutedEventArgs? e)
    {
        if(playingIndex>=0){Pause();StopSequence();return;}
        if(edit?.Cuts.Length>0 && video is {Loaded:true})
        {
            playingIndex=0;
            Jump(edit.Cuts[0].Start);
            video.Paused=false;Sync(true);Refresh();
        }
    }
    void MarkIn(object? s,RoutedEventArgs? e)
    {
        if(edit==null)return;
        if(pending!=null){CancelMark();return;}
        StopSequence();
        if(pos>=edit.Video.Duration){Notify("请在视频结束之前设置入点");return;}
        pending=pos; Refresh();
        Notify($"入点   {Stamp(pos)}   ·   O 完成，I 取消");Pop(InButton);
    }
    void CancelMark()
    {
        if(Track.IsMouseCaptured)Track.ReleaseMouseCapture();
        pending=null;Refresh();Notify("已取消入点");
    }
    void MarkOut(object? s,RoutedEventArgs? e)
    {
        if(edit==null)return;
        if(pending is not double a) {Notify("先按 I 标记入点");return;}
        if(pos<=a+.0001){Notify("出点须晚于入点");return;}
        pending=null;Commit([..edit.Cuts,new(a,pos)],edit.Cuts.Length);
        Track.RevealCut(selected);Pop(ListButton);
        if(panel=="list")DrawerScroll.ScrollToEnd();
        Notify($"已添加片段 {selected+1:00}    ·    {Stamp(pos-a)}");
    }
    void Save(Cut[] old)
    {
        undo.Add(old);if(undo.Count>120)undo.RemoveAt(0);
        redo.Clear();
    }
    void Commit(Cut[] cuts,int index,bool history=true)
    {
        if(edit==null)return;
        StopSequence();
        if(history)Save(edit.Cuts);
        edit=edit with {Cuts=cuts};
        selected=Math.Clamp(index,-1,cuts.Length-1);
        Refresh();
        if(edit.Sound!=null)Sync(true);
    }
    void Trim(int index,Cut cut,bool final)
    {
        if(edit==null || index>=edit.Cuts.Length)return;
        if(final)
        {
            if(dragHistory!=null && !dragHistory.SequenceEqual(edit.Cuts))Save(dragHistory);
            dragHistory=null;Refresh();
            return;
        }
        dragHistory??=edit.Cuts;
        var copy=edit.Cuts.ToArray();copy[index]=cut;
        edit=edit with {Cuts=copy};Track.Project=edit;Track.InvalidateVisual();
    }
    void Delete(int index)
    {
        if(edit==null || index<0 || index>=edit.Cuts.Length)return;
        Commit(edit.Cuts.Where((_,i)=>i!=index).ToArray(),index);
    }
    void Move(int index,int by)
    {
        if(edit==null)return;
        var c=edit.Cuts.ToList();
        var item=c[index];c.RemoveAt(index);c.Insert(index+by,item);
        Commit(c.ToArray(),index+by);
    }
    void Undo(object? s,RoutedEventArgs? e)
    {
        if(edit==null)return;
        if(pending!=null){CancelMark();return;}
        if(undo.Count==0)return;
        redo.Add(edit.Cuts);
        var c=undo[^1];undo.RemoveAt(undo.Count-1);
        Commit(c,selected,false);
    }
    void Redo(object? s,RoutedEventArgs? e)
    {
        if(edit==null||redo.Count==0)return;
        undo.Add(edit.Cuts);
        var c=redo[^1];redo.RemoveAt(redo.Count-1);
        Commit(c,selected,false);
    }
    void Help(object? s,RoutedEventArgs? e)=>TogglePanel("keys");
    void ShowClips(object s,RoutedEventArgs e)=>TogglePanel("list");
    void DrawerClose(object s,RoutedEventArgs e)=>OpenPanel("");
    void TogglePanel(string id)=>OpenPanel(panel==id?"":id);
    void OpenPanel(string id)
    {
        if(Drawer.IsKeyboardFocusWithin)FocusEditor();
        Drawer.IsEnabled=id!="";
        panel=id;
        if(id!=""){RefreshDrawer();DrawerScroll.ScrollToTop();}
        Accent(ListButton,id=="list");
        var width=id==""?0:348;
        var animation=new DoubleAnimation(width,TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation?230:0))
            {EasingFunction=new QuarticEase { EasingMode=EasingMode.EaseOut }};
        Drawer.BeginAnimation(WidthProperty,animation);
        if(id!=""){PanelBody.Opacity=.15;Fade(PanelBody,1,260);}
    }
    static TextBlock Caption(string text,double size=13,string color="Soft") =>
        new(){Text=text,FontSize=size,Foreground=B(color),TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
    static Tool ActionButton(string label,string symbol,Action action,string? hint=null)
    {
        var b=new Tool{Label=label,Symbol=symbol,ToolTip=hint,Size=16};
        b.Click+=(_,_)=>action();return b;
    }
    void RefreshDrawer()
    {
        if(PanelBody.IsKeyboardFocusWithin)FocusEditor();
        PanelBody.Children.Clear();
        if(panel=="keys")
        {
            PanelTitle.Text="快捷键";
            foreach(var (what,how) in new (string,string)[]{
                ("播放 / 暂停","Space"),("上一帧 / 下一帧","D   F"),("快退 / 快进 5 秒","←   →"),
                ("重置速度 / 减速 / 加速","Z   X   C"),("标记入点 / 完成片段","I   O"),("取消待定入点","I 或 Esc"),("调整片段边界","拖动 I / O"),
                ("缩放时间线","滚轮"),("平移时间线","Shift + 滚轮"),("跳到首尾","Home   End"),
                ("删除选中片段","Delete"),("撤销 / 重做","Ctrl + Z / Y"),("导入 / 导出","Ctrl + O / E"),
                ("保存工程","Ctrl + S"),
                ("静音 / 专注预览","M   F11")})
            {
                Grid g=new(){Margin=new(4,6,4,6)};
                g.Children.Add(Caption(what,13,"Ink"));var key=Caption(how,13,"Mint");
                key.HorizontalAlignment=HorizontalAlignment.Right;g.Children.Add(key);PanelBody.Children.Add(g);
            }
        }
        if(panel=="list")
        {
            PanelTitle.Text="拼接片段";
            if(edit==null||edit.Cuts.Length==0)
            {
                PanelBody.Children.Add(Caption("按 I 标记入点，再按 O 保存片段。重复标记即可按顺序拼接。"));
                return;
            }
            var title=Caption($"共 {edit.Cuts.Length} 段     ·     成片时长  {Stamp(edit.Duration)}");
            title.Margin=new(0,0,0,12);PanelBody.Children.Add(title);
            for(int i=0;i<edit.Cuts.Length;i++)AddCut(i,edit.Cuts[i]);
        }
        if(panel=="audio" && edit?.Sound!=null)AudioPanel(edit.Sound);
    }
    void AddCut(int i,Cut cut)
    {
        var block=new StackPanel();
        var row=new DockPanel{LastChildFill=false};
        var play=ActionButton($"{i+1:00}   {Stamp(cut.Length)}","play",()=>
        {
            selected=i; Seek(cut.Start); Refresh();
            if(video!=null){playingIndex=i;video.Paused=false;Sync(true);Refresh();}
        },"从这段开始预览");
        play.Foreground=selected==i?B("Mint"):B("Ink");
        row.Children.Add(play);
        void Right(Tool t,bool enabled=true){DockPanel.SetDock(t,Dock.Right); t.IsEnabled=enabled;row.Children.Add(t);}
        Right(ActionButton("","delete",()=>Delete(i),"删除片段"));
        Right(ActionButton("","down",()=>Move(i,1),"下移"),i+1<edit!.Cuts.Length);
        Right(ActionButton("","up",()=>Move(i,-1),"上移"),i>0);
        block.Children.Add(row);
        var fields=new StackPanel{Orientation=Orientation.Horizontal,Margin=new(3,5,0,4)};
        TextBox Field(double seconds,string tip)
        {
            TextBox t=new(){Text=Stamp(seconds),Width=111,FontSize=12.5,ToolTip=tip,Padding=new(7,0,0,0)};
            t.GotKeyboardFocus+=(_,_)=>t.SelectAll();
            fields.Children.Add(t);return t;
        }
        var start=Field(cut.Start,"入点，可输入秒数");
        fields.Children.Add(new Border {Width=10,Height=1,Background=B("Soft"),Margin=new(5,0,5,0)});
        var end=Field(cut.End,"出点，可输入秒数");
        void Apply()
        {
            if(edit==null)return;
            var a=Read(start.Text);var b=Read(end.Text);
            if(a<0 || b<=a || b>edit.Video.Duration+.0005){Notify("时间无效，请检查起止范围");return;}
            a=start.Text==Stamp(cut.Start)?cut.Start:a;b=end.Text==Stamp(cut.End)?cut.End:b;
            b=Math.Min(b,edit.Video.Duration);
            if(a>=b){Notify("出点须晚于入点");return;}
            Commit(edit.Cuts.Select((c,k)=>k==i?new Cut(a,b):c).ToArray(),i);
            Seek(a);
        }
        var ok=ActionButton("","tick",Apply,"应用时间  ·  Enter");ok.Foreground=B("Mint");ok.Margin=new(4,0,0,0);
        fields.Children.Add(ok);
        fields.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Apply();}};
        block.Children.Add(fields);
        PanelBody.Children.Add(new Border{Child=block,CornerRadius=new(8),Padding=new(8),Background=selected==i?B("Raised"):B("Shell"),Margin=new(0,0,0,8)});
    }
    void AudioPanel(Sound sound)
    {
        PanelTitle.Text="音轨设置";
        void Add(UIElement c)=>PanelBody.Children.Add(c);
        void TitleLine(string name){var item=Caption(name,13,"Soft");item.Margin=new(0,19,0,7);Add(item);}
        Add(Caption(sound.Track.Name,14,"Ink"));
        TitleLine("原视频声音");
        ComboBox Choice(string[] choices,int index,Action<int> action)
        {
            var cb=new ComboBox{ItemsSource=choices,SelectedIndex=index};
            cb.SelectionChanged+=(_,_)=>action(cb.SelectedIndex);
            Add(cb);return cb;
        }
        void SetSound(Sound next)
        {
            if(edit==null)return;
            var alignChanged=sound.Continuous!=next.Continuous;
            sound=next;edit=edit with{Sound=next};ApplyVolume();
            if(alignChanged) Sync(true);
            Refresh();
        }
        Slider? original=null;
        Choice(["叠加   ·   保留原声","覆盖   ·   仅使用外部音轨"],sound.Replace?1:0,i=>
        {
            SetSound(sound with { Replace=i==1 });
            if(original!=null)original.IsEnabled=i==0;
        });
        TitleLine("拼接时的音频对齐");
        Choice(["跟随原视频剪切","从成片开头连续播放"],sound.Continuous?1:0,i=>SetSound(sound with{Continuous=i==1}));
        Slider Gain(string name,double gain,Action<double> change)
        {
            var text=Caption($"{name}    {gain:P0}");text.Margin=new(0,17,0,2);Add(text);
            var slider=new Slider{Maximum=1,Value=gain};
            slider.ValueChanged+=(_,e)=>{text.Text=$"{name}    {e.NewValue:P0}";change(e.NewValue);};
            Add(slider);return slider;
        }
        if(edit!.Video.Audio)
        {
            original=Gain("原声",edit.OriginalGain,g=>{edit=edit with {OriginalGain=g};ApplyVolume();Refresh();});
            original.IsEnabled=!sound.Replace;
        }
        Gain("外部音轨",sound.Gain,g=>SetSound(sound with {Gain=g}));
        var row=new StackPanel{Orientation=Orientation.Horizontal,Margin=new(0,18,0,0)};
        row.Children.Add(ActionButton("更换音频","music",()=>AudioClick(null,null)));
        row.Children.Add(ActionButton("移除音频","delete",()=>
        {
            readAudio?.Cancel();music?.Dispose();music=null;
            Track.External=null;Track.Status=edit.Video.Audio?"":"视频没有音轨";
            edit=edit with {Sound=null,OriginalGain=1};OpenPanel("");ApplyVolume();Refresh();
        }));Add(row);
    }
    void ExportClick(object? s,RoutedEventArgs? e)
    {
        if(edit==null)return;
        if(pending!=null){Notify("有未完成的片段，按 O 确认或 Esc 取消");return;}
        Pause();
        SaveRecovery();
        new ExportWindow(edit){Owner=this}.ShowDialog();
        FocusEditor();
    }
}
