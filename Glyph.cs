using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;

namespace Framecut;

// Lexend has proportional numerals. Fixed digit cells stop the transport
// readout and the following duration from jumping on every new frame.
public sealed class TimeReadout : StackPanel
{
    string current="";
    public TimeReadout() => Orientation=Orientation.Horizontal;
    public string Text
    {
        get=>current;
        set
        {
            if(current.Length!=value.Length)
            {
                Children.Clear();
                foreach(char ch in value)
                    Children.Add(new TextBlock {Width=char.IsDigit(ch)?10:4.5,TextAlignment=TextAlignment.Center});
                current="";
            }
            for(int i=0;i<value.Length;i++)
                if(i>=current.Length || current[i]!=value[i])((TextBlock)Children[i]).Text=value[i].ToString();
            current=value;
        }
    }
}

public class Glyph : FrameworkElement
{
    static readonly Dictionary<string, string> Paths = new() {
        ["save"]="M4 3H16L21 8V19Q21 21 19 21H5Q3 21 3 19V4Q3 3 4 3 M8 3V9H15V3 M7 21V14H17V21",
        ["file"]="M3 7V5Q3 4 4 4H10L12 7H20Q21 7 21 8V10 M3 9H21Q22 9 21.6 11L20 18Q19.8 20 18 20H5Q3 20 3 18Z",
        ["music"]="M9 17V5L20 3V15M9 9L20 7 M9 17A3.4 2.9 0 1 1 2.2 17A3.4 2.9 0 1 1 9 17 M20 15A3.4 2.9 0 1 1 13.2 15A3.4 2.9 0 1 1 20 15",
        ["keys"]="M4 5H20Q22 5 22 7V17Q22 19 20 19H4Q2 19 2 17V7Q2 5 4 5 M6 9H6.1M10 9H10.1M14 9H14.1M18 9H18.1M6 12H6.1M10 12H10.1M14 12H14.1M18 12H18.1M8 15H16",
        ["export"]="M12 15V3M7 8L12 3L17 8M4 14V19Q4 21 6 21H18Q20 21 20 19V14",
        ["play"]="!M6 3L21 12L6 21Z",
        ["pause"]="!M5 4H10V20H5Z M14 4H19V20H14Z",
        ["prev"]="M5 5V19M19 5L9 12L19 19Z",
        ["next"]="M19 5V19M5 5L15 12L5 19Z",
        ["back"]="M12 6L4 12L12 18ZM21 6L13 12L21 18Z",
        ["forward"]="M3 6L11 12L3 18Z M12 6L20 12L12 18Z",
        ["down"]="M6 9L12 15L18 9",
        ["up"]="M6 15L12 9L18 15",
        ["in"]="M13 3H6V21H13M10 12H21",
        ["out"]="M11 3H18V21H11M3 12H14",
        ["full"]="M4 10V4H10M14 4H20V10M20 14V20H14M10 20H4V14",
        ["fit"]="M3 5V19M21 5V19M6 12H18M9 9L6 12L9 15M15 9L18 12L15 15",
        ["sound"]="M3 9H7L12 5V19L7 15H3ZM16 9Q19 12 16 15M19 6Q25 12 19 18",
        ["mute"]="M3 9H7L12 5V19L7 15H3ZM16 10L21 15M21 10L16 15",
        ["list"]="M4 5H8V9H4Z M4 15H8V19H4Z M12 7H21M12 17H21",
        ["zoomIn"]="M4 12H20M12 4V20", ["zoomOut"]="M4 12H20",
        ["wave"]="M2 10V14M6 6V18M10 3V21M14 8V16M18 5V19M22 10V14",
        ["spectrum"]="M3 5H21M3 10H12M16 10H20M3 15H7M11 15H21M3 20H21",
        ["undo"]="M9 5L3 11L9 17M3 11H14Q21 11 21 19",
        ["redo"]="M15 5L21 11L15 17M21 11H10Q3 11 3 19",
        ["close"]="M5 5L19 19M19 5L5 19",["max"]="M4 4H20V20H4Z",["min"]="M4 12H20",
        ["restore"]="M8 7V4H20V16H17 M4 8H16V20H4Z",
        ["delete"]="M3 6H21M9 6V3H15V6M5 6L6 21H18L19 6M10 10V17M14 10V17",
        ["preview"]="M6 4H3V20H6M18 4H21V20H18 M9 7L16 12L9 17Z",
        ["tick"]="M4 12L10 18L20 6",
        ["film"]="M4 4H20V20H4Z M4 8H20 M4 16H20 M9 4V8M15 4V8M9 16V20M15 16V20",
        ["mix"]="M3 7H7M11 7H21M3 17H13M17 17H21M11 7A2 2 0 1 1 7 7A2 2 0 1 1 11 7M17 17A2 2 0 1 1 13 17A2 2 0 1 1 17 17"
    };
    public Brush? Ink {get; set;}
    string symbol="";
    public string NameId { get=>symbol; set {symbol=value; InvalidateVisual();} }
    protected override void OnRender(DrawingContext dc)
    {
        if (!Paths.TryGetValue(symbol,out var path)) return;
        var brush=Ink ?? TextBlock.GetForeground(this);
        dc.PushTransform(new ScaleTransform(ActualWidth/24,ActualHeight/24));
        bool fill=path.StartsWith('!');
        dc.DrawGeometry(fill?brush:null,fill ? null : new Pen(brush,1.85) {StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round},Geometry.Parse(path.TrimStart('!')));
        dc.Pop();
    }
}

public class Tool : Button
{
    readonly StackPanel body=new() {Orientation=Orientation.Horizontal};
    readonly Glyph icon=new() {Width=18,Height=18};
    readonly TextBlock label=new() {VerticalAlignment=VerticalAlignment.Center};
    readonly TextBlock key=new() {FontSize=11,FontWeight=FontWeights.SemiBold,HorizontalAlignment=HorizontalAlignment.Center};
    readonly Border cap;
    public Tool()
    {
        Content=body;
        cap=new Border { Child=key,CornerRadius=new(4),BorderThickness=new(1),BorderBrush=new SolidColorBrush(Color.FromRgb(76,84,97)),MinWidth=19,Padding=new(3,0,3,1),VerticalAlignment=VerticalAlignment.Center,Margin=new(9,0,0,0) };
        body.Children.Add(icon);body.Children.Add(label);body.Children.Add(cap);
        LayoutParts();
    }
    public string Symbol { get=>icon.NameId;set {icon.NameId=value;LayoutParts();} }
    public double Size {get=>icon.Width;set {icon.Height=icon.Width=value;} }
    public string Label {get=>label.Text;set {label.Text=value;LayoutParts();} }
    public string Shortcut {get=>key.Text;set {key.Text=value;LayoutParts();} }
    public bool IconOnly
    {
        get=>label.Visibility==Visibility.Collapsed;
        set=>label.Visibility=value?Visibility.Collapsed:Visibility.Visible;
    }
    void LayoutParts()
    {
        icon.Visibility=Symbol==""?Visibility.Collapsed:Visibility.Visible;
        label.Margin=new Thickness(Label!=""&&Symbol!=""?7:0,0,0,0);
        cap.Visibility=Shortcut==""?Visibility.Collapsed:Visibility.Visible;
        AutomationProperties.SetName(this,Label=="" ? Symbol:Label);
    }
}
