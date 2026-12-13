using System.Diagnostics;
using System.Text.Json;
using System.Text;

namespace Framecut;

public record Media(string Path, int Width, int Height, double Fps, double Duration, bool Audio, int Stream)
{
    public bool Video => Stream >= 0;
    public string Name => System.IO.Path.GetFileName(Path);
}
public record Cut(double Start, double End)
{
    public double Length => End - Start;
}
public record Sound(Media Track, bool Replace = false, bool Continuous = false, double Gain = 0.8);
public record Project(Media Video, Cut[] Cuts, Sound? Sound, double OriginalGain = 1)
{
    public Cut[] Sequence => Cuts.Length == 0 ? [new(0, Video.Duration)] : Cuts;
    public bool UseOriginal => Video.Audio && Sound?.Replace != true;
    public bool HasAudio => UseOriginal || Sound != null;
    public double Duration => Sequence.Sum(c => c.Length);
    public double SoundPosition(double time, int playingIndex = -1)
    {
        if (Sound?.Continuous != true || Cuts.Length == 0) return time;
        int i = playingIndex >= 0 ? playingIndex : Array.FindIndex(Cuts, c => time >= c.Start && time < c.End);
        return i < 0 ? -1 : Cuts.Take(i).Sum(c => c.Length) + time - Cuts[i].Start;
    }
}

public static class Clock
{
    public static string F(double n) => n.ToString("0.########", InvariantCulture);
    public static string Stamp(double n)
    {
        var t = TimeSpan.FromMilliseconds(Math.Round(Math.Max(0, n) * 1000));
        return $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}.{t.Milliseconds:000}";
    }

    public static double Read(string s)
    {
        double result = 0;
        var parts = s.Trim().Replace('：', ':').Split(':');
        if (parts.Length > 3) return -1;
        foreach (string p in parts)
        {
            if (!double.TryParse(p, System.Globalization.NumberStyles.AllowDecimalPoint, InvariantCulture, out var n)
                || !double.IsFinite(n)) return -1;
            result = result * 60 + n;
        }
        return result;
    }
}

public static class Engine
{
    public static string Bin(string name) => Path.Combine(AppContext.BaseDirectory, "engine", name);
    public static async Task Run(string tool, IEnumerable<string> args, Func<Stream, Task> consume, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(Bin(tool + ".exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException("无法启动 " + tool);
        void Stop()
        {
            try { if (!process.HasExited) process.Kill(true); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) {}
        }
        using var kill = token.Register(Stop);
        var errors = process.StandardError.ReadToEndAsync();
        try
        {
            await consume(process.StandardOutput.BaseStream).ConfigureAwait(false);
            await process.WaitForExitAsync().ConfigureAwait(false);
            var error = (await errors).Trim();
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0) throw new IOException(error.Length == 0 ? tool + " 处理失败" : error[^Math.Min(800,error.Length)..]);
        }
        finally { Stop(); }
    }

    public static async Task<Media> Probe(string path, CancellationToken cancel)
    {
        string json = "";
        await Run("ffprobe", ["-v","error","-show_entries",
            "stream=index,codec_type,width,height,avg_frame_rate,r_frame_rate,duration:stream_disposition=attached_pic:stream_side_data=rotation:format=duration",
            "-of","json",path], async s => json = await new StreamReader(s,Encoding.UTF8).ReadToEndAsync(cancel), cancel);
        using var doc = JsonDocument.Parse(json);
        static string Get(JsonElement el,string key) => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(key,out var v) ? v.ToString() : "";
        static double Num(string value)
        {
            var parts = value.Split('/');
            double.TryParse(parts[0],System.Globalization.NumberStyles.Float,InvariantCulture,out double n);
            if (parts.Length == 2 && double.TryParse(parts[1],out double den)) n = den > 0 ? n/den : 0;
            return double.IsFinite(n) ? n : 0;
        }
        var streams = doc.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        var video = streams.FirstOrDefault(x => Get(x,"codec_type") == "video" &&
            (!x.TryGetProperty("disposition",out var d) || Get(d,"attached_pic") != "1"));
        var audio = streams.FirstOrDefault(x => Get(x,"codec_type") == "audio");
        bool hasVideo = video.ValueKind != JsonValueKind.Undefined;
        var duration = Num(Get(hasVideo ? video : audio, "duration"));
        if (duration <= 0) duration = Num(Get(doc.RootElement.GetProperty("format"),"duration"));
        if (duration <= 0) throw new IOException("读不到素材时长，请换一个完整的本地文件。");
        var fps = Num(Get(video,"avg_frame_rate"));
        if (fps <= 0) fps = Num(Get(video,"r_frame_rate"));
        int w=(int)Num(Get(video,"width")), h=(int)Num(Get(video,"height"));
        if (hasVideo && video.TryGetProperty("side_data_list",out var list)
            && list.EnumerateArray().Any(el => Math.Abs(Num(Get(el,"rotation")))%180 == 90)) (w,h)=(h,w);
        return new(path,w,h,fps > 0 ? fps : 30,duration,audio.ValueKind != JsonValueKind.Undefined,
            hasVideo ? (int)Num(Get(video,"index")) : -1);
    }
}
