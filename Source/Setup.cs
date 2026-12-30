using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Prompter {
    // First run: pick languages, download small models, paste one free key.
    internal sealed class Setup {
        internal const string KeyPage="https://console.groq.com/keys";
        readonly Options cfg;
        internal readonly Window Win;
        readonly CancellationTokenSource stop=new CancellationTokenSource();
        readonly PasswordBox key;
        readonly TextBlock keyState;
        readonly Dictionary<VoicePack,CheckBox> picks=new Dictionary<VoicePack,CheckBox>();
        readonly Dictionary<VoicePack,TextBlock> states=new Dictionary<VoicePack,TextBlock>();
        readonly ComboBox speech;
        readonly ProgressBar bar;
        readonly Button load,check;
        bool loading;
        internal static void Browse(string url){try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}catch{UI.ClipboardText(url);MessageBox.Show("Откройте в браузере адрес, он скопирован:\n"+url,"Суфлёр");}}
        static TextBlock Note(string s){var t=UI.Txt(s,13,"Muted");t.LineHeight=18;t.Margin=new Thickness(0,5,0,0);return t;}
        public Setup(Window owner,Options options){
            cfg=options;
            var body=new DockPanel();
            Win=UI.Popup(owner,"Мастер настройки",600,690,body);
            var finish=UI.Btn("Готово",()=>Win.Close(),"Primary");
            finish.HorizontalAlignment=HorizontalAlignment.Right;finish.Margin=new Thickness(0,12,0,0);UI.Put(body,finish,Dock.Bottom);
            var page=new StackPanel{Margin=new Thickness(2,0,14,4)};
            body.Children.Add(UI.Scroll(page));

            page.Children.Add(UI.Txt("1.  Языки, которые нужно слышать",16,"Text",true));
            page.Children.Add(Note("Модели работают прямо на компьютере, даже старом. Загружаются один раз. Чем меньше языков, тем быстрее."));
            foreach(var pack in VoicePack.All){
                var row=new DockPanel{Margin=new Thickness(0,11,0,0)};
                var state=UI.Txt("",13,"Muted");UI.Put(row,state,Dock.Right);
                var box=new CheckBox{Content=pack.Name,IsChecked=!pack.Ready&&pack.Lang!="en"};
                row.Children.Add(box);page.Children.Add(row);
                picks[pack]=box;states[pack]=state;
            }
            bar=new ProgressBar{Height=6,Maximum=1,Margin=new Thickness(0,12,0,0),Foreground=UI.Ink("Mint"),Background=UI.Ink("Soft"),BorderThickness=new Thickness(0),Visibility=Visibility.Collapsed};
            page.Children.Add(bar);
            load=UI.Btn("Загрузить выбранные",Load);load.HorizontalAlignment=HorizontalAlignment.Left;load.Margin=new Thickness(0,12,0,0);page.Children.Add(load);

            var ask=UI.Txt("На каком языке говорят чаще всего",14,"Text",true);ask.Margin=new Thickness(0,16,0,6);page.Children.Add(ask);
            speech=new ComboBox{ItemsSource=new[]{"Авто  ·  медленнее, возможны ошибки в коротких фразах","Українська","Русский","English"},SelectedIndex=cfg.Input};
            page.Children.Add(speech);

            var title=UI.Txt("2.  Бесплатный ключ Groq",16,"Text",true);title.Margin=new Thickness(0,25,0,0);page.Children.Add(title);
            page.Children.Add(Note("Нужен для ответов и точного распознавания вопросов. Нажмите кнопку, войдите через Google или почту, выберите Create API Key и вставьте ключ сюда."));
            var open=UI.Btn("Открыть страницу ключей",()=>Browse(KeyPage));open.HorizontalAlignment=HorizontalAlignment.Left;open.Margin=new Thickness(0,11,0,10);page.Children.Add(open);
            var line=new DockPanel();
            check=UI.Btn("Проверить",Verify);check.Margin=new Thickness(9,0,0,0);UI.Put(line,check,Dock.Right);
            key=new PasswordBox{Password=cfg.GroqKey,Background=UI.Ink("Bg"),Foreground=UI.Ink("Text"),BorderBrush=UI.Ink("Line"),Padding=new Thickness(8),MaxLength=500};
            line.Children.Add(key);page.Children.Add(line);
            keyState=Note("Ключ хранится в зашифрованных настройках Windows.");page.Children.Add(keyState);
            page.Children.Add(Note("Без ключа программа будет только записывать разговор текстом. Codex или OpenAI можно выбрать в «Настройки → Подключение»."));
            Win.Closing+=(s,e)=>{
                stop.Cancel();
                cfg.GroqKey=key.Password.Trim();cfg.Input=Math.Max(0,speech.SelectedIndex);
                // Entering a key here means the person wants to use it.
                if(cfg.GroqKey!=""&&cfg.Api)cfg.Groq=true;
            };
            Refresh();
        }
        void Refresh(){
            foreach(var pack in VoicePack.All){
                bool ready=pack.Ready;
                states[pack].Text=ready?"установлена":pack.Megabytes;states[pack].Foreground=UI.Ink(ready?"Mint":"Muted");
                picks[pack].IsEnabled=!ready&&!loading;if(ready)picks[pack].IsChecked=true;
            }
            load.IsEnabled=!loading&&VoicePack.All.Any(p=>!p.Ready);
        }
        async void Load(){
            var list=VoicePack.All.Where(p=>!p.Ready&&picks[p].IsChecked==true).ToArray();
            if(list.Length==0||loading)return;
            loading=true;Refresh();bar.Visibility=Visibility.Visible;
            string error=null;
            foreach(var item in list){
                var pack=item;
                try{
                    await Task.Run(()=>pack.Install((x,text)=>Win.Dispatcher.BeginInvoke(new Action(()=>{
                        if(!loading||pack.Ready)return;
                        bar.Value=x;states[pack].Text=text;
                    })),stop.Token));
                }catch(OperationCanceledException){return;}
                catch(Exception e){error=e.GetBaseException().Message;break;}
                Refresh();
            }
            loading=false;bar.Visibility=Visibility.Collapsed;Refresh();
            if(error!=null)MessageBox.Show(Win,error,"Загрузка модели",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
        async void Verify(){
            string value=key.Password.Trim();
            if(value==""){keyState.Text="Сначала вставьте ключ.";return;}
            check.IsEnabled=false;keyState.Text="Проверяю…";keyState.Foreground=UI.Ink("Muted");
            string text="Ключ работает.";string ink="Mint";
            using(var limit=CancellationTokenSource.CreateLinkedTokenSource(stop.Token)){
                limit.CancelAfter(15000);
                try{await Groq.Test(value,limit.Token);}
                catch(CloudError e){text=e.Message;ink="#FFC884";}
                catch(Exception){text="Нет ответа от Groq. Проверьте интернет.";ink="#FFC884";}
            }
            if(stop.IsCancellationRequested)return;
            keyState.Text=text;keyState.Foreground=UI.Ink(ink);check.IsEnabled=true;
        }
        public void Show(){Win.ShowDialog();}
    }
}
