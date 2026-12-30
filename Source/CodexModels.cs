using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Prompter {
    public sealed class EffortSpec {
        public string reasoningEffort {get;set;}
    }
    public sealed class ModelSpec {
        public string model {get;set;}
        public string displayName {get;set;}
        public string defaultReasoningEffort {get;set;}
        public bool hidden {get;set;}
        public bool isDefault {get;set;}
        public string[] inputModalities {get;set;}
        public EffortSpec[] supportedReasoningEfforts {get;set;}
        public string Title(){
            var s=String.IsNullOrWhiteSpace(displayName)?model:displayName;
            return Regex.Replace(s,@"^(GPT-\d+(?:\.\d+)?)-","$1 ",RegexOptions.IgnoreCase);
        }
        public IEnumerable<string> Levels(){
            return (supportedReasoningEfforts??new EffortSpec[0]).Where(x=>x!=null&&CodexModels.Valid(x.reasoningEffort))
                .Select(x=>x.reasoningEffort).Distinct();
        }
    }

    public static class CodexModels {
        class Page {public ModelSpec[] data{get;set;} public string nextCursor{get;set;}}
        public static ModelSpec[] Items=new ModelSpec[0];
        public static bool Loading,Live;
        public static string Error="";
        public static event Action Changed;
        static string Cache{get{return Path.Combine(Vault.Root,"codex-models.dat");}}
        public static bool Valid(string value){
            return !String.IsNullOrEmpty(value)&&Regex.IsMatch(value,@"\A[A-Za-z0-9][A-Za-z0-9._:/-]{0,119}\z");
        }
        static ModelSpec[] Clean(IEnumerable<ModelSpec> items){
            return items.Where(x=>x!=null&&Valid(x.model)&&(x.inputModalities==null||x.inputModalities.Contains("text")))
                .GroupBy(x=>x.model).Select(g=>g.First()).OrderBy(x=>x.hidden).ToArray();
        }
        static string Read(Process p,int expected,CancellationToken token){
            var json=Vault.Json();
            while(true){
                token.ThrowIfCancellationRequested();
                string line=p.StandardOutput.ReadLine();
                if(line==null)throw new IOException("Codex закрыл соединение.");
                var msg=json.Deserialize<Dictionary<string,object>>(line);
                if(!msg.ContainsKey("id")||Convert.ToString(msg["id"])!=expected.ToString()||msg.ContainsKey("method"))continue;
                if(!msg.ContainsKey("result"))throw new IOException("Codex не вернул каталог.");
                return json.Serialize(msg["result"]);
            }
        }
        // Query the installed CLI over its standard pipes. No web listener or chat is started.
        public static ModelSpec[] Query(){
            var cli=Engines.FindCodex();
            if(cli==null)throw new FileNotFoundException("Установите Codex для Windows.");
            var info=new ProcessStartInfo(cli,"app-server --stdio --disable apps --disable plugins --disable hooks --disable shell_tool --disable remote_plugin -c model_provider=openai"){
                WorkingDirectory=Path.GetTempPath(),UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
            };
            info.EnvironmentVariables.Remove("CODEX_API_KEY");info.EnvironmentVariables.Remove("OPENAI_API_KEY");
            var result=new List<ModelSpec>();var json=Vault.Json();
            using(var p=Process.Start(info))
            using(var timeout=new CancellationTokenSource(15000))
            using(timeout.Token.Register(()=>{try{if(!p.HasExited)p.Kill();}catch{}})){
                p.BeginErrorReadLine();
                try{
                    Action<object> send=message=>{
                        byte[] bytes=Encoding.UTF8.GetBytes(json.Serialize(message)+"\n");
                        p.StandardInput.BaseStream.Write(bytes,0,bytes.Length);p.StandardInput.BaseStream.Flush();
                    };
                    send(new {id=1,method="initialize",@params=new {clientInfo=new {name="sufler_voice",title="Sufler",version="1.7.0"}}});
                    Read(p,1,timeout.Token);
                    send(new {method="initialized",@params=new {}});
                    string cursor=null;
                    var cursors=new HashSet<string>();int n=2;
                    do{
                        send(new {id=n,method="model/list",@params=new {includeHidden=true,limit=100,cursor=cursor,modelProvider="openai"}});
                        var page=json.Deserialize<Page>(Read(p,n++,timeout.Token));
                        if(page==null||page.data==null)throw new InvalidDataException();
                        result.AddRange(page.data);cursor=page.nextCursor;
                        if(!String.IsNullOrEmpty(cursor)&&!cursors.Add(cursor))throw new InvalidDataException();
                    }while(!String.IsNullOrEmpty(cursor));
                }finally{
                    try{p.StandardInput.Close();}catch(IOException){}
                    if(!p.WaitForExit(1600))try{p.Kill();}catch{}
                }
            }
            var models=Clean(result);
            if(models.Length==0)throw new InvalidDataException("Пустой список моделей.");
            return models;
        }
        static void Notify(){if(Changed!=null)Changed();}
        public static async void Refresh(){
            if(Loading)return;
            if(Items.Length==0&&File.Exists(Cache))try{Items=Clean(Vault.Read<ModelSpec[]>(Cache));}catch{}
            Loading=true;Error="";Notify();
            try{
                Items=await Task.Run(()=>Query()).ConfigureAwait(true);
                Live=true;
                try{Vault.Write(Cache,Items);}catch{}
            }catch(Exception){
                Live=false;Error=Items.Length==0?"Не удалось получить модели. Проверьте вход в Codex и обновите список.":"Нет связи с Codex. Показан сохранённый список.";
            }finally{Loading=false;Notify();}
        }
        public static ModelSpec Find(string id){
            return String.IsNullOrEmpty(id)?Items.FirstOrDefault(m=>m.isDefault&&!m.hidden):Items.FirstOrDefault(m=>m.model==id);
        }
        public static string Name(string id){
            var m=Find(id);
            return m!=null?m.Title():String.IsNullOrEmpty(id)?"По умолчанию":id;
        }
        public static string Label(string e){
            switch(e){
                case "none":return "Без рассуждения";
                case "minimal":return "Минимальный";
                case "low":return "Низкий";
                case "medium":return "Средний";
                case "high":return "Высокий";
                case "xhigh":return "Очень высокий";
                case "max":return "Максимальный";
                case "ultra":return "Ультра";
                case "persistent":return "Длительный";
                case null:case "":return "Авто";
                default:return e;
            }
        }
        public static string Hint(string e){
            switch(e){
                case "none":return "Без дополнительного обдумывания";
                case "minimal":return "Минимальная задержка";
                case "low":return "Быстрые ответы на простые вопросы";
                case "medium":return "Баланс скорости и глубины";
                case "high":return "Для сложных вопросов и расчётов";
                case "xhigh":return "Подробный разбор сложных задач";
                case "max":return "Для самых сложных задач";
                case "ultra":return "Углублённый разбор, дольше обычного";
                case "persistent":return "Для продолжительной работы";
                default:return e;
            }
        }
        public static string Effective(Options o){
            if(!String.IsNullOrEmpty(o.CodexEffort))return o.CodexEffort;
            var m=Find(o.CodexModel);return m==null?"":m.defaultReasoningEffort;
        }
        public static void Choose(Options o,string id){
            var m=Find(id);
            if(!String.IsNullOrEmpty(id)&&(m==null||!Valid(id)))throw new ArgumentException("Неизвестная модель.");
            o.CodexModel=id??"";
            if(m==null||!m.Levels().Contains(o.CodexEffort))o.CodexEffort="";
        }
        public static string Flags(Options o){
            var id=o.CodexModel??"";var effort=o.CodexEffort??"";
            var m=Find(id);
            if(id!=""&&(!Valid(id)||(Live&&m==null)))throw new InvalidOperationException("Выбранная модель больше не указана в каталоге Codex. Выберите другую.");
            if(effort!=""&&(!Valid(effort)||(m!=null&&!m.Levels().Contains(effort))))
                throw new InvalidOperationException("Эта модель не поддерживает выбранный уровень. Выберите другой или «По умолчанию».");
            return (id!=""?" --model "+id:"")+(effort!=""?" -c model_reasoning_effort="+effort:"");
        }
        public static string Caption(Options o){
            if(o.Api)return o.AnswerModel();
            return Name(o.CodexModel)+" · "+Label(Effective(o));
        }
        public static int TimeoutMs(Options o,bool summary){
            if(o.Api)return summary?420000:120000;
            switch(Effective(o)){
                case "persistent":return 1800000;
                case "ultra":case "max":case "xhigh":return 900000;
                case "high":return summary?600000:360000;
                default:return summary?420000:120000;
            }
        }
    }
}
