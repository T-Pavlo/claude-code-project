using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

// Lightweight recognizer for old processors. One persistent process, framed
// 16 kHz PCM on stdin, one text line per phrase on stdout. The working
// directory is the model folder: libvosk cannot open non-ASCII paths, so
// models are always addressed by a short relative name.
internal static class VoskWorker {
    const string Lib="libvosk.dll";
    [DllImport("kernel32.dll")]static extern uint SetErrorMode(uint flags);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern bool SetDllDirectory(string path);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern void vosk_set_log_level(int level);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern IntPtr vosk_model_new(string path);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern IntPtr vosk_recognizer_new(IntPtr model,float rate);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern void vosk_recognizer_set_words(IntPtr r,int on);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern int vosk_recognizer_accept_waveform(IntPtr r,byte[] data,int bytes);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern IntPtr vosk_recognizer_result(IntPtr r);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern IntPtr vosk_recognizer_final_result(IntPtr r);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern void vosk_recognizer_free(IntPtr r);

    // Confidence that a model never reached on speech in another language
    // (measured on FLEURS recordings). Above it no other language is tried.
    static double Sure(string lang){return lang=="uk"?.91:lang=="ru"?.89:.85;}
    const int Probe=5*32000; // other languages listen only to the first seconds
    static readonly Dictionary<string,IntPtr> models=new Dictionary<string,IntPtr>();
    static string last="";

    static string Utf8(IntPtr p){
        int n=0;while(Marshal.ReadByte(p,n)!=0)n++;
        var b=new byte[n];Marshal.Copy(p,b,0,n);return Encoding.UTF8.GetString(b);
    }
    static readonly Regex Text=new Regex("\"text\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"",RegexOptions.Compiled);
    static readonly Regex Conf=new Regex("\"conf\"\\s*:\\s*([0-9.]+)",RegexOptions.Compiled);
    sealed class Guess {public string Lang,Text="";public double Total;public int Words;
        public double Score{get{return Words==0?0:Total/Words;}}}
    static void Collect(Guess g,string json){
        var m=Text.Match(json);
        string s=m.Success?Regex.Unescape(m.Groups[1].Value).Trim():"";
        if(s.Length==0)return;
        g.Text=g.Text.Length==0?s:g.Text+" "+s;
        foreach(Match c in Conf.Matches(json)){g.Total+=Double.Parse(c.Groups[1].Value,CultureInfo.InvariantCulture);g.Words++;}
    }
    static Guess Decode(string lang,byte[] pcm){
        var g=new Guess{Lang=lang};
        IntPtr r=vosk_recognizer_new(models[lang],16000);
        if(r==IntPtr.Zero)throw new InvalidDataException("recognizer");
        try{
            vosk_recognizer_set_words(r,1);
            var part=new byte[8000];
            for(int at=0;at<pcm.Length;at+=part.Length){
                int n=Math.Min(part.Length,pcm.Length-at);
                Buffer.BlockCopy(pcm,at,part,0,n);
                if(vosk_recognizer_accept_waveform(r,part,n)==1)Collect(g,Utf8(vosk_recognizer_result(r)));
            }
            Collect(g,Utf8(vosk_recognizer_final_result(r)));
        }finally{vosk_recognizer_free(r);}
        return g;
    }
    static Guess Best(string wanted,byte[] pcm){
        if(wanted!="auto"&&models.ContainsKey(wanted))return Decode(wanted,pcm);
        string[] order=models.Keys.OrderByDescending(k=>k==last).ToArray();
        var best=Decode(order[0],pcm);
        if(best.Score>=Sure(order[0])&&best.Words>=3){last=order[0];return best;}
        bool cut=pcm.Length>Probe*3/2;
        byte[] head=pcm;
        if(cut){head=new byte[Probe];Buffer.BlockCopy(pcm,0,head,0,Probe);}
        string winner=order[0];
        // A few words are weak evidence, so a conversation keeps its language.
        double lead=last!=""&&best.Words<8?.08:0;
        foreach(string lang in order.Skip(1)){
            var g=Decode(lang,head);
            if(g.Score>best.Score+(winner==order[0]?lead:0)){best=g;winner=lang;}
            if(winner==lang&&g.Score>=Sure(lang)&&g.Words>=3)break;
        }
        if(cut&&winner!=order[0])best=Decode(winner,pcm);
        if(best.Words>1)last=best.Lang;
        return best;
    }
    // args: language folders to load
    static int Main(string[] args){
        try{
            SetErrorMode(0x8003);
            SetDllDirectory(AppDomain.CurrentDomain.BaseDirectory);
            vosk_set_log_level(-1);
            foreach(string lang in args){
                IntPtr m=vosk_model_new(lang);
                if(m==IntPtr.Zero){Console.Error.WriteLine("model "+lang);return 2;}
                models[lang]=m;
            }
            if(models.Count==0)return 3;
            using(var input=new BinaryReader(Console.OpenStandardInput())){
                Console.WriteLine("READY\t"+String.Join(",",models.Keys));Console.Out.Flush();
                while(true){
                    int count=input.ReadInt32();
                    if(count==0)break;
                    if(count<2||count%2!=0||count>16000*2*900)return 4;
                    string wanted=input.ReadString();
                    byte[] pcm=input.ReadBytes(count);
                    if(pcm.Length!=count)return 5;
                    var g=Best(wanted,pcm);
                    Console.WriteLine("OK\t"+g.Lang+"\t"+g.Score.ToString("0.000",CultureInfo.InvariantCulture)+"\t"+Convert.ToBase64String(Encoding.UTF8.GetBytes(g.Text)));
                    Console.Out.Flush();
                }
            }
            return 0;
        }catch(EndOfStreamException){return 0;}
        catch(Exception e){Console.Error.WriteLine(e.GetType().Name+" "+e.Message);return 1;}
    }
}
