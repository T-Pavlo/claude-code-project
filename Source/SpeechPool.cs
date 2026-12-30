using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Collections.Generic;

namespace Prompter {
    // Native drivers are isolated in workers. A failed GPU never takes down the UI.
    internal static class SpeechPool {
        static readonly object Gate=new object();
        static readonly string[] modes={"auto","cuda","vulkan","cpu"};
        static Process child;
        static string key,active;
        static volatile string backend="",detail="";
        static int generation;
        static readonly CancellationTokenSource exit=new CancellationTokenSource();
        public static string Status {get{return backend;}}
        public static string Detail {get{return detail;}}
        public static int Index(string mode){return Math.Max(0,Array.IndexOf(modes,mode));}
        public static string Mode(int i){return modes[i];}
        public static string Label(string id){
            return id=="cuda"?"CUDA":id=="vulkan"?"Vulkan":id=="cpu"?"CPU":"Авто";
        }
        internal static string[] Order(string requested){
            if(requested=="cpu")return new[]{"cpu"};
            if(requested=="cuda"||requested=="vulkan")return new[]{requested,"cpu"};
            // Without a driver library the worker could only fail after a long timeout.
            var list=new List<string>();
            string sys=Environment.SystemDirectory;
            if(File.Exists(Path.Combine(sys,"nvcuda.dll")))list.Add("cuda");
            if(File.Exists(Path.Combine(sys,"vulkan-1.dll")))list.Add("vulkan");
            list.Add("cpu");
            return list.ToArray();
        }
        static string Decode64(string value){return Encoding.UTF8.GetString(Convert.FromBase64String(value));}
        static void Kill(Process p){try{if(!p.HasExited)p.Kill();}catch{}}
        static void Reset(){
            var p=child;child=null;backend="";detail="";active=null;key=null;
            if(p==null)return;
            try{p.StandardInput.Close();if(!p.WaitForExit(800))Kill(p);}catch{Kill(p);}
            p.Dispose();
        }
        static Process Launch(string mode,string request,string preferred){
            string dir=mode=="vulkan"?Path.Combine(Engines.SpeechDir,"Vulkan"):Engines.SpeechDir;
            string args=request+" "+mode;
            if(!String.IsNullOrWhiteSpace(preferred))args+=" "+Convert.ToBase64String(Encoding.UTF8.GetBytes(preferred));
            var start=new ProcessStartInfo(Path.Combine(dir,"VoiceWorker.exe"),args){WorkingDirectory=dir,
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
            start.EnvironmentVariables.Remove("OPENAI_API_KEY");start.EnvironmentVariables.Remove("CODEX_API_KEY");
            start.EnvironmentVariables.Remove("GGML_BACKEND_PATH");
            var p=Process.Start(start);
            p.BeginErrorReadLine();
            return p;
        }
        internal static string[] ListCards(string mode){
            var names=new List<string>();
            if(mode!="cuda"&&mode!="vulkan")return names.ToArray();
            try{
                using(var p=Launch(mode,"list",null))
                using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(exit.Token))
                using(timeout.Token.Register(()=>Kill(p))){
                    timeout.CancelAfter(9000);
                    string line;
                    while((line=p.StandardOutput.ReadLine())!=null){
                        var fields=line.Split('\t');
                        if(fields.Length!=3||fields[0]!="GPU")continue;
                        var id=Decode64(fields[1]);
                        if(id.Length>0&&!names.Contains(id))names.Add(id);
                    }
                    if(!p.WaitForExit(500))Kill(p);
                }
            }catch(Exception){names.Clear();}
            return names.ToArray();
        }
        static void Start(Options cfg,string mode,string fingerprint,CancellationToken ct){
            backend="Загрузка "+Label(mode)+"…";
            string wanted=cfg.Acceleration==mode&&mode!="cpu"?cfg.AdapterName:"";
            var p=child=Launch(mode,cfg.Mode(),wanted);
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct,exit.Token))
            using(timeout.Token.Register(()=>Kill(p))){
                timeout.CancelAfter(mode=="cuda"?25000:60000);
                string ready=p.StandardOutput.ReadLine();
                if(ready==null)throw new IOException("Модуль "+Label(mode)+" недоступен.");
                var parts=ready.Split('\t');
                if(parts.Length!=3||parts[0]!="READY"||parts[1]!=mode)throw new IOException("Не удалось загрузить Whisper.");
                string card=Decode64(parts[2]);
                if(mode!="cpu"&&String.IsNullOrEmpty(card))throw new IOException("Не найдена видеокарта.");
                active=mode;key=fingerprint;
                bool fallback=(cfg.Acceleration=="cuda"||cfg.Acceleration=="vulkan")&&mode=="cpu";
                backend=fallback?Label(cfg.Acceleration)+" → CPU":Label(mode);
                detail=fallback?"Выбранная видеокарта недоступна. Распознавание продолжено на процессоре. Проверьте драйвер, объём видеопамяти и выбор устройства.":
                    mode=="cpu"?"Распознавание на процессоре":Label(mode)+" · "+card;
            }
        }
        static Transcript Send(byte[] wav,Options cfg,CancellationToken ct){
            var p=child;
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct,exit.Token))
            using(timeout.Token.Register(()=>Kill(p))){
                if(active!="cpu"&&wav.Length<=44+29*32000)timeout.CancelAfter(active=="vulkan"?60000:35000);
                var writer=new BinaryWriter(p.StandardInput.BaseStream,Encoding.UTF8,true);
                writer.Write(wav.Length-44);writer.Write((byte)cfg.Input);
                writer.Write(cfg.Glossary??"");writer.Write(cfg.Previous??"");writer.Write(cfg.PriorLanguage??"");
                writer.Write(wav,44,wav.Length-44);writer.Flush();
                var line=p.StandardOutput.ReadLine();
                ct.ThrowIfCancellationRequested();
                if(line==null||line.Length<3||line[2]!='\t')throw new IOException("Распознавание прервано.");
                string text=Decode64(line.Substring(3)).Trim();
                return new Transcript{Text=text,Lang=line.Substring(0,2)};
            }
        }
        // With a null clip this only warms the model. Keep a working fallback
        // until the user changes the configuration or starts a new session.
        static Transcript ProcessClip(byte[] wav,Options cfg,CancellationToken ct){
            string fingerprint=cfg.Mode()+"|"+cfg.Acceleration+"|"+cfg.AdapterName;
            var modesToTry=Order(cfg.Acceleration);
            int first=0;
            if(child!=null&&key==fingerprint&&!child.HasExited)first=Math.Max(0,Array.IndexOf(modesToTry,active));
            else Reset();
            for(int i=first;i<modesToTry.Length;i++){
                var mode=modesToTry[i];
                ct.ThrowIfCancellationRequested();exit.Token.ThrowIfCancellationRequested();
                try{
                    if(child==null)Start(cfg,mode,fingerprint,ct);
                    ct.ThrowIfCancellationRequested();
                    return wav==null?null:Send(wav,cfg,ct);
                }catch(Exception){
                    Reset();
                    ct.ThrowIfCancellationRequested();exit.Token.ThrowIfCancellationRequested();
                    if(mode=="cpu")throw;
                }
            }
            throw new IOException("Нет доступного модуля Whisper.");
        }
        public static void Warm(Options options){
            var cfg=options.Copy();
            int id=Interlocked.Increment(ref generation);
            Task.Run(()=>{lock(Gate){
                if(id!=generation)return;
                try{
                    if(active=="cpu"&&cfg.Acceleration!="cpu")Reset();
                    ProcessClip(null,cfg,exit.Token);
                }catch{Reset();}
            }});
        }
        public static void ReleaseSoon(){
            int id=Interlocked.Increment(ref generation);
            Task.Delay(15000).ContinueWith(t=>{lock(Gate)if(generation==id)Reset();});
        }
        public static void Shutdown(){
            exit.Cancel();
            if(!Monitor.TryEnter(Gate))return;
            try{Reset();}finally{Monitor.Exit(Gate);}
        }
        public static Transcript Decode(byte[] wav,Options cfg,CancellationToken ct){
            lock(Gate){
                Interlocked.Increment(ref generation);
                return ProcessClip(wav,cfg,ct);
            }
        }
        public static void CliStatus(){
            lock(Gate){Reset();backend="CPU";detail="Файл обрабатывается резервным модулем Whisper на процессоре.";}
        }
        public static bool IsPcm(byte[] b){
            return b.Length>44 && b.Length<=44+900*32000 && Encoding.ASCII.GetString(b,0,4)=="RIFF"
                && Encoding.ASCII.GetString(b,36,4)=="data" && BitConverter.ToInt16(b,20)==1
                && BitConverter.ToInt16(b,22)==1 && BitConverter.ToInt32(b,24)==16000
                && BitConverter.ToInt16(b,34)==16&&BitConverter.ToInt32(b,40)==b.Length-44;
        }
    }
}
