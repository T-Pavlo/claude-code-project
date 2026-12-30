using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shell;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Input;
using System.Reflection;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;

namespace Prompter {
 public static class UI {
    // The meters repaint several times a second. Shared frozen brushes make an
    // unchanged colour a no-op instead of a redraw.
    static readonly Dictionary<string,Brush> inks=new Dictionary<string,Brush>();
    public static Brush Ink(string key){
        if(!key.StartsWith("#"))return (Brush)Application.Current.FindResource(key);
        Brush b;
        if(!inks.TryGetValue(key,out b)){b=(Brush)new BrushConverter().ConvertFromString(key);b.Freeze();inks[key]=b;}
        return b;
    }
    public static object Resource(string name){
        using(Stream s=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))return XamlReader.Load(s);
    }
    public static void Chrome(Window w,FrameworkElement title){
        WindowChrome.SetWindowChrome(w,new WindowChrome{CaptionHeight=0,GlassFrameThickness=new Thickness(0),CornerRadius=new CornerRadius(0),ResizeBorderThickness=new Thickness(5),UseAeroCaptionButtons=false});
        title.MouseLeftButtonDown+=(s,e)=>{
            if(e.ChangedButton!=MouseButton.Left || e.LeftButton!=MouseButtonState.Pressed)return;
            if(e.ClickCount==2&&w.ResizeMode==ResizeMode.CanResize){w.WindowState=w.WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;return;}
            if(w.WindowState==WindowState.Normal)w.DragMove();
        };
    }
    public static Button Btn(string caption,Action act,string style=null,string tip=null){
        var b=new Button{Content=caption,ToolTip=tip};
        if(style!=null)b.SetResourceReference(FrameworkElement.StyleProperty,style);
        if(act!=null)b.Click+=(s,e)=>act();
        return b;
    }
    public static TextBlock Txt(string text,double size=14,string color="Text",bool bold=false){
        return new TextBlock{Text=text,FontSize=size,Foreground=Ink(color),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
    }
    public static void Put(DockPanel p,UIElement child,Dock side){
        DockPanel.SetDock(child,side);p.Children.Add(child);
    }
    public static Window Popup(Window owner,string name,int width,int height,DockPanel body,bool floating=false){
        var w=new Window{Title=name,Width=Math.Min(width,SystemParameters.WorkArea.Width-12),Height=Math.Min(height,SystemParameters.WorkArea.Height-12),Topmost=owner!=null&&owner.Topmost,ShowInTaskbar=false,Owner=owner,WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=floating?ResizeMode.CanResize:ResizeMode.NoResize};
        if(floating){w.MinWidth=345;w.MinHeight=225;w.Topmost=true;}
        var dock=new DockPanel();
        var title=new DockPanel{Height=55,Background=Brushes.Transparent};
        var label=Txt(name,18,"Text",true);label.Margin=new Thickness(3,0,0,0);
        Put(title,Btn("\uE8BB",w.Close,"Icon","Закрыть"),Dock.Right);
        if(floating)Put(title,Btn("\uE922",()=>w.WindowState=w.WindowState==WindowState.Normal?WindowState.Maximized:WindowState.Normal,"Icon","Развернуть"),Dock.Right);
        title.Children.Add(label);
        Put(dock,title,Dock.Top);
        dock.Children.Add(body);
        w.Content=new Border{Background=Ink("Bg"),BorderThickness=new Thickness(1),BorderBrush=Ink("#404C62"),Padding=new Thickness(17,0,17,16),Child=dock};
        Chrome(w,title);
        w.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){w.Close();e.Handled=true;}};
        return w;
    }
    public static void ClipboardText(string s){
        try{Clipboard.SetText(s);}catch(Exception){MessageBox.Show("Буфер обмена занят. Повторите копирование.","Суфлёр");}
    }
    public static TextBox Selectable(string text,double size){
        return new TextBox{Text=text,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,Background=Brushes.Transparent,Padding=new Thickness(0),BorderThickness=new Thickness(0),FontSize=size};
    }
    public static ScrollViewer Scroll(FrameworkElement content){
        return new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    }
    public static void Info(Window owner,string title,string text){
        var p=new DockPanel();
        var w=Popup(owner,title,595,480,p);
        p.Children.Add(Scroll(new Border{Background=Ink("Surface"),CornerRadius=new CornerRadius(12),Padding=new Thickness(16),Child=Selectable(text,15)}));w.ShowDialog();
    }
    public static string Edit(Window owner,string title,string text,bool single=false){
        var p=new DockPanel();
        var w=Popup(owner,title,530,single?182:300,p);
        var btn=Btn("Сохранить",()=>w.DialogResult=true,"Primary");btn.HorizontalAlignment=HorizontalAlignment.Right;btn.Margin=new Thickness(0,14,0,0);
        Put(p,btn,Dock.Bottom);
        var box=new TextBox{Text=text,TextWrapping=TextWrapping.Wrap,AcceptsReturn=!single,MaxLength=single?80:12000,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        p.Children.Add(box);
        if(single)btn.IsDefault=true;
        w.Loaded+=(s,e)=>{box.Focus();if(single)box.SelectAll();};
        return w.ShowDialog()==true&&!String.IsNullOrWhiteSpace(box.Text)?box.Text.Trim():null;
    }
 }

 public partial class Settings {
    readonly Options cfg;
    internal readonly ModelPicker Picker;
    readonly List<Action> commit=new List<Action>();
    readonly List<Button> tabs=new List<Button>();
    readonly List<StackPanel> pages=new List<StackPanel>();
    readonly StackPanel rail=new StackPanel();
    readonly ScrollViewer viewport=UI.Scroll(null);
    StackPanel active;
    public readonly Window Win;
    public void Select(int i){
        for(int n=0;n<tabs.Count;n++){
            tabs[n].Background=UI.Ink(n==i?"#213C3D":"Bg");
            tabs[n].Foreground=UI.Ink(n==i?"Mint":"Muted");
        }
        viewport.Content=pages[i];viewport.ScrollToTop();
    }
    void Page(string name,string glyph){
        int i=tabs.Count;
        var b=UI.Btn("",()=>Select(i));
        b.HorizontalContentAlignment=HorizontalAlignment.Left;b.Margin=new Thickness(0,0,8,6);
        var cap=new StackPanel{Orientation=Orientation.Horizontal};
        var icon=UI.Txt(glyph,16);icon.FontFamily=new FontFamily("Segoe MDL2 Assets");icon.Margin=new Thickness(0,0,9,0);icon.ClearValue(TextBlock.ForegroundProperty);
        cap.Children.Add(icon);cap.Children.Add(new TextBlock{Text=name});
        b.Content=cap;b.Height=40;
        tabs.Add(b);rail.Children.Add(b);
        active=new StackPanel{Margin=new Thickness(17,0,18,15)};pages.Add(active);
        active.Children.Add(UI.Txt(name,19,"Text",true));
    }
    void Label(string name){var text=UI.Txt(name,14,"Text",true);text.Margin=new Thickness(0,15,0,6);active.Children.Add(text);}
    void Hint(string s){var t=UI.Txt(s,13,"Muted");t.Margin=new Thickness(0,6,0,0);t.LineHeight=18;active.Children.Add(t);}
    void Flag(string name,bool current,Action<bool> save){
        var check=new CheckBox{Content=name,IsChecked=current,Margin=new Thickness(0,17,0,1)};
        active.Children.Add(check);commit.Add(()=>save(check.IsChecked==true));
    }
    ComboBox Choice(string label,System.Collections.IEnumerable source,int index,Action<int> save){
        Label(label);
        var box=new ComboBox{ItemsSource=source,SelectedIndex=index};
        active.Children.Add(box);
        commit.Add(()=>save(Math.Max(0,box.SelectedIndex)));
        return box;
    }
    void Device(string name,bool loop,string id,Action<string> apply){
        var devs=Endpoint.List(loop);
        Choice(name,devs,Math.Max(0,devs.FindIndex(d=>d.Id==id)),i=>apply(devs[i].Id));
    }
    void Range(string name,int start,int lo,int hi,int step,string unit,Action<int> save){
        var row=new DockPanel{Margin=new Thickness(0,15,0,3)};
        var value=UI.Txt(start+unit,14,"Mint",true);UI.Put(row,value,Dock.Right);
        row.Children.Add(UI.Txt(name,14,"Text",true));
        active.Children.Add(row);
        var bar=new Slider{Minimum=lo,Maximum=hi,Value=start,TickFrequency=step,IsSnapToTickEnabled=true,IsMoveToPointEnabled=true,Foreground=UI.Ink("Mint")};
        bar.ValueChanged+=(s,e)=>value.Text=((int)bar.Value)+unit;
        active.Children.Add(bar);commit.Add(()=>save((int)bar.Value));
    }
    public Settings(Window parent,Options original,bool running){
        cfg=original.Copy();
        var body=new DockPanel();
        Win=UI.Popup(parent,"Настройки",747,622,body);
        var buttons=new DockPanel{LastChildFill=false,Margin=new Thickness(0,13,0,0)};
        UI.Put(buttons,UI.Btn("Сохранить",Save,"Primary"),Dock.Right);
        var cancel=UI.Btn("Отмена",Win.Close,"Ghost");cancel.Margin=new Thickness(0,0,10,0);UI.Put(buttons,cancel,Dock.Right);
        if(running)UI.Put(buttons,UI.Txt("Смена модели ответа не прерывает запись.",13,"Muted"),Dock.Left);
        UI.Put(body,buttons,Dock.Bottom);
        rail.Width=177;UI.Put(body,rail,Dock.Left);
        body.Children.Add(new Border{Background=UI.Ink("Surface"),CornerRadius=new CornerRadius(12),Padding=new Thickness(0,15,2,8),Child=viewport});
        Page("Звук и язык","\uE720");
        PasswordBox groq=null;ComboBox language=null;
        var wizard=UI.Btn("Мастер настройки  ·  модели речи и ключ",()=>{
            cfg.GroqKey=groq.Password.Trim();
            new Setup(Win,cfg).Show();
            groq.Password=cfg.GroqKey;
            if(language!=null)language.SelectedIndex=cfg.Input;
        });
        wizard.Margin=new Thickness(0,12,0,0);wizard.HorizontalAlignment=HorizontalAlignment.Left;active.Children.Add(wizard);
        var ids=new List<string>{"mix","vosk","cloud"};
        var names=new List<string>{"Комбинированно  ·  рекомендуется","Только этот компьютер  ·  без интернета","Только облако  ·  точнее, есть дневной лимит"};
        if(Engines.WhisperReady("turbo")){ids.Add("turbo");names.Add("Whisper Turbo  ·  для мощного ПК");}
        if(Engines.WhisperReady("small")){ids.Add("small");names.Add("Whisper Small  ·  для мощного ПК");}
        if(Engines.WhisperReady("large")){ids.Add("large");names.Add("Whisper Large v3  ·  для мощной видеокарты");}
        var speech=Choice("Где распознавать речь",names,Math.Max(0,ids.IndexOf(cfg.Speech=="whisper"?cfg.Mode():cfg.Speech)),i=>{
            bool w=i>2;cfg.Speech=w?"whisper":ids[i];
            if(w){cfg.CompactModel=ids[i]=="small";cfg.FullModel=ids[i]=="large";}
        });
        Hint("Комбинированно: компьютер слушает сам, а вопрос перед ответом заново распознаёт точная модель в облаке Groq. Без ключа или интернета остаётся местный текст.");
        AcceleratorSettings(speech);
        language=Choice("Язык речи",new[]{"Авто  ·  Українська, Русский, English","Українська","Русский","English"},cfg.Input,i=>cfg.Input=i);
        Hint("«Авто» сравнивает все установленные языки. Если разговор на одном языке, выберите его: так быстрее и точнее.");
        Device("Микрофон",false,cfg.MicId,s=>cfg.MicId=s);
        Device("Системный звук",true,cfg.LoopId,s=>cfg.LoopId=s);
        Hint("Авто слушает основной выход и устройство связи. Если программа звонков использует другой выход, выберите его или «Все выходы Windows».");
        if(ids.Count>3)Flag("Silero VAD для режима Whisper",cfg.Silero,b=>cfg.Silero=b);
        Flag("Подавлять постоянный фоновый шум",cfg.Denoise,b=>cfg.Denoise=b);
        Flag("Адаптивная пауза",cfg.Adaptive,b=>cfg.Adaptive=b);
        Hint("Для коротких реплик пауза длиннее. Ползунок задаёт верхнюю границу. Отключите адаптацию для фиксированной паузы.");
        Range("Пауза между фразами",cfg.Gap,400,2400,100," мс",i=>cfg.Gap=i);
        Range("Чувствительность",cfg.Sens,25,60,1,"",i=>cfg.Sens=i);
        Hint("Увеличьте для тихой речи. Уменьшите, если появляются фразы из фонового шума.");
        Page("Ответы","\uE8BD");
        Choice("Язык ответа",Options.Answers,cfg.Output,i=>cfg.Output=i);
        Choice("Режим",Options.Styles,cfg.Profile,i=>cfg.Profile=i);
        Hint("Для перевода лучше указать язык ответа. В автоматическом режиме английский переводится на русский, остальные языки на английский.");
        Choice("Длина",Options.Sizes,cfg.Length,i=>cfg.Length=i);
        Flag("Отвечать на распознанные вопросы",cfg.Auto,b=>cfg.Auto=b);
        Flag("Автоответ только на звук системы",cfg.OnlyLoop,b=>cfg.OnlyLoop=b);
        Flag("Переключаться на новые автоответы",cfg.FollowAuto,b=>cfg.FollowAuto=b);
        Flag("Отвечать на все фразы системы, даже без «?»",cfg.AllSystemPhrases,b=>cfg.AllSystemPhrases=b);
        Flag("Открывать ответы в отдельных карточках",cfg.Pop,b=>cfg.Pop=b);
        Hint("Режим всех фраз требует включённого автоответа и расходует больше запросов. В компактном режиме ответы всегда открываются отдельно.");
        Page("Контекст","\uE8F1");
        Flag("Подбирать замены слов с помощью ИИ",cfg.WordSuggestions,b=>cfg.WordSuggestions=b);
        Hint("При нажатии на слово выбранный сервис получает фразу и до трёх соседних реплик в пределах настройки ниже. Расходуется дневной лимит сервиса. Без ИИ доступны словарь, слова встречи и ручной ввод.");
        Flag("Учитывать прошлую фразу (только Whisper на ПК)",cfg.SpeechContext,b=>cfg.SpeechContext=b);
        Label("Словарь для распознавания");
        var terms=new TextBox{Text=cfg.Glossary,TextWrapping=TextWrapping.Wrap,Height=72,AcceptsReturn=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxLength=240};
        active.Children.Add(terms);commit.Add(()=>cfg.Glossary=terms.Text.Trim());
        Hint("Введите имена и термины через запятую на языке разговора. Например, густина, об'єм, закон Архімеда. Словарь помогает точной модели в облаке и Whisper.");
        Range("Последние фразы в запросе",cfg.Memory,0,24,1,"",i=>cfg.Memory=i);
        Flag("Учитывать четыре предыдущих ответа",cfg.History,b=>cfg.History=b);
        Label("Что важно знать о встрече");
        var notes=new TextBox{Text=cfg.Notes,TextWrapping=TextWrapping.Wrap,Height=157,AcceptsReturn=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxLength=6000};
        active.Children.Add(notes);commit.Add(()=>cfg.Notes=notes.Text.Trim());
        Hint("Например, укажите должность, ваш опыт, термины проекта и пожелания к ответам. Этот текст сохраняется и уходит вместе с каждым запросом. Не вводите пароли.");
        Hint("«Итоги встречи» использует всю расшифровку. Если её нет, учитывается текстовый диалог.");
        Page("Подключение","\uE839");
        var provider=Choice("Генерация ответов",new[]{"Groq  ·  бесплатный тариф, быстро","Codex  ·  через подписку ChatGPT","OpenAI API  ·  платно"},!cfg.Api?1:cfg.Groq?0:2,i=>{cfg.Api=i!=1;cfg.Groq=i==0;});
        var connection=active;
        var groqFields=new StackPanel();connection.Children.Add(groqFields);active=groqFields;
        Label("Ключ Groq");
        groq=new PasswordBox{Password=cfg.GroqKey,Background=UI.Ink("Bg"),Foreground=UI.Ink("Text"),BorderBrush=UI.Ink("Line"),Padding=new Thickness(8),MaxLength=500};
        active.Children.Add(groq);
        var groqLink=UI.Btn("Получить бесплатный ключ",()=>Setup.Browse(Setup.KeyPage),"Ghost");
        groqLink.Foreground=UI.Ink("Lila");groqLink.HorizontalAlignment=HorizontalAlignment.Left;groqLink.Margin=new Thickness(0,6,0,0);active.Children.Add(groqLink);
        Hint("Этот же ключ нужен для точного распознавания вопросов. Он хранится зашифрованным для вашей учётной записи Windows.");
        var groqModel=new TextBox{Text=cfg.GroqModel,MaxLength=100};
        Label("Модель Groq");active.Children.Add(groqModel);
        Hint("По умолчанию "+Prompter.Groq.DefaultModel+". При исчерпании лимита программа сама попробует "+Prompter.Groq.SpareModel+".");
        commit.Add(()=>{cfg.GroqKey=groq.Password.Trim();cfg.GroqModel=groqModel.Text.Trim().Length>0?groqModel.Text.Trim():Prompter.Groq.DefaultModel;});
        var codexFields=new StackPanel();connection.Children.Add(codexFields);active=codexFields;
        Picker=new ModelPicker(()=>cfg,()=>{},false);active.Children.Add(Picker.View);
        var explain=new Border{CornerRadius=new CornerRadius(10),Background=UI.Ink("#212838"),Padding=new Thickness(14,10,14,12),Margin=new Thickness(0,12,0,6)};
        var help=new StackPanel();explain.Child=help;active.Children.Add(explain);
        help.Children.Add(UI.Txt("Как выбрать уровень",14,"Lila",true));
        var how=UI.Txt("Для быстрого ответа на встрече выберите «Низкий». Для сложных задач попробуйте «Высокий» или «Очень высокий». Уровни зависят от модели.",13,"Muted");how.Margin=new Thickness(0,5,0,0);how.LineHeight=19;help.Children.Add(how);
        Hint(Engines.FindCodex()==null?"Codex не найден. Установите Codex для Windows и войдите через ChatGPT.":"Codex найден. Используется вход в Codex на этом компьютере и лимиты вашего аккаунта.");
        Hint("Модель и уровень можно менять прямо над ответом. Скрытые в Codex модели могут быть недоступны для обычных запросов.");
        var apiModel=new StackPanel();connection.Children.Add(apiModel);active=apiModel;
        Label("Модель для OpenAI API");
        var model=new TextBox{Text=cfg.Model,MaxLength=100};active.Children.Add(model);
        var apiKey=new StackPanel();connection.Children.Add(apiKey);active=apiKey;
        Label("Ключ OpenAI API");
        var pass=new PasswordBox{Password=cfg.Key,Background=UI.Ink("Bg"),Foreground=UI.Ink("Text"),BorderBrush=UI.Ink("Line"),Padding=new Thickness(8),MaxLength=500};
        active.Children.Add(pass);
        Hint("Нужен только для OpenAI. Если поле пустое, API использует OPENAI_API_KEY. Запросы к API оплачиваются отдельно.");
        var link=UI.Btn("Открыть страницу ключей OpenAI",()=>Process.Start("https://platform.openai.com/api-keys"),"Ghost");
        link.Foreground=UI.Ink("Lila");link.HorizontalAlignment=HorizontalAlignment.Left;link.Margin=new Thickness(0,9,0,0);active.Children.Add(link);
        Hint("Ключ хранится в зашифрованных настройках Windows для вашей учётной записи.");
        Action fields=()=>{
            bool codex=provider.SelectedIndex==1,openai=provider.SelectedIndex==2;
            groqFields.Visibility=provider.SelectedIndex==0||(speech.SelectedIndex!=1&&speech.SelectedIndex<3)?Visibility.Visible:Visibility.Collapsed;
            codexFields.Visibility=codex?Visibility.Visible:Visibility.Collapsed;
            apiModel.Visibility=openai?Visibility.Visible:Visibility.Collapsed;
            apiKey.Visibility=openai||speech.SelectedIndex==2?Visibility.Visible:Visibility.Collapsed;
        };
        provider.SelectionChanged+=(s,e)=>{fields();if(provider.SelectedIndex==1&&!CodexModels.Live)CodexModels.Refresh();};
        speech.SelectionChanged+=(s,e)=>fields();fields();
        commit.Add(()=>{cfg.Key=pass.Password.Trim();cfg.Model=model.Text.Trim();});
        Page("Окно и клавиши","\uE7F4");
        Range("Размер текста ответов",cfg.TextSize,14,30,1," пт",i=>cfg.TextSize=i);
        Range("Непрозрачность",cfg.Alpha,55,100,5," %",i=>cfg.Alpha=i);
        Flag("Поверх других окон",cfg.Pinned,b=>cfg.Pinned=b);
        Flag("Глобальные клавиши F6 и F9",cfg.GlobalKeys,b=>cfg.GlobalKeys=b);
        Hint("F6 открывает поле вопроса. F9 отправляет последнюю фразу. Если вы говорите сейчас, программа сначала завершит распознавание.");
        Label("В главном окне");
        Hint("Ctrl+M    Компактный вид\nCtrl+S     Сохранить встречу в архив\nF3            Задать вопрос повторно\nF7            Открыть архив\nF1            Краткая справка");
        Page("Фон","\uE91B");
        PictureSettings();
        Select(0);
    }
    internal Options CollectOptions(){
        foreach(var f in commit)f();
        return cfg;
    }
    void Save(){
        CollectOptions();
        if(cfg.Api&&!cfg.Groq&&cfg.Token()==""){Select(3);MessageBox.Show(Win,"Для ответов через OpenAI API нужен ключ.");return;}
        if(cfg.Speech=="cloud"&&cfg.CloudToken()==""){Select(3);MessageBox.Show(Win,"Для облачного распознавания нужен ключ Groq или OpenAI.");return;}
        if(cfg.Api&&!cfg.Groq&&String.IsNullOrWhiteSpace(cfg.Model)){Select(3);MessageBox.Show(Win,"Укажите модель API.");return;}
        if(!SavePicture())return;
        Win.DialogResult=true;
    }
    public Options Show(){return Win.ShowDialog()==true?cfg:null;}
 }
}
