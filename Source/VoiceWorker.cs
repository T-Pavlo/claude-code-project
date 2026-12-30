using System;
using System.Runtime.InteropServices;
using System.Text;
using System.IO;
using System.Linq;
using System.Collections.Generic;

// One isolated, persistent whisper.cpp b5907 process. Only framed 16 kHz
// PCM is accepted over stdin. No microphone, files from the user or sockets.
internal static class VoiceWorker {
    // Native layout of whisper_full_params (b5907, Windows x64).
    [StructLayout(LayoutKind.Sequential)]
    struct Params {
        public int strategy,threads,maxText,offset,duration;
        public byte translate,noContext,noTimestamps,single,printSpecial,printProgress,printRealtime,printTimestamps,tokenTimestamps;
        public float threshold,thresholdSum;
        public int maxLen;
        public byte splitWords;
        public int maxTokens;
        public byte debug;
        public int audioCtx;
        public byte tdrz;
        public IntPtr regex,prompt;
        public byte carry;
        public IntPtr promptTokens;
        public int promptCount;
        public IntPtr language;
        public byte detect,suppressBlank,suppressNst;
        public float temp,initialTimestamp,lengthPenalty,tempInc,entropy,logprob,noSpeech;
        public int bestOf,beamSize;
        public float patience;
        public IntPtr segment,segmentData,progress,progressData,encoder,encoderData,abort,abortData,logits,logitsData;
        public IntPtr rules,ruleCount,ruleStart;
        public float grammarPenalty;
        public byte vad;
        public IntPtr vadModel;
        public float vadThreshold;
        public int vadSpeechMs,vadSilenceMs;
        public float vadMax;
        public int vadPad;
        public float vadOverlap;
    }
    const string Lib="whisper.dll";
#if VULKAN
    const string Registry="ggml-whisper.dll",BaseLib="ggml-base-whisper.dll",Prefix="../";
#else
    const string Registry="ggml.dll",BaseLib="ggml-base.dll",Prefix="";
#endif
    [StructLayout(LayoutKind.Sequential)]
    struct ContextOptions {
        public byte gpu,flash;
        public int device;
        public byte dtw;
        public int preset,top;
        public UIntPtr count;
        public IntPtr heads;
        public UIntPtr memory;
    }
    [DllImport("kernel32.dll")]static extern uint SetErrorMode(uint flags);
    [DllImport(Registry)]static extern void ggml_backend_load_all_from_path(string path);
    [DllImport(Registry)]static extern ulong ggml_backend_dev_count();
    [DllImport(Registry)]static extern IntPtr ggml_backend_dev_get(ulong n);
    [DllImport(BaseLib)]static extern int ggml_backend_dev_type(IntPtr d);
    [DllImport(BaseLib)]static extern IntPtr ggml_backend_dev_description(IntPtr d);
    [DllImport(BaseLib)]static extern IntPtr ggml_backend_dev_name(IntPtr d);
    [DllImport(BaseLib)]static extern void ggml_backend_dev_memory(IntPtr d,out ulong free,out ulong total);
    [DllImport(Lib)]static extern ContextOptions whisper_context_default_params();
    [DllImport(Lib)]static extern IntPtr whisper_init_from_file_with_params(string file,ContextOptions cfg);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate void NativeLog(int level,IntPtr text,IntPtr state);
    static string gpuName;
    static bool gpuActive;
    static readonly NativeLog logger=Log;
    [DllImport(Lib)]static extern void whisper_log_set(NativeLog logger,IntPtr state);
    static void Log(int level,IntPtr text,IntPtr state){
        string message=Utf8(text);
        if(gpuName!=null){
            if(message.Contains("using "+gpuName+" backend"))gpuActive=true;
            if(message.Contains("failed to initialize "+gpuName+" backend"))gpuActive=false;
        }
        if(level==4)Console.Error.Write(message);
    }
    class Adapter {
        public int Index,Type;
        public string Id,Name;
        public ulong Memory;
    }
    static string Encode(string text){return Convert.ToBase64String(Encoding.UTF8.GetBytes(text));}
    static List<Adapter> Adapters(string mode){
#if VULKAN
        if(mode!="vulkan")throw new InvalidOperationException();
#else
        ggml_backend_load_all_from_path(".");
        if(mode=="cpu")return new List<Adapter>();
        if(mode!="cuda"||ggml_backend_load("Cuda/ggml-cuda.dll")==IntPtr.Zero)return new List<Adapter>();
#endif
        var cards=new List<Adapter>();
        int index=0;
        for(ulong i=0;i<ggml_backend_dev_count();i++){
            var dev=ggml_backend_dev_get(i);
            int type=ggml_backend_dev_type(dev);
            if(type!=1&&type!=2)continue;
            string name=Utf8(ggml_backend_dev_name(dev));
            int device=index++;
            if(!name.StartsWith(mode,StringComparison.OrdinalIgnoreCase))continue;
            ulong free,total;ggml_backend_dev_memory(dev,out free,out total);
            cards.Add(new Adapter{Type=type,Index=device,Id=name,Name=Utf8(ggml_backend_dev_description(dev)),Memory=total});
        }
        return cards.OrderBy(c=>c.Type).ThenByDescending(c=>c.Memory).ToList();
    }
    [DllImport(Lib)]static extern void whisper_free(IntPtr ctx);
    [DllImport(Lib)]static extern IntPtr whisper_full_default_params_by_ref(int strategy);
    [DllImport(Lib)]static extern void whisper_free_params(IntPtr p);
    [DllImport(Lib)]static extern int whisper_full(IntPtr ctx,Params p,float[] v,int len);
    [DllImport(Lib)]static extern int whisper_full_n_segments(IntPtr ctx);
    [DllImport(Lib)]static extern IntPtr whisper_full_get_segment_text(IntPtr ctx,int i);
    [DllImport(Lib)]static extern int whisper_lang_max_id();
    [DllImport(Lib)]static extern int whisper_lang_id(string lang);
    [DllImport(Lib)]static extern int whisper_pcm_to_mel(IntPtr ctx,float[] v,int len,int threads);
    [DllImport(Lib)]static extern int whisper_lang_auto_detect(IntPtr ctx,int offset,int threads,[Out] float[] probabilities);
    static string Utf8(IntPtr ptr){
        int n=0;while(Marshal.ReadByte(ptr,n)!=0)n++;
        var bytes=new byte[n];Marshal.Copy(ptr,bytes,0,n);return Encoding.UTF8.GetString(bytes);
    }
    static readonly string[] Codes={"auto","uk","ru","en"};
    [DllImport(Registry)]static extern IntPtr ggml_backend_load(string name);
    [StructLayout(LayoutKind.Sequential)]struct VadConfig{public int threads;public byte gpu;public int device;}
    [DllImport(Lib)]static extern IntPtr whisper_vad_init_from_file_with_params(string model,VadConfig cfg);
    [DllImport(Lib)]static extern byte whisper_vad_detect_speech_no_reset(IntPtr vad,float[] frame,int samples);
    [DllImport(Lib)]static extern IntPtr whisper_vad_probs(IntPtr vad);
    [DllImport(Lib)]static extern int whisper_vad_n_probs(IntPtr vad);
    [DllImport(Lib)]static extern void whisper_vad_reset_state(IntPtr vad);
    [DllImport(Lib)]static extern void whisper_vad_free(IntPtr vad);
    // Isolate the small CPU detector from CUDA and the long running ASR call.
    static int Vad(){
        if(ggml_backend_load("ggml-cpu-x64.dll")==IntPtr.Zero)return 5;
        IntPtr vad=whisper_vad_init_from_file_with_params("ggml-silero-v6.2.0.bin",new VadConfig{threads=1});
        if(vad==IntPtr.Zero)return 6;
        try{
            using(var r=new BinaryReader(Console.OpenStandardInput()))
            using(var w=new BinaryWriter(Console.OpenStandardOutput())){
                w.Write(1);w.Flush();
                var frame=new float[512];var prob=new float[1];
                while(true){
                    byte op=r.ReadByte();
                    if(op==0)break;
                    if(op==2){whisper_vad_reset_state(vad);continue;}
                    byte[] block=r.ReadBytes(2048);
                    if(block.Length!=2048)return 7;
                    Buffer.BlockCopy(block,0,frame,0,2048);
                    if(whisper_vad_detect_speech_no_reset(vad,frame,512)==0||whisper_vad_n_probs(vad)<1)return 8;
                    Marshal.Copy(whisper_vad_probs(vad),prob,0,1);
                    w.Write(prob[0]);w.Flush();
                }
            }
        }finally{whisper_vad_free(vad);}
        return 0;
    }
    static string Decode(IntPtr ctx,Params p,int choice,byte[] pcm,string glossary,string previous,string priorLanguage){
        var signal=new float[pcm.Length/2];
        for(int i=0;i<signal.Length;i++)signal[i]=BitConverter.ToInt16(pcm,i*2)/32768f;
        var lang=Codes[choice];
        if(choice==0){
            var probs=new float[whisper_lang_max_id()+1];
            if(whisper_pcm_to_mel(ctx,signal,signal.Length,p.threads)!=0||whisper_lang_auto_detect(ctx,0,p.threads,probs)<0)throw new InvalidDataException();
            lang=Codes.Skip(1).OrderByDescending(l=>probs[whisper_lang_id(l)]).First();
        }
        string prompt=priorLanguage==lang?previous:"";
        if(glossary.Length>0)prompt=glossary+". "+prompt;
        if(prompt.Length>0){
            byte[] utf=Encoding.UTF8.GetBytes(prompt.Trim()+"\0");
            p.prompt=Marshal.AllocHGlobal(utf.Length);
            Marshal.Copy(utf,0,p.prompt,utf.Length);
        }
        p.language=Marshal.StringToHGlobalAnsi(lang);
        try{
            if(whisper_full(ctx,p,signal,signal.Length)!=0)throw new InvalidDataException();
            var words=new List<string>();
            for(int i=0;i<whisper_full_n_segments(ctx);i++){
                string text=Utf8(whisper_full_get_segment_text(ctx,i)).Trim();
                if(!String.IsNullOrEmpty(text))words.Add(text);
            }
            return lang+"\t"+Convert.ToBase64String(Encoding.UTF8.GetBytes(String.Join(" ",words)));
        }finally{Marshal.FreeHGlobal(p.language);if(p.prompt!=IntPtr.Zero)Marshal.FreeHGlobal(p.prompt);}
    }
    static int Main(string[] args){
        IntPtr ctx=IntPtr.Zero;
        try{
            SetErrorMode(0x8003);
            if(args.Length>0&&args[0]=="vad")return Vad();
            string mode=args[1];
            var cards=Adapters(mode);
            if(args[0]=="list"){
                foreach(var c in cards)Console.WriteLine("GPU\t"+Encode(c.Name)+"\t"+c.Memory);
                return 0;
            }
            var options=whisper_context_default_params();
            if(Marshal.SizeOf(typeof(ContextOptions))!=48||options.gpu!=1||options.device!=0)throw new InvalidDataException("Context ABI mismatch");
            options.gpu=(byte)(mode=="cpu"?0:1);
            string description="";
            if(mode!="cpu"){
                var preferred=args.Length>2?cards.FirstOrDefault(c=>Encode(c.Name)==args[2]):cards.FirstOrDefault();
                if(preferred==null)return 10;
                gpuName=preferred.Id;description=preferred.Name;options.device=preferred.Index;
            }
            whisper_log_set(logger,IntPtr.Zero);
            var defaults=whisper_full_default_params_by_ref(1);
            var p=(Params)Marshal.PtrToStructure(defaults,typeof(Params));
            whisper_free_params(defaults);
            if(p.strategy!=1||p.beamSize!=5||p.temp!=0||p.audioCtx!=0)throw new InvalidDataException("ABI mismatch");
            p.threads=Math.Max(1,Environment.ProcessorCount<=4?Environment.ProcessorCount:Math.Min(6,Environment.ProcessorCount/2));
            p.noContext=1;p.printProgress=p.printRealtime=p.printTimestamps=0;p.suppressNst=1;
            p.beamSize=4;p.bestOf=3;p.tempInc=0;
            string file=args[0]=="small"?"ggml-small-q5_1.bin":args[0]=="large"?"ggml-large-v3.bin":"ggml-large-v3-turbo-q8_0.bin";
            ctx=whisper_init_from_file_with_params(Prefix+file,options);
            if(ctx==IntPtr.Zero)return 2;
            if(mode!="cpu"&&!gpuActive)return 11;
            using(var stream=new BinaryReader(Console.OpenStandardInput())){
                Console.WriteLine("READY\t"+mode+"\t"+Encode(description));Console.Out.Flush();
                while(true){
                    int count=stream.ReadInt32();
                    if(count==0)break;
                    if(count<2||count>16000*2*900||count%2!=0)return 3;
                    int choice=stream.ReadByte();
                    string glossary=stream.ReadString(),previous=stream.ReadString(),priorLanguage=stream.ReadString();
                    byte[] bytes=stream.ReadBytes(count);
                    if(bytes.Length!=count)return 4;
                    Console.WriteLine(Decode(ctx,p,choice,bytes,glossary,previous,priorLanguage));Console.Out.Flush();
                }
            }
            return 0;
        }catch(EndOfStreamException){return 0;}
        catch(Exception e){Console.Error.WriteLine(e.GetType().Name+" "+e.Message);return 1;}
        finally{if(ctx!=IntPtr.Zero)whisper_free(ctx);}
    }
}
