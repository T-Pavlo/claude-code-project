using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.IO;
using System.Speech.Synthesis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Prompter {
 public partial class Desktop {
    class Clip {public string Source,Ext,Time,Device; public byte[] Bytes;public Options Cfg; public DateTime End;}
    class Job {public string Q,Language;public bool Summary,Auto;public Phrase Origin;}
    Phrase requestedEdit;
    readonly Queue<Clip> audio=new Queue<Clip>();
    readonly Queue<Job> pending=new Queue<Job>();
    Clip activeClip,requestedClip;
    CancellationTokenSource answerStop;
    SpeechSynthesizer voice;
    bool busy,cancelled;
    int pos=-1;
    string activeQuestion,draft;
    static string PhraseKey(string q){return (q??"").Trim().TrimEnd('.','?','!','…').TrimEnd().ToLowerInvariant();}
    bool refining;
    int failures;
    // Swap the quick local text for the precise one before it goes to the model.
    async Task Refine(Phrase p){
        if(cfg.Speech!="mix"||p.Sound==null||p.Edited||cfg.GroqToken()=="")return;
        var sound=p.Sound;p.Sound=null;string old=p.Text;
        T("State").Text="Уточняю фразу…";
        var t=await Engines.Refine(sound,cfg.Copy(),life.Token);
        if(leaving)return;
        AudioUI();
        if(t==null||p.Text!=old||p.Edited||!meeting.Speech.Contains(p))return;
        p.Text=t.Text;if(!String.IsNullOrEmpty(t.Lang))p.Lang=t.Lang;
        p.Question=Language.IsQuestion(p.Text);dirty=true;
        CloseWords();
        var lines=At<StackPanel>("Lines");
        int index=lines.Children.Cast<FrameworkElement>().ToList().FindIndex(el=>el.Tag==p);
        if(index>=0){lines.Children.RemoveAt(index);Draw(p,index);UpdateEmpty();}
    }
    async void OpenLine(Phrase p){
        if(refining)return;
        if(!busy&&!meeting.Chat.Any(t=>PhraseKey(t.Question)==PhraseKey(p.Text))){
            refining=true;
            try{await Refine(p);}catch(OperationCanceledException){return;}finally{refining=false;}
            if(leaving||!meeting.Speech.Contains(p))return;
        }
        if(!p.Edited){OpenPhrase(p.Text,p.Lang);return;}
        int match=meeting.Chat.FindLastIndex(t=>t.Question==p.Text);
        if(match>=0){ShowTurn(match);return;}
        if(busy){
            if(activeQuestion==p.Text){ShowTurn(meeting.Chat.Count);return;}
            requestedEdit=p;
            Warn("Исправленный вопрос будет следующим. Чтобы отменить запросы, нажмите квадрат в поле вопроса.");
            return;
        }
        Request(p.Text,p.Lang,false,false,p);
    }
    void OpenPhrase(string q,string lang){
        int match=meeting.Chat.FindLastIndex(t=>PhraseKey(t.Question)==PhraseKey(q));
        if(match>=0){ShowTurn(match);return;}
        if(busy&&PhraseKey(activeQuestion)==PhraseKey(q)){ShowTurn(meeting.Chat.Count);return;}
        Request(q,lang,false);
    }
    void Import(){
        var fd=new OpenFileDialog{Title="Распознать аудио",Filter="Аудио|*.wav;*.mp3;*.flac;*.ogg"};
        if(fd.ShowDialog(Win)!=true)return;
        try{
            var file=new FileInfo(fd.FileName);
            if(file.Length<44||file.Length>24000000){Warn("Выберите непустую запись размером до 24 МБ.");return;}
            Enqueue(File.ReadAllBytes(fd.FileName),file.Extension.ToLowerInvariant(),"Файл");
        }catch(Exception ex){Warn("Не удалось открыть запись. "+ex.Message);}
    }
    void Enqueue(byte[] bytes,string ext,string source){
        EnqueueRoute(bytes,ext,source,"");
    }
    void EnqueueRoute(byte[] bytes,string ext,string source,string device){
        if(leaving)return;
        if(audio.Count>=18){Warn("Не успеваю распознавать звук. Пропущен фрагмент. Остановите запись или увеличьте паузу между фразами.");return;}
        audio.Enqueue(new Clip{Bytes=bytes,Ext=ext,Source=source,Device=device,Time=TimeText(),Cfg=cfg.Copy(),End=DateTime.UtcNow});
        if(!reading)Drain();
    }
    string previousWords,previousDevice;
    DateTime previousEnd;
    bool Duplicate(Clip clip,string text){
        if(clip.Source!="Система")return false;
        string words=String.Concat(text.Where(Char.IsLetterOrDigit)).ToLowerInvariant();
        if(clip.Device!=previousDevice&&(clip.End-previousEnd).TotalSeconds<3&&words==previousWords)return true;
        previousWords=words;previousDevice=clip.Device;previousEnd=clip.End;
        return false;
    }
    bool Wanted(Clip clip,Transcript t){
        return requestedClip==null&&cfg.Auto&&clip.Cfg.Auto&&clip.Source!="Файл"&&(!cfg.OnlyLoop||clip.Source=="Система")
            &&(Language.IsQuestion(t.Text)||(clip.Source=="Система"&&cfg.AllSystemPhrases));
    }
    async void Drain(){
        reading=true;UpdateEmpty();
        while(audio.Count>0&&!leaving){
            var clip=activeClip=audio.Dequeue();
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(life.Token)){
                timeout.CancelAfter(clip.Source=="Файл"?600000:180000);
                try{
                    if(clip.Cfg.SpeechContext&&!clip.Cfg.Cloud&&clip.Source!="Файл"){
                        var prior=meeting.Speech.LastOrDefault(p=>p.Source==clip.Source&&p.Device==clip.Device);
                        if(prior!=null&&!String.IsNullOrWhiteSpace(prior.Text)){
                            string tail=prior.Text.Trim();
                            clip.Cfg.Previous=tail.Substring(Math.Max(0,tail.Length-140));
                            clip.Cfg.PriorLanguage=prior.Lang;
                        }
                    }
                    bool mix=clip.Cfg.Speech=="mix",file=clip.Source=="Файл",key=clip.Cfg.GroqToken()!="",exact=false;
                    Transcript t=null;
                    if(clip.Cfg.Speech=="cloud"||(mix&&file&&key)){
                        try{t=await Engines.Cloud(clip.Bytes,clip.Ext,clip.Cfg,timeout.Token);exact=true;Engines.RefineError="";}
                        catch(Exception ex){
                            // A lost connection must not stop the recording.
                            if(leaving)return;
                            if(timeout.IsCancellationRequested||!LightSpeech.Ready)throw;
                            Engines.RefineError=ex.GetBaseException().Message;
                            Warn("Облако недоступно, фраза распознана на компьютере. "+Engines.RefineError);
                        }
                    }
                    if(t==null)t=await Engines.Local(clip.Bytes,clip.Cfg,timeout.Token);
                    failures=0;
                    if(leaving)return;
                    if(String.IsNullOrWhiteSpace(t.Text)||t.Text=="."||t.Text=="..."){
                        if(clip.Source=="Файл"||clip==requestedClip)Warn("В записи не удалось разобрать речь.");
                        if(clip==requestedClip){requestedClip=null;AudioUI();}
                        continue;
                    }
                    if(Duplicate(clip,t.Text)){
                        if(clip==requestedClip){requestedClip=null;AudioUI();AskLatest();}
                        continue;
                    }
                    if(mix&&!exact&&!file&&key&&(clip==requestedClip||Wanted(clip,t))){
                        var better=await Engines.Refine(clip.Bytes,clip.Cfg,timeout.Token);
                        if(leaving)return;
                        if(better!=null){t=better;exact=true;}
                    }
                    var line=new Phrase{Sound=mix&&!exact&&!file?clip.Bytes:null,Source=clip.Source,Text=t.Text,Time=clip.Time,Device=clip.Device,Lang=t.Lang,Question=Language.IsQuestion(t.Text)};
                    meeting.Speech.Add(line);dirty=true;
                    if(meeting.Speech.Count>20)meeting.Speech[meeting.Speech.Count-21].Sound=null;
                    Draw(line);UpdateEmpty();
                    var log=At<ScrollViewer>("Log");
                    if(wordMenu==null&&log.ScrollableHeight-log.VerticalOffset<55)log.ScrollToEnd();
                    if(clip==requestedClip){requestedClip=null;AudioUI();AskLatest();}
                    else if(Wanted(clip,t))
                        Request(line.Text,line.Lang,false,true,line);
                }catch(Exception ex){
                    if(leaving)return;
                    // One bad phrase is skipped. Only repeated failures end the recording.
                    bool stopNow=++failures>=3;
                    if(stopNow){if(running)StopFeeds();audio.Clear();}
                    requestedClip=null;AudioUI();
                    Warn((stopNow?"Запись остановлена. ":"Фраза пропущена. ")+(timeout.IsCancellationRequested?"Распознавание заняло слишком много времени. Попробуйте запись короче.":ex.GetBaseException().Message));
                }
            }
        }
        reading=false;activeClip=null;UpdateEmpty();
        if(!running){SpeechPool.ReleaseSoon();LightSpeech.ReleaseSoon();}
    }
    void AskLast(){
        if(busy){Warn("Дождитесь ответа или остановите его квадратной кнопкой в поле вопроса.");return;}
        if(mic!=null)mic.Flush();if(loop!=null)loop.Flush();
        Later(()=>{
            if(busy)return;
            requestedClip=audio.Count>0?audio.Last():activeClip;
            if(requestedClip!=null)T("State").Text="Распознаю…";else AskLatest();
        });
    }
    void AskLatest(){
        AudioUI();
        if(meeting.Speech.Count==0){FocusPrompt();Warn("Пока нет распознанной речи. Начните разговор или введите вопрос.");return;}
        OpenLine(meeting.Speech.Last());
    }
    void UpdateEmpty(){
        int all=meeting.Speech.Count,n=filter?meeting.Speech.Count(p=>p.Question):all;
        T("Count").Text=reading?"Распознаю…":(filter?"Вопросов":"Фраз")+"  ·  "+n;
        B("Filter").Content=filter?"Вопросы":"Все фразы";
        B("Filter").Foreground=UI.Ink(filter?"Mint":"Muted");
        See("Quiet",n==0);
        if(n>0)return;
        T("ListenTitle").Text=reading?"Распознаю речь…":filter?"Вопросов пока нет":running?"Слушаю…":"Начните разговор";
        T("ListenHint").Text=reading?"Текст появится после обработки звука.":filter?"Нажмите «Вопросы», чтобы вернуться ко всем фразам.":running?"Сделайте небольшую паузу, чтобы завершить фразу.":"Нажмите «Начать» или загрузите запись.\nЗдесь появятся фразы на украинском,\nрусском и английском.";
    }
    void RenderAll(){
        CloseWords();
        var lines=At<StackPanel>("Lines");lines.Children.Clear();
        foreach(var item in meeting.Speech)Draw(item);
        UpdateEmpty();At<ScrollViewer>("Log").ScrollToEnd();
    }
    void EditPhrase(Phrase p,string text,bool undo=false){
        if(!meeting.Speech.Contains(p)||(!undo&&String.IsNullOrWhiteSpace(text)))return;
        CloseWords();
        var old=p.Text;
        p.Edit(text,undo);
        if(old==p.Text)return;
        dirty=true;
        // A queued auto-answer for the old text must not run after a correction.
        for(int n=pending.Count;n>0;n--){
            var job=pending.Dequeue();
            if(job.Origin!=p)pending.Enqueue(job);
        }
        if(requestedEdit==p){requestedEdit=null;See("Notice",false);}
        var lines=At<StackPanel>("Lines");
        if(filter&&!p.Question){
            filter=false;RenderAll();
            Later(()=>{
                var changed=lines.Children.Cast<FrameworkElement>().FirstOrDefault(el=>el.Tag==p);
                if(changed!=null)changed.BringIntoView();
            });
            return;
        }
        int index=lines.Children.Cast<FrameworkElement>().ToList().FindIndex(el=>el.Tag==p);
        if(index<0){RenderAll();return;}
        lines.Children.RemoveAt(index);Draw(p,index);UpdateEmpty();
        var line=(FrameworkElement)lines.Children[index];
        Later(()=>{if(line.IsLoaded)line.BringIntoView();});
    }
    void Draw(Phrase p,int at=-1){
        if(filter&&!p.Question)return;
        var card=new StackPanel{Margin=new Thickness(0,9,0,0)};
        var head=new DockPanel{LastChildFill=false};
        var source=UI.Txt(p.Source,13,p.Source=="Микрофон"?"Mint":"Lila",true);
        if(!String.IsNullOrEmpty(p.Device))source.ToolTip=p.Device;
        UI.Put(head,source,Dock.Left);
        var meta=UI.Txt("   "+p.Time+"   ·   "+Options.Label(p.Lang),12,"Muted");UI.Put(head,meta,Dock.Left);
        var ask=UI.Btn("\uE72A",()=>OpenLine(p),"Icon","Открыть ответ или получить новый");ask.Foreground=UI.Ink(p.Question?"Mint":"Muted");
        UI.Put(head,ask,Dock.Right);
        UI.Put(head,UI.Btn("\uE70F",()=>{
            string text=UI.Edit(Win,"Правка фразы",p.Text);
            if(text!=null)EditPhrase(p,text);
        },"Icon","Исправить расшифровку"),Dock.Right);
        card.Children.Add(head);
        var content=UI.Selectable(p.Text,15);content.Margin=new Thickness(0,1,2,0);card.Children.Add(content);
        EnableWordClick(content,p);
        if(p.Edited){
            var actions=new DockPanel{Margin=new Thickness(0,9,0,0)};
            var reply=UI.Btn("Ответить",()=>OpenLine(p),"Primary","Ответить на исправленную фразу");
            reply.Padding=new Thickness(12,5,12,5);reply.FontSize=13;UI.Put(actions,reply,Dock.Right);
            if(p.UndoText!=null){
                var undo=UI.Btn("Отменить",()=>EditPhrase(p,null,true),"Ghost","Вернуть предыдущий текст");
                undo.FontSize=13;undo.Margin=new Thickness(0,0,5,0);UI.Put(actions,undo,Dock.Right);
            }
            actions.Children.Add(UI.Txt("Исправлено",12.5,"Mint",true));card.Children.Add(actions);
        }
        var border=new Border{Tag=p,BorderThickness=new Thickness(0,0,0,1),BorderBrush=UI.Ink("Line"),Padding=new Thickness(4,0,2,13),Child=card};
        var lines=At<StackPanel>("Lines");
        if(at<0)lines.Children.Add(border);else lines.Children.Insert(at,border);
    }
    void Send(){
        if(busy){cancelled=true;pending.Clear();requestedEdit=null;See("Notice",false);if(answerStop!=null)answerStop.Cancel();return;}
        string q=Box("Prompt").Text.Trim();if(q.Length==0){AskLast();return;}
        Box("Prompt").Clear();Request(q,Language.Guess(q),false);
    }
    Turn Current(){return pos>=0&&pos<meeting.Chat.Count?meeting.Chat[pos]:null;}
    void Retry(){var t=Current();if(t!=null)Request(t.Question,Language.Guess(t.Question),t.Question=="Итоги встречи");}
    void ShowTurn(int index){
        StopVoice();
        pos=index;var t=Current();
        See("Ready",t==null&&!busy);See("Conversation",busy||t!=null);
        if(busy&&t==null){T("Question").Text=activeQuestion;Box("Answer").Text=draft;T("Position").Text="Запрос";}
        if(t!=null){
            T("Question").Text=t.Question;Box("Answer").Text=t.Answer;
            T("Position").Text=(pos+1)+" / "+meeting.Chat.Count;
            T("Position").ToolTip=T("Question").ToolTip=t.Engine+t.Timing;
            At<ScrollViewer>("Reading").ScrollToTop();
        }
        RefreshNav();
    }
    void RefreshNav(){
        var t=Current();
        if(t!=null)T("Position").Text=(pos+1)+" / "+meeting.Chat.Count+(busy?"  …":"");
        B("Prev").IsEnabled=pos>0;B("Next").IsEnabled=pos+1<meeting.Chat.Count+(busy?1:0);
        B("Next").Foreground=UI.Ink(B("Next").IsEnabled?"Mint":"Muted");
        B("Next").ToolTip=busy&&pos+1==meeting.Chat.Count?"Открыть текущий запрос":"Следующий ответ";
        foreach(var id in new[]{"Detach","Copy"})B(id).IsEnabled=t!=null;
        B("Retry").IsEnabled=B("Read").IsEnabled=!busy&&t!=null;
        foreach(var id in new[]{"Summary","Ask","Quick"})B(id).IsEnabled=!busy;
        B("Send").Content=busy?"\uE71A":"\uE74A";B("Send").ToolTip=busy?"Остановить ответ и очистить очередь":"Спросить   Enter";
    }
    async void Request(string q,string lang,bool summary,bool auto=false,Phrase origin=null){
        if(auto&&(meeting.Chat.Any(t=>PhraseKey(t.Question)==PhraseKey(q))||pending.Any(j=>PhraseKey(j.Q)==PhraseKey(q))||(busy&&PhraseKey(activeQuestion)==PhraseKey(q))))return;
        if(busy){
            if(auto&&pending.Count<5)pending.Enqueue(new Job{Q=q,Language=lang,Summary=summary,Auto=auto,Origin=origin});
            else Warn(auto?"Очередь ответов заполнена. Фраза осталась в расшифровке.":"Один ответ уже готовится. Дождитесь его или остановите генерацию.");
            return;
        }
        See("Notice",false);
        var next=new Job{Q=q,Language=lang,Summary=summary,Auto=auto,Origin=origin};
        while(next!=null&&!leaving){
            var options=cfg.Copy();busy=true;cancelled=false;
            string engine=CodexModels.Caption(options);
            activeQuestion=next.Q;draft=engine+" готовит ответ…";
            if(next.Auto&&Current()!=null&&!options.FollowAuto&&!mini)RefreshNav();
            else {ShowTurn(meeting.Chat.Count);At<ScrollViewer>("Reading").ScrollToTop();T("Position").ToolTip=engine;}
            bool completed=false;
            using(var stop=CancellationTokenSource.CreateLinkedTokenSource(life.Token)){
                answerStop=stop;stop.CancelAfter(CodexModels.TimeoutMs(options,next.Summary));
                try{
                    string langId=next.Summary&&meeting.Speech.Count>0?meeting.Speech.GroupBy(p=>p.Lang).OrderByDescending(g=>g.Count()).First().Key:next.Language;
                    string rules=Engines.Rules(options,langId,next.Summary);
                    string input=Engines.Input(meeting,options,next.Q,next.Summary);
                    // The free plan accepts about 8000 tokens a minute.
                    int part=options.Api&&options.Groq?10000:36000;
                    if(input.Length>part*4/3&&next.Summary){
                        var notes=new StringBuilder();
                        for(int n=0;n<input.Length;n+=part){
                            draft="Обрабатываю часть "+(n/part+1)+" из "+((input.Length+part-1)/part)+"…";
                            notes.AppendLine(await Engines.Answer(rules,input.Substring(n,Math.Min(part,input.Length-n)),options,null,stop.Token));
                        }
                        input="Объедини итоги всех частей в общий отчёт.\n"+notes.ToString();
                    }
                    var latency=System.Diagnostics.Stopwatch.StartNew();
                    long first=-1;
                    var answer=await Engines.Answer(rules,input,options,partial=>{
                        if(first<0&&!String.IsNullOrWhiteSpace(partial))first=latency.ElapsedMilliseconds;
                        Later(()=>{if(answerStop==stop){draft=partial;if(Current()==null)Box("Answer").Text=partial;}});
                    },stop.Token);
                    if(leaving)return;
                    if(options.Api&&options.Groq&&!String.IsNullOrEmpty(options.ActualModel))engine="Groq · "+options.ActualModel;
                    if(!options.Api&&!String.IsNullOrWhiteSpace(options.ActualModel)){
                        engine=CodexModels.Name(options.ActualModel)+" · "+CodexModels.Label(String.IsNullOrEmpty(options.ActualEffort)?CodexModels.Effective(options):options.ActualEffort);
                    }
                    string timing=first<0?"":"\nНачало ответа за "+(first/1000.0).ToString("0.00")+" с после отправки";
                    var result=new Turn{Question=next.Q,Answer=answer,Time=TimeText(),Engine=engine,Timing=timing};
                    meeting.Chat.Add(result);dirty=true;completed=true;
                    if((options.Pop||mini)&&Current()==result)Float(result);
                }catch(Exception ex){
                    if(leaving)return;
                    pending.Clear();
                    if(!cancelled)Warn(stop.IsCancellationRequested?"Ответ занял слишком много времени. Повторите запрос.":ex.GetBaseException().Message);
                    if(!next.Auto&&!next.Summary&&(next.Origin==null||next.Origin.Text==next.Q)&&Box("Prompt").Text.Length==0)Box("Prompt").Text=next.Q;
                }finally{
                    busy=false;answerStop=null;
                    if(!leaving){
                        if(Current()==null)ShowTurn(meeting.Chat.Count-1);
                        else if(completed&&pos==meeting.Chat.Count-1)ShowTurn(pos);
                        else RefreshNav();
                    }
                }
            }
            if(requestedEdit!=null){
                var p=requestedEdit;requestedEdit=null;See("Notice",false);
                next=new Job{Q=p.Text,Language=p.Lang,Origin=p};
            }else next=pending.Count>0?pending.Dequeue():null;
        }
    }
    void StopVoice(){
        if(voice!=null){voice.SpeakAsyncCancelAll();voice.Dispose();voice=null;}
        B("Read").Content="\uE767";
    }
    void Speak(){
        if(voice!=null){StopVoice();return;}
        var t=Current();if(t==null)return;
        if(running){Warn("Остановите захват звука перед чтением вслух, чтобы голос программы не попал в расшифровку.");return;}
        try{
            var synth=new SpeechSynthesizer();voice=synth;var lang=Language.Guess(t.Answer);
            var chosen=synth.GetInstalledVoices().FirstOrDefault(x=>x.Enabled&&x.VoiceInfo.Culture.TwoLetterISOLanguageName==lang);
            if(chosen==null&&lang!=""){StopVoice();Warn("В Windows не найден голос для языка «"+Options.Label(lang)+"».");return;}
            if(chosen!=null)synth.SelectVoice(chosen.VoiceInfo.Name);
            B("Read").Content="\uE71A";
            synth.SpeakCompleted+=(s,e)=>Later(()=>{if(voice==synth)StopVoice();});
            synth.SpeakAsync(t.Answer);
        }catch(Exception ex){StopVoice();Warn(ex.Message);}
    }
    void Float(Turn t){
        if(t==null)return;
        var p=new DockPanel();
        var w=UI.Popup(Win,"Ответ   ·   "+t.Engine,475,364,p,true);w.Opacity=cfg.Alpha/100.0;
        var tools=new DockPanel{LastChildFill=false,Margin=new Thickness(0,10,0,0)};
        UI.Put(tools,UI.Btn("Копировать",()=>UI.ClipboardText(t.Answer),"Ghost"),Dock.Left);
        UI.Put(tools,UI.Btn("Уточнить",()=>{FocusPrompt();Box("Prompt").Text="По поводу «"+t.Question+"» — ";Box("Prompt").CaretIndex=Box("Prompt").Text.Length;}),Dock.Right);
        UI.Put(p,tools,Dock.Bottom);
        var text=new StackPanel();var q=UI.Txt(t.Question,15,"Lila",true);q.Margin=new Thickness(0,0,0,12);text.Children.Add(q);
        text.Children.Add(UI.Selectable(t.Answer,cfg.TextSize));p.Children.Add(UI.Scroll(text));
        w.WindowStartupLocation=WindowStartupLocation.Manual;w.ShowActivated=false;
        w.Left=Math.Max(SystemParameters.WorkArea.Left,Math.Min(SystemParameters.WorkArea.Right-w.Width,Win.Left+Win.ActualWidth-w.Width-10));
        w.Top=Math.Max(SystemParameters.WorkArea.Top,Math.Min(SystemParameters.WorkArea.Bottom-w.Height,Win.Top+(mini?Win.ActualHeight+7:100)));
        w.Show();
    }
 }
}
