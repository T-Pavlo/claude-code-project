using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Prompter {
 public partial class Desktop {
    bool ConfirmLeave(bool close){
        if(!close&&(running||reading||busy)){
            Warn("Перед сменой встречи нажмите «Стоп» и дождитесь обработки всех фраз и ответов.");return false;
        }
        if(close&&(running||reading||busy)&&MessageBox.Show(Win,"Завершить работу? Незаконченные фразы и запросы будут отменены.","Суфлёр",MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK)return false;
        if(!dirty||!meeting.HasData())return true;
        var ask=MessageBox.Show(Win,"Сохранить расшифровку и ответы в локальный архив?","Суфлёр",MessageBoxButton.YesNoCancel,MessageBoxImage.Question);
        return ask==MessageBoxResult.No||(ask==MessageBoxResult.Yes&&SaveMeeting());
    }
    bool SaveMeeting(){
        if(!meeting.HasData()){Warn("Сначала добавьте фразы или задайте вопрос.");return false;}
        var name=UI.Edit(Win,"Сохранить в архив",meeting.Title,true);if(name==null)return false;
        meeting.Title=name;
        try{
            Vault.Write(Vault.FileFor(meeting),meeting);
            dirty=false;T("State").Text="Сохранено";return true;
        }catch(Exception ex){Warn("Ошибка сохранения. "+ex.Message);return false;}
    }
    void SwitchMeeting(Meeting m){
        CloseWords();wordCache.Clear();requestedEdit=null;
        meeting=m;dirty=false;filter=false;watch.Reset();StopVoice();
        Box("Prompt").Clear();See("Notice",false);
        foreach(Window w in Win.OwnedWindows.Cast<Window>().ToArray())w.Close();
        RenderAll();ShowTurn(meeting.Chat.Count-1);AudioUI();
        if(m.HasData())T("State").Text="Из архива";
        Tick();
    }
    void Export(){
        if(!meeting.HasData()){Warn("Сначала добавьте фразы или задайте вопрос.");return;}
        var dialog=new SaveFileDialog{Filter="Текст UTF-8|*.txt",FileName="Суфлёр "+DateTime.Now.ToString("yyyy-MM-dd HH-mm")+".txt",Title="Сохранить незашифрованный текст"};
        if(dialog.ShowDialog(Win)==true){
            try{File.WriteAllText(dialog.FileName,meeting.Export(),new UTF8Encoding(true));}catch(Exception ex){Warn(ex.Message);}
        }
    }
    void Archive(){
        var body=new DockPanel();
        var win=UI.Popup(Win,"Архив встреч",610,505,body);
        var find=new TextBox{Margin=new Thickness(0,3,0,9),ToolTip="Название встречи или слова из разговора"};
        UI.Put(body,UI.Txt("Поиск по названию и содержимому",13,"Muted"),Dock.Top);UI.Put(body,find,Dock.Top);
        var list=new StackPanel();body.Children.Add(UI.Scroll(list));
        var items=new List<Meeting>();
        int failed=0;
        try{
            if(Directory.Exists(Vault.Sessions))
                foreach(var path in Directory.GetFiles(Vault.Sessions,"*.dat").OrderByDescending(p=>File.GetLastWriteTime(p))){
                    try{var m=Vault.Read<Meeting>(path);if(Vault.FileFor(m)==path)items.Add(m);}catch{failed++;}
                }
        }catch(Exception ex){Warn(ex.Message);return;}
        Meeting selected=null;
        Action refresh=null;
        refresh=()=>{
            list.Children.Clear();
            if(failed>0)list.Children.Add(UI.Txt("Не удалось открыть записей: "+failed,13,"Muted"));
            foreach(var m in items.Where(item=>item.Export().IndexOf(find.Text,StringComparison.CurrentCultureIgnoreCase)>=0)){
                var row=new DockPanel{Margin=new Thickness(0,4,0,4)};
                var del=UI.Btn("\uE74D",()=>{
                    if(MessageBox.Show(win,"Удалить из архива «"+m.Title+"»?","Суфлёр",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
                    try{File.Delete(Vault.FileFor(m));items.Remove(m);refresh();}catch(Exception ex){MessageBox.Show(win,ex.Message);}
                },"Icon","Удалить из архива");
                UI.Put(row,del,Dock.Right);
                var open=UI.Btn("",()=>{selected=m;win.Close();});open.HorizontalContentAlignment=HorizontalAlignment.Left;
                var details=new StackPanel();details.Children.Add(UI.Txt(m.Title,15,"Text",true));details.Children.Add(UI.Txt("Фраз  ·  "+m.Speech.Count+"       Ответов  ·  "+m.Chat.Count,13,"Muted"));open.Content=details;
                row.Children.Add(open);list.Children.Add(row);
            }
            if(list.Children.Count==0)list.Children.Add(UI.Txt(items.Count==0?"Здесь будут сохранённые встречи. Нажмите Ctrl+S в основном окне, чтобы добавить встречу.":"Ничего не найдено.",14,"Muted"));
        };
        find.TextChanged+=(s,e)=>refresh();refresh();win.ShowDialog();
        if(selected!=null&&ConfirmLeave(false))SwitchMeeting(selected);
    }
    void Help(){
        UI.Info(Win,"Как пользоваться Суфлёром",
          "1. Включите «Микрофон» для своего голоса или «Система» для звука звонка. Можно включить оба источника. Для звонка лучше надеть наушники. Согласуйте обработку речи с участниками.\n\n"+
          "2. «Звук ПК → Авто» подключает основное устройство и отдельный выход для звонков. Кнопка «Проверить звук» проверяет их до начала записи. Если звонок слышен через другой выход, выберите его в списке или укажите «Все выходы Windows».\n\n"+
          "Нажмите «Начать» и сделайте паузу после фразы. В шуме или при коротких фразах выберите язык вручную. В «Контекст» добавьте сложные слова в словарь.\n\n"+
          "3. Нажмите на ошибочное слово в расшифровке. Выберите подсказку или введите свой вариант. Затем нажмите «Ответить» под исправленной фразой. Карандаш позволяет изменить фразу целиком. F9 работает с последней фразой.\n\n"+
          "4. Введите вопрос и нажмите Enter. Shift+Enter переносит строку. Задать вопрос можно и без записи. Для перевода выберите «Перевод» и нужный язык ответа.\n\n"+
          "5. Модели речи и бесплатный ключ Groq настраиваются в «Настройки → Мастер настройки». Модель ответов меняется в «Настройки → Подключение».\n\n"+
          "F6   Поле вопроса     •     F9   Ответить на фразу\nF3   Повторить вопрос     •     F7   Архив\nCtrl+M   Компактный вид     •     Ctrl+,   Настройки\nCtrl+S   Сохранить     •     F1   Справка\n\n"+
          "Речь распознаётся на компьютере. В комбинированном режиме звук вопроса перед ответом отправляется в Groq для точной расшифровки. Для ответов туда же уходит текст вопроса и выбранный контекст.\n\n"+
          "Настройки и вручную сохранённые встречи зашифрованы средствами Windows. Экспорт TXT создаёт обычный текстовый файл. Проверяйте важные факты и имена.");
    }
 }
}
