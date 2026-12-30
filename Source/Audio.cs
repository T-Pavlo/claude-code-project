using System;
using System.Collections.Generic;
using System.IO;
using System.Diagnostics;
using System.Text;
using System.Linq;
using NAudio.Wave;
using NAudio.CoreAudioApi;

namespace Prompter {
    public class Endpoint {
        public string Id,Name;
        public override string ToString(){return Name;}
        public static List<Endpoint> List(bool loop){
            var result=new List<Endpoint>{new Endpoint{Id="",Name=loop?"Авто · мультимедиа и связь":"По умолчанию в Windows"}};
            if(loop)result.Add(new Endpoint{Id="*",Name="Все выходы Windows"});
            try{
                using(var en=new MMDeviceEnumerator())
                    foreach(var d in en.EnumerateAudioEndPoints(loop?DataFlow.Render:DataFlow.Capture,DeviceState.Active))
                        using(d) result.Add(new Endpoint{Id=d.ID,Name=d.FriendlyName});
            }catch(Exception){}
            return result;
        }
        public static List<Endpoint> Resolve(string id){
            if(id=="*")return List(true).Skip(2).ToList();
            var list=new List<Endpoint>();
            using(var en=new MMDeviceEnumerator()){
                if(!String.IsNullOrEmpty(id)){
                    using(var d=en.GetDevice(id))list.Add(new Endpoint{Id=d.ID,Name=d.FriendlyName});
                }else foreach(var role in new[]{Role.Multimedia,Role.Communications,Role.Console}){
                    try{
                        using(var d=en.GetDefaultAudioEndpoint(DataFlow.Render,role)){
                            if(!list.Any(x=>x.Id==d.ID))list.Add(new Endpoint{Id=d.ID,Name=d.FriendlyName});
                        }
                    }catch(System.Runtime.InteropServices.COMException){}
                }
            }
            return list;
        }
    }

    // Render and communications endpoints may point to physically different devices.
    public sealed class SystemInputs:IDisposable {
        readonly Dictionary<string,AudioFeed> feeds=new Dictionary<string,AudioFeed>();
        readonly Dictionary<string,string> names=new Dictionary<string,string>();
        readonly Options options;
        readonly Action<byte[],string> deliver;
        readonly Action<string> warn;
        readonly Stopwatch scan=Stopwatch.StartNew();
        readonly Stopwatch heard=Stopwatch.StartNew();
        public string Live="";
        public int Count {get{return feeds.Count;}}
        public bool UsingSilero {get{return feeds.Values.All(f=>f.UsingSilero);}}
        public bool Silent {get{return heard.ElapsedMilliseconds>6500;}}
        public string Devices {get{return String.Join("\n",names.Values);}}
        public SystemInputs(Options cfg,Action<byte[],string> receive,Action<string> error){
            options=cfg.Copy();deliver=receive;warn=error;
            Refresh();
            if(feeds.Count==0)throw new IOException("Выходы Windows недоступны. Выберите другое устройство в списке.");
        }
        void Refresh(){
            var targets=Endpoint.Resolve(options.LoopId);
            foreach(var key in feeds.Keys.ToArray()){
                if(!targets.Any(t=>t.Id==key)||feeds[key].Failed){
                    feeds[key].Dispose();feeds.Remove(key);names.Remove(key);
                }
            }
            var failed=new List<string>();
            foreach(var target in targets){
                if(feeds.ContainsKey(target.Id))continue;
                try{
                    var config=options.Copy();config.LoopId=target.Id;
                    var room=target.Name;
                    feeds.Add(target.Id,new AudioFeed(true,config,b=>deliver(b,room),s=>{}));
                    names.Add(target.Id,room);
                }catch{failed.Add(target.Name);}
            }
            if(failed.Count>0&&feeds.Count>0&&scan.ElapsedMilliseconds<2500)
                warn("Недоступен выход «"+failed[0]+"». Проверьте настройки Windows или выберите другой выход.");
            scan.Restart();
        }
        public double Poll(){
            if(scan.ElapsedMilliseconds>=3000){
                try{Refresh();}catch{scan.Restart();}
            }
            double best=0;
            foreach(var pair in feeds){
                double level=pair.Value.Poll();
                if(level>best){
                    best=level;
                    if(level>.04){heard.Restart();Live=names[pair.Key];}
                }
            }
            return best;
        }
        public void Flush(){foreach(var f in feeds.Values)f.Flush();}
        public void Dispose(){foreach(var f in feeds.Values)f.Dispose();feeds.Clear();names.Clear();}
    }

    // A rolling pre-buffer preserves consonants before the first loud vowel.
    // Use 20 ms windows at 16 kHz so the timing does not depend on the driver.
    public class Segmenter:IDisposable {
        const int Frame=320;
        readonly short[] pre=new short[16*Frame],frame=new short[Frame];
        readonly List<short> samples=new List<short>(220000);
        readonly int pause;
        readonly bool adaptive,denoise,light;
        SpeechGate gate;
        public bool UsingSilero {get{return gate!=null;}}
        public int IdleLimit {get{return 20*Math.Max(1,FramesToEnd()-quiet);}}
        int FramesToEnd(){
            if(!adaptive)return pause;
            // Vosk and cloud Whisper need whole phrases more than an early cut.
            if(light)return Math.Min(pause,voiced<50?42:36);
            return Math.Min(pause,voiced<26?36:voiced<50?28:20);
        }
        double last,hp,floor=1e-5,blockMin=1;
        readonly double[] recent=new double[6];
        int blockSize,blockAt;
        public void Dispose(){if(gate!=null){gate.Dispose();gate=null;}}
        readonly double threshold;
        readonly Action<byte[]> emit;
        int index,available,f,voiced,quiet;
        double power;
        public double Meter;
        public Segmenter(Options cfg,Action<byte[]> onSegment,bool system=false) {
            pause=Math.Max(20,cfg.Gap/20);adaptive=cfg.Adaptive;denoise=cfg.Denoise;light=cfg.Speech!="whisper";
            if(cfg.Silero&&cfg.Speech=="whisper")try{gate=new SpeechGate();}catch{gate=null;}
            threshold=Math.Pow(10,-(system?Math.Min(78,cfg.Sens+19):cfg.Sens)/20.0);emit=onSegment;
        }
        public void Add(double signal) {
            if(Double.IsNaN(signal))signal=0;
            signal=Math.Max(-1,Math.Min(1,signal));
            if(denoise){
                hp=.975*hp+signal-last;last=signal;
                signal=Math.Max(-1,Math.Min(1,hp));
            }
            power+=signal*signal;
            frame[f++]=(short)(signal*32767);
            if(f<Frame)return;
            var rms=Math.Sqrt(power/Frame);
            f=0;power=0;
            Meter=Math.Max(Meter*0.86,Math.Min(1,Math.Max(0,0.24+Math.Log10(Math.Max(1e-9,rms)/threshold)*0.36)));
            // Without a neural detector compare with the quietest moment of the last
            // three seconds. Speech always has short dips, a fan or hum does not.
            blockMin=Math.Min(blockMin,rms);
            if(++blockSize==25){
                blockSize=0;recent[blockAt++%recent.Length]=blockMin;blockMin=1;
                floor=blockAt<recent.Length?1e-5:Math.Min(.02,recent.Min());
            }
            bool speech=rms>=threshold&&(gate!=null||rms>=floor*2.2);
            if(gate!=null){
                try{
                    float prob=gate.Score(frame,rms);
                    speech=rms>=threshold*.3&&prob>=(voiced>0?.24:.46);
                }catch{Dispose();}
            }
            if(speech){
                if(voiced==0){
                    for(int j=0;j<available;j++)samples.Add(pre[(index+pre.Length-available+j)%pre.Length]);
                    available=0;
                }
                voiced++;quiet=0;
            }else if(voiced==0){
                Array.Copy(frame,0,pre,index,Frame);index=(index+Frame)%pre.Length;available=Math.Min(available+Frame,pre.Length);
                return;
            }else quiet++;
            samples.AddRange(frame);
            if(quiet>=FramesToEnd()||samples.Count>=20*16000) Flush();
        }
        public void Flush(){
            if(voiced>=(gate==null?11:6)){
                if(denoise)NoiseFilter.Reduce(samples,quiet*Frame);
                if(f>0)for(int j=0;j<f;j++)samples.Add(frame[j]);
                int size=samples.Count*2;
                using(var ms=new MemoryStream(size+44))
                using(var writer=new BinaryWriter(ms)){
                    writer.Write(Encoding.ASCII.GetBytes("RIFF"));writer.Write(size+36);
                    writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));writer.Write(16);writer.Write((short)1);writer.Write((short)1);
                    writer.Write(16000);writer.Write(32000);writer.Write((short)2);writer.Write((short)16);
                    writer.Write(Encoding.ASCII.GetBytes("data"));writer.Write(size);
                    int peak=1;
                    foreach(short s in samples)peak=Math.Max(peak,Math.Abs((int)s));
                    double gain=Math.Max(1.0,Math.Min(90.0,23400.0/peak));
                    foreach(short s in samples)writer.Write((short)(s*gain));
                    emit(ms.ToArray());
                }
            }
            if(gate!=null&&(voiced>0||available>0))try{gate.Reset();}catch{Dispose();}
            samples.Clear();voiced=quiet=f=available=0;power=last=hp=0;
        }
    }

    public class AudioFeed:IDisposable {
        readonly object gate=new object();
        readonly Segmenter split;
        readonly Stopwatch elapsed=Stopwatch.StartNew();
        
        readonly Action<string> report;
        WasapiCapture input;
        MMDevice device;
        volatile bool closed;
        public volatile bool Failed;
        public bool UsingSilero {get{return split.UsingSilero;}}
        int channels,rate,stride,width;
        bool floating;
        double total;
        int phase,count;
        internal AudioFeed(WaveFormat format,Options cfg,Action<byte[]> onSegment){
            split=new Segmenter(cfg,onSegment);SetFormat(format);
        }
        void SetFormat(WaveFormat source){
            var fmt=source.AsStandardWaveFormat();
            channels=fmt.Channels;rate=fmt.SampleRate;stride=fmt.BlockAlign;width=fmt.BitsPerSample/8;
            floating=fmt.Encoding==WaveFormatEncoding.IeeeFloat;
            if((!floating&&fmt.Encoding!=WaveFormatEncoding.Pcm)||width<2||width>4||channels<1||rate<8000||
                (floating&&width!=4)||stride!=channels*width)
                throw new NotSupportedException("Выберите устройство с форматом PCM 16 или 24 бита.");
        }
        public AudioFeed(bool loop,Options cfg,Action<byte[]> onSegment,Action<string> error){
            split=new Segmenter(cfg,onSegment,loop);report=error;
            try{
                var id=loop?cfg.LoopId:cfg.MicId;
                using(var en=new MMDeviceEnumerator())
                    device=String.IsNullOrEmpty(id)?en.GetDefaultAudioEndpoint(loop?DataFlow.Render:DataFlow.Capture,Role.Multimedia):en.GetDevice(id);
                input=loop?(WasapiCapture)new WasapiLoopbackCapture(device):new WasapiCapture(device);
                SetFormat(input.WaveFormat);
                input.DataAvailable+=Read;
                input.RecordingStopped+=(s,e)=>{if(!closed){Failed=true;report("Устройство отключено. Проверьте настройки звука.");}};
                input.StartRecording();
            }catch{Dispose();throw;}
        }
        internal void Read(object sender,WaveInEventArgs args){
            lock(gate){
                if(closed)return;
                elapsed.Restart();
                var b=args.Buffer;
                for(int i=0;i+stride<=args.BytesRecorded;i+=stride){
                    double sum=0;
                    for(int c=0;c<channels;c++){
                        int j=i+c*width;
                        sum+=floating?BitConverter.ToSingle(b,j):width==2?BitConverter.ToInt16(b,j)/32768.0:
                            width==3?((b[j]<<8)|(b[j+1]<<16)|(b[j+2]<<24))/2147483648.0:BitConverter.ToInt32(b,j)/2147483648.0;
                    }
                    total+=sum/channels;count++;phase+=16000;
                    if(phase>=rate){
                        var x=total/count;
                        do{split.Add(x);phase-=rate;}while(phase>=rate);
                        count=0;total=0;
                    }
                }
            }
        }
        public double Poll(){
            // WASAPI loopback can stop producing packets during silence.
            lock(gate){
                if(elapsed.ElapsedMilliseconds>=Math.Max(160,split.IdleLimit)){split.Flush();split.Meter=0;}
                return elapsed.ElapsedMilliseconds>240?0:split.Meter;
            }
        }
        public void Flush(){lock(gate)split.Flush();}
        public void Dispose(){
            lock(gate){if(closed)return;closed=true;split.Flush();split.Dispose();}
            if(input!=null){input.DataAvailable-=Read;try{input.StopRecording();}catch{}try{input.Dispose();}catch{}}
            if(device!=null)device.Dispose();
        }
    }
}
