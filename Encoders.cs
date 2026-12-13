namespace Framecut;

public enum VideoEncoder { Nvenc, QuickSync, Software }
public enum VideoFormat { H264, Hevc, Av1 }
public enum EncodingSpeed { Fastest, Fast, Balanced, Quality }

public record EncodingOptions(VideoFormat Codec=VideoFormat.H264, int Bitrate=0, int Quality=19,
    EncodingSpeed Speed=EncodingSpeed.Fast, int Height=0, int Fps=0, int AudioKbps=192,
    VideoEncoder Encoder=VideoEncoder.Software)
{
    public string EncoderId => (Encoder,Codec) switch
    {
        (VideoEncoder.Software,VideoFormat.H264) => "libx264",
        (VideoEncoder.Software,VideoFormat.Hevc) => "libx265",
        (VideoEncoder.Nvenc,VideoFormat.H264) => "h264_nvenc",
        (VideoEncoder.Nvenc,VideoFormat.Hevc) => "hevc_nvenc",
        (VideoEncoder.Nvenc,VideoFormat.Av1) => "av1_nvenc",
        (VideoEncoder.QuickSync,VideoFormat.H264) => "h264_qsv",
        (VideoEncoder.QuickSync,VideoFormat.Hevc) => "hevc_qsv",
        (VideoEncoder.QuickSync,VideoFormat.Av1) => "av1_qsv",
        _ => throw new NotSupportedException("所选编码器不支持这种视频格式。")
    };
    public string PixelFormat => Encoder==VideoEncoder.Software?"yuv420p":"nv12";
    public string QualityMode => Encoder switch
    {
        VideoEncoder.Nvenc => "CQ",
        VideoEncoder.QuickSync => "ICQ",
        _ => "CRF"
    };
    public int MaxQuality => Encoder==VideoEncoder.Nvenc && Codec==VideoFormat.Av1 ? 63 : 51;
    public string SpeedName => Encoder==VideoEncoder.Nvenc
        ? Speed switch { EncodingSpeed.Fastest=>"p1", EncodingSpeed.Fast=>"p4", EncodingSpeed.Balanced=>"p5", _=>"p7" }
        : Speed switch { EncodingSpeed.Fastest=>"veryfast", EncodingSpeed.Fast=>"fast", EncodingSpeed.Balanced=>"medium", _=>"slow" };

    // Probes and actual exports must use the same encoder options.
    internal void AddVideoArguments(List<string> args)
    {
        if(Bitrate==0 && (Quality<1 || Quality>MaxQuality) || Bitrate!=0 && Bitrate is <50 or >500000)
            throw new ArgumentOutOfRangeException(nameof(Quality),"请检查画质或码率。");
        args.AddRange(["-c:v",EncoderId,"-preset",SpeedName]);
        if(Codec==VideoFormat.Hevc)args.AddRange(["-tag:v","hvc1"]);
        if(Codec==VideoFormat.Av1)args.AddRange(["-tag:v","av01"]);
        if(Encoder==VideoEncoder.Software)
        {
            args.AddRange(["-threads","8"]);
            if(Codec==VideoFormat.Hevc)args.AddRange(["-x265-params","log-level=error:pools=6"]);
        }
        if(Encoder==VideoEncoder.Nvenc)args.AddRange(["-rc","vbr"]);
        if(Bitrate>0)
        {
            args.AddRange(["-b:v",$"{Bitrate}k"]);
            return;
        }
        var value=Quality.ToString(InvariantCulture);
        switch(Encoder)
        {
            case VideoEncoder.Nvenc: args.AddRange(["-cq",value,"-b:v","0"]);break;
            case VideoEncoder.QuickSync: args.AddRange(["-global_quality",value]);break;
            default: args.AddRange(["-crf",value]);break;
        }
    }
}

internal sealed class EncoderSupport
{
    // FFmpeg can list a backend even when this particular GPU or driver cannot use it.
    // One probe per format per session, serialized on each device.
    static readonly Lazy<Task<EncoderSupport>> detection=new(()=>Task.Run(Detect));
    public static Task<EncoderSupport> Current => detection.Value;
    internal static readonly VideoFormat[] Formats=Enum.GetValues<VideoFormat>();
    readonly HashSet<(VideoEncoder,VideoFormat)> supported;

    internal EncoderSupport(IEnumerable<(VideoEncoder,VideoFormat)> hardware)
    {
        supported=new(hardware){(VideoEncoder.Software,VideoFormat.H264),(VideoEncoder.Software,VideoFormat.Hevc)};
    }
    public bool Has(VideoEncoder encoder,VideoFormat codec)=>supported.Contains((encoder,codec));
    public bool Has(VideoEncoder encoder)=>Formats.Any(codec=>Has(encoder,codec));
    public VideoEncoder Preferred=>Enum.GetValues<VideoEncoder>().First(e=>Has(e,VideoFormat.H264));

    static async Task<EncoderSupport> Detect()
    {
        var devices=await Task.WhenAll(Probe(VideoEncoder.Nvenc),Probe(VideoEncoder.QuickSync));
        return new(devices.SelectMany(device=>device));
    }
    static async Task<List<(VideoEncoder,VideoFormat)>> Probe(VideoEncoder encoder)
    {
        List<(VideoEncoder,VideoFormat)> found=[];
        foreach(var format in Formats)
        {
            var settings=new EncodingOptions(Codec:format,Encoder:encoder);
            List<string> args=["-hide_banner","-nostdin","-v","error","-f","lavfi","-i",
                $"color=s=1280x720:r=30,format={settings.PixelFormat}","-frames:v","2"];
            settings.AddVideoArguments(args);
            args.AddRange(["-f","null","-"]);
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                await Engine.Run("ffmpeg",args,stream=>stream.CopyToAsync(Stream.Null,timeout.Token),timeout.Token);
                found.Add((encoder,format));
            }
            catch(OperationCanceledException){break;}
            catch(Exception error) when(error is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
            { /* Keep other codecs and the software encoder available. */ }
        }
        return found;
    }
}
