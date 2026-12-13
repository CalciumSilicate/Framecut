using System.Windows;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using static Framecut.Clock;

namespace Framecut;

public class Timeline : FrameworkElement
{
    static SolidColorBrush Paint(string color) {var b=(SolidColorBrush)new BrushConverter().ConvertFromString(color)!;b.Freeze();return b;}
    static readonly Brush Ink=Paint("#F2F9FF"),Mut=Paint("#929DAF"),Mint=Paint("#6DEAC6"),
        Line=Paint("#3B424F"),Bed=Paint("#0F131A"),Selection=Paint("#2320EABE"),
        Edge=Paint("#63BAAE"),Draft=Paint("#FFD080"),Dark=Paint("#0F2927");
    static readonly Typeface Type=new(App.UiFont,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
    public Project? Project;
    public Spectrum? Original,External;
    public bool Frequency;
    public string Status="";
    public double? Mark;
    public int Selected=-1;
    public event Action<double>? Scrub;
    public event Action<int,Cut,bool>? Trim;
    public event Action<double>? MoveMark;
    public event Action<double>? ZoomChanged;
    public event Action<int>? Pick;
    public double Duration=>Project?.Video.Duration??1;
    public double MinSpan=>Math.Min(Duration,Math.Max(.1,12/(Project?.Video.Fps??30)));
    public double MaxZoom=>Duration/MinSpan;
    public double Zoom=>Duration/Span;
    public double Span=>Duration/Math.Clamp(Math.Pow(2,LogZoom),1,MaxZoom);
    const double Top=21,TabY=1;
    bool ShowScroll=>Zoom>1.001;
    double Bottom=>ActualHeight-(ShowScroll?11:0);
    bool OverScroll(Point p)=>ShowScroll && p.Y>=Bottom;
    readonly List<double> rulerLabels=[];
    const int PendingHandle=-2;
    double left,position,hover=-1,panStart,panLeft,anchorTime,anchorX,dragOffset;
    (int Index,int Side) hot=(-1,0);
    int drag=-1,edge;
    Cut? originalCut;
    bool panning;
    double X(double t)=>(t-left)*ActualWidth/Span;
    double Time(double x)=>Math.Clamp(left+x/Math.Max(1,ActualWidth)*Span,0,Duration);
    public static readonly DependencyProperty LogZoomProperty=DependencyProperty.Register(nameof(LogZoom),typeof(double),typeof(Timeline),new PropertyMetadata(0d,(d,_)=>((Timeline)d).ApplyZoom()));
    public double LogZoom {get=>(double)GetValue(LogZoomProperty);set=>SetValue(LogZoomProperty,value);}
    static readonly DependencyProperty RevealProperty=DependencyProperty.Register("Reveal",typeof(double),typeof(Timeline),
        new FrameworkPropertyMetadata(1d,FrameworkPropertyMetadataOptions.AffectsRender));
    int revealIndex=-1;
    public void RevealCut(int index)
    {
        if(!SystemParameters.ClientAreaAnimation)return;
        revealIndex=index;
        BeginAnimation(RevealProperty,new DoubleAnimation(.04,1,TimeSpan.FromMilliseconds(320))
            {EasingFunction=new QuarticEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
    }
    public double Position
    {
        get=>position;
        set
        {
            position=value;
            if(!IsMouseCaptured && (value<left || value>left+Span)) Pan(value-.15*Span);
            InvalidateVisual();
        }
    }
    public void ClearCache() {track=null;InvalidateVisual();}
    void Pan(double t)
    {
        left=Math.Clamp(t,0,Math.Max(0,Duration-Span));
        ClearCache();
    }
    void ApplyZoom()
    {
        Pan(anchorTime-Span*anchorX);
        ZoomChanged?.Invoke(Zoom);
    }
    public void Scale(double zoom,double? x=null,bool animate=true)
    {
        anchorTime=x.HasValue ? Time(x.Value) : Math.Clamp(position,left,left+Span);
        anchorX=(anchorTime-left)/Span;
        var from=LogZoom;
        var to=Math.Log2(Math.Clamp(zoom,1,MaxZoom));
        BeginAnimation(LogZoomProperty,null);
        LogZoom=to;
        if(animate && SystemParameters.ClientAreaAnimation)
            BeginAnimation(LogZoomProperty,new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(175))
                {EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
        ApplyZoom();
    }
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) Pan(left-e.Delta/120d*.12*Span);
        else Scale(Zoom*Math.Pow(1.53,e.Delta/120d),e.GetPosition(this).X);
        e.Handled=true;
    }

    // Keep both drag targets usable even when a whole cut fits under one pixel.
    double TabCenter(double x,double end,int side)
    {
        var mid=Math.Clamp((x+end)/2,24,Math.Max(24,ActualWidth-24));
        var target=end-x<26 ? mid+side*13 : side<0?x:end;
        return Math.Clamp(target,11,Math.Max(11,ActualWidth-11));
    }
    internal (int Index,int Side) Hit(Point p)
    {
        if(Project==null || p.Y<0 || p.Y>=Bottom)return (-1,0);
        bool tabs=p.Y<Top;
        double best=tabs?12:6;
        (int,int) result=(-1,0);
        void Try(int index,int side,double x,double cx)
        {
            if(x<-.01 || x>ActualWidth+.01)return;
            double dist=Math.Abs(p.X-(tabs?cx:x));
            if(dist<best || (dist==best && (index==Selected || index==PendingHandle)))
            {best=dist;result=(index,side);}
        }
        for(int i=0;i<Project.Cuts.Length;i++)
        {
            var c=Project.Cuts[i];var a=X(c.Start);var b=X(c.End);
            Try(i,-1,a,TabCenter(a,b,-1));Try(i,1,b,TabCenter(a,b,1));
        }
        if(Mark is double m)Try(PendingHandle,-1,X(m),Math.Clamp(X(m),11,Math.Max(11,ActualWidth-11)));
        return result;
    }
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        if(BeginPointer(e.GetPosition(this),e.ChangedButton))e.Handled=true;
    }
    internal bool BeginPointer(Point p,MouseButton button)
    {
        if(Project==null || IsMouseCaptured)return false;
        Focus();
        panning=button==MouseButton.Middle || (button==MouseButton.Left && OverScroll(p));
        if(panning)
        {
            if(button==MouseButton.Left && (p.X<ActualWidth*left/Duration || p.X>ActualWidth*(left+Span)/Duration))
                Pan(p.X/ActualWidth*Duration-Span/2);
            panStart=p.X;
            panLeft=left;
        }
        else if(button==MouseButton.Left)
        {
            (drag,edge)=Hit(p);
            if(drag!=-1)
            {
                if(drag>=0){originalCut=Project.Cuts[drag];Pick?.Invoke(drag);}
                var time=drag==PendingHandle?Mark!.Value:edge<0?originalCut!.Start:originalCut!.End;
                dragOffset=p.X-X(time);
                Scrub?.Invoke(time);
            }
            else
            {
                int index=Array.FindIndex(Project.Cuts,c=>c.Start<=Time(p.X)&&Time(p.X)<c.End);
                if(index>=0)Pick?.Invoke(index);
                Scrub?.Invoke(Time(p.X));
            }
        }
        else return false;
        return CaptureMouse();
    }
    protected override void OnMouseMove(MouseEventArgs e)=>MovePointer(e.GetPosition(this),e.MiddleButton==MouseButtonState.Pressed);
    internal void MovePointer(Point p,bool middle=false)
    {
        hover=OverScroll(p) && !IsMouseCaptured?-1:p.X;
        hot=Hit(p);
        Cursor=hot.Index!=-1 || drag!=-1 ? Cursors.SizeWE : OverScroll(p)||panning ? Cursors.Hand : Cursors.Cross;
        if(IsMouseCaptured && Project!=null)
        {
            if(panning) Pan(panLeft+(p.X-panStart)/ActualWidth*(middle?-Span:Duration));
            else if(drag==PendingHandle && Mark.HasValue)
            {
                double t=Math.Min(Time(p.X-dragOffset),Math.Max(0,Duration-1/Project.Video.Fps));
                Mark=t;MoveMark?.Invoke(t);Scrub?.Invoke(t);
            }
            else if(drag>=0 && originalCut!=null)
            {
                double dt=Math.Min(1/Project.Video.Fps,originalCut.Length);
                double t=Time(p.X-dragOffset);
                var cut=edge<0 ? originalCut with {Start=Math.Min(t,originalCut.End-dt)} :
                    originalCut with {End=Math.Max(t,originalCut.Start+dt)};
                Trim?.Invoke(drag,cut,false);
                Scrub?.Invoke(edge<0?cut.Start:cut.End);
            }
            else Scrub?.Invoke(Time(p.X));
        }
        InvalidateVisual();
    }
    protected override void OnMouseUp(MouseButtonEventArgs e) { if(IsMouseCaptured) ReleaseMouseCapture(); }
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if(drag>=0 && Project!=null && drag<Project.Cuts.Length) Trim?.Invoke(drag,Project.Cuts[drag],true);
        drag=-1;panning=false;originalCut=null;InvalidateVisual();
    }
    protected override void OnMouseLeave(MouseEventArgs e){hover=-1;hot=(-1,0);InvalidateVisual();}

    BitmapSource? track;
    protected override void OnRenderSizeChanged(SizeChangedInfo info) {base.OnRenderSizeChanged(info); ClearCache();}
    AudioLevel Level(double t,double dt)
    {
        if(Project==null)return default;
        AudioLevel level=default;
        if(Project.UseOriginal && Original!=null)level=Original.Volume(t,t+dt,Project.OriginalGain);
        if(External!=null && Project.Sound!=null)
        {
            double ext=Project.SoundPosition(t);
            level+=External.Volume(ext,ext+dt,Project.Sound.Gain);
        }
        return level;
    }
    BitmapSource MakeTrack(int w,int h)
    {
        var pixels=new uint[w*h];
        if(Project!=null)
        {
            Span<byte> rows=stackalloc byte[Spectrum.Bands];
            var reference=Math.Max(Project.UseOriginal?Original?.ReferenceRms??0:0,External?.ReferenceRms??0);
            reference=Math.Max(.008,reference);
            for(int x=0;x<w;x++)
            {
                var t=Time(x*ActualWidth/w);
                double dt=Span/w;
                if(Frequency)
                {
                    rows.Clear();
                    if(Project.UseOriginal)Original?.Sample(t,t+dt,rows,Project.OriginalGain);
                    if(Project.Sound!=null)
                    {
                        var ext=Project.SoundPosition(t);
                        External?.Sample(ext,ext+dt,rows,Project.Sound.Gain);
                    }
                    for(int y=0;y<h;y++)
                    {
                        double k=(h-1-y)*(rows.Length-1.0)/h;
                        int i=(int)k;
                        double s=(rows[i]*(1-k+i)+rows[i+1]*(k-i))/255;
                        if(s>.015) pixels[y*w+x]=Tint(s);
                    }
                }
                else
                {
                    var level=Level(t,dt);
                    int mid=h/2,range=mid-1;
                    int body=(int)Math.Round(range*Math.Min(1,.8*Math.Pow(level.Rms/reference,.82)));
                    int outer=(int)Math.Round(range*Math.Min(1,.94*Math.Pow(level.Peak/(3*reference),.74)));
                    pixels[mid*w+x]=0xFF35515D;
                    for(int i=0;i<Math.Max(body,outer);i++)
                    {
                        double z=i/(double)range;
                        uint color=i>=body?0xFF2C5669u :
                            0xFF000000u | ((uint)(64+70*z)<<16) | ((uint)(177+71*z)<<8) | (uint)(202+18*z);
                        pixels[(mid+i)*w+x]=pixels[(mid-i)*w+x]=color;
                    }
                }
            }
        }
        var result=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pixels,w*4);result.Freeze();return result;
    }
    static uint Tint(double s)
    {
        double r=16+47*s+191*Math.Pow(s,4);
        double g=21+225*Math.Min(1,s*1.2);
        double b=39+182*Math.Sin(s*2.23);
        return 0xff000000u|((uint)r<<16)|((uint)g<<8)|(uint)b;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w=ActualWidth,h=ActualHeight,bottom=Bottom,top=Top;
        if(w<2 || bottom<top+12) return;
        dc.PushClip(new RectangleGeometry(new Rect(0,0,w,h)));
        dc.DrawRectangle(Brushes.Transparent,null,new(0,0,w,h));
        void Stroke(double x,double y,double x2,double y2,Brush brush,double size=1)=>
            dc.DrawLine(new Pen(brush,size),new(x,y),new(x2,y2));
        void Text(string text,double x,double y,Brush brush,double size=11)
        {
            var ft=new FormattedText(text,InvariantCulture,FlowDirection.LeftToRight,Type,size,brush,VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(ft,new Point(x,y));
        }
        void Handle(int index,int side,double x,double cx,Brush brush)
        {
            if(x<-.01 || x>w+.01)return;
            bool active=drag==index&&edge==side || drag==-1&&hot==(index,side);
            if(active)brush=Ink;
            Stroke(cx,TabY+16,x,top+1,brush,2);
            dc.DrawRoundedRectangle(brush,null,new(cx-10,TabY,20,18),4,4);
            var letter=new FormattedText(side<0?"I":"O",InvariantCulture,FlowDirection.LeftToRight,
                new Typeface(App.UiFont,FontStyles.Normal,FontWeights.SemiBold,FontStretches.Normal),12,Dark,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(letter,new(cx-letter.Width/2,TabY+(18-letter.Height)/2));
            dc.DrawRoundedRectangle(brush,null,new(x-2.5,top,5,bottom-top),2,2);
            Stroke(x,top+(bottom-top)*.41,x,top+(bottom-top)*.59,Dark,1.2);
        }
        // Timestamps, clip numbers and draggable I/O tabs share a single lane.
        // Reserve complete labels, so a tab never leaves half a timestamp visible.
        rulerLabels.Clear();
        if(Project!=null)
        {
            foreach(var cut in Project.Cuts)
            {
                double a=X(cut.Start),b=X(cut.End);
                if(a>w || b<0)continue;
                if(a>=0)rulerLabels.Add(TabCenter(a,b,-1));
                if(b<=w)rulerLabels.Add(TabCenter(a,b,1));
                if(b-a>69)rulerLabels.Add((a+b)/2);
            }
            if(Mark is double pending && X(pending)>=0 && X(pending)<=w)
                rulerLabels.Add(Math.Clamp(X(pending),11,Math.Max(11,w-11)));
        }
        double step=new double[]{.005,.01,.02,.05,.1,.2,.5,1,2,5,10,15,30,60,120,300,600,900,1800,3600,7200,14400,28800,86400}
            .FirstOrDefault(s=>s*w/Span>87,86400);
        int parts=5;
        for(double t=Math.Floor(left/step)*step;t<=left+Span+.00001;t+=step)
        {
            double x=Math.Round(X(t))+.5;
            Stroke(x,11,x,19,Mut);
            for(int j=1;j<parts;j++){double sx=x+j*step*w/Span/parts;Stroke(sx,16,sx,19,Line);}
            var stamp=Stamp(t);
            string label=Duration>=3600 ? stamp[..8] : stamp[3..8];
            if(step<1) label+=stamp[8..];
            double right=x+4+label.Length*7.2;
            if(x>=0 && right<w && !rulerLabels.Any(cx=>cx>=x-14 && cx<=right+14))Text(label,x+4,1,Mut,11);
        }
        dc.DrawRoundedRectangle(Bed,null,new(0,top,w,bottom-top),4,4);
        if(Project!=null)
        {
            if(Original!=null || External!=null)
            {
                track??=MakeTrack(Math.Max(1,(int)w),Math.Max(4,(int)(bottom-top-2)));
                dc.PushOpacity(Frequency?.86:1);
                dc.DrawImage(track,new Rect(0,top+1,w,bottom-top-2));dc.Pop();
            }
            else Stroke(0,(top+bottom)/2,w,(top+bottom)/2,Line);
            void DrawCut(int i)
            {
                var c=Project.Cuts[i];double x=X(c.Start),end=X(c.End);
                if(x>w||end<0)return;
                var border=Selected==i?Mint:Edge;
                var rect=new Rect(x,top,Math.Max(1,end-x),bottom-top);
                var reveal=revealIndex==i?(double)GetValue(RevealProperty):1;
                dc.DrawRectangle(Selection,null,new(x,top,rect.Width*reveal,rect.Height));
                dc.DrawRoundedRectangle(null,new Pen(border,1.3),rect,3,3);
                if(end-x>69)
                {
                    double center=(x+end)/2;
                    string number=$"{i+1:00}";
                    double half=number.Length*3.6;
                    dc.DrawRoundedRectangle(Bed,null,new(center-half-4,TabY+1,half*2+8,16),4,4);
                    Text(number,center-half,TabY+1,border,11);
                }
                Handle(i,-1,x,TabCenter(x,end,-1),border);
                Handle(i,1,end,TabCenter(x,end,1),border);
            }
            for(int i=0;i<Project.Cuts.Length;i++)if(i!=Selected)DrawCut(i);
            if(Selected>=0 && Selected<Project.Cuts.Length)DrawCut(Selected);
            if(Mark is double m)
            {
                double mx=X(m);
                if(position>m)dc.DrawRectangle(Paint("#32F1BC63"),null,new(mx,top,X(position)-mx,bottom-top));
                Handle(PendingHandle,-1,mx,Math.Clamp(mx,11,Math.Max(11,w-11)),Draft);
            }
        }
        if(Status!="")
        {
            var ft=new FormattedText(Status,InvariantCulture,FlowDirection.LeftToRight,Type,12,Mut,VisualTreeHelper.GetDpi(this).PixelsPerDip);
            var note=new Rect((w-ft.Width)/2-10,(bottom+top-ft.Height)/2-3,ft.Width+20,ft.Height+6);
            dc.DrawRoundedRectangle(Bed,null,note,5,5);
            dc.DrawText(ft,new Point(note.X+10,note.Y+3));
        }
        if(hover>=0 && !panning && Project!=null)
        {
            Stroke(hover,top,hover,bottom,Mut);
            var target=drag!=-1?(drag,edge):hot;
            double time=Time(hover);
            if(target.Item1==PendingHandle && Mark.HasValue)time=Mark.Value;
            else if(target.Item1>=0 && target.Item1<Project.Cuts.Length)
            {
                var c=Project.Cuts[target.Item1];
                time=target.Item2<0?c.Start:c.End;
            }
            string hint=Stamp(time);
            if(target.Item1!=-1)hint=(target.Item2<0?"入点   ":"出点   ")+hint;
            else if(!Frequency && Project.HasAudio)
            {
                var rms=Level(time,Math.Max(.08,Span/w)).Rms;
                hint+=rms<.00001?"    静音":$"    {20*Math.Log10(rms):0.0} dBFS";
            }
            var bubble=new FormattedText(hint,InvariantCulture,FlowDirection.LeftToRight,Type,11.5,Ink,VisualTreeHelper.GetDpi(this).PixelsPerDip);
            // Show the exact time next to the pointer, never on top of the tab being dragged.
            double lx=hover+bubble.Width+34<=w ? hover+18 : hover-bubble.Width-34;
            lx=Math.Max(0,lx);
            dc.DrawRoundedRectangle(Line,null,new(lx,0,bubble.Width+16,20),5,5);
            dc.DrawText(bubble,new(lx+8,(20-bubble.Height)/2));
        }
        double cursor=Math.Clamp(X(position),1,Math.Max(1,w-1));
        if(X(position)>=-.5 && X(position)<=w+.5)
        {
            Stroke(cursor,top-1,cursor,bottom+3,Ink,1.6);
            var pin=new StreamGeometry();
            using(var g=pin.Open())
            {
                g.BeginFigure(new Point(cursor-6,top-2),true,true);
                g.PolyLineTo([new(cursor+6,top-2),new(cursor,top+6)],true,true);
            }
            dc.DrawGeometry(Ink,null,pin);
        }
        if(ShowScroll)
        {
            dc.DrawRoundedRectangle(Bed,null,new(0,h-7,w,4),2,2);
            double thumb=Math.Min(w,Math.Max(7,w/Zoom));
            dc.DrawRoundedRectangle(Mut,null,new(Math.Min(w-thumb,left*w/Duration),h-7,thumb,4),2,2);
        }
        dc.Pop();
    }
}
