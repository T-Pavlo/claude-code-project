using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using NAudio.Dsp;

namespace Prompter {
    // Each input has its own Silero recurrent state. Use a CPU-only worker so
    // a GPU transcription never blocks detection of the next utterance.
    internal sealed class SpeechGate:IDisposable {
        readonly float[] frame=new float[512];
        readonly byte[] packet=new byte[2049];
        readonly BinaryReader reader;
        readonly Stream pipe;
        readonly Timer watchdog;
        Process child;
        int n;
        float probability;
        double envelope=.01;
        public SpeechGate(){
            var start=new ProcessStartInfo(Path.Combine(Engines.SpeechDir,"VoiceWorker.exe"),"vad"){
                WorkingDirectory=Engines.SpeechDir,UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true
            };
            start.EnvironmentVariables.Remove("OPENAI_API_KEY");start.EnvironmentVariables.Remove("CODEX_API_KEY");
            child=Process.Start(start);
            watchdog=new Timer(s=>Kill(),null,3000,Timeout.Infinite);
            try{
                child.BeginErrorReadLine();
                reader=new BinaryReader(child.StandardOutput.BaseStream);
                pipe=child.StandardInput.BaseStream;
                if(reader.ReadInt32()!=1)throw new IOException();
                watchdog.Change(Timeout.Infinite,Timeout.Infinite);
            }catch{Dispose();throw;}
        }
        public float Score(short[] samples,double rms){
            envelope=Math.Max(.001,Math.Max(rms,envelope*.96));
            double gain=Math.Min(65,.06/envelope)/32768;
            foreach(short sample in samples){
                frame[n++]=(float)Math.Max(-1,Math.Min(1,sample*gain));
                if(n<frame.Length)continue;
                n=0;packet[0]=1;Buffer.BlockCopy(frame,0,packet,1,2048);
                watchdog.Change(800,Timeout.Infinite);
                pipe.Write(packet,0,packet.Length);pipe.Flush();
                probability=reader.ReadSingle();
                watchdog.Change(Timeout.Infinite,Timeout.Infinite);
            }
            return probability;
        }
        public void Reset(){
            n=0;probability=0;envelope=.01;
            pipe.WriteByte(2);pipe.Flush();
        }
        void Kill(){try{if(child!=null&&!child.HasExited)child.Kill();}catch{}}
        public void Dispose(){
            if(child==null)return;
            watchdog.Dispose();
            try{child.StandardInput.Close();if(!child.WaitForExit(150))Kill();}catch{Kill();}
            child.Dispose();child=null;
        }
    }

    internal static class NoiseFilter {
        // Estimate stationary noise from the unvoiced tail only. Half-overlap
        // sine windows and a gain floor protect quiet consonants.
        const int N=512,Hop=256;
        static float Power(Complex c){return c.X*c.X+c.Y*c.Y;}
        public static void Reduce(List<short> samples,int silent){
            int size=samples.Count;
            if(silent<3200||size<silent+N)return;
            int start=size-Math.Min(3840,silent-960);
            var noise=new float[N];var buf=new Complex[N];var win=new float[N];
            var output=new float[size];int frames=0;
            for(int j=0;j<N;j++)win[j]=(float)Math.Sin(Math.PI*(j+.5)/N);
            for(int i=start;i+N<=size;i+=Hop){
                for(int j=0;j<N;j++){buf[j].X=samples[i+j]*win[j];buf[j].Y=0;}
                FastFourierTransform.FFT(true,9,buf);
                for(int j=0;j<N;j++)noise[j]+=Power(buf[j]);
                frames++;
            }
            double energy=0;
            for(int j=0;j<N;j++){noise[j]/=frames;energy+=noise[j];}
            if(energy<2)return;
            for(int i=-Hop;i<size;i+=Hop){
                for(int j=0;j<N;j++){buf[j].X=i+j>=0&&i+j<size?samples[i+j]*win[j]:0;buf[j].Y=0;}
                FastFourierTransform.FFT(true,9,buf);
                for(int j=0;j<N;j++){
                    float g=(float)Math.Sqrt(Math.Max(.09,1-1.4*noise[j]/(Power(buf[j])+.00001)));
                    buf[j].X*=g;buf[j].Y*=g;
                }
                FastFourierTransform.FFT(false,9,buf);
                for(int j=0;j<N&&i+j<size;j++)if(i+j>=0)output[i+j]+=buf[j].X*win[j];
            }
            for(int i=0;i<size;i++)samples[i]=(short)Math.Max(-32767,Math.Min(32767,output[i]));
        }
    }
}
