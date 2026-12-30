using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Prompter {
    // Both the compact answer header and the connection settings use the same selector.
    internal sealed class ModelPicker {
        readonly Func<Options> read;
        readonly Action changed;
        readonly bool compact;
        readonly TextBlock modelText,effortText,note;
        internal readonly Button ModelButton,EffortButton;
        internal readonly StackPanel View=new StackPanel();
        internal readonly Popup Menu=new Popup{AllowsTransparency=true,StaysOpen=false,Placement=PlacementMode.Bottom,VerticalOffset=5};
        internal Border MenuBody;
        internal StackPanel Entries;
        bool levels;
        public ModelPicker(Func<Options> options,Action onChange,bool small){
            read=options;changed=onChange;compact=small;
            modelText=UI.Txt("",small?12.5:14,small?"Lila":"Text",true);
            effortText=UI.Txt("",small?12.5:14,"Text");
            ModelButton=MakeButton(modelText,false);EffortButton=MakeButton(effortText,true);
            ModelButton.Name="CodexModelButton";EffortButton.Name="CodexEffortButton";
            var row=new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1.08,GridUnitType.Star)});
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(small?5:12)});
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            var left=new StackPanel();var right=new StackPanel();Grid.SetColumn(right,2);
            row.Children.Add(left);row.Children.Add(right);
            if(!small){
                var a=UI.Txt("Модель Codex",14,"Text",true);
                var b=UI.Txt("Уровень рассуждения",14,"Text",true);
                a.Margin=b.Margin=new Thickness(0,16,0,7);
                left.Children.Add(a);right.Children.Add(b);
            }
            left.Children.Add(ModelButton);right.Children.Add(EffortButton);View.Children.Add(row);
            note=UI.Txt("",13,"Muted");note.LineHeight=19;
            if(!small){
                var bar=new DockPanel{Margin=new Thickness(0,10,0,0)};
                var update=UI.Btn("\uE72C",CodexModels.Refresh,"Icon","Обновить каталог Codex");
                UI.Put(bar,update,Dock.Right);bar.Children.Add(note);View.Children.Add(bar);
            }
            View.Loaded+=(s,e)=>{CodexModels.Changed-=Refresh;CodexModels.Changed+=Refresh;Refresh();};
            View.Unloaded+=(s,e)=>{CodexModels.Changed-=Refresh;Menu.IsOpen=false;};
            Refresh();
        }
        Button MakeButton(TextBlock text,bool effort){
            var btn=UI.Btn("",null);
            btn.Height=compact?32:39;btn.Padding=new Thickness(compact?8:12,1,compact?8:12,1);
            btn.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            btn.Background=UI.Ink(compact&&!effort?"#302C48":"Soft");
            btn.BorderBrush=UI.Ink(compact?(effort?"#364052":"#443C62"):"#3C4659");
            text.TextTrimming=TextTrimming.CharacterEllipsis;text.TextWrapping=TextWrapping.NoWrap;
            var content=new DockPanel();
            var arrow=UI.Txt("\uE70D",10,effort?"Muted":"Lila");
            arrow.FontFamily=new FontFamily("Segoe MDL2 Assets");arrow.Margin=new Thickness(5,1,0,0);
            UI.Put(content,arrow,Dock.Right);content.Children.Add(text);btn.Content=content;
            btn.Click+=(s,e)=>Open(effort);
            return btn;
        }
        public void Refresh(){
            var cfg=read();var m=CodexModels.Find(cfg.CodexModel);
            string model=CodexModels.Name(cfg.CodexModel);
            string eff=CodexModels.Label(CodexModels.Effective(cfg));
            bool auto=String.IsNullOrEmpty(cfg.CodexModel);
            modelText.Text=auto&&!compact?"По умолчанию":model;
            effortText.Text=String.IsNullOrEmpty(cfg.CodexEffort)&&!compact?"По умолчанию":eff;
            ModelButton.ToolTip="Модель Codex  ·  "+model+(auto?"  (по умолчанию)":"")+"\nВыбрать модель для следующих ответов";
            EffortButton.ToolTip="Уровень рассуждения  ·  "+eff+(String.IsNullOrEmpty(cfg.CodexEffort)?"  (по умолчанию)":"");
            note.Text=CodexModels.Loading?"Получаю список из Codex…":CodexModels.Error!=""?CodexModels.Error:
                m==null?"Обновите каталог или выберите модель по умолчанию.":
                "Для следующего ответа   ·   "+model+"   /   "+eff;
            if(Menu.IsOpen)Build();
        }
        void Open(bool effort){
            if(Menu.IsOpen)Menu.IsOpen=false;
            levels=effort;
            Menu.PlacementTarget=effort?EffortButton:ModelButton;
            if(CodexModels.Items.Length==0&&!CodexModels.Loading)CodexModels.Refresh();
            Build();Menu.IsOpen=true;
        }
        void AddRow(string title,string hint,string tag,bool selected,Action choose){
            var b=UI.Btn("",null);b.Tag=tag;
            b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.Padding=new Thickness(11,hint==null?7:8,10,hint==null?7:8);
            b.Background=selected?UI.Ink("#34344C"):Brushes.Transparent;
            var row=new DockPanel();
            var tick=UI.Txt(selected?"\uE73E":"",14,"Lila",true);tick.Width=17;
            tick.FontFamily=new FontFamily("Segoe MDL2 Assets");tick.Margin=new Thickness(10,0,0,0);UI.Put(row,tick,Dock.Right);
            var texts=new StackPanel();
            texts.Children.Add(UI.Txt(title,14,selected?"Lila":"Text",selected));
            if(!String.IsNullOrEmpty(hint)){
                var sub=UI.Txt(hint,12.5,"Muted");sub.Margin=new Thickness(0,2,0,0);texts.Children.Add(sub);
            }
            row.Children.Add(texts);b.Content=row;
            b.Click+=(s,e)=>{Menu.IsOpen=false;choose();Refresh();changed();};
            Entries.Children.Add(b);
            if(selected)Entries.Tag=b;
        }
        void Section(string name){
            var label=UI.Txt(name,12,"Muted",true);label.Margin=new Thickness(11,11,8,5);Entries.Children.Add(label);
        }
        void Build(){
            var cfg=read();var model=CodexModels.Find(cfg.CodexModel);
            var body=new DockPanel();
            var top=new DockPanel{Margin=new Thickness(11,0,3,3)};
            var reload=UI.Btn("\uE72C",CodexModels.Refresh,"Icon","Обновить список моделей");reload.FontSize=14;
            reload.IsEnabled=!CodexModels.Loading;UI.Put(top,reload,Dock.Right);
            top.Children.Add(UI.Txt(levels?"Уровень рассуждения":"Выбрать модель",13,"Muted",true));
            UI.Put(body,top,Dock.Top);
            if(CodexModels.Loading||CodexModels.Error!=""){
                var msg=UI.Txt(CodexModels.Loading?"Запрашиваю каталог…":CodexModels.Error,12.5,"Muted");
                msg.Margin=new Thickness(11,3,12,8);UI.Put(body,msg,Dock.Top);
            }
            Entries=new StackPanel();
            if(!levels){
                var current=CodexModels.Find("");
                AddRow("По умолчанию",current==null?"Рекомендация Codex":"Рекомендация Codex  ·  "+current.Title(),"",String.IsNullOrEmpty(cfg.CodexModel),()=>CodexModels.Choose(cfg,""));
                bool extra=false;
                foreach(var item in CodexModels.Items){
                    if(item.hidden&&!extra){Section("Дополнительные модели");extra=true;}
                    string hint=item.hidden?(item.model=="codex-auto-review"?"Служебная проверка действий Codex":"Скрыта в основном меню Codex"):null;
                    AddRow(item.Title(),hint,item.model,cfg.CodexModel==item.model,()=>CodexModels.Choose(cfg,item.model));
                }
            }else{
                AddRow("По умолчанию",model==null?"Рекомендация Codex":"Для этой модели  ·  "+CodexModels.Label(model.defaultReasoningEffort),"",String.IsNullOrEmpty(cfg.CodexEffort),()=>cfg.CodexEffort="");
                if(model!=null)foreach(string effort in model.Levels()){
                    AddRow(CodexModels.Label(effort),CodexModels.Hint(effort),effort,cfg.CodexEffort==effort,()=>cfg.CodexEffort=effort);
                }
            }
            var scroll=UI.Scroll(Entries);scroll.MaxHeight=Math.Min(levels?396:373,Math.Max(190,SystemParameters.WorkArea.Height*0.54));
            body.Children.Add(scroll);
            var panel=new Border{Width=levels?333:304,CornerRadius=new CornerRadius(15),Padding=new Thickness(6,5,6,7),BorderThickness=new Thickness(1),BorderBrush=UI.Ink("#444D60"),Background=UI.Ink("#222735"),Child=body};
            panel.PreviewKeyDown+=(s,e)=>{
                if(e.Key==Key.Escape){Menu.IsOpen=false;(levels?EffortButton:ModelButton).Focus();e.Handled=true;}
                if(e.Key==Key.Down||e.Key==Key.Up){
                    var el=Keyboard.FocusedElement as UIElement;
                    if(el!=null)el.MoveFocus(new TraversalRequest(e.Key==Key.Down?FocusNavigationDirection.Next:FocusNavigationDirection.Previous));
                    e.Handled=true;
                }
            };
            KeyboardNavigation.SetTabNavigation(panel,KeyboardNavigationMode.Cycle);
            MenuBody=panel;Menu.Child=panel;
            var focus=Entries.Tag as Button;
            if(focus!=null)panel.Loaded+=(s,e)=>panel.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(()=>{
                if(Menu.IsOpen&&Menu.Child==panel){focus.Focus();focus.BringIntoView();}
            }));
        }
    }
}
