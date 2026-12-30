using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Prompter {
    // Only a local image is accepted. A stream snapshot keeps the original file unlocked.
    internal static class Backdrop {
        static string FileName {get{return Path.Combine(Vault.Root,"wallpaper.dat");}}
        internal static BitmapSource Decode(Stream source){
            var decoder=BitmapDecoder.Create(source,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
            if(!(decoder is PngBitmapDecoder||decoder is JpegBitmapDecoder||decoder is BmpBitmapDecoder))
                throw new InvalidDataException("Подойдут PNG, JPEG или BMP.");
            var frame=decoder.Frames[0];
            int w=frame.PixelWidth,h=frame.PixelHeight;
            if(w<1||h<1||(long)w*h>64000000)throw new InvalidDataException("Максимум 64 мегапикселя.");
            source.Position=0;
            var b=new BitmapImage();b.BeginInit();b.CacheOption=BitmapCacheOption.OnLoad;
            if(Math.Max(w,h)>3200){if(w>=h)b.DecodePixelWidth=3200;else b.DecodePixelHeight=3200;}
            b.StreamSource=source;b.EndInit();b.Freeze();return b;
        }
        internal static BitmapSource Read(int kind){
            if(kind==1){
                try{
                    using(var s=new MemoryStream(Convert.FromBase64String(Vault.Read<string>(FileName)),false))return Decode(s);
                }catch{return null;}
            }
            return null;
        }
        internal static void Store(byte[] data){Vault.Write(FileName,Convert.ToBase64String(data));}
        internal static ImageBrush Brush(BitmapSource source,int fit){
            if(source==null)return null;
            var b=new ImageBrush(source){Stretch=fit==1?Stretch.Uniform:Stretch.UniformToFill,AlignmentX=AlignmentX.Center,
                AlignmentY=AlignmentY.Center,TileMode=TileMode.None};
            RenderOptions.SetBitmapScalingMode(b,BitmapScalingMode.HighQuality);
            b.Freeze();return b;
        }
    }
    public partial class Desktop {
        void SetBackground(){
            var source=Backdrop.Read(cfg.Picture);
            At<Border>("Wallpaper").Background=Backdrop.Brush(source,cfg.Fit);
            At<Border>("WallShade").Opacity=source==null?0:Math.Max(0,Math.Min(.9,cfg.Shade*.01));
            See("WallEdges",source!=null);
            foreach(string name in new[]{"SpeechPanel","AnswerPanel","AudioBar"}){
                var panel=At<Border>(name);
                panel.Background=UI.Ink(source==null?"Surface":name=="AudioBar"?"#A3121824":"#45101725");
                panel.BorderBrush=UI.Ink(source==null?"Line":"#4057667D");
            }
        }
    }
    public partial class Settings {
        internal byte[] pendingPicture;
        internal Border pictureSample;
        internal Slider shade;
        internal ComboBox fit;
        internal Button hidePicture;
        BitmapSource picture;
        TextBlock feedback;
        Border cover;
        void UpdateSample(){
            pictureSample.Background=Backdrop.Brush(picture,fit.SelectedIndex);
            cover.Opacity=picture==null?0:shade.Value/100;
            shade.IsEnabled=fit.IsEnabled=picture!=null;
            feedback.Foreground=UI.Ink("Muted");
            feedback.Text=cfg.Picture!=1?"Однотонный тёмный фон":
                picture!=null?"Своя фотография":"Не удалось открыть фон. Выберите другой файл.";
        }
        internal void LoadPicture(string path){
            try{
                var info=new FileInfo(path);
                if(info.Length<20||info.Length>16*1024*1024)throw new InvalidDataException("Выберите изображение до 16 МБ.");
                var bytes=File.ReadAllBytes(path);
                using(var stream=new MemoryStream(bytes,false))picture=Backdrop.Decode(stream);
                pendingPicture=bytes;cfg.Picture=1;UpdateSample();
            }catch(Exception ex){
                feedback.Foreground=UI.Ink("#FFC884");
                feedback.Text=ex is InvalidDataException?ex.Message:"Не удалось открыть файл. Выберите изображение PNG, JPEG или BMP.";
            }
        }
        void PictureSettings(){
            picture=Backdrop.Read(cfg.Picture);
            Hint("Фотография появится в главном окне. Текст и кнопки останутся поверх неё. На слабом компьютере лучше оставить однотонный фон.");
            var sample=new Grid{Height=157,Background=UI.Ink("Bg"),ClipToBounds=true};
            pictureSample=new Border();cover=new Border{Background=UI.Ink("#080E19")};
            sample.Children.Add(pictureSample);sample.Children.Add(cover);
            var label=UI.Txt("Пример текста ответа",16,"Text",true);
            sample.Children.Add(new Border{VerticalAlignment=VerticalAlignment.Bottom,Background=UI.Ink("#45101725"),Padding=new Thickness(14,10,14,10),Child=label});
            active.Children.Add(new Border{BorderBrush=UI.Ink("#3D485E"),BorderThickness=new Thickness(1),Margin=new Thickness(0,11,0,0),Child=sample});
            feedback=UI.Txt("",12.5,"Muted");feedback.Margin=new Thickness(0,6,0,8);active.Children.Add(feedback);
            var buttons=new WrapPanel();active.Children.Add(buttons);
            var choose=UI.Btn("Загрузить фото…",()=>{
                var file=new OpenFileDialog{Title="Выберите фон",Filter="Изображения|*.png;*.jpg;*.jpeg;*.bmp",CheckFileExists=true};
                if(file.ShowDialog(Win)==true)LoadPicture(file.FileName);
            },"Primary");
            hidePicture=UI.Btn("Без фото",()=>{cfg.Picture=2;pendingPicture=null;picture=null;UpdateSample();},"Ghost");
            foreach(var b in new[]{choose,hidePicture}){b.FontSize=13;b.Margin=new Thickness(0,0,6,0);buttons.Children.Add(b);}
            fit=Choice("Размещение",new[]{"Заполнить окно","Показать фото целиком"},cfg.Fit,i=>cfg.Fit=i);
            Range("Затемнение",cfg.Shade,0,90,1," %",i=>cfg.Shade=i);
            shade=(Slider)active.Children[active.Children.Count-1];
            fit.SelectionChanged+=(s,e)=>UpdateSample();
            shade.ValueChanged+=(s,e)=>cover.Opacity=shade.Value/100;
            Hint("PNG, JPEG или BMP до 16 МБ. Своё фото вы храните в зашифрованном виде на этом компьютере. Модель его не получает.");
            UpdateSample();
        }
        internal bool SavePicture(){
            if(cfg.Picture!=1||pendingPicture==null)return true;
            try{Backdrop.Store(pendingPicture);return true;}
            catch{Select(5);feedback.Text="Не удалось сохранить фотографию в профиле Windows.";feedback.Foreground=UI.Ink("#FFC884");return false;}
        }
    }
}
