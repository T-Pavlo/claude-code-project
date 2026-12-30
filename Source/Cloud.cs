using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Prompter {
    public sealed class CloudError:Exception {
        public readonly int Code,Wait;
        public CloudError(string text,int code,int wait):base(text){Code=code;Wait=wait;}
    }
    // Groq has a free plan. One key covers precise speech recognition and answers.
    internal static class Groq {
        internal static string Root="https://api.groq.com/openai/v1/";
        public const string DefaultModel="openai/gpt-oss-120b",SpareModel="openai/gpt-oss-20b";
        // Each model has its own daily limit, so the second one doubles the quota.
        static readonly string[] Speech={"whisper-large-v3","whisper-large-v3-turbo"};
        internal static HttpClient Client;
        static Groq(){
            Net.Setup();
            Client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=Timeout.InfiniteTimeSpan};
        }
        static async Task<HttpResponseMessage> Send(Func<HttpRequestMessage> make,string key,CancellationToken ct){
            if(String.IsNullOrEmpty(key))throw new CloudError("Укажите бесплатный ключ Groq в «Настройки → Мастер настройки».",401,0);
            using(var req=make()){
                req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",key);
                HttpResponseMessage res;
                try{res=await Client.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false);}
                catch(HttpRequestException e){throw new CloudError("Нет связи с Groq. Проверьте интернет. "+e.GetBaseException().Message,0,0);}
                if(res.IsSuccessStatusCode)return res;
                using(res){
                    int code=(int)res.StatusCode,wait=0;
                    if(res.Headers.RetryAfter!=null&&res.Headers.RetryAfter.Delta.HasValue)wait=(int)Math.Ceiling(res.Headers.RetryAfter.Delta.Value.TotalSeconds);
                    string detail="";
                    try{
                        var m=Regex.Match(await res.Content.ReadAsStringAsync().ConfigureAwait(false),"\"message\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
                        detail=m.Groups[1].Value;if(detail.Length>160)detail=detail.Substring(0,160)+"…";
                    }catch{}
                    string hint=code==401?"Ключ не подошёл. Проверьте его в мастере настройки.":
                        code==429?"Исчерпан бесплатный лимит"+(wait>0?". Повторите через "+Span(wait)+".":". Повторите позже."):
                        code==413?"Слишком длинный запрос. Уменьшите «Последние фразы в запросе».":
                        code==403?"Доступ отклонён. Возможно, мешает VPN или регион.":
                        code==404?"Модель недоступна. Выберите другую в настройках.":
                        code>=500?"Сервис временно недоступен.":detail;
                    throw new CloudError("Groq ("+code+"). "+hint,code,wait);
                }
            }
        }
        static string Span(int s){return s<90?s+" с":s<5400?(s+59)/60+" мин":(s+3599)/3600+" ч";}
        class Reply{public string text{get;set;} public string language{get;set;}}
        static string Code(string name){
            switch((name??"").ToLowerInvariant()){
                case "uk":case "ukrainian":return "uk";
                case "ru":case "russian":return "ru";
                case "en":case "english":return "en";
                default:return "";
            }
        }
        public static async Task<Transcript> Listen(byte[] bytes,string ext,Options cfg,CancellationToken ct){
            CloudError last=null;
            foreach(string model in Speech){
                try{
                    using(var res=await Send(()=>{
                        var form=new MultipartFormDataContent();
                        form.Add(new StringContent(model),"\"model\"");
                        form.Add(new StringContent("verbose_json"),"\"response_format\"");
                        form.Add(new StringContent("0"),"\"temperature\"");
                        if(cfg.Input>0)form.Add(new StringContent(Options.Codes[cfg.Input]),"\"language\"");
                        if(!String.IsNullOrWhiteSpace(cfg.Glossary))form.Add(new StringContent(cfg.Glossary),"\"prompt\"");
                        var file=new ByteArrayContent(bytes);
                        file.Headers.ContentType=new MediaTypeHeaderValue(ext==".mp3"?"audio/mpeg":"audio/"+ext.Substring(1));
                        form.Add(file,"\"file\"","\"speech"+ext+"\"");
                        return new HttpRequestMessage(HttpMethod.Post,Root+"audio/transcriptions"){Content=form};
                    },cfg.GroqToken(),ct).ConfigureAwait(false))
                    using(ct.Register(res.Dispose)){
                        var r=Vault.Json().Deserialize<Reply>(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
                        string text=(r.text??"").Trim(),lang=Code(r.language);
                        if(lang=="")lang=Language.Guess(text);
                        return new Transcript{Text=text,Lang=cfg.Input>0?Options.Codes[cfg.Input]:lang};
                    }
                }catch(CloudError e){
                    last=e;
                    if(e.Code!=429&&e.Code!=404&&e.Code<500)throw;
                }
            }
            throw last;
        }
        static string Body(string model,string rules,string input){
            var data=new Dictionary<string,object>{
                {"model",model},{"stream",true},{"max_completion_tokens",2000},
                {"messages",new[]{new {role="system",content=rules},new {role="user",content=input}}}
            };
            if(model.StartsWith("openai/gpt-oss")){data["reasoning_effort"]="low";data["include_reasoning"]=false;}
            return Vault.Json().Serialize(data);
        }
        static HttpRequestMessage Chat(string body){
            return new HttpRequestMessage(HttpMethod.Post,Root+"chat/completions"){Content=new StringContent(body,Encoding.UTF8,"application/json")};
        }
        public static async Task<string> Answer(string rules,string input,Options cfg,Action<string> delta,CancellationToken ct,int patience=12){
            string first=String.IsNullOrWhiteSpace(cfg.GroqModel)?DefaultModel:cfg.GroqModel.Trim();
            var order=first==SpareModel?new[]{first}:new[]{first,SpareModel};
            for(int round=0;;round++){
                CloudError last=null;int wait=Int32.MaxValue;
                foreach(string model in order){
                    bool started=false;
                    try{
                        string body=Body(model,rules,input);
                        using(var res=await Send(()=>Chat(body),cfg.GroqToken(),ct).ConfigureAwait(false))
                        using(ct.Register(res.Dispose))
                        using(var reader=new StreamReader(await res.Content.ReadAsStreamAsync().ConfigureAwait(false),Encoding.UTF8)){
                            string text=await Read(reader,s=>{started=true;if(delta!=null)delta(s);},ct).ConfigureAwait(false);
                            cfg.ActualModel=model;
                            return text;
                        }
                    }catch(CloudError e){
                        last=e;
                        if(started||(e.Code!=429&&e.Code!=404&&e.Code!=413&&e.Code<500))throw;
                        if(e.Code==429&&e.Wait>0)wait=Math.Min(wait,e.Wait);
                    }
                }
                if(round>0||wait>patience)throw last;
                await Task.Delay(wait*1000+300,ct).ConfigureAwait(false);
            }
        }
        class Piece{public string content{get;set;}}
        class Choice{public Piece delta{get;set;} public string finish_reason{get;set;}}
        class Chunk{public Choice[] choices{get;set;} public Dictionary<string,object> error{get;set;}}
        internal static async Task<string> Read(TextReader reader,Action<string> delta,CancellationToken ct){
            var output=new StringBuilder();var json=Vault.Json();string finish=null,line;
            while((line=await reader.ReadLineAsync().ConfigureAwait(false))!=null){
                ct.ThrowIfCancellationRequested();
                if(!line.StartsWith("data:"))continue;
                string data=line.Substring(5).Trim();
                if(data=="[DONE]")break;
                var c=json.Deserialize<Chunk>(data);
                if(c.error!=null)throw new CloudError("Groq прервал ответ. Повторите запрос.",500,0);
                if(c.choices==null||c.choices.Length==0)continue;
                var part=c.choices[0];
                if(part.finish_reason!=null)finish=part.finish_reason;
                if(part.delta==null||String.IsNullOrEmpty(part.delta.content))continue;
                output.Append(part.delta.content);delta(output.ToString());
            }
            ct.ThrowIfCancellationRequested();
            string text=output.ToString().Trim();
            if(text.Length==0)throw new CloudError("Groq вернул пустой ответ. Повторите запрос.",500,0);
            if(finish==null)text+="\n\n[Связь прервалась. Повторите запрос.]";
            else if(finish=="length")text+="\n\n[Ответ сокращён. Попросите продолжить.]";
            return text;
        }
        public static async Task Test(string key,CancellationToken ct){
            using(await Send(()=>new HttpRequestMessage(HttpMethod.Get,Root+"models"),key,ct).ConfigureAwait(false)){}
        }
    }
    internal static class Net {
        static bool done;
        // The compiler from .NET Framework marks the program as 4.0, which would
        // leave only SSL3 and TLS 1.0. Every current API refuses both.
        public static void Setup(){
            if(done)return;done=true;
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            ServicePointManager.Expect100Continue=false;
            ServicePointManager.DefaultConnectionLimit=8;
        }
    }
}
