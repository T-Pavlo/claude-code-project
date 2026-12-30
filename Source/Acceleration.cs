using System;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;

namespace Prompter {
 public partial class Settings {
    internal ComboBox Compute,Adapter;
    int scanNumber;
    void AcceleratorSettings(ComboBox speech){
        var parent=active;
        var block=new StackPanel();active.Children.Add(block);active=block;
        Compute=Choice("Ускорение Whisper",new[]{"Авто  ·  CUDA → Vulkan → CPU","CUDA  ·  NVIDIA","Vulkan  ·  AMD, Intel и NVIDIA","CPU  ·  только процессор"},
            SpeechPool.Index(cfg.Acceleration),i=>cfg.Acceleration=SpeechPool.Mode(i));
        var state=UI.Txt("",13,"Muted");state.Margin=new Thickness(0,7,0,3);state.LineHeight=18;
        active.Children.Add(state);
        var devices=new StackPanel{Margin=new Thickness(0,5,0,0)};
        var row=new DockPanel();
        var refresh=UI.Btn("\uE72C",null,"Icon","Обновить список видеокарт");
        refresh.Margin=new Thickness(5,0,0,0);UI.Put(row,refresh,Dock.Right);
        Adapter=new ComboBox{FontSize=13};row.Children.Add(Adapter);
        devices.Children.Add(row);active.Children.Add(devices);
        active=parent;
        string last=cfg.Acceleration;
        string selected=cfg.AdapterName??"";
        Action scan=async ()=>{
            int revision=++scanNumber;
            string mode=SpeechPool.Mode(Compute.SelectedIndex);
            bool local=speech.SelectedIndex>2;
            block.Visibility=local?Visibility.Visible:Visibility.Collapsed;
            if(!local)return;
            bool gpu=mode=="cuda"||mode=="vulkan";
            devices.Visibility=gpu?Visibility.Visible:Visibility.Collapsed;
            if(!gpu){
                state.Text=mode=="auto"?"Сначала проверяется CUDA, затем Vulkan. Приоритет у дискретной видеокарты. Если ускорение недоступно, используется процессор.":"Видеокарта не используется. Для слабого процессора попробуйте Whisper Small.";
                last=mode;return;
            }
            if(last==mode&&Adapter.SelectedIndex>=0)selected=Adapter.SelectedIndex>0?(string)Adapter.SelectedItem:"";
            if(last!=mode)selected=cfg.Acceleration==mode?cfg.AdapterName:"";
            last=mode;
            Adapter.Items.Clear();Adapter.Items.Add("Автовыбор видеокарты");
            if(!String.IsNullOrEmpty(selected))Adapter.Items.Add(selected);
            Adapter.SelectedIndex=Adapter.Items.Count-1;
            Adapter.IsEnabled=false;refresh.IsEnabled=false;
            state.Text="Поиск видеокарт "+SpeechPool.Label(mode)+"…";
            var cards=await Task.Run(()=>SpeechPool.ListCards(mode)).ConfigureAwait(false);
            await Win.Dispatcher.InvokeAsync(()=>{
                if(revision!=scanNumber)return;
                Adapter.Items.Clear();Adapter.Items.Add("Автовыбор видеокарты");
                foreach(var card in cards)Adapter.Items.Add(card);
                int found=Adapter.Items.IndexOf(selected);
                Adapter.SelectedIndex=Math.Max(0,found);
                Adapter.IsEnabled=cards.Length>0;refresh.IsEnabled=true;
                state.Text=cards.Length==0?"Совместимые видеокарты не найдены. Проверьте драйвер. Пока будет использоваться CPU.":
                    found<0&&!String.IsNullOrEmpty(selected)?"Сохранённая видеокарта не найдена. Выберите доступную.":
                    "Автовыбор · "+cards[0]+". При сбое ускорения используется CPU.";
            });
        };
        refresh.Click+=(s,e)=>scan();Compute.SelectionChanged+=(s,e)=>scan();
        speech.SelectionChanged+=(s,e)=>scan();Win.Closed+=(s,e)=>scanNumber++;
        commit.Add(()=>{
            if(speech.SelectedIndex>2)cfg.AdapterName=(cfg.Acceleration=="cuda"||cfg.Acceleration=="vulkan")&&Adapter.SelectedIndex>0?(string)Adapter.SelectedItem:"";
        });
        scan();
    }
 }
}
