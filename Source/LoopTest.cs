using System;
using System.IO;
using System.Threading;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Collections.Concurrent;
using NAudio.Wave;
using NAudio.CoreAudioApi;
namespace Prompter {
    internal static class LoopTest {
        internal static MemoryStream Tone(int frequency) {
            var m=new MemoryStream();
            using(var w=new WaveFileWriter(new NAudio.Utils.IgnoreDisposeStream(m),new WaveFormat(48000,1))){
                for(int i=0;i<48000;i++){
                    double amp=Math.Min(1.0,Math.Min(i,48000-i)/2000.0);
                    w.WriteSample((float)(.007*amp*Math.Sin(2*Math.PI*frequency*i/48000)));
                }
            }
            m.Position=0;return m;
        }
        internal static double Match(byte[] wav,int hz){
            double sin=0,cos=0,total=0;
            for(int p=44;p<wav.Length;p+=2){
                double v=BitConverter.ToInt16(wav,p);
                sin+=v*Math.Sin(Math.PI*hz*(p-44)/16000);
                cos+=v*Math.Cos(Math.PI*hz*(p-44)/16000);
                total+=v*v;
            }
            return Math.Sqrt((sin*sin+cos*cos)/Math.Max(1,total)/((wav.Length-44)/2));
        }
        internal static bool Check(Options cfg,Action<string> status){
                if(cfg.LoopId=="*")cfg.LoopId="";
                var targets=Endpoint.Resolve(cfg.LoopId);var hits=new ConcurrentDictionary<string,double>();
                int hz=700,passed=0;
                using(var output=new MMDeviceEnumerator())
                using(var loop=new SystemInputs(cfg,(b,n)=>hits[n]=Math.Max(hits.ContainsKey(n)?hits[n]:0,Match(b,hz)),status)){
                    foreach(var ep in targets){
                        using(var dev=output.GetDevice(ep.Id)){
                            float existing=0;for(int i=0;i<10;i++){existing=Math.Max(existing,dev.AudioMeterInformation.MasterPeakValue);Thread.Sleep(30);}
                            if(existing>.0003){
                                double level=0;
                                for(int i=0;i<20;i++){level=Math.Max(level,loop.Poll());Thread.Sleep(40);}
                                bool ok=level>.04&&loop.Live==ep.Name;
                                if(ok)passed++;
                                status(ep.Name+(ok?"  —  звук поступает":"  —  приостановите звук и повторите тест"));
                                continue;
                            }
                            hits.Clear();hz+=50;
                            using(var sound=Tone(hz))
                            using(var reader=new WaveFileReader(sound))
                            using(var player=new WasapiOut(dev,AudioClientShareMode.Shared,false,70)){
                                player.Init(reader);player.Play();var sw=Stopwatch.StartNew();
                                double strongest=0;
                                while(sw.ElapsedMilliseconds<2900){strongest=Math.Max(strongest,loop.Poll());Thread.Sleep(50);}
                                loop.Flush();
                                double quality=0;hits.TryGetValue(ep.Name,out quality);
                                if(quality>.14)passed++;
                                status(ep.Name+(quality>.14?"  —  тест пройден":"  —  сигнал не обнаружен"));
                            }
                        }
                    }
                }
                return passed>0&&passed==targets.Count;
        }
        public static int Main(string[] args){
            Console.OutputEncoding=Encoding.UTF8;
            try{
                var cfg=new Options();cfg.Migrate();
                return Check(cfg,Console.WriteLine)?0:1;
            }catch(Exception e){Console.WriteLine(e);return 2;}
        }
    }
}
