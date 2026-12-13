"""Render the optional, original practice clip with moderngl and numpy."""
import moderngl as gl, subprocess as sp, numpy as np, wave, sys
ctx = gl.create_standalone_context()
width,height,fps,duration = 1920,800,30,24
buf=ctx.simple_framebuffer((width,height))
buf.use()
prg=ctx.program(vertex_shader="""#version 330
void main(){gl_Position=vec4((gl_VertexID==1)?3.:-1.,(gl_VertexID==2)?3.:-1.,0.,1.);}
""",fragment_shader="""#version 330
uniform float t;
out vec4 color;
float hash(vec2 p){
    vec3 a=fract(vec3(p.xyx)*vec3(.1031,.1030,.0973));
    a+=dot(a,a.yzx+33.33);
    return fract((a.x+a.y)*a.z);
}
float n(vec2 p) {
    vec2 i=floor(p),u=fract(p); u=u*u*(3.-2.*u);
    return mix(mix(hash(i),hash(i+vec2(1,0)),u.x),mix(hash(i+vec2(0,1)),hash(i+1.),u.x),u.y);
}
float fbm(vec2 p) {
    float r=0.,a=.5;
    for(int i=0;i<8;i++){r+=a*n(p); p=mat2(1.6,-1.2,1.2,1.6)*p+7.7;a*=.51;}
    return r;
}
float wave(vec2 p){
    float f=0.,a=.49;
    for(int i=0;i<6;i++){
      p+=.022*sin(p.yx*4.+t*.48);
      f+=a*sin(6.*n(p+float(i)*3.+t*.26)+sin(2.*p.y+t*.69));
      p=mat2(1.95,.45,-.33,2.13)*p;
      a*=.56;
    }
    return f;
}
void main(){
    vec2 p=(vec2(gl_FragCoord.x,800.-gl_FragCoord.y)-vec2(960,315))/800.;
    p*=1.03-.004*t;
    float x=p.x,y=p.y; vec2 sun=vec2(.225-.005*t,.118+.035*cos(.15*t));
    float d=length(p-sun);
    vec3 fire=vec3(1.,.49,.215);
    vec3 col=mix(vec3(1.,.43,.265),vec3(.08,.18,.32),smoothstep(.04,.63,y+.118*abs(x-sun.x)));
    float cl=fbm(vec2(1.7*x+t*.014,10.*y+fbm(1.9*p)*1.5));
    col+=smoothstep(.42,.68,cl)*vec3(.28,.105,.06)*smoothstep(.0,.3,y);
    col*=1.-.38*smoothstep(.57,.79,cl);
    col+=vec3(.33,.28,.16)*exp(-2.9*d)+vec3(.42,.24,.11)*exp(-7.*d);
    col=mix(col,vec3(1.,.99,.8),1.-smoothstep(.108,.11,d));
    col+=vec3(1.,.46,.13)*exp(-abs(d-.108)*65.)*.22;
    for(int i=0;i<7;i++){
        float j=float(i);
        float xx=x+t*(.002+.00075*j);
        float q=abs(xx-.10);
        float h=fbm(vec2(xx*(1.5+.23*j)+21.*j,7.014*j));
        float edge=(h-.37)*(.14+.31*q)+.03+.31*pow(q,1.33)-.053*j+.028*sin(j*1.7+xx*3.);
        float depth=.003*j;
        vec3 ridge=mix(vec3(.735,.349,.335),vec3(.023,.08,.14),j/6.);
        ridge+=vec3(.27,.103,.044)*exp(-pow((x-sun.x)*2.,2.)*.7);
        ridge+=vec3(.16,.115,.11)*exp(-max(0.,y+depth)*12.)*(1.-j/7.);
        ridge+=vec3(.125,.026,.008)*(fbm(vec2(16.*xx-4.*y,y*7.))-.45);
        col=mix(col,ridge,smoothstep(-.001,.001,edge-y)*smoothstep(-.001,.001,y+depth));
    }
    if(y<0.){
       float z=-y;
       float f=wave(vec2(x*.56,1.)*7./(.095+z)+vec2(t*.42,t*.25));
       float s=wave(vec2(x*.34,1.)*14./(.12+z)-t*.22);
       float u=x-sun.x+.14*f+.03*s;
       float a=.045+z*.245;
       float glint=exp(-pow(abs(u)/a,1.8))*smoothstep(-.15,.65,f+s*.5+.36);
       vec3 ocean=mix(vec3(.92,.42,.29),vec3(.036,.135,.203),smoothstep(-.01,.36,z+.13*abs(x)+.052*f));
       ocean+=vec3(.111,.103,.121)*(f*.65+s*.35);
       ocean+=vec3(.51,.145,.055)*exp(-u*u*5.)*(1.-z*1.7);
       ocean+=vec3(1.,.88,.48)*glint*(1.-z*1.5);
       ocean+=vec3(1.,.76,.38)*smoothstep(.54,.78,s+f)*exp(-abs(u)*6.);
       col=mix(ocean,col,smoothstep(.008,.0,z)*smoothstep(.34,.78,abs(x)));
       for(int i=0;i<3;i++){
        float j=float(i);
        float xx=x+.018*t+j*3.;
        float edge=fbm(vec2(xx*4.,j+5.))*.17+abs(x+.1)*.2-.127-.09*j-.082;
        float b=abs(x-.15)+.04*f;
        col=mix(col,mix(vec3(.21,.163,.22),vec3(.015,.05,.105),j*.5)+vec3(.27,.09,.04)*exp(-3.*b),smoothstep(-.001,.001,edge-y)*smoothstep(.003,-.002,z-.011-.021*j+.003*f)*smoothstep(.32,1.,b));
       }
    }
    for(int i=0;i<12;i++){
       float j=float(i);
       vec2 center=vec2(-.77+t*.062-.038*j,.239+.061*sin(j*6.8+t*.4)+.04*sin(4.*j+t*.19));
       vec2 q=(p-center)/(.006+.008*hash(vec2(j,7)));
       float g=abs(q.x);
       float wing=.46*sin(4.*t+1.63*j)*g+.22*sin(g*3.);
       float k=length(vec2(max(0.,g-.94),q.y-wing));
       col=mix(col,vec3(.071,.055,.09),1.-smoothstep(.018,.159-.093*min(1.,g),k));
    }
    col*=1.-.185*dot(p,p);
    col+=(hash(gl_FragCoord.xy+t)-.5)*.026;
    color=vec4(col,1.);
}
""".replace('pow((x-sun.x)*2.,2.)','pow(abs(x-sun.x)*2.,2.)'))
vao=ctx.vertex_array(prg,[])
def frame(i):
    prg['t'].value=i/fps
    vao.render(vertices=3)
    return buf.read(components=3)
args=['ffmpeg','-hide_banner','-loglevel','error','-y','-f','rawvideo','-s',f'{width}x{height}','-pix_fmt','rgb24','-framerate',str(fps),'-i','-']
if 'test' in sys.argv:
    sp.run(args+['-frames:v','1','-vf','scale=1080:-2','.build/view.png'],input=frame(237),check=True)
    quit()
rate=48000
mix=np.zeros(rate*duration)
rng=np.random.default_rng(53)
for i in range(48):
    t=np.arange(rate*4)/rate
    for note in [[45,52,59,60,64,67,71,64],[41,48,57,60,64,69,72,67],[36,43,52,55,62,64,67,74],[43,50,55,59,62,67,69,62]][i//8%4][i%8:i%8+1]+([33+i//8%3*2] if i%8==0 else []):
        f=440*2**((note-69)/12)
        voice=sum(a*np.sin(2*np.pi*f*h*t+0.3*np.sin(3*t)) for h,a in [(1,1.),(1.001,.55),(2,.32),(2.996,.13),(4,.04)])
        voice*=np.exp(-t*(.77 if note<45 else 1.6))*(1-np.exp(-t*35))*(.5+.48*rng.random())
        for delay,weight in [(0,1.),(.375,.36),(.75,.2)]:
            start=int((i*.5+delay)*rate)
            if start<len(mix):
                chunk=mix[start:start+len(t)]
                chunk+=weight*voice[:len(chunk)]
mix*=np.clip(np.arange(len(mix))[::-1]/rate/2,0,1)
with wave.open('.build/tides.wav','w') as out:
    out.setparams((1,2,rate,len(mix),'NONE',''))
    out.writeframes(np.int16(mix*21111/max(abs(mix))).tobytes())
with sp.Popen(args+['-i','.build/tides.wav','-pix_fmt','yuv420p','-c:v','libx264','-threads','6','-crf','18','-g','30','-c:a','aac','-b:a','192k','Tides.mp4'],stdin=sp.PIPE) as proc:
    for i in range(fps*duration):
        proc.stdin.write(frame(i))
    proc.stdin.close()
    if proc.wait(): raise RuntimeError('Encoding failed')
