using static Framecut.Clock;
namespace Framecut;

public static class Export
{
    public static List<string> Arguments(Project project, EncodingOptions settings, string output)
    {
        var sequence = project.Sequence;
        if (sequence.Any(c => c.Start < 0 || c.End > project.Video.Duration + .0005 || c.Length <= 0))
            throw new ArgumentException("片段时间超出视频范围。");
        List<string> args = ["-hide_banner","-loglevel","error","-nostdin","-n","-progress","pipe:1","-filter_complex_threads","4"];
        var graph = new List<string>();
        var audio = project.Sound;
        var input = 0;
        int AddInput(string path,double start,double duration,bool onlyAudio)
        {
            args.AddRange(["-threads",sequence.Length > 3 ? "2" : "0","-ss",F(start),"-t",F(duration)]);
            if (onlyAudio) args.Add("-vn");
            args.AddRange(["-i",path]);
            return input++;
        }
        string Samples(int index, double duration, double gain)
        {
            var source = index < 0 ? "anullsrc=r=48000:cl=stereo," : $"[{index}:a:0]";
            return $"{source}aresample=48000:async=1:first_pts=0,aformat=sample_fmts=fltp:channel_layouts=stereo,apad,atrim=duration={F(duration)},asetpts=PTS-STARTPTS,volume={F(gain)}";
        }
        var labels = "";
        for (int i=0; i<sequence.Length; ++i)
        {
            var cut=sequence[i];
            var vid=AddInput(project.Video.Path,cut.Start,cut.Length,false);
            graph.Add($"[{vid}:{project.Video.Stream}]trim=duration={F(cut.Length)},setpts=PTS-STARTPTS[v{i}]");
            labels += $"[v{i}]";
            if (project.UseOriginal)
                graph.Add(Samples(vid,cut.Length,project.OriginalGain)+$"[o{i}]");
            if (audio is { Continuous:false })
            {
                var ext=cut.Start >= audio.Track.Duration ? -1 : AddInput(audio.Track.Path,cut.Start,cut.Length,true);
                graph.Add(Samples(ext,cut.Length,audio.Gain)+$"[e{i}]");
            }
            if (project.UseOriginal) labels+=$"[o{i}]";
            if (audio is { Continuous:false }) labels+=$"[e{i}]";
        }
        bool original=project.UseOriginal, split=audio is { Continuous:false };
        graph.Add(labels+$"concat=n={sequence.Length}:v=1:a={(original?1:0)+(split?1:0)}[joined]"+(original?"[orig]":"")+(split?"[ext]":""));
        if (audio is { Continuous:true })
        {
            var ext=AddInput(audio.Track.Path,0,project.Duration,true);
            graph.Add(Samples(ext,project.Duration,audio.Gain)+"[ext]");
        }
        string aout=original ? "[orig]" : "[ext]";
        if (audio != null && original)
        {
            graph.Add("[orig][ext]amix=inputs=2:duration=first:normalize=0,alimiter=limit=0.98:level=0:latency=1[mix]");
            aout="[mix]";
        }
        var scale=settings.Height == 0 ? "scale=trunc(iw/2)*2:trunc(ih/2)*2" :
            $"scale=-2:{settings.Height}:flags=lanczos";
        graph.Add("[joined]"+scale+(settings.Fps > 0 ? $",fps={settings.Fps}" : "")+$",format={settings.PixelFormat}[video]");
        args.AddRange(["-filter_complex",string.Join(";",graph),"-map","[video]"]);
        if (project.HasAudio) args.AddRange(["-map",aout,"-c:a","aac","-b:a",$"{settings.AudioKbps}k"]);
        settings.AddVideoArguments(args);
        args.AddRange(["-t",F(project.Duration),"-movflags","+faststart",output]);
        return args;
    }

    public static async Task Render(Project project,EncodingOptions settings,string destination,
        IProgress<double> progress,CancellationToken token)
    {
        var full=Path.GetFullPath(destination);
        if (new[]{project.Video.Path,project.Sound?.Track.Path}.Any(s=>s!=null &&
            string.Equals(Path.GetFullPath(s),full,StringComparison.OrdinalIgnoreCase)))
            throw new IOException("不能覆盖源素材，请选择其他文件名。");
        string temp=Path.Combine(Path.GetDirectoryName(full)!, $".framecut-{Guid.NewGuid():N}.partial.mp4");
        try
        {
            await Engine.Run("ffmpeg",Arguments(project,settings,temp),async stream =>
            {
                using var reader=new StreamReader(stream);
                while(await reader.ReadLineAsync(token) is {} line)
                    if (line.StartsWith("out_time_us=") && long.TryParse(line[12..],out long us))
                        progress.Report(Math.Clamp(us / (project.Duration*1e6),0,0.999));
            },token);
            token.ThrowIfCancellationRequested();
            File.Move(temp,full,true);
            progress.Report(1);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
