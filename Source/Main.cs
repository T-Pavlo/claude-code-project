using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Reflection;

[assembly: AssemblyTitle("Суфлёр")]
[assembly: AssemblyProduct("Суфлёр для Windows")]
[assembly: AssemblyVersion("1.8.0.0")]
namespace Prompter {
 public static class Program {
    [STAThread] public static void Main(){
        try{
            var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
            app.Resources=(ResourceDictionary)UI.Resource("Theme.xaml");
            Net.Setup();
            var desktop=new Desktop();
            app.DispatcherUnhandledException+=(s,e)=>{e.Handled=true;Log(e.Exception);desktop.Report(e.Exception);};
            TaskScheduler.UnobservedTaskException+=(s,e)=>{e.SetObserved();Log(e.Exception);};
            app.Run(desktop.Win);
        }catch(Exception ex){Log(ex);MessageBox.Show("Не удалось запустить приложение. "+ex.GetBaseException().Message,"Суфлёр",MessageBoxButton.OK,MessageBoxImage.Error);}
    }
    // Only technical details. Speech, questions and keys never get here.
    internal static void Log(Exception e){
        try{
            Directory.CreateDirectory(Vault.Root);
            string file=System.IO.Path.Combine(Vault.Root,"error.log");
            if(File.Exists(file)&&new FileInfo(file).Length>200000)File.Delete(file);
            File.AppendAllText(file,DateTime.Now.ToString("s")+"  "+e.GetType().Name+"\r\n"+e.StackTrace+"\r\n\r\n");
        }catch{}
    }
 }
 public partial class Desktop {
    public readonly Window Win=(Window)UI.Resource("Home.xaml");
    T At<T>(string id)where T:class{return (T)Win.FindName(id);}
    Button B(string id){return At<Button>(id);}
    TextBlock T(string id){return At<TextBlock>(id);}
    TextBox Box(string id){return At<TextBox>(id);}
    ComboBox Choice(string id){return At<ComboBox>(id);}
    void Click(string name,Action act){B(name).Click+=(s,e)=>act();}
    void See(string name,bool visible){At<UIElement>(name).Visibility=visible?Visibility.Visible:Visibility.Collapsed;}
    void Later(Action act){if(!leaving)Win.Dispatcher.BeginInvoke(act);}
    Options cfg=new Options();
    internal readonly ModelPicker Picker;
    Meeting meeting=new Meeting();
    bool updating,mini,running,dirty,filter,leaving,reading,testing;
    double windowScale=1;
    readonly Stopwatch watch=new Stopwatch();
    readonly DispatcherTimer pulse=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(125)};
    readonly CancellationTokenSource life=new CancellationTokenSource();
    string TimeText(){return watch.Elapsed.ToString(watch.Elapsed.TotalHours>=1?@"hh\:mm\:ss":@"mm\:ss");}
    Rect saved;
    string initialError;
    AudioFeed mic;
    SystemInputs loop;
    bool probing;
    string routeNames="";
    IntPtr handle;
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd,int id,uint mod,uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    public Desktop(bool test=false){
        testing=test;
        if(!test&&File.Exists(Vault.Config)){
            try{cfg=Vault.Read<Options>(Vault.Config);}catch{initialError="Сохранённые настройки не прочитаны. Восстановлены стандартные параметры.";}
        }
        cfg.Migrate();
        Picker=new ModelPicker(()=>cfg,Persist,true);
        At<ContentControl>("CodexPicker").Content=Picker.View;
        if(!test)Win.Loaded+=(s,e)=>{if(!cfg.Api){CodexModels.Refresh();CodexStream.Warm(cfg,life.Token);}if(!cfg.SetupDone)Later(OpenSetup);};
        Win.WindowStartupLocation=WindowStartupLocation.CenterScreen;
        Win.MaxHeight=SystemParameters.WorkArea.Height;Win.MaxWidth=SystemParameters.WorkArea.Width;
        if(Win.MaxWidth<Win.MinWidth||Win.MaxHeight<Win.MinHeight){
            double z=windowScale=Math.Min(Win.MaxWidth/920,Win.MaxHeight/540);
            ((FrameworkElement)Win.Content).LayoutTransform=new ScaleTransform(z,z);Win.MinWidth=904*z;Win.MinHeight=536*z;
        }
        UI.Chrome(Win,At<Grid>("TitleBar"));
        Win.SourceInitialized+=(s,e)=>{
            if(test)return;
            handle=new WindowInteropHelper(Win).Handle;HwndSource.FromHwnd(handle).AddHook(Hotkey);Register();
        };
        Win.StateChanged+=(s,e)=>B("Max").Content=Win.WindowState==WindowState.Maximized?"\uE923":"\uE922";
        Win.Closing+=(s,e)=>{
            if(!testing&&(!ConfirmLeave(true))){e.Cancel=true;return;}
            leaving=true;CloseWords();pulse.Stop();Unregister();life.Cancel();StopFeeds();StopVoice();SpeechPool.Shutdown();LightSpeech.Shutdown();CodexStream.Shutdown();
        };
        Win.Deactivated+=(s,e)=>CloseWords();
        Win.LocationChanged+=(s,e)=>CloseWords();
        Win.SizeChanged+=(s,e)=>CloseWords();
        Win.PreviewKeyDown+=KeyDown;
        Click("Dismiss",()=>See("Notice",false));Click("Close",Win.Close);Click("Min",()=>Win.WindowState=WindowState.Minimized);
        Click("Max",()=>Win.WindowState=Win.WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized);
        Click("Top",()=>{cfg.Pinned=!cfg.Pinned;SetTop();Persist();});
        Click("Mini",ToggleMini);Click("Prefs",Configure);
        Click("Start",()=>{if(running)StopFeeds();else StartFeeds();});
        Click("Mic",()=>ToggleSource(false));Click("Loop",()=>ToggleSource(true));
        Click("CheckSound",TestSound);
        Choice("Route").SelectionChanged+=(s,e)=>{
            var target=Choice("Route").SelectedItem as Endpoint;
            if(updating||target==null)return;
            cfg.LoopId=target.Id;cfg.Loop=true;
            if(loop!=null){loop.Dispose();loop=null;}
            if(running){loop=OpenSystem();if(loop==null&&mic==null)StopFeeds();}
            Persist();AudioUI();RouteInfo();
        };
        Choice("Route").DropDownOpened+=(s,e)=>{if(!updating)FillRoutes();};
        Click("Save",()=>SaveMeeting());Click("Archive",Archive);Click("Export",Export);
        Click("New",()=>{if(ConfirmLeave(false))SwitchMeeting(new Meeting());});
        Click("Summary",()=>{if(reading||running){Warn("Для полного итога нажмите «Стоп» и дождитесь расшифровки последних фраз.");return;}if(meeting.HasData())Request("Итоги встречи","",true);else Warn("Сначала распознайте речь или задайте вопрос.");});
        Click("Import",Import);Click("Filter",()=>{filter=!filter;RenderAll();});Click("Help",Help);
        Click("Ask",AskLast);Click("Quick",AskLast);Click("Send",Send);
        Click("Detach",()=>Float(Current()));Click("Copy",()=>{if(Current()!=null)UI.ClipboardText(Current().Answer);});
        Click("Prev",()=>ShowTurn(pos-1));Click("Next",()=>ShowTurn(pos+1));Click("Retry",Retry);Click("Read",Speak);
        Box("Prompt").TextChanged+=(s,e)=>See("Placeholder",Box("Prompt").Text.Length==0);
        Box("Prompt").PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.None){e.Handled=true;Send();}};
        Choice("Language").ItemsSource=new[]{"Язык  ·  авто","Українська","Русский","English"};
        Choice("OutLang").ItemsSource=Options.Answers;Choice("Profile").ItemsSource=Options.Styles;
        Choice("Language").SelectionChanged+=(s,e)=>{if(!updating){cfg.Input=Choice("Language").SelectedIndex;Persist();}};
        Choice("OutLang").SelectionChanged+=(s,e)=>{if(!updating){cfg.Output=Choice("OutLang").SelectedIndex;Persist();}};
        Choice("Profile").SelectionChanged+=(s,e)=>{if(!updating){cfg.Profile=Choice("Profile").SelectedIndex;Persist();}};
        At<CheckBox>("Auto").Click+=(s,e)=>{cfg.Auto=At<CheckBox>("Auto").IsChecked==true;if(!cfg.Auto)pending.Clear();Persist();};
        foreach(var name in new[]{"MicBars","LoopBars"})
            foreach(var h in new[]{6,11,15,9,6})At<StackPanel>(name).Children.Add(new Border{Height=h,Width=3,Margin=new Thickness(1,0,1,0),CornerRadius=new CornerRadius(2)});
        int[] wave={3,5,9,6,4,12,18,8,5,9,21,35,19,10,15,29,48,30,12,23,56,40,17,28,38,15,9,17,23,9,5,10,6,4,6,3};
        for(int i=0;i<wave.Length;i++){
            var bar=new Border{Height=wave[i],Width=3,CornerRadius=new CornerRadius(2),Background=UI.Ink("Mint"),Opacity=0.24+0.76*(1-Math.Abs(i-18)/18.0),Margin=new Thickness(1.5,0,1.5,0)};
            bar.Tag=wave[i];At<StackPanel>("Wave").Children.Add(bar);
        }
        ApplyOptions();RenderAll();ShowTurn(-1);Tick();
        if(!testing){pulse.Tick+=(s,e)=>Tick();pulse.Start();}
        if(initialError!=null)Warn(initialError);
    }
    void SetTop(){Win.Topmost=cfg.Pinned;B("Top").Foreground=UI.Ink(cfg.Pinned?"Mint":"Muted");}
    void ApplyOptions(){
        updating=true;
        try{
            Choice("Language").SelectedIndex=cfg.Input;Choice("OutLang").SelectedIndex=cfg.Output;Choice("Profile").SelectedIndex=cfg.Profile;
            At<CheckBox>("Auto").IsChecked=cfg.Auto;T("Engine").Text=(cfg.Groq?"Groq  ·  ":"API  ·  ")+cfg.AnswerModel();
            See("ApiChip",cfg.Api);See("CodexPicker",!cfg.Api);Picker.Refresh();
            Win.Opacity=cfg.Alpha/100.0;Box("Answer").FontSize=cfg.TextSize;
            SetBackground();
            SetTop();FillRoutes();AudioUI();
        }finally{updating=false;}
    }
    void FillRoutes(){
        bool old=updating;updating=true;
        try{
            var outputs=Endpoint.List(true);
            int ix=outputs.FindIndex(x=>x.Id==cfg.LoopId);
            if(ix<0){ix=0;cfg.LoopId="";}
            Choice("Route").ItemsSource=outputs;Choice("Route").SelectedIndex=ix;
        }finally{updating=old;}
        RouteInfo();
    }
    void RouteInfo(){
        try{
            var names=Endpoint.Resolve(cfg.LoopId).Select(x=>x.Name).ToArray();
            routeNames=names.Length==0?"Нет активных выходов":String.Join("  +  ",names.Select(n=>n.Split('(')[0].Trim()));
            T("RouteStatus").ToolTip=String.Join("\n",names);
        }catch{routeNames="Выход недоступен. Выберите другой.";}
    }
    async void TestSound(){
        if(running||probing)return;
        var testCfg=cfg.Copy();
        var messages=new List<string>();probing=true;
        foreach(var id in new[]{"CheckSound","Start","Mic","Loop","Prefs"})B(id).IsEnabled=false;
        Choice("Route").IsEnabled=false;B("CheckSound").Content="Проверяю…";
        try{
            bool ok=await Task.Run(()=>LoopTest.Check(testCfg,messages.Add));
            if(!leaving)MessageBox.Show(Win,String.Join("\n",messages)+(ok?"\n\nЗахват работает. Включите «Система» и нажмите «Начать».":"\n\nВыберите устройство, на которое приложение выводит звук. Проверьте, что оно не отключено и не занято в монопольном режиме."),"Проверка системного звука",MessageBoxButton.OK,ok?MessageBoxImage.Information:MessageBoxImage.Warning);
        }catch(Exception ex){if(!leaving)Warn("Не удалось проверить выход Windows. "+ex.Message);}
        finally{
            probing=false;
            foreach(var id in new[]{"CheckSound","Start","Mic","Loop","Prefs"})B(id).IsEnabled=true;
            Choice("Route").IsEnabled=true;B("CheckSound").Content="Проверить звук";
        }
    }
    void Persist(){
        if(testing)return;
        try{Vault.Write(Vault.Config,cfg);}catch{Warn("Не удалось записать настройки в профиль Windows.");}
    }
    void Configure(){
        var changed=new Settings(Win,cfg,running).Show();
        if(changed==null)return;
        bool soundChanged=changed.Speech!=cfg.Speech||changed.CompactModel!=cfg.CompactModel||
            changed.FullModel!=cfg.FullModel||changed.Silero!=cfg.Silero||changed.Adaptive!=cfg.Adaptive||changed.Denoise!=cfg.Denoise||
            changed.MicId!=cfg.MicId||changed.LoopId!=cfg.LoopId||changed.Gap!=cfg.Gap||changed.Sens!=cfg.Sens;
        if(running&&soundChanged)StopFeeds();
        if(!changed.Auto)pending.Clear();
        if(!changed.Api&&(cfg.Api||changed.CodexModel!=cfg.CodexModel))CodexStream.Warm(changed,life.Token);
        bool routeChanged=cfg.Acceleration!=changed.Acceleration||cfg.AdapterName!=changed.AdapterName;
        cfg=changed;ApplyOptions();Persist();Register();Tick();
        if(running&&cfg.Speech=="whisper"&&routeChanged)SpeechPool.Warm(cfg);
        if(!cfg.Api&&!CodexModels.Live)CodexModels.Refresh();
    }
    internal void Report(Exception e){if(!leaving)Warn("Внутренняя ошибка. Работу можно продолжить. "+e.GetBaseException().Message);}
    void OpenSetup(){
        if(leaving||running)return;
        new Setup(Win,cfg).Show();
        cfg.SetupDone=true;ApplyOptions();Persist();Tick();
    }
    void Warn(string text){T("NoticeText").Text=text;See("Notice",true);if(mini)ToggleMini();}
    void Unregister(){if(handle!=IntPtr.Zero){UnregisterHotKey(handle,106);UnregisterHotKey(handle,109);}}
    void Register(){
        if(handle==IntPtr.Zero)return;
        Unregister();if(!cfg.GlobalKeys)return;
        bool a=RegisterHotKey(handle,106,0x4000,0x75),b=RegisterHotKey(handle,109,0x4000,0x78);
        if(!a||!b)Warn("Другая программа использует "+(!a?"F6 ":"")+(!b?"F9":"")+". Если клавиша не сработает, используйте кнопку в окне.");
    }
    IntPtr Hotkey(IntPtr hwnd,int msg,IntPtr id,IntPtr param,ref bool handled){
        if(msg==0x0312&&Win.IsEnabled){
            if(id.ToInt32()==106){FocusPrompt();handled=true;}
            if(id.ToInt32()==109){AskLast();handled=true;}
        }
        return IntPtr.Zero;
    }
    void FocusPrompt(){
        if(mini)ToggleMini();if(Win.WindowState==WindowState.Minimized)Win.WindowState=WindowState.Normal;
        Win.Activate();Box("Prompt").Focus();
    }
    void KeyDown(object sender,KeyEventArgs e){
        if(e.Key==Key.Escape&&wordMenu!=null){CloseWords();e.Handled=true;return;}
        if(Keyboard.Modifiers==ModifierKeys.Control){
            if(e.Key==Key.M)ToggleMini();else if(e.Key==Key.S)SaveMeeting();else if(e.Key==Key.OemComma)Configure();else return;
        }else if(Keyboard.Modifiers==ModifierKeys.None){
            if(e.Key==Key.F9)AskLast();else if(e.Key==Key.F6)FocusPrompt();else if(e.Key==Key.F1)Help();
            else if(e.Key==Key.F3)Retry();else if(e.Key==Key.F7)Archive();else return;
        }else return;
        e.Handled=true;
    }
    void ToggleMini(){
        if(Win.WindowState!=WindowState.Normal)Win.WindowState=WindowState.Normal;
        mini=!mini;
        foreach(var id in new[]{"Body","Footer","FileTools","Max","RouteRow"})See(id,!mini);
        See("Compact",mini);
        var bar=At<Border>("AudioBar");
        if(mini){
            saved=new Rect(Win.Left,Win.Top,Win.ActualWidth,Win.ActualHeight);
            See("Notice",false);Win.ResizeMode=ResizeMode.NoResize;
            Win.MinHeight=120*windowScale;Win.Height=166*windowScale;Win.Width=914*windowScale;
            At<Grid>("TitleBar").Height=50;bar.Padding=new Thickness(10,9,10,9);bar.Margin=new Thickness(0,0,0,6);
            B("Mini").ToolTip="Полное окно   Ctrl+M";B("Mini").Content="\uE923";
        }else{
            Win.ResizeMode=ResizeMode.CanResize;Win.MinHeight=536*windowScale;
            Win.Width=saved.Width;Win.Height=saved.Height;
            Win.Left=Math.Max(SystemParameters.WorkArea.Left,Math.Min(Win.Left,SystemParameters.WorkArea.Right-Win.Width));
            Win.Top=Math.Max(SystemParameters.WorkArea.Top,Math.Min(Win.Top,SystemParameters.WorkArea.Bottom-Win.Height));
            At<Grid>("TitleBar").Height=62;bar.Padding=new Thickness(14,11,14,11);bar.Margin=new Thickness(0,0,0,9);
            B("Mini").ToolTip="Компактная панель   Ctrl+M";B("Mini").Content="\uE8A7";
        }
    }
    void ToggleSource(bool system){
        if(system)cfg.Loop=!cfg.Loop;else cfg.Mic=!cfg.Mic;
        if(running){
            if(!cfg.Mic&&!cfg.Loop)StopFeeds();
            else if(system){
                if(cfg.Loop)loop=OpenSystem();else{if(loop!=null)loop.Dispose();loop=null;}
            }else{
                if(cfg.Mic)mic=OpenMic();else{if(mic!=null)mic.Dispose();mic=null;}
            }
        }
        Persist();AudioUI();
    }
    SystemInputs OpenSystem(){
        try{
            return new SystemInputs(cfg,(bytes,device)=>Later(()=>EnqueueRoute(bytes,".wav","Система",device)),msg=>Later(()=>Warn(msg)));
        }catch(Exception ex){
            cfg.Loop=false;Warn("Не удалось подключить системный звук. "+ex.Message);return null;
        }
    }
    AudioFeed OpenMic(){
        try{
            return new AudioFeed(false,cfg,bytes=>Later(()=>Enqueue(bytes,".wav","Микрофон")),msg=>Later(()=>{
                if(mic==null||!mic.Failed)return;
                mic.Dispose();mic=null;cfg.Mic=false;if(loop==null)StopFeeds();AudioUI();Warn("Микрофон. "+msg);
            }));
        }catch(Exception){
            cfg.Mic=false;
            Warn("Микрофон недоступен. Проверьте выбранное устройство, разрешения Windows и формат аудио.");
            return null;
        }
    }
    void StartFeeds(){
        See("Notice",false);StopVoice();
        if(!cfg.Mic&&!cfg.Loop){Warn("Включите «Микрофон» или «Система» и нажмите «Начать».");return;}
        if(cfg.Speech=="whisper"&&!Engines.WhisperReady(cfg.Mode())){Warn("Не найдена модель Whisper в папке Voice. Выберите «Комбинированно» в настройках.");return;}
        if(cfg.Speech=="cloud"&&cfg.CloudToken()==""){Warn("Укажите ключ Groq в мастере настройки или выберите распознавание на компьютере.");return;}
        if((cfg.Speech=="mix"||cfg.Speech=="vosk")&&!LightSpeech.Ready){
            OpenSetup();
            if(!LightSpeech.Ready){Warn("Для распознавания речи загрузите хотя бы одну модель в мастере настройки.");return;}
        }
        failures=0;
        if(cfg.Loop)loop=OpenSystem();if(cfg.Mic)mic=OpenMic();
        running=mic!=null||loop!=null;
        if(running){watch.Start();if(!cfg.Api)CodexStream.Warm(cfg,life.Token);if(cfg.Speech=="whisper")SpeechPool.Warm(cfg);else if(LightSpeech.Ready)LightSpeech.Warm(cfg);}
        AudioUI();
    }
    void StopFeeds(){
        running=false;watch.Stop();
        if(mic!=null){mic.Dispose();mic=null;}
        if(loop!=null){loop.Dispose();loop=null;}
        if(!reading){SpeechPool.ReleaseSoon();LightSpeech.ReleaseSoon();}
        AudioUI();
    }
    void AudioUI(){
        foreach(string name in new[]{"Mic","Loop"}){
            bool live=name=="Mic"?cfg.Mic:cfg.Loop;
            T(name+"Flag").Text=live?"ВКЛ":"ВЫКЛ";
            B(name).Background=UI.Ink(live?"#193633":"Soft");B(name).Foreground=UI.Ink(live?"Mint":"Muted");
            B(name).BorderBrush=UI.Ink(live?"#2A574F":"Line");
        }
        T("PlayIcon").Text=running?"\uE71A":"\uE768";T("StartText").Text=running?"Стоп":"Начать";
        B("Start").Background=UI.Ink(running?"#FF9B9F":"Mint");
        At<Ellipse>("Light").Fill=UI.Ink(running?"Mint":"#7F8CA4");
        T("State").Text=running?"Слушаю":watch.Elapsed.TotalSeconds>0?"Остановлено":"Готов к работе";
        T("State").Foreground=UI.Ink(running?"Mint":"Muted");
        B("CheckSound").IsEnabled=!running&&!probing;
        B("CheckSound").ToolTip=running?"Для проверки нажмите «Стоп»":"Тихий тестовый сигнал без отправки в ИИ. Для всех выходов проверяются основные устройства.";
        UpdateEmpty();
    }
    void PaintMeter(string name,double volume,bool on){
        int n=0;foreach(Border bar in At<StackPanel>(name).Children){
            bar.Background=UI.Ink(!on?"#586277":volume>n++/5.0?"Mint":"#42786D");
        }
    }
    void Tick(){
        double a=mic==null?0:mic.Poll(),b=loop==null?0:loop.Poll();
        var route=T("RouteStatus");
        route.Text=probing?"Проверяю захват звука Windows…":!cfg.Loop?"Захват выключен. Нажмите «Система».":loop==null?routeNames:
            loop.Count==0?"Выход недоступен. Выберите другой.":loop.Silent?"Нет сигнала. Проверьте выход слева.":loop.Live==""?"Подключено выходов · "+loop.Count:
            (b>.04?"Слышу · ":"Последний звук · ")+loop.Live;
        if(loop!=null)route.ToolTip=loop.Devices;
        route.Foreground=(loop!=null&&(loop.Silent||loop.Count==0))?UI.Ink("#FFC884"):UI.Ink(b>.04?"Mint":"Muted");
        PaintMeter("MicBars",a,cfg.Mic);PaintMeter("LoopBars",b,cfg.Loop);
        if(At<StackPanel>("Quiet").Visibility==Visibility.Visible){
            int i=0;foreach(Border bar in At<StackPanel>("Wave").Children){
                bar.Height=!running?(int)bar.Tag:Math.Min(58,3+(int)bar.Tag*(0.15+Math.Max(a,b)*1.6)*(.8+.35*Math.Sin(i++*.63+watch.Elapsed.TotalSeconds*8)));
            }
        }
        T("Timer").Text=TimeText();
        int count=audio.Count+(reading?1:0);
        string info=cfg.Speech=="cloud"?"Речь в облаке":cfg.Speech!="whisper"?"Речь на этом ПК"+(LightSpeech.Status!=""?"  ·  "+LightSpeech.Status:cfg.Speech=="mix"?(cfg.GroqToken()==""?"  ·  без уточнения":Engines.RefineError!=""?"  ·  облако недоступно":"  ·  вопросы уточняет облако"):""):(cfg.CompactModel?"Whisper Small":cfg.FullModel?"Whisper Large v3":"Whisper Large v3 Turbo")+"  ·  "+(SpeechPool.Status==""?"локально":SpeechPool.Status);
        info+=count>0?"     Распознаю  ·  "+count:running?"     "+(Math.Max(a,b)>0.13?"Есть звук":"Жду речь"):"     Аудио не сохраняется";
        if(busy)info+="     Готовлю ответ"+(pending.Count>0?"  ·  в очереди "+pending.Count:"");
        bool vadOk=(mic==null||mic.UsingSilero)&&(loop==null||loop.UsingSilero);
        if(running&&cfg.Speech=="whisper"&&cfg.Silero&&!vadOk)info+="   ·   VAD недоступен";
        T("FooterText").Text=info;
        T("FooterText").ToolTip=cfg.Speech!="whisper"?(Engines.RefineError==""?null:Engines.RefineError):SpeechPool.Detail==""?"Локальный режим · "+SpeechPool.Label(cfg.Acceleration):SpeechPool.Detail;
        T("LastLine").Text=busy?"Готовлю ответ…":count>0?"Распознаю речь…":meeting.Speech.Count==0?info:meeting.Speech.Last().Text;
    }
 }
}
