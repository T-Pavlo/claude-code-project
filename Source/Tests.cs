using System;
using System.IO;
using System.Threading;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Controls;
using NAudio.Wave;
using NAudio.CoreAudioApi;
using System.Linq;
namespace Prompter {
    public static class Tests {
        static void ThemeTest(){
            Vault.Root=Path.GetFullPath("work/test/v17profile");
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            app.Resources=(ResourceDictionary)UI.Resource("Theme.xaml");
            var original=new Options();
            var settings=new Settings(null,original,false);
            settings.Select(5);
            var surface=(FrameworkElement)settings.Win.Content;
            Layout(surface,747,622,"theme17");
            settings.LoadPicture("work/test/theme17.png");
            Check(settings.pendingPicture!=null&&original.Picture==2,"non-destructive preview");
            settings.shade.Value=62;settings.fit.SelectedIndex=1;
            var opt=settings.CollectOptions();
            Check(opt.Picture==1&&opt.Fit==1&&opt.Shade==62,"custom picture settings");
            settings.LoadPicture(typeof(Tests).Assembly.Location);
            Check(opt.Picture==1&&settings.pendingPicture!=null,"invalid file keeps preview");
            Check(settings.SavePicture()&&Backdrop.Read(1).PixelWidth==747,"encrypted custom photo load");
            settings.hidePicture.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(settings.pictureSample.Background==null&&Backdrop.Read(2)==null&&opt.Picture==2,"disable background");
            settings.Select(0);settings.Compute.SelectedIndex=2;
            var timer=System.Diagnostics.Stopwatch.StartNew();
            while(!settings.Adapter.IsEnabled&&timer.ElapsedMilliseconds<12000){
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background,new Action(()=>{}));
                Thread.Sleep(20);
            }
            if(settings.Adapter.Items.Count>1)settings.Adapter.SelectedIndex=1;
            Layout(surface,747,622,"acceleration17");
            var saved=settings.CollectOptions();
            Vault.Write(Vault.Config,saved);
            var read=Vault.Read<Options>(Vault.Config);
            Check(read.Shade==62&&read.Fit==1&&read.Acceleration=="vulkan"&&read.AdapterName==saved.AdapterName,"settings round trip "+read.AdapterName);
        }
        static void BackendTest(string mode,string model,string device){
            var cfg=new Options{Acceleration=mode,Input=1,CompactModel=model=="small",FullModel=model=="large"};
            if(device=="missing")cfg.AdapterName="UNAVAILABLE GPU";
            else if(device!="")cfg.AdapterName=SpeechPool.ListCards(mode).Single(x=>x.IndexOf(device,StringComparison.OrdinalIgnoreCase)>=0);
            using(var timeout=new CancellationTokenSource(125000)){
                for(int i=0;i<2;i++){
                    var sw=System.Diagnostics.Stopwatch.StartNew();
                    var sample=File.ReadAllBytes("work/test/physics1.wav");
                    var result=SpeechPool.Decode(sample,cfg,timeout.Token);
                    Console.WriteLine(mode+" "+model+" "+SpeechPool.Status+" | "+SpeechPool.Detail+" | "+sw.ElapsedMilliseconds+" ms | "+result.Text);
                    Check(result.Text.Length>5&&result.Lang=="uk","transcription");
                    if(device=="missing")Check(SpeechPool.Status.EndsWith("CPU"),"missing device fallback");
                    else if(mode!="auto")Check(SpeechPool.Status==SpeechPool.Label(mode),"requested backend");
                    if(device!=""&&device!="missing")Check(SpeechPool.Detail.Contains(cfg.AdapterName),"requested GPU");
                }
            }
        }
        static void Benchmark(){
            var samples=new[]{
                new[]{"uk","Що таке рідно?","рідно","рідина"},
                new[]{"uk","Що таке гусина?","гусина","густина"},
                new[]{"ru","Как устроена малекула?","малекула","молекула"},
                new[]{"ru","Из чего сделан карандош?","карандош","карандаш"},
                new[]{"en","How much flower do we need for bread?","flower","flour"},
                new[]{"en","Where is the fone?","fone","phone"},
                new[]{"en","I want to sea the ocean.","sea","see"},
                new[]{"uk","Як знайти швиткість?","швиткість","швидкість"},
                new[]{"uk","Що таке гравитація?","гравитація","гравітація"},
                new[]{"ru","Как зарядить тилифон?","тилифон","телефон"},
                new[]{"ru","Где мой веласипед?","веласипед","велосипед"},
                new[]{"en","See you at knight.","knight","night"},
                new[]{"en","Let us meat later.","meat","meet"}};
            var times=new System.Collections.Generic.List<double>();
            int hits=0;
            for(int i=0;i<11;i++)foreach(var sample in samples){
                var t=Correction.At(sample[1],sample[1].IndexOf(sample[2],StringComparison.Ordinal));
                var m=new Meeting();var p=new Phrase{Text=sample[1],Lang=sample[0]};m.Speech.Add(p);
                var timer=System.Diagnostics.Stopwatch.StartNew();
                var results=t.Fast(m,p,new Options());
                double ms=timer.Elapsed.TotalMilliseconds;
                if(i==0){
                    Console.WriteLine(sample[2]+" => "+String.Join(", ",results)+" "+ms.ToString("F2")+" ms");
                    if(results.Contains(sample[3]))hits++;
                }else times.Add(ms);
            }
            times.Sort();Console.WriteLine("hits "+hits+"/"+samples.Length+" median "+times[times.Count/2]+" p95 "+times[(int)(times.Count*.95)]);
        }
        static void CorrectionTest(bool online){
            var cfg=new Options();
            var meet=new Meeting();
            var phrase=new Phrase{Text="«Повтори,  слово, слово!»",Lang="ru",Source="Система"};
            meet.Speech.Add(phrase);
            var selected=Correction.At(phrase.Text,phrase.Text.LastIndexOf("слово")+4);
            Check(selected.Word=="слово"&&selected.Replace(phrase.Text,"снова")=="«Повтори,  слово, снова!»","one occurrence, spaces and punctuation");
            Check(Correction.At(phrase.Text,0)==null&&Correction.At(phrase.Text,10)==null&&Correction.At(phrase.Text,phrase.Text.Length)==null,"ignore punctuation");
            Check(selected.Replace("изменено","два")==null&&selected.Replace(phrase.Text,"два слова")==null,"stale and invalid substitutions");
            foreach(string s in new[]{"об’єм","півʼяблука","зв'язок","по-русски","isn't","Wi-Fi","3D","п'ять","X‑ray"}){
                Check(Correction.At("("+s+")",2).Word==s,"token "+s);
            }
            var parsed=Correction.Parse("~~~json\n[\"слово\", \"слова\", \"Слова\", \"снова\", \"не слово\", \"<tag>\",null, 3]\n~~~");
            Check(String.Join(",",selected.Choices(parsed))=="слова,снова","validate and deduplicate");
            Check(Correction.Parse("not a suggestion").Length==0,"reject prose");
            phrase.Edit(selected.Replace(phrase.Text,"снова"));
            Check(phrase.Edited&&meet.Export().Contains("слово, снова!"),"edited transcript export");
            var saved=Vault.Json().Deserialize<Meeting>(Vault.Json().Serialize(meet));
            Check(saved.Speech[0].Edited&&saved.Speech[0].Text==phrase.Text&&saved.Speech[0].UndoText==null,"saved correction");
            phrase.Edit(null,true);Check(!phrase.Edited&&phrase.Text==selected.Original,"undo");
            cfg.Glossary="молекула, электричество";
            phrase.Text="Что такое малекула?";
            Check(Correction.At(phrase.Text,11).Local(meet,phrase,cfg).Contains("молекула"),"local glossary");
            meet.Speech.Insert(0,new Phrase{Text="Изучаем молекулу и атомы."});
            meet.Speech.Add(new Phrase{Text="Уточните вопрос."});
            var token=Correction.At(phrase.Text,11);string data=token.Input(meet,phrase,cfg);
            Check(data.Contains("атомы")&&data.Contains("Уточните")&&!data.Contains("электричество"),"nearby phrases, local glossary stays local");
            cfg.Memory=0;Check(!token.Input(meet,phrase,cfg).Contains("атомы"),"context limit");
            if(!online)return;
            cfg.Memory=8;
            cfg.CodexModel="gpt-6.2-sol";
            if(File.Exists("work/test/catalog.json"))CodexModels.Items=Vault.Json().Deserialize<ModelSpec[]>(File.ReadAllText("work/test/catalog.json"));
            foreach(string[] sample in new[]{
                new[]{"uk","Встреча прошла вчера.","Що таке рідно?","рідно","рідина"},
                new[]{"ru","Рассматриваем электрическую цепь.","Как измерить силу тока амперметрам?","амперметрам","амперметром"},
                new[]{"en","The recipe calls for wheat and yeast.","How much flower do we need for this bread?","flower","flour"}}){
                meet=new Meeting();
                if(sample[1]!="")meet.Speech.Add(new Phrase{Text=sample[1]});
                var q=new Phrase{Text=sample[2],Lang=sample[0]};meet.Speech.Add(q);
                var t=Correction.At(q.Text,q.Text.IndexOf(sample[3],StringComparison.Ordinal));
                using(var timeout=new CancellationTokenSource(40000)){
                    var watch=System.Diagnostics.Stopwatch.StartNew();
                    var choices=t.Choices(Correction.Suggest(t.Input(meet,q,cfg),cfg,timeout.Token).GetAwaiter().GetResult()).ToArray();
                    Console.WriteLine("context "+watch.ElapsedMilliseconds+" ms");
                    Console.WriteLine(q.Lang+"  "+String.Join(", ",choices));
                    File.WriteAllText("work/test/suggestions-"+q.Lang+".json",Vault.Json().Serialize(choices));
                    Check(choices.Contains(sample[4]),"expected suggestion");
                    q.Edit(t.Replace(q.Text,sample[4]));
                    Check(q.Question&&Engines.Input(meet,cfg,q.Text,false).EndsWith(q.Text+Environment.NewLine),"corrected question input");
                }
            }
        }
        static void Layout(FrameworkElement element,int width,int height,string label){
            element.Measure(new Size(width,height));element.Arrange(new Rect(0,0,width,height));element.UpdateLayout();
            var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            bitmap.Render(element);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
            using(var file=File.Create("work/test/"+label+".png"))png.Save(file);
        }
        static void WordUI(bool live){
            // Exercise the WPF controls in memory. No HWND, sound capture or mouse input.
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            app.Resources=(ResourceDictionary)UI.Resource("Theme.xaml");
            if(File.Exists("work/test/catalog.json"))CodexModels.Items=Vault.Json().Deserialize<ModelSpec[]>(File.ReadAllText("work/test/catalog.json"));
            var desktop=new Desktop(true);
            var root=desktop.Win;
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            var meeting=new Meeting();
            var p=new Phrase{Text="Що таке рідно?",Time="00:03",Source="Система",Lang="uk",Question=true};
            meeting.Speech.Add(p);
            meeting.Speech.Add(new Phrase{Text="Можете навести приклад?",Time="00:09",Source="Система",Lang="uk",Question=true});
            meeting.Chat.Add(new Turn{Question=p.Text,Answer="Попередня відповідь",Engine="Codex"});
            typeof(Desktop).GetMethod("SwitchMeeting",flags).Invoke(desktop,new object[]{meeting});
            var lines=(StackPanel)root.FindName("Lines");
            var body=(Grid)root.FindName("Body");
            var surface=(FrameworkElement)root.Content;
            var cfg=(Options)typeof(Desktop).GetField("cfg",flags).GetValue(desktop);
            cfg.Input=1;cfg.CodexEffort="low";cfg.CodexModel="gpt-6.3-astra";
            typeof(Desktop).GetMethod("ApplyOptions",flags).Invoke(desktop,null);
            Layout(surface,1060,700,"before-word");
            var box=(TextBox)((StackPanel)((Border)lines.Children[0]).Child).Children[1];
            var word=Correction.At(p.Text,10);
            var rect=box.GetRectFromCharacterIndex(10);
            if(!rect.IsEmpty){
                var pt=new Point(rect.Left+1,rect.Top+rect.Height*.5);
                var hit=Correction.At(box.Text,box.GetCharacterIndexFromPoint(pt,false));
                Check(hit!=null&&hit.Word==word.Word,"word hit test");
            }
            string[] choices=File.Exists("work/test/suggestions-uk.json")?
                Vault.Json().Deserialize<string[]>(File.ReadAllText("work/test/suggestions-uk.json")):new[]{"рідина","рідня"};
            var menu=new WordMenu(word,word.Fast(meeting,p,cfg),text=>typeof(Desktop).GetMethod("EditPhrase",flags).Invoke(desktop,new object[]{p,text,false}),CancellationToken.None);
            menu.ShowChoices(choices,"");
            menu.View.HorizontalAlignment=HorizontalAlignment.Left;menu.View.VerticalAlignment=VerticalAlignment.Top;
            menu.View.Margin=new Thickness(98,136,0,0);
            body.Children.Add(menu.View);
            box.Select(word.Offset,word.Word.Length);
            Layout(surface,1060,700,"word-options");
            var candidate=menu.Quick.Single(b=>Convert.ToString(b.Content)=="рідина");
            candidate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            body.Children.Remove(menu.View);
            Check(p.Text=="Що таке рідина?"&&p.Edited&&meeting.Chat.Count==1,"WPF choice edits only one phrase, no auto request");
            var first=(StackPanel)((Border)lines.Children[0]).Child;
            Check(((TextBox)first.Children[1]).Text==p.Text,"visible corrected phrase");
            var bar=(DockPanel)first.Children[2];
            var reply=bar.Children.OfType<Button>().Single(b=>Convert.ToString(b.Content)=="Ответить");
            var manual=new WordMenu(word,new string[0],s=>Check(s==p.Text,"manual replacement"),CancellationToken.None);
            manual.Custom.Text="два слова";Check(!manual.Apply.IsEnabled,"manual validation");
            manual.Custom.Text="рідина";manual.Apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(live){
                var frame=new DispatcherFrame();
                var limit=System.Diagnostics.Stopwatch.StartNew();
                var poll=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(80)};
                poll.Tick+=(s,e)=>{
                    if(!(bool)typeof(Desktop).GetField("busy",flags).GetValue(desktop)||limit.ElapsedMilliseconds>50000)frame.Continue=false;
                };
                root.Dispatcher.BeginInvoke(new Action(()=>{
                    reply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    poll.Start();
                }));
                Dispatcher.PushFrame(frame);poll.Stop();
                Console.WriteLine(((TextBlock)root.FindName("NoticeText")).Text);
                Check(meeting.Chat.Count==2&&meeting.Chat.Last().Question==p.Text&&meeting.Chat.Last().Answer.Length>0,"real response to corrected question");
                Console.WriteLine(meeting.Chat.Last().Answer);
                Check(((TextBox)root.FindName("Answer")).Text==meeting.Chat.Last().Answer,"shows new answer");
                reply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(meeting.Chat.Count==2&&!(bool)typeof(Desktop).GetField("busy",flags).GetValue(desktop),"reuses corrected answer");
            }
            Layout(surface,1060,700,"word-result");
            Layout(surface,904,536,"word-small");
            bar.Children.OfType<Button>().Single(b=>Convert.ToString(b.Content)=="Отменить").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(p.Text==word.Original&&!p.Edited,"undo button restores original");
            app.Shutdown();
        }
        static void Pipeline(){
            // Paced PCM fixture. No audio devices, windows or meeting data.
            var cfg=new Options{Input=1,FullModel=true,Glossary="об'єм",CodexModel="gpt-6.3-astra",CodexEffort="low"};
            using(var stop=new CancellationTokenSource(60000)){
                try{
                    CodexStream.Warm(cfg,stop.Token);
                    var source=File.ReadAllBytes("work/test/physics1.wav");
                    SpeechPool.Decode(source,cfg,stop.Token);
                    byte[] clip=null;
                    var time=new System.Diagnostics.Stopwatch();
                    int end=0;
                    using(var gate=new Segmenter(cfg,b=>clip=b,true)){
                        Check(gate.UsingSilero,"Silero");
                        time.Start();
                        for(int j=0;j<(source.Length-44)/2+24000&&clip==null;j++){
                            double v=j<(source.Length-44)/2?BitConverter.ToInt16(source,44+j*2)/32768.0:0;
                            if(Math.Abs(v)>.015)end=j/16;
                            if(j%320==319){
                                int delay=(j+1)/16-(int)time.ElapsedMilliseconds;
                                if(delay>0)Thread.Sleep(delay);
                            }
                            gate.Add(.04*v);
                        }
                    }
                    Check(clip!=null,"gate");
                    long pause=time.ElapsedMilliseconds-end;
                    var speech=SpeechPool.Decode(clip,cfg,stop.Token);
                    long decoded=time.ElapsedMilliseconds-end;
                    Console.WriteLine(speech.Text);
                    Check(Language.IsQuestion(speech.Text)&&speech.Lang=="uk","question");
                    var meeting=new Meeting();
                    meeting.Speech.Add(new Phrase{Text=speech.Text,Lang=speech.Lang,Time="00:03",Source="Система",Question=true});
                    long first=-1;
                    var response=Engines.Answer(Engines.Rules(cfg,speech.Lang,false),Engines.Input(meeting,cfg,speech.Text,false),cfg,
                        s=>{if(first<0&&!String.IsNullOrWhiteSpace(s))first=time.ElapsedMilliseconds-end;},stop.Token).GetAwaiter().GetResult();
                    Console.WriteLine("pause {0} ASR {1} TTFT {2} end-to-first {3} end-to-final {4} ms",pause,decoded-pause,first-decoded,first,time.ElapsedMilliseconds-end);
                    Check(first>decoded&&response.Length>10&&!CodexStream.Fallback,"streamed pipeline");
                }finally{stop.Cancel();SpeechPool.Shutdown();CodexStream.Shutdown();}
            }
        }
        static void Physics(){
            var cfg=new Options{Input=1};
            var random=new Random(45);
            byte[] clip=null;int count=0;
            var clips=new System.Collections.Generic.List<byte[]>();
            using(var segment=new Segmenter(cfg,b=>{clip=b;count++;},true)){
                Check(segment.UsingSilero,"Silero 6.2.0 active");
                Check(segment.IdleLimit==720,"adaptive gap");
                var original=cfg.Copy();original.Silero=false;original.Adaptive=false;
                using(var fixedGap=new Segmenter(original,b=>{}))Check(fixedGap.IdleLimit==900,"fixed pause");
                var still=new System.Collections.Generic.List<short>();
                for(int k=0;k<16000;k++)still.Add((short)(1000*Math.Sin(.16*k)));
                NoiseFilter.Reduce(still,5000);Check(still.Average(v=>Math.Abs((double)v))<430,"filter reduces steady tone");
                for(int j=0;j<48000;j++)segment.Add(.007*Math.Sin(j*.16)+.001*random.NextDouble());
                segment.Flush();Check(count==0,"stationary noise ignored");
                for(int i=0;i<3;i++){
                    var wav=File.ReadAllBytes("work/test/physics"+i+".wav");
                    int end=0;clip=null;
                    for(int j=0;j<(wav.Length-44)/2+20000;j++){
                        double v=j<(wav.Length-44)/2?BitConverter.ToInt16(wav,44+j*2)/32768.0:0;
                        if(Math.Abs(v)>.015)end=j;
                        segment.Add((i==1?.04:1)*v);
                        if(clip!=null){Console.WriteLine("tail "+(j-end)/16+" ms");break;}
                    }
                    Check(clip!=null&&count==i+1&&segment.UsingSilero,"speech "+i+" segmented");
                    clips.Add(clip);
                }
                var noisy=File.ReadAllBytes("work/test/physics1.wav");
                clip=null;
                for(int j=0;j<(noisy.Length-44)/2+20000;j++){
                    double v=j<(noisy.Length-44)/2?BitConverter.ToInt16(noisy,44+j*2)/32768.0:0;
                    segment.Add(v+.005*Math.Sin(j*.11)+.003*(random.NextDouble()-.5));
                }
                Check(clip!=null&&count==4&&segment.UsingSilero,"speech over background noise");
                clips.Add(clip);
            }
            try{
                foreach(bool large in new[]{false,true}){
                    cfg.FullModel=large;
                    for(int pass=0;pass<2;pass++){
                        cfg.Glossary=pass==0?"":"об'єм";
                        cfg.Previous="";cfg.PriorLanguage="";
                        for(int i=0;i<clips.Count;i++){
                            var timer=System.Diagnostics.Stopwatch.StartNew();
                            var t=SpeechPool.Decode(clips[i],cfg,CancellationToken.None);
                            Console.WriteLine("{0} {1} {2} {3} ms {4} {5}",cfg.Mode(),pass,i,timer.ElapsedMilliseconds,t.Lang,t.Text);
                            if(t.Text.Length<4)throw new Exception("empty transcript");
                            cfg.Previous=t.Text;cfg.PriorLanguage=t.Lang;
                        }
                    }
                }
            }finally{SpeechPool.Shutdown();}
        }
        static void Catalog(bool generate){
            var models=CodexModels.Query();CodexModels.Items=models;CodexModels.Live=true;
            Console.WriteLine("Codex: "+models.Count(x=>!x.hidden)+" visible, "+models.Count(x=>x.hidden)+" additional");
            var opt=new Options();int tests=0;
            foreach(var model in models){
                CodexModels.Choose(opt,model.model);
                Console.WriteLine(model.Title()+"  "+String.Join(", ",model.Levels()));
                foreach(var level in model.Levels()){
                    opt.CodexEffort=level;
                    if(CodexModels.Flags(opt)!=" --model "+model.model+" -c model_reasoning_effort="+level)throw new Exception("CLI parameters");
                    tests++;
                }
            }
            Check(tests>0,"model and effort pairs "+tests);
            File.WriteAllText("work/test/catalog.json",Vault.Json().Serialize(models));
            if(!generate)return;
            var second=models.First(x=>!x.hidden&&!x.isDefault&&x.Levels().Contains("medium"));
            CodexModels.Choose(opt,second.model);opt.CodexEffort="medium";
            using(var ct=new CancellationTokenSource(90000)){
                string r=Engines.Answer("Reply with OK only. Do not use tools.","Test",opt,null,ct.Token).GetAwaiter().GetResult();
                Console.WriteLine("CLI reported "+opt.ActualModel+" / "+opt.ActualEffort+" / "+r);
                Check(opt.ActualModel==second.model&&opt.ActualEffort==opt.CodexEffort&&r.Length>0,"actual response metadata");
            }
        }
        static void Pick(ModelPicker ui,string id){
            var item=ui.Entries.Children.OfType<Button>().Single(b=>Convert.ToString(b.Tag)==id);
            item.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        static void OpenMenu(ModelPicker ui,bool levels){
            var b=levels?ui.EffortButton:ui.ModelButton;
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            b.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
            Check(ui.Menu.IsOpen,"open "+b.Name);
        }
        static void PreviewMenu(Window w,ModelPicker picker,bool levels,string file){
            OpenMenu(picker,levels);
            var grid=(Grid)w.FindName("Body");
            var popup=picker.MenuBody;
            popup.UpdateLayout();
            var visual=new RenderTargetBitmap((int)Math.Ceiling(popup.ActualWidth),(int)Math.Ceiling(popup.ActualHeight),96,96,PixelFormats.Pbgra32);
            visual.Render(popup);
            var offset=(levels?picker.EffortButton:picker.ModelButton).TranslatePoint(new Point(0,35),grid);
            picker.Menu.IsOpen=false;
            var shot=new Image{Source=visual,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(Math.Min(grid.ActualWidth-visual.Width-6,offset.X),offset.Y,0,0)};
            Grid.SetColumnSpan(shot,3);grid.Children.Add(shot);Paint(w,file);grid.Children.Remove(shot);
        }
        static void TestPickers(Desktop desktop){
            var ui=desktop.Picker;
            var root=desktop.Win;
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            var cfg=(Options)typeof(Desktop).GetField("cfg",flags).GetValue(desktop);
            var d=CodexModels.Find("");
            Check(d!=null,"default picker item");
            OpenMenu(ui,false);
            Check(ui.Entries.Children.OfType<Button>().Count()==CodexModels.Items.Length+1,"every returned model plus default");
            Pick(ui,d.model);Check(cfg.CodexModel==d.model,"explicit model");
            OpenMenu(ui,true);
            Check(ui.Entries.Children.OfType<Button>().Count()==d.Levels().Count()+1,"effort list matches selected model");
            Pick(ui,"xhigh");Check(cfg.CodexEffort=="xhigh","choose very high");
            PreviewMenu(root,ui,false,"model-menu");
            PreviewMenu(root,ui,true,"level-menu");
            var testDir=Path.Combine("work","test","pickers");
            Vault.Root=Path.GetFullPath(testDir);Vault.Write(Vault.Config,cfg);
            var saved=Vault.Read<Options>(Vault.Config);
            Check(saved.CodexModel==d.model&&saved.CodexEffort=="xhigh","settings round trip");
            var limited=CodexModels.Items.FirstOrDefault(x=>!x.hidden&&!x.Levels().Contains("persistent"));
            if(d.Levels().Contains("persistent")&&limited!=null){
                OpenMenu(ui,true);Pick(ui,"persistent");OpenMenu(ui,false);Pick(ui,limited.model);
                Check(cfg.CodexEffort=="","unsupported level resets to default");
                OpenMenu(ui,true);Check(!ui.Entries.Children.OfType<Button>().Any(b=>(string)b.Tag=="persistent"),"incompatible level not present");
                Pick(ui,"");OpenMenu(ui,false);Pick(ui,"");
                Check(CodexModels.Flags(cfg)=="","both automatic");
            }
            bool rejected=false;
            try{CodexModels.Flags(new Options{CodexModel="bad --extra-option"});}catch(InvalidOperationException){rejected=true;}
            Check(rejected,"reject malformed model argument");
            var prefs=new Settings(root,saved,false);Open(prefs.Win);prefs.Select(3);Paint(prefs.Win,"connection");
            OpenMenu(prefs.Picker,false);Pick(prefs.Picker,CodexModels.Items.First(x=>!x.hidden&&!x.isDefault).model);
            prefs.Win.Close();Check(saved.CodexModel==d.model,"cancel settings leaves selection unchanged");
            var next=new Settings(root,saved,false);next.Select(3);
            var alt=CodexModels.Items.First(x=>!x.hidden&&!x.isDefault);
            next.Win.ContentRendered+=(s,e)=>next.Win.Dispatcher.BeginInvoke(new Action(()=>{
                OpenMenu(next.Picker,false);Pick(next.Picker,alt.model);
                OpenMenu(next.Picker,true);Pick(next.Picker,"medium");
                typeof(Settings).GetMethod("Save",flags).Invoke(next,null);
            }));
            next.Win.WindowStartupLocation=WindowStartupLocation.Manual;next.Win.Left=-28000;next.Win.Top=-28000;
            var applied=next.Show();
            Check(applied!=null&&applied.CodexModel==alt.model&&applied.CodexEffort=="medium"&&applied.Model==saved.Model,"save selected model without changing API model");
        }
        static void RouteTest(){
            var opt=new Options{Mic=false,Input=0};opt.Migrate();
            var targets=Endpoint.Resolve("");
            var captured=new System.Collections.Concurrent.ConcurrentDictionary<string,byte[]>();
            int ok=0;
            try{
                using(var en=new MMDeviceEnumerator())
                using(var listener=new SystemInputs(opt,(bytes,id)=>captured[id]=bytes,Console.WriteLine)){
                    foreach(var item in targets){
                        using(var device=en.GetDevice(item.Id)){
                            float peak=0;
                            for(int i=0;i<15;i++){peak=Math.Max(peak,device.AudioMeterInformation.MasterPeakValue);Thread.Sleep(25);}
                            if(peak>.0003){Console.WriteLine("Busy, skipped");continue;}
                            captured.Clear();
                            using(var input=new WaveFileReader("work/test/physics1.wav"))
                            using(var player=new WasapiOut(device,AudioClientShareMode.Shared,false,70)){
                                var volume=new NAudio.Wave.SampleProviders.VolumeSampleProvider(input.ToSampleProvider()){Volume=.04f};
                                player.Init(volume.ToWaveProvider());player.Play();
                                var timer=System.Diagnostics.Stopwatch.StartNew();
                                while(timer.ElapsedMilliseconds<5300){listener.Poll();Thread.Sleep(40);}
                                listener.Flush();
                                byte[] data;
                                Check(captured.TryGetValue(item.Name,out data),"received PCM via "+item.Name);
                                var before=timer.ElapsedMilliseconds;
                                var t=Engines.Local(data,opt,CancellationToken.None).GetAwaiter().GetResult();
                                Console.WriteLine(SpeechPool.Status+" "+(timer.ElapsedMilliseconds-before)+"ms · "+t.Lang);
                                if(t.Text.Contains("фізичне")&&t.Text.Contains("рідиною")&&Language.IsQuestion(t.Text)&&t.Lang=="uk"){
                                    Console.WriteLine("Ukrainian test question detected");ok++;
                                }else Console.WriteLine("Test phrase did not match");
                            }
                        }
                    }
                }
                Check(ok==targets.Count&&ok>0,"all real outputs passed");
            }finally{SpeechPool.Shutdown();}
        }
        static void EndToEnd(bool ukrainian){
            var a=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            a.Resources=(ResourceDictionary)UI.Resource("Theme.xaml");
            var desktop=new Desktop(true);var root=desktop.Win;Open(root);
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            var m=(Meeting)typeof(Desktop).GetField("meeting",flags).GetValue(desktop);
            var opt=(Options)typeof(Desktop).GetField("cfg",flags).GetValue(desktop);
            opt.Auto=true;((CheckBox)root.FindName("Auto")).IsChecked=true;
            if(ukrainian){
                Press(root,"Mic");opt.OnlyLoop=true;
                ((ComboBox)root.FindName("Language")).SelectedIndex=1;
                ((ComboBox)root.FindName("OutLang")).SelectedIndex=1;
            }
            var frame=new DispatcherFrame();
            var done=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(120)};
            var start=DateTime.UtcNow;
            done.Tick+=(s,e)=>{
                if(m.Chat.Count>0||((Border)root.FindName("Notice")).IsVisible||(DateTime.UtcNow-start).TotalSeconds>60)frame.Continue=false;
            };
            byte[] clip=null;
            var splitter=new Segmenter(opt,chunk=>clip=chunk,true);
            if(ukrainian){
                var sample=File.ReadAllBytes("work/test/physics1.wav");
                for(int i=44;i<sample.Length-1;i+=2)splitter.Add(.04*BitConverter.ToInt16(sample,i)/32768.0);
                for(int i=0;i<20000;i++)splitter.Add(0);
            }else
            using(var data=new MemoryStream())
            using(var voice=new System.Speech.Synthesis.SpeechSynthesizer()){
                voice.SelectVoiceByHints(System.Speech.Synthesis.VoiceGender.Female,System.Speech.Synthesis.VoiceAge.Adult,0,new System.Globalization.CultureInfo("ru-RU"));
                voice.SetOutputToAudioStream(data,new System.Speech.AudioFormat.SpeechAudioFormatInfo(16000,System.Speech.AudioFormat.AudioBitsPerSample.Sixteen,System.Speech.AudioFormat.AudioChannel.Mono));
                voice.Speak("Сколько дней в одной неделе?");
                var bytes=data.ToArray();
                for(int i=0;i<bytes.Length-1;i+=2)splitter.Add(BitConverter.ToInt16(bytes,i)/32768.0);
                for(int i=0;i<20000;i++)splitter.Add(0);
            }
            Check(clip!=null,"synthetic voice in memory");
            root.Dispatcher.BeginInvoke(new Action(()=>typeof(Desktop).GetMethod("Enqueue",flags).Invoke(desktop,new object[]{clip,".wav","Система"})));
            done.Start();Dispatcher.PushFrame(frame);done.Stop();
            Console.WriteLine(((TextBlock)root.FindName("NoticeText")).Text);
            Console.WriteLine(m.Export());
            Check(m.Speech.Count==1&&m.Speech[0].Lang==(ukrainian?"uk":"ru"),"speech detection in WPF");
            Check(m.Chat.Count==1&&m.Chat[0].Answer.Length>0,"automatic response");
            Paint(root,"endtoend");
            Vault.Root=Path.GetFullPath("work/test/profile");
            Vault.Write(Vault.Config,opt);
            Vault.Write(Vault.FileFor(m),m);
            Check(Vault.Read<Meeting>(Vault.FileFor(m)).Export()==m.Export()&&Vault.Read<Options>(Vault.Config).Auto,"protected settings and archive");
            root.Close();a.Shutdown();
        }
        static void Paint(Window w,string label){
            w.UpdateLayout();
            w.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
            w.UpdateLayout();
            var v=(FrameworkElement)w.Content;
            var b=new RenderTargetBitmap((int)v.ActualWidth,(int)v.ActualHeight,96,96,PixelFormats.Pbgra32);
            b.Render(v);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(b));
            using(var fs=File.Create("work/test/"+label+".png"))png.Save(fs);
            Console.WriteLine(label+"  "+v.ActualWidth+" x "+v.ActualHeight);
        }
        static void Open(Window w){
            w.ShowInTaskbar=false;w.ShowActivated=false;w.WindowStartupLocation=WindowStartupLocation.Manual;
            w.Left=-28000;w.Top=-28000;w.Topmost=false;w.Show();
        }
        static void Press(Window w,string label){((Button)w.FindName(label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
        static void UItest(){
            var a=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            a.Resources=(ResourceDictionary)UI.Resource("Theme.xaml");
            if(File.Exists("work/test/catalog.json")){
                CodexModels.Items=Vault.Json().Deserialize<ModelSpec[]>(File.ReadAllText("work/test/catalog.json"));
                CodexModels.Live=true;
            }
            var desk=new Desktop(true);var root=desk.Win;
            Open(root);Paint(root,"home");
            var wizard=new Setup(root,new Options());Open(wizard.Win);Paint(wizard.Win,"wizard");wizard.Win.Close();
            if(CodexModels.Items.Length>0)TestPickers(desk);
            var settings=new Settings(root,new Options(),false);Open(settings.Win);
            for(int i=0;i<5;i++){ settings.Select(i);Paint(settings.Win,"options"+i); }
            settings.Win.Close();
            Press(root,"Mini");Paint(root,"compact");Press(root,"Mini");
            var turn=new Turn{Question="Що таке індекс у базі даних?",Answer="Індекс допомагає швидко знайти потрібні рядки в таблиці. Наприклад, за індексом на стовпці email база може знайти користувача без перегляду всіх записів.",Engine="Codex",Time="00:09"};
            var meet=new Meeting();
            meet.Speech.Add(new Phrase{Text="Давайте начнём с баз данных.",Time="00:02",Source="Микрофон",Lang="ru"});
            meet.Speech.Add(new Phrase{Text=turn.Question,Question=true,Time="00:09",Source="Система",Lang="uk"});
            meet.Speech.Add(new Phrase{Text="Can you give an example?",Question=true,Time="00:19",Source="Система",Lang="en"});
            meet.Chat.Add(turn);
            typeof(Desktop).GetMethod("SwitchMeeting",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(desk,new object[]{meet});
            meet.Chat.Add(new Turn{Question="Next?",Answer="Second",Engine="Test"});
            Press(root,"Next");
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            typeof(Desktop).GetMethod("OpenPhrase",flags).Invoke(desk,new object[]{turn.Question,"uk"});
            Check(((TextBox)root.FindName("Answer")).Text==turn.Answer&&meet.Chat.Count==2,"cached history");
            Check(!Language.IsQuestion("Спасибо?")&&!Language.IsQuestion("Я знаю, что он сказал.")&&Language.IsQuestion("Що таке вода?"),"speech filter");
            Press(root,"Next");Check(((TextBox)root.FindName("Answer")).Text=="Second","next saved answer");
            Press(root,"Prev");
            Paint(root,"talk");Press(root,"Filter");Check(((StackPanel)root.FindName("Lines")).Children.Count==2,"question filter");
            root.Width=root.MinWidth;root.Height=root.MinHeight;Paint(root,"small");
            root.Close();a.Shutdown();
        }
        static void Expect(string part,string what,Func<System.Threading.Tasks.Task<string>> run){
            try{run().GetAwaiter().GetResult();}
            catch(Exception e){Check(e.GetBaseException().Message.Contains(part),what+": "+e.GetBaseException().Message);return;}
            throw new Exception("no error: "+what);
        }
        // Needs the local mock from tools/mock.py
        static void CloudTest(string root){
            Groq.Root=root;
            var cfg=new Options{GroqKey="good"};string shown="";int steps=0;
            Action<string> grow=x=>{shown=x;steps++;};
            string a=Engines.Answer("rules","ordinary",cfg,grow,CancellationToken.None).Result;
            Check(a=="Привіт, світе!"&&shown==a&&steps==3&&cfg.ActualModel==Groq.DefaultModel,"Groq stream");
            a=Engines.Answer("rules","LIMIT",cfg,null,CancellationToken.None).Result;
            Check(a=="Привіт, світе!"&&cfg.ActualModel==Groq.SpareModel,"daily limit switches to the spare model");
            var sw=System.Diagnostics.Stopwatch.StartNew();
            a=Engines.Answer("rules","BUSY",cfg,null,CancellationToken.None).Result;
            Check(a=="Привіт, світе!"&&sw.ElapsedMilliseconds>1900,"short limit is waited out");
            Expect("лимит","long limit is reported",()=>Engines.Answer("rules","EXHAUSTED",cfg,null,CancellationToken.None));
            Check(Engines.Answer("rules","CUT",cfg,null,CancellationToken.None).Result.Contains("прервалась"),"broken stream keeps partial text");
            cfg.GroqKey="bad";Expect("Ключ не подошёл","wrong key",()=>Engines.Answer("rules","x",cfg,null,CancellationToken.None));
            cfg.GroqKey="good";
            var wav=File.ReadAllBytes("work/test/uk.wav");
            var t=Engines.Cloud(wav,".wav",cfg,CancellationToken.None).Result;
            Check(t.Text=="Що таке густина?"&&t.Lang=="uk","multipart speech request");
            cfg.Input=1;t=Engines.Refine(wav,cfg,CancellationToken.None).Result;
            Check(t!=null&&t.Lang=="uk","spare speech model after 429");
            Groq.Root="http://127.0.0.1:9/";
            Check(Engines.Refine(wav,cfg,CancellationToken.None).Result==null&&Engines.RefineError!="","offline keeps local text");
        }
        static void InstallTest(string root){
            Vault.Root=Path.GetFullPath("work/test/install");
            if(Directory.Exists(Vault.Root))Directory.Delete(Vault.Root,true);
            var p=VoicePack.All[1];p.Urls=new[]{root+p.Folder+".zip"};
            string base0=Engines.Base;Engines.Base=Vault.Root;
            Check(!p.Ready,"no model at first");
            int steps=0;string last="";p.Install((x,m)=>{steps++;last=m;},CancellationToken.None);
            Check(p.Ready&&steps>2&&Directory.GetFiles(VoicePack.Store,"*.part").Length==0,"download after a broken connection, verify, unpack");
            Engines.Base=base0;
        }
        static void LightTest(){
            var cfg=new Options{Speech="vosk"};
            foreach(var lang in new[]{"uk","ru","en"}){
                var t=Engines.Local(File.ReadAllBytes("work/test/"+lang+".wav"),cfg,CancellationToken.None).Result;
                Console.WriteLine(t.Lang+"  "+t.Text);Check(t.Lang==lang&&t.Text.Length>10,"light speech, auto language "+lang);
            }
            cfg.Input=2;
            Check(Engines.Local(File.ReadAllBytes("work/test/ru.wav"),cfg,CancellationToken.None).Result.Lang=="ru","fixed language");
            LightSpeech.Shutdown();
        }
        // Real window, real capture and recognition; only the answer server is a mock.
        static void LiveTest(string root,int seconds){
            Groq.Root=root;Vault.Root=Path.GetFullPath("work/test/live");
            if(Directory.Exists(Vault.Root))Directory.Delete(Vault.Root,true);
            Vault.Write(Vault.Config,new Options{AudioRevision=3,SetupDone=true,GroqKey="good",Mic=seconds%2==1,Loop=seconds%2==0,Auto=true});
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            app.Resources=(ResourceDictionary)UI.Resource("Theme.xaml");
            var desk=new Desktop();desk.Win.Show();Press(desk.Win,"Start");
            Console.WriteLine("STARTED "+((TextBlock)desk.Win.FindName("State")).Text);
            var end=new DispatcherTimer{Interval=TimeSpan.FromSeconds(seconds)};
            end.Tick+=(s,e)=>{
                end.Stop();
                var m=(Meeting)typeof(Desktop).GetField("meeting",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(desk);
                Console.WriteLine(m.Export());Console.WriteLine("NOTICE "+((TextBlock)desk.Win.FindName("NoticeText")).Text);
                Paint(desk.Win,"live");LightSpeech.Shutdown();Environment.Exit(m.Speech.Count>0&&m.Chat.Count>0?0:1);
            };
            end.Start();app.Run();
        }
        static void NoiseTest(){
            var cfg=new Options();int cuts=0;var rnd=new Random(1);
            var split=new Segmenter(cfg,b=>cuts++);
            // Four seconds to learn a steady fan, then ten more seconds of it.
            for(int i=0;i<16000*4;i++)split.Add((rnd.NextDouble()-.5)*.03);
            split.Flush();cuts=0;
            for(int i=0;i<16000*10;i++)split.Add((rnd.NextDouble()-.5)*.03);
            split.Flush();Check(cuts==0,"steady noise is not speech");
            for(int k=0;k<5;k++){
                for(int i=0;i<16000;i++)split.Add(.12*Math.Sin(i*.07)+(rnd.NextDouble()-.5)*.03);
                for(int i=0;i<16000;i++)split.Add((rnd.NextDouble()-.5)*.03);
            }
            Check(cuts==5,"speech above noise gives separate phrases: "+cuts);
        }
        static void Check(bool value,string what){
            if(!value)throw new Exception(what);
            Console.WriteLine("OK  "+what);
        }
        [STAThread]public static void Main(string[] args){
            Directory.CreateDirectory("work/test");
            Console.OutputEncoding=Encoding.UTF8;
            var cfg=new Options();
            if(args.Length==1&&args[0]=="theme"){
                try{ThemeTest();}catch(Exception ex){Console.WriteLine(ex);Environment.ExitCode=1;}
                return;
            }
            if(args.Length>=1&&new[]{"cloud","install","light","noise","live"}.Contains(args[0])){
                try{
                    if(args[0]=="cloud")CloudTest(args[1]);else if(args[0]=="install")InstallTest(args[1]);
                    else if(args[0]=="light")LightTest();else if(args[0]=="live")LiveTest(args[1],Int32.Parse(args[2]));else NoiseTest();
                }catch(Exception ex){Console.WriteLine(ex);Environment.ExitCode=1;}
                return;
            }
            if(args.Length>=2&&args[0]=="backend"){
                try{BackendTest(args[1],args.Length>2?args[2]:"small",args.Length>3?args[3]:"");}
                catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}
                finally{SpeechPool.Shutdown();}
                return;
            }
            if(args.Length==1&&args[0]=="bench"){Benchmark();return;}
            if(args.Length==1&&(args[0]=="word-ui"||args[0]=="word-answer")){
                try{WordUI(args[0]=="word-answer");}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}
                finally{CodexStream.Shutdown();}
                return;
            }
            if(args.Length==1&&(args[0]=="words"||args[0]=="words-live")){
                try{CorrectionTest(args[0]=="words-live");}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}finally{CodexStream.Shutdown();}
                return;
            }
            if(args.Length==1&&args[0]=="pipeline"){
                try{Pipeline();}catch(Exception e){Console.WriteLine(e.Message);Environment.ExitCode=1;}
                return;
            }
            if(args.Length==1&&args[0]=="auto"){
                try{
                    for(int i=0;i<3;i++){
                        var t=SpeechPool.Decode(File.ReadAllBytes("work/test/physics"+i+".wav"),cfg,CancellationToken.None);
                        Check(t.Lang=="uk"&&t.Text.Length>5,"auto "+i+" "+t.Text);
                    }
                }catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}
                finally{SpeechPool.Shutdown();}
                return;
            }
            if(args.Length==1&&args[0]=="physics"){
                try{Physics();}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}
                return;
            }
            if(args.Length==1&&args[0]=="stream"){
                try{
                    using(var ct=new CancellationTokenSource(60000)){
                        cfg.CodexModel="gpt-6.3-astra";cfg.CodexEffort="low";
                        CodexStream.Warm(cfg,ct.Token);
                        foreach(var question in new[]{"Що таке рідина?","Чому рідина зберігає об'єм?"}){
                            Thread.Sleep(1600);
                            var sw=System.Diagnostics.Stopwatch.StartNew();long first=-1;int count=0;
                            string answer=Engines.Answer(Engines.Rules(cfg,"uk",false),Engines.Input(new Meeting(),cfg,question,false),cfg,
                              text=>{if(first<0&&text.Trim().Length>0)first=sw.ElapsedMilliseconds;count++;},ct.Token).GetAwaiter().GetResult();
                            Console.WriteLine("Setup "+CodexStream.LastSetup+" ms");
                            Console.WriteLine("{0} {1} first {2} total {3} ms, updates {4}, fallback {5}, processes {6}",cfg.ActualModel,cfg.ActualEffort,first,sw.ElapsedMilliseconds,count,CodexStream.Fallback,CodexStream.Starts);
                            Check(first>=0&&answer.Length>5&&!CodexStream.Fallback&&CodexStream.Starts==1&&cfg.ActualModel==cfg.CodexModel,"live stream");
                        }
                    }
                }catch(Exception ex){Console.WriteLine(ex.Message);Environment.ExitCode=1;}
                finally{CodexStream.Shutdown();}
                return;
            }
            if(args.Length==1&&(args[0]=="catalog"||args[0]=="modeltest")){
                try{Catalog(args[0]=="modeltest");}catch(Exception ex){Console.Error.WriteLine(ex);Environment.ExitCode=1;}
                return;
            }
            if(args.Length==1&&args[0]=="routes"){
                try{RouteTest();}catch(Exception ex){Console.Error.WriteLine(ex);Environment.ExitCode=1;}
                return;
            }
            if(args.Length==1&&args[0]=="signals"){Environment.ExitCode=LoopTest.Main(args);return;}
            if(args.Length==1&&(args[0]=="endtoend"||args[0]=="ukrainian")){
                try{EndToEnd(args[0]=="ukrainian");}catch(Exception ex){Console.Error.WriteLine(ex);Environment.ExitCode=1;}
                return;
            }
            if(args.Length==1&&args[0]=="ui"){
                try{UItest();}catch(Exception ex){Console.Error.WriteLine(ex);Environment.ExitCode=1;}
                return;
            }
            if(args.Length==1&&args[0]=="codex"){
                Console.WriteLine(Engines.FindCodex());
                using(var ct=new CancellationTokenSource(90000)){
                    var text=Engines.Codex(Engines.Rules(cfg,"uk",false),Engines.Input(new Meeting(),cfg,"Скільки днів у тижні? Дай одну коротку відповідь словами.",false),ct.Token).GetAwaiter().GetResult();
                    Console.WriteLine(text);Check(text.Length>0,"Codex response");
                }
                return;
            }
            if(args.Length==1&&args[0]=="speech"){
                foreach(string pair in new[]{"uk.mp3:uk","ru.mp3:ru","jfk.wav:en"}){
                    var spec=pair.Split(':');
                    var bytes=File.ReadAllBytes("work/test/"+spec[0]);
                    var t=Engines.Local(bytes,cfg,CancellationToken.None).GetAwaiter().GetResult();
                    Console.WriteLine(t.Text);Check(t.Lang==spec[1]&&t.Text.Length>20,spec[1]);
                }
                return;
            }
            if(args.Length==0){
            Console.WriteLine("Devices "+Endpoint.List(false).Count+" / "+Endpoint.List(true).Count);
            using(var en=new MMDeviceEnumerator()){
                foreach(var stream in new[]{DataFlow.Capture,DataFlow.Render})
                    using(var dev=en.GetDefaultAudioEndpoint(stream,Role.Multimedia))
                    using(var feed=new AudioFeed(dev.AudioClient.MixFormat,cfg,_=>{}))
                        Console.WriteLine(stream+" "+dev.AudioClient.MixFormat.AsStandardWaveFormat());
            }
            }
            cfg.Silero=false;cfg.Denoise=false; // synthetic pure tones
            foreach(int rate in new[]{44100,48000,96000}){
                byte[] converted=null;
                using(var feed=new AudioFeed(WaveFormat.CreateIeeeFloatWaveFormat(rate,2),cfg,data=>converted=data)){
                    var packet=new float[rate*2];for(int j=0;j<packet.Length;j++)packet[j]=(float)(0.3*Math.Sin(j*0.022));
                    var bytes=new byte[packet.Length*4];Buffer.BlockCopy(packet,0,bytes,0,bytes.Length);
                    feed.Read(null,new WaveInEventArgs(bytes,bytes.Length));feed.Flush();
                    Check(converted!=null&&converted.Length==32044,"stereo to 16 kHz, rate "+rate);
                }
            }
            byte[] wav=null;var split=new Segmenter(cfg,b=>wav=b);
            for(int i=0;i<20000;i++)split.Add(0);
            Check(wav==null,"no silent uploads");
            for(int i=0;i<12000;i++)split.Add(0.25*Math.Sin(i*0.05));
            for(int i=0;i<16000;i++)split.Add(0);
            Check(wav!=null&&BitConverter.ToInt32(wav,24)==16000&&BitConverter.ToInt32(wav,40)==wav.Length-44,"pause, WAV header and length");
            var legacy=Vault.Json().Deserialize<Options>("{\"Mic\":true,\"Loop\":false,\"Auto\":true,\"Input\":1,\"Output\":1,\"Sens\":43}");
            legacy.Migrate();Check(legacy.Mic&&legacy.Loop&&legacy.Input==1&&legacy.Output==1&&legacy.Auto&&!legacy.CompactModel,"restore preferences and activate PC sound");
            legacy.Loop=false;legacy.Migrate();Check(!legacy.Loop,"manual opt-out persists");
            var old=Vault.Json().Deserialize<Options>("{\"AudioRevision\":2,\"Api\":false,\"Cloud\":false,\"Picture\":0}");
            old.Migrate();Check(old.Speech=="mix"&&old.Picture==2&&(Engines.FindCodex()!=null||(old.Api&&old.Groq)),"1.7 settings move to the light mode");
            byte[] low=null;
            legacy.Denoise=false;legacy.Silero=false;var quiet=new Segmenter(legacy,b=>low=b,true);
            for(int i=0;i<9000;i++)quiet.Add(0.001*Math.Sin(i*.07));
            quiet.Flush();Check(low!=null&&Math.Abs((int)BitConverter.ToInt16(low,84))>900,"quiet loopback and gain");
            Check(Language.IsQuestion("Яке фізичне тіло називають рідиною."),"Ukrainian question without question mark");
            foreach(var s in new[]{"Що таке індекс","Как работает память","What is RAM"})Check(Language.IsQuestion(s),s);
            Check(!Language.IsQuestion("Let's begin."),"statement");
            Check(Engines.ReadStream(new StringReader("data: {\"type\":\"response.output_text.delta\",\"delta\":\"Привіт!\"}\n\ndata: {\"type\":\"response.completed\"}\n"),null,CancellationToken.None).Result=="Привіт!","SSE");
        }
    }
}
