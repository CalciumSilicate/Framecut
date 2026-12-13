namespace Framecut;

// RMS and sample peak are linear amplitudes. Keep the power for time averaging,
// since a single brief peak must not fill an entire zoomed-out column.
public readonly record struct AudioLevel(double Power,double Peak)
{
    public double Rms=>Math.Sqrt(Power);
    public static AudioLevel operator +(AudioLevel a,AudioLevel b)=>
        new(a.Power+b.Power,Math.Max(a.Peak,b.Peak));
}

// Stereo envelope and optional mono frequency display share one bounded, streaming decode.
public sealed class Spectrum
{
    const int Rate=16000, N=256;
    public const int Bands=32;
    public readonly double Duration;
    readonly int count;
    readonly byte[] levels;
    readonly int samplesPerBucket;
    readonly float[] power,peak;
    readonly int[] histogram=new int[97];
    public double ReferenceRms {get;private set;}=.2;
    static readonly float[] Window=Enumerable.Range(0,N).Select(i=>(float)(.5-.5*Math.Cos(Math.Tau*i/N))).ToArray();
    static readonly int[] Row=Enumerable.Range(0,N/2+1).Select(i=>
        Math.Min(Bands-1,(int)(Math.Log2(Math.Max(i,1))*Bands/7))).ToArray();
    static readonly (float C,float S)[] Twiddle=Enumerable.Range(0,N/2)
        .Select(i=>((float)Math.Cos(-Math.Tau*i/N),(float)Math.Sin(-Math.Tau*i/N))).ToArray();

    Spectrum(double duration)
    {
        Duration=duration;
        count=(int)Math.Clamp(Math.Ceiling(duration*Rate/N),1,120000);
        levels=new byte[Bands*count];
        samplesPerBucket=N*Math.Max(1,(int)Math.Ceiling(duration*Rate/N/600000));
        power=new float[Math.Max(1,(int)Math.Ceiling(duration*Rate/samplesPerBucket))];
        peak=new float[power.Length];
    }
    public static Task<Spectrum> Analyze(Media media,CancellationToken token,
        IProgress<(Spectrum Audio,double Progress)>? partial=null) => Task.Run(async ()=>
    {
        var spec=new Spectrum(media.Duration);
        await Engine.Run("ffmpeg",["-v","error","-nostdin","-i",media.Path,"-map","0:a:0","-vn","-ac","2","-af",
            "aresample=16000:async=1:first_pts=0","-ar","16000","-f","s16le","pipe:1"], async stream =>
        {
            var buf=new byte[32768];
            long samples=0;
            var data=new float[N*2];
            long lastUpdate=Environment.TickCount64;
            long energy=0;
            int maxSample=0,frames=0;
            void StoreBucket()
            {
                int at=(int)((samples-1)/spec.samplesPerBucket);
                if(at<spec.power.Length)
                {
                    var p=energy/(2.0*frames*32768*32768);
                    spec.power[at]=(float)p;
                    spec.peak[at]=maxSample/32768f;
                    if(p>1e-8)spec.histogram[(int)Math.Clamp(-10*Math.Log10(p),0,96)]++;
                }
                frames=0;maxSample=0;energy=0;
            }
            while(true)
            {
                int read=await stream.ReadAtLeastAsync(buf,buf.Length,false,token);
                if (read==0) break;
                for(int i=0;i<read;i+=N*4)
                {
                    int b=(int)Math.Min(spec.count-1, samples*spec.count/(Rate*spec.Duration));
                    int length=Math.Min(N,(read-i)/4);
                    for(int j=0;j<length;j++)
                    {
                        int a=i+j*4;
                        int l=(short)(buf[a]|buf[a+1]<<8),r=(short)(buf[a+2]|buf[a+3]<<8);
                        energy+=(long)l*l+(long)r*r;
                        maxSample=Math.Max(maxSample,Math.Max(Math.Abs(l),Math.Abs(r)));
                        data[j*2]=(l+r)*Window[j]/65536;
                        data[j*2+1]=0;
                    }
                    if(length<N)Array.Clear(data,length*2,(N-length)*2);
                    spec.Transform(data,b);
                    samples+=length;
                    frames+=length;
                    if(frames==spec.samplesPerBucket)StoreBucket();
                }
                if(partial!=null && Environment.TickCount64-lastUpdate>=500)
                {
                    spec.Calibrate();
                    partial.Report((spec,Math.Min(.99,samples/(Rate*spec.Duration))));
                    lastUpdate=Environment.TickCount64;
                }
            }
            if(frames>0)StoreBucket();
            spec.Calibrate();
        },token);
        return spec;
    },token);

    void Transform(float[] v,int bucket)
    {
        for(int i=1,j=0;i<N;i++)
        {
            int bit=N/2;
            for(; (j&bit)!=0;bit>>=1) j^=bit;
            j^=bit;
            if(i<j) (v[2*i],v[2*j])=(v[2*j],v[2*i]);
        }
        for(int size=2;size<=N;size*=2)
        for(int start=0;start<N;start+=size)
        for(int j=0;j<size/2;j++)
        {
            int a=2*(start+j), b=a+size;
            var (c,s)=Twiddle[j*N/size];
            float x=c*v[b]-s*v[b+1],y=s*v[b]+c*v[b+1];
            v[b]=v[a]-x; v[b+1]=v[a+1]-y;
            v[a]+=x; v[a+1]+=y;
        }
        int previous=0,priorLevel=0;
        for(int i=1;i<=N/2;i++)
        {
            float p=v[2*i]*v[2*i]+v[2*i+1]*v[2*i+1];
            byte level=(byte)Math.Clamp(255+32*Math.Log10(p/4096.0+1e-12),0,255);
            int k=bucket*Bands+Row[i];
            levels[k]=Math.Max(levels[k],level);
            // Interpolate the gaps between sparse FFT bins on the logarithmic lower axis.
            for(int row=previous+1;row<Row[i];row++)
            {
                var value=priorLevel+(level-priorLevel)*(row-previous)/(Row[i]-previous);
                int index=bucket*Bands+row;
                levels[index]=Math.Max(levels[index],(byte)value);
            }
            previous=Row[i];priorLevel=level;
        }
    }

    // A robust reference keeps quiet recordings readable and avoids pumping on zoom.
    void Calibrate()
    {
        int remaining=Math.Max(1,(int)Math.Ceiling(histogram.Sum()*.02));
        for(int db=0;db<histogram.Length;db++)
        {
            remaining-=histogram[db];
            if(remaining>0)continue;
            ReferenceRms=Math.Pow(10,-Math.Min(42,db)/20d);
            break;
        }
    }
    public AudioLevel Volume(double start,double end,double gain=1)
    {
        if(start<0 || start>=Duration || gain<=0 || end<=start)return default;
        double first=start*Rate/samplesPerBucket,last=Math.Min(Duration,end)*Rate/samplesPerBucket;
        int lo=(int)first,hi=Math.Min(power.Length,(int)Math.Ceiling(last));
        double sum=0,top=0;
        for(int i=lo;i<hi;i++)
        {
            sum+=power[i]*(Math.Min(i+1,last)-Math.Max(i,first));
            top=Math.Max(top,peak[i]);
        }
        return new(sum/(last-first)*gain*gain,top*gain);
    }
    public void Sample(double start,double end,Span<byte> rows,double gain)
    {
        if(start<0 || start>=Duration || gain<=0) return;
        int offset=(int)(64*Math.Log10(gain));
        int lo=(int)(start*count/Duration),hi=Math.Min(count,Math.Max(lo+1,(int)Math.Ceiling(end*count/Duration)));
        for (int i=lo;i<hi;i++)
        {
            for(int j=0;j<rows.Length;j++) rows[j]=(byte)Math.Max(rows[j],levels[i*Bands+j]+offset);
        }
    }
}
