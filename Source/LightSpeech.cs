using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Prompter {
    // Languages available to the light recognizer.
    internal sealed class VoicePack {
        public string Lang,Name,Folder,Hash;
        public long Size;
        public string[] Urls;
        const string Main="https://alphacephei.com/vosk/models/",Mirror="https://huggingface.co/rhasspy/vosk-models/resolve/main/";
        VoicePack(string lang,string name,string folder,long size,string hash){
            Lang=lang;Name=name;Folder=folder;Size=size;Hash=hash;
            Urls=new[]{Mirror+lang+"/"+folder+".zip",Main+folder+".zip"};
        }
        public static readonly VoicePack[] All={
            new VoicePack("uk","Українська","vosk-model-small-uk-v3-small",143914407,"ee05b6a8c796c53c61cd1c821d38e897e5bd67b4d691d8797ec8f9e5100d4247"),
            new VoicePack("ru","Русский","vosk-model-small-ru-0.22",46236750,"961d5ff98a17f4aa6de69864d0aa71fa5bac682301d2b5d17a3f24c5c99a46d4"),
            new VoicePack("en","English","vosk-model-small-en-us-0.15",41205931,"30f26242c4eb449f948e42cb302dd7a686cb29a3423a8367f99ff41780942498")
        };
        public string Megabytes{get{return (Size/1000000)+" МБ";}}
        // Models shipped next to the program win over the ones in the profile.
        static IEnumerable<string> Roots(){
            yield return Path.Combine(Engines.Base,"Models");
            yield return Store;
        }
        public static string Store{get{return Path.Combine(Vault.Root,"Models");}}
        static bool Complete(string dir){return File.Exists(Path.Combine(dir,"am","final.mdl"))&&File.Exists(Path.Combine(dir,"conf","mfcc.conf"));}
        public string Home(){return Roots().Select(r=>Path.Combine(r,Lang)).FirstOrDefault(Complete);}
        public bool Ready{get{return Home()!=null;}}
        public static VoicePack[] Installed(){return All.Where(p=>p.Ready).ToArray();}

        static string Sha(string file,CancellationToken ct){
            using(var sha=SHA256.Create())
            using(var s=File.OpenRead(file)){
                var b=new byte[1<<18];int n;
                while((n=s.Read(b,0,b.Length))>0){ct.ThrowIfCancellationRequested();sha.TransformBlock(b,0,n,null,0);}
                sha.TransformFinalBlock(b,0,0);
                return String.Concat(sha.Hash.Select(x=>x.ToString("x2")));
            }
        }
        void Unpack(string zip,CancellationToken ct){
            string temp=Path.Combine(Store,"~"+Lang),target=Path.Combine(Store,Lang);
            if(Directory.Exists(temp))Directory.Delete(temp,true);
            Directory.CreateDirectory(temp);
            string root=Path.GetFullPath(temp)+Path.DirectorySeparatorChar;
            using(var archive=ZipFile.OpenRead(zip))
                foreach(var item in archive.Entries){
                    ct.ThrowIfCancellationRequested();
                    int cut=item.FullName.IndexOf('/');
                    if(cut<0||item.FullName.EndsWith("/"))continue;
                    string path=Path.GetFullPath(Path.Combine(temp,item.FullName.Substring(cut+1)));
                    if(!path.StartsWith(root,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Повреждённый архив модели.");
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    item.ExtractToFile(path,true);
                }
            if(!Complete(temp))throw new InvalidDataException("В архиве нет нужных файлов модели.");
            if(Directory.Exists(target))Directory.Delete(target,true);
            Directory.Move(temp,target);
        }
        void Fetch(string url,string part,Action<double> progress,CancellationToken ct){
            long have=File.Exists(part)?new FileInfo(part).Length:0;
            if(have>=Size){if(have>Size)File.Delete(part);else return;have=0;}
            var req=(HttpWebRequest)WebRequest.Create(url);
            req.UserAgent="Mozilla/5.0";req.Timeout=20000;req.ReadWriteTimeout=30000;
            if(have>0)req.AddRange(have);
            using(ct.Register(req.Abort))
            using(var res=(HttpWebResponse)req.GetResponse())
            using(var input=res.GetResponseStream())
            using(var file=new FileStream(part,res.StatusCode==HttpStatusCode.PartialContent?FileMode.Append:FileMode.Create,FileAccess.Write)){
                var b=new byte[1<<16];int n;long done=file.Length;var tick=Stopwatch.StartNew();
                while((n=input.Read(b,0,b.Length))>0){
                    file.Write(b,0,n);done+=n;
                    if(done>Size)throw new InvalidDataException("Неверный размер файла.");
                    if(tick.ElapsedMilliseconds>200){progress((double)done/Size);tick.Restart();}
                }
            }
        }
        // Resumable. A copied ZIP placed beside the program is used without network.
        public void Install(Action<double,string> report,CancellationToken ct){
            Directory.CreateDirectory(Store);
            foreach(string dir in new[]{Engines.Base,Path.Combine(Engines.Base,"Models")}){
                string local=Path.Combine(dir,Folder+".zip");
                if(!File.Exists(local)||new FileInfo(local).Length!=Size)continue;
                report(1,"проверка файла…");
                if(Sha(local,ct)!=Hash)continue;
                report(1,"распаковка…");Unpack(local,ct);return;
            }
            string part=Path.Combine(Store,Folder+".part");
            Exception error=null;
            for(int attempt=0;attempt<6;attempt++){
                ct.ThrowIfCancellationRequested();
                try{
                    Fetch(Urls[attempt%Urls.Length],part,x=>report(x,"загрузка "+(int)(x*100)+" %"),ct);
                    if(!File.Exists(part)||new FileInfo(part).Length<Size)throw new IOException("Загрузка прервалась.");
                    report(1,"проверка файла…");
                    if(Sha(part,ct)!=Hash){File.Delete(part);throw new InvalidDataException("Контрольная сумма не совпала.");}
                    report(1,"распаковка…");Unpack(part,ct);File.Delete(part);
                    return;
                }catch(Exception e){
                    ct.ThrowIfCancellationRequested();
                    if(e is UnauthorizedAccessException)throw;
                    error=e;
                    if(ct.WaitHandle.WaitOne(700*(attempt+1)))ct.ThrowIfCancellationRequested();
                }
            }
            throw new IOException("Не удалось загрузить модель «"+Name+"». "+error.Message+" Загрузка продолжится с того же места при повторе.");
        }
    }

    // Keeps one low priority worker alive so that calls stay smooth on two cores.
    internal static class LightSpeech {
        static readonly object gate=new object();
        static Process child;
        static string loaded="";
        static int generation;
        static volatile bool closed;
        static volatile string status="";
        public static string Status{get{return status;}}
        public static string Exe{get{return Path.Combine(Engines.Base,"Light","VoskWorker.exe");}}
        public static bool Ready{get{return File.Exists(Exe)&&VoicePack.Installed().Length>0;}}
        static void Kill(Process p){try{if(!p.HasExited)p.Kill();}catch{}}
        static void Reset(){
            var p=child;child=null;loaded="";status="";
            if(p==null)return;
            try{p.StandardInput.Close();if(!p.WaitForExit(500))Kill(p);}catch{Kill(p);}
            p.Dispose();
        }
        static VoicePack[] Select(Options cfg){
            var all=VoicePack.Installed();
            string code=Options.Codes[cfg.Input];
            var one=all.Where(p=>p.Lang==code).ToArray();
            if(cfg.Input>0&&one.Length==0)
                throw new IOException("Не установлена модель речи «"+Options.Languages[cfg.Input]+"». Откройте «Настройки → Мастер настройки».");
            var chosen=cfg.Input>0?one:all;
            if(chosen.Length==0)throw new IOException("Не установлены модели речи. Откройте «Настройки → Мастер настройки».");
            return chosen;
        }
        static void Ensure(Options cfg,CancellationToken ct){
            if(closed)throw new OperationCanceledException();
            var packs=Select(cfg);
            // Every model must be addressed from one working directory.
            string root=Path.GetDirectoryName(packs[0].Home());
            packs=packs.Where(p=>Path.GetDirectoryName(p.Home())==root||p==packs[0]).ToArray();
            string key=root+"|"+String.Join(" ",packs.Select(p=>p.Lang));
            if(child!=null&&!child.HasExited&&loaded==key)return;
            Reset();status="загрузка модели…";
            var start=new ProcessStartInfo(Exe,String.Join(" ",packs.Select(p=>p.Lang))){WorkingDirectory=root,
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var name in new[]{"OPENAI_API_KEY","CODEX_API_KEY","GROQ_API_KEY"})start.EnvironmentVariables.Remove(name);
            var worker=child=Process.Start(start);
            try{worker.PriorityClass=ProcessPriorityClass.BelowNormal;}catch{}
            worker.BeginErrorReadLine();
            using(var limit=CancellationTokenSource.CreateLinkedTokenSource(ct))
            using(limit.Token.Register(()=>Kill(worker))){
                limit.CancelAfter(120000); // a cold HDD reads the Ukrainian model slowly
                string line=worker.StandardOutput.ReadLine();
                if(line==null||!line.StartsWith("READY"))throw new IOException("Не удалось запустить лёгкое распознавание. Проверьте папку Light и свободную память.");
            }
            loaded=key;status="";
        }
        internal static string Pretty(string text){
            if(String.IsNullOrWhiteSpace(text))return "";
            text=text.Replace("<unk>","").Trim();
            if(text.Length==0)return "";
            return Char.ToUpper(text[0])+text.Substring(1)+(Language.IsQuestion(text)?"?":".");
        }
        public static Transcript Decode(byte[] wav,Options cfg,CancellationToken ct){
            lock(gate){
                Interlocked.Increment(ref generation);
                for(int attempt=0;;attempt++){
                    ct.ThrowIfCancellationRequested();
                    try{
                        Ensure(cfg,ct);
                        var worker=child;
                        using(ct.Register(()=>Kill(worker))){
                            var w=new BinaryWriter(worker.StandardInput.BaseStream,Encoding.UTF8,true);
                            w.Write(wav.Length-44);w.Write(Options.Codes[cfg.Input]);w.Write(wav,44,wav.Length-44);w.Flush();
                            var line=worker.StandardOutput.ReadLine();
                            ct.ThrowIfCancellationRequested();
                            var f=(line??"").Split('\t');
                            if(f.Length!=4||f[0]!="OK")throw new IOException("Распознавание прервано.");
                            return new Transcript{Lang=f[1],Text=Pretty(Encoding.UTF8.GetString(Convert.FromBase64String(f[3])))};
                        }
                    }catch(Exception){
                        Reset();ct.ThrowIfCancellationRequested();
                        if(attempt>0||closed)throw;
                    }
                }
            }
        }
        public static void Warm(Options options){
            var cfg=options.Copy();Interlocked.Increment(ref generation);
            Task.Run(()=>{lock(gate)try{Ensure(cfg,CancellationToken.None);}catch{Reset();}});
        }
        public static void ReleaseSoon(){
            int id=Interlocked.Increment(ref generation);
            Task.Delay(60000).ContinueWith(t=>{lock(gate)if(id==generation)Reset();});
        }
        public static void Shutdown(){
            closed=true;
            var p=child;if(p!=null)Kill(p);
            if(Monitor.TryEnter(gate,1000))try{Reset();}finally{Monitor.Exit(gate);}
        }
    }
}
