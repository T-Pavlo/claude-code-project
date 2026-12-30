using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;

namespace Prompter {
    internal sealed class WordMenu {
        internal readonly Border View;
        internal readonly StackPanel Rows=new StackPanel();
        internal readonly TextBox Custom=new TextBox{MaxLength=80,FontSize=14,Padding=new Thickness(8,6,8,6)};
        internal readonly Button Apply;
        readonly Popup popup=new Popup{AllowsTransparency=true,StaysOpen=false,Placement=PlacementMode.Bottom,VerticalOffset=4};
        readonly TextBlock status=UI.Txt("",12.5,"Muted");
        readonly Correction word;
        readonly Action<string> replace;
        readonly string[] local;
        internal readonly List<Button> Quick=new List<Button>();
        internal readonly CancellationTokenSource Stop;
        bool closed;
        public WordMenu(Correction selected,string[] immediate,Action<string> onReplace,CancellationToken life){
            word=selected;local=immediate;replace=onReplace;
            Stop=CancellationTokenSource.CreateLinkedTokenSource(life);
            var body=new StackPanel();
            var title=new DockPanel{Margin=new Thickness(6,0,0,3)};
            UI.Put(title,UI.Btn("\uE8BB",Close,"Icon","Закрыть   Esc"),Dock.Right);
            var caption=UI.Txt("Заменить «"+word.Word+"»",15,"Text",true);
            caption.TextWrapping=TextWrapping.NoWrap;caption.TextTrimming=TextTrimming.CharacterEllipsis;
            title.Children.Add(caption);body.Children.Add(title);
            if(local.Length>0){
                var label=UI.Txt("По звучанию и написанию",12.5,"Muted");
                label.Margin=new Thickness(6,1,0,4);body.Children.Add(label);
                var choices=new WrapPanel();
                foreach(var value in local){
                    var b=UI.Btn(value,()=>Choose(value));b.Foreground=UI.Ink("Mint");Quick.Add(b);
                    b.Background=UI.Ink("#193634");b.FontSize=13;b.Padding=new Thickness(9,5,9,5);
                    b.Margin=new Thickness(2,1,3,3);b.MaxWidth=275;choices.Children.Add(b);
                }
                body.Children.Add(choices);
            }
            status.Margin=new Thickness(6,6,4,5);body.Children.Add(status);
            var scroll=UI.Scroll(Rows);
            scroll.MaxHeight=local.Length==0?195:156;
            body.Children.Add(scroll);
            var manual=new DockPanel{Margin=new Thickness(3,9,3,5)};
            Apply=UI.Btn("Заменить",()=>Choose(Custom.Text.Trim()),"Primary");
            Apply.Margin=new Thickness(6,0,0,0);Apply.IsEnabled=false;Apply.FontSize=13;
            Apply.Padding=new Thickness(10,5,10,5);UI.Put(manual,Apply,Dock.Right);
            var field=new Grid();field.Children.Add(Custom);
            var hint=UI.Txt("Свой вариант",13,"Muted");hint.IsHitTestVisible=false;
            hint.Margin=new Thickness(10,0,0,0);field.Children.Add(hint);
            manual.Children.Add(field);body.Children.Add(manual);
            Custom.ToolTip="Введите одно слово и нажмите Enter";
            Custom.TextChanged+=(s,e)=>{
                hint.Visibility=Custom.Text.Length>0?Visibility.Collapsed:Visibility.Visible;
                Apply.IsEnabled=word.Replace(word.Original,Custom.Text.Trim())!=null;
            };
            var outer=UI.Scroll(body);outer.MaxHeight=Math.Min(430,SystemParameters.WorkArea.Height*.8);
            View=new Border{Child=outer,Width=312,Padding=new Thickness(9,5,9,8),CornerRadius=new CornerRadius(15),
                BorderBrush=UI.Ink("#485369"),BorderThickness=new Thickness(1),Background=UI.Ink("#1E2533"),
                Focusable=true};
            TextElement.SetFontFamily(View,new FontFamily("Segoe UI"));
            KeyboardNavigation.SetTabNavigation(View,KeyboardNavigationMode.Cycle);
            View.PreviewKeyDown+=(s,e)=>{
                if(e.Key==Key.Escape){Close();e.Handled=true;}
                else if(e.Key==Key.Enter&&Custom.IsKeyboardFocusWithin&&Apply.IsEnabled){Choose(Custom.Text.Trim());e.Handled=true;}
                else if((e.Key==Key.Down||e.Key==Key.Up)&&Rows.Children.Count>0){
                    int i=Rows.Children.IndexOf(Keyboard.FocusedElement as UIElement);
                    int count=Rows.Children.Count;
                    Rows.Children[(i<0?(e.Key==Key.Down?0:count-1):(i+count+(e.Key==Key.Down?1:-1))%count)].Focus();
                    e.Handled=true;
                }
            };
        }
        void Choose(string value){
            if(closed)return;
            var changed=word.Replace(word.Original,value);
            if(changed==null)return;
            Close();replace(changed);
        }
        public void Loading(string provider){status.Text=provider+" подбирает варианты по смыслу…";}
        public void ShowChoices(string[] values,string empty){
            if(closed)return;
            Rows.Children.Clear();
            var ranked=word.Choices(values).ToArray();
            var preferred=Quick.Where(b=>ranked.Take(2).Contains((string)b.Content,StringComparer.OrdinalIgnoreCase)).ToArray();
            foreach(var b in preferred){b.Background=UI.Ink("Mint");b.Foreground=UI.Ink("#0D2927");b.FontWeight=FontWeights.SemiBold;}
            foreach(var value in ranked.Where(s=>!local.Contains(s,StringComparer.OrdinalIgnoreCase)).Take(5)){
                var b=UI.Btn("",()=>Choose(value),"Ghost");
                b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                b.Padding=new Thickness(8,6,8,6);b.Tag=value;
                var row=new DockPanel();
                var arrow=UI.Txt("\uE8AB",13,"Muted");arrow.FontFamily=new FontFamily("Segoe MDL2 Assets");
                UI.Put(row,arrow,Dock.Right);
                bool top=ranked.Take(2).Contains(value);
                row.Children.Add(UI.Txt(value,15,top?"Mint":"Text",top));
                if(top)b.Background=UI.Ink("#213A3B");
                b.Content=row;Rows.Children.Add(b);
            }
            status.Text=preferred.Length>0?"По смыслу · "+String.Join(" / ",preferred.Select(b=>(string)b.Content)):Rows.Children.Count==0?empty:"По смыслу фразы";
        }
        public void Open(TextBox target,Rect bounds,Action onClose){
            popup.Child=View;popup.PlacementTarget=target;popup.PlacementRectangle=bounds;
            popup.Closed+=(s,e)=>{
                Close();
                if(target.Text==word.Original&&target.SelectionStart==word.Offset&&target.SelectionLength==word.Word.Length)
                    target.Select(word.Offset,0);
                onClose();
            };
            target.Select(word.Offset,word.Word.Length);
            popup.IsOpen=true;View.Focus();
        }
        public void Close(){
            if(closed)return;
            closed=true;Stop.Cancel();Stop.Dispose();
            popup.IsOpen=false;
        }
    }

    public partial class Desktop {
        WordMenu wordMenu;
        readonly Dictionary<string,string[]> wordCache=new Dictionary<string,string[]>();
        void CloseWords(){
            if(wordMenu!=null)wordMenu.Close();
            wordMenu=null;
        }
        void EnableWordClick(TextBox text,Phrase phrase){
            text.ToolTip="Нажмите на слово для замены. Чтобы скопировать текст, выделите его мышью.";
            text.IsInactiveSelectionHighlightEnabled=true;
            text.SelectionOpacity=.65;
            Point down=new Point();bool click=false;
            text.AddHandler(Mouse.PreviewMouseDownEvent,new MouseButtonEventHandler((s,e)=>{
                click=e.ChangedButton==MouseButton.Left&&e.ClickCount==1&&Keyboard.Modifiers==ModifierKeys.None;
                down=e.GetPosition(text);
            }),true);
            text.AddHandler(Mouse.MouseUpEvent,new MouseButtonEventHandler((s,e)=>{
                if(!click||e.ChangedButton!=MouseButton.Left)return;
                click=false;
                var at=e.GetPosition(text);
                if(text.SelectionLength!=0||Math.Abs(down.X-at.X)>SystemParameters.MinimumHorizontalDragDistance||
                    Math.Abs(down.Y-at.Y)>SystemParameters.MinimumVerticalDragDistance)return;
                int index=text.GetCharacterIndexFromPoint(at,false);
                if(index>=0)Later(()=>OpenWords(text,phrase,index));
            }),true);
            text.PreviewKeyDown+=(s,e)=>{
                if(e.Key==Key.Enter&&text.SelectionLength==0){
                    OpenWords(text,phrase,Math.Min(text.CaretIndex,text.Text.Length-1));e.Handled=true;
                }
            };
            text.Unloaded+=(s,e)=>{if(wordMenu!=null&&text.SelectionLength>0)CloseWords();};
        }
        async void OpenWords(TextBox target,Phrase phrase,int index){
            var word=Correction.At(phrase.Text,index);
            if(word==null||leaving||!target.IsLoaded||target.Text!=phrase.Text||!meeting.Speech.Contains(phrase))return;
            CloseWords();
            var bounds=target.GetRectFromCharacterIndex(index);
            if(bounds.IsEmpty)return;
            var options=cfg.Copy();
            var owner=meeting;
            var local=word.Fast(owner,phrase,options);
            var menu=new WordMenu(word,local,updated=>{
                if(!leaving&&owner==meeting&&phrase.Text==word.Original)EditPhrase(phrase,updated);
            },life.Token);
            wordMenu=menu;
            var token=menu.Stop.Token;
            menu.Open(target,bounds,()=>{if(wordMenu==menu)wordMenu=null;});
            if(!options.WordSuggestions){menu.ShowChoices(new string[0],"Подсказки ИИ отключены в настройках.");return;}
            string input=word.Input(owner,phrase,options);
            string key=(options.Api?"api/"+options.AnswerModel():"codex/"+options.CodexModel)+"\n"+input;
            string[] values;
            if(wordCache.TryGetValue(key,out values)){menu.ShowChoices(values,"Других вариантов нет.");return;}
            menu.Loading(options.Api?(options.Groq?"Groq":"OpenAI API"):"Codex");
            try{
                menu.Stop.CancelAfter(30000);
                values=await Correction.Suggest(input,options,token);
                if(wordMenu!=menu||owner!=meeting||phrase.Text!=word.Original||leaving)return;
                if(values.Length!=0){
                    if(wordCache.Count>=48)wordCache.Clear();
                    wordCache[key]=values;
                }
                menu.ShowChoices(values,local.Length>0?"Других вариантов нет.":"Нет подходящих слов. Введите свой вариант.");
            }catch(Exception){
                if(wordMenu==menu&&!leaving)menu.ShowChoices(new string[0],token.IsCancellationRequested?
                    "Подбор занял слишком много времени. Введите слово вручную.":"Подсказки ИИ недоступны. Проверьте подключение или введите слово вручную.");
            }
        }
    }
}
