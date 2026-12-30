using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Prompter {
    internal static class Phonetics {
        sealed class Entry {
            internal string Word,Sound,Stem;
            internal int Rank;
        }
        sealed class Index {
            internal Dictionary<string,List<Entry>> Buckets=new Dictionary<string,List<Entry>>();
            internal void Add(string key,Entry e){
                List<Entry> list;
                if(!Buckets.TryGetValue(key,out list))Buckets[key]=list=new List<Entry>();
                list.Add(e);
            }
            internal Index(string lang){
                using(var stream=typeof(Index).Assembly.GetManifestResourceStream(lang+".txt"))
                using(var reader=new StreamReader(stream,Encoding.UTF8)){
                    string line;int rank=0;
                    while((line=reader.ReadLine())!=null){
                        int n=line.IndexOf(' ');if(n<2||n>36)continue;
                        var word=line.Substring(0,n);
                        if(!word.All(Char.IsLetter)||word.Any(c=>lang=="en"?c>'z':c<'а'))continue;
                        if(lang=="uk"&&word.IndexOfAny(RussianOnly)>=0)continue;
                        var sound=Sounds(word,lang);var stem=Skeleton(sound);
                        var e=new Entry{Word=word,Sound=sound,Stem=stem,Rank=rank++};
                        Add("="+stem,e);
                        Add(":"+word.Substring(0,2),e);
                        if(stem.Length>=2)Add("~"+stem.Substring(0,2),e);
                    }
                }
            }
        }
        static readonly char[] RussianOnly="ыэёъ".ToCharArray();
        static readonly Dictionary<string,Lazy<Index>> All=new[]{"uk","ru","en"}.ToDictionary(l=>l,l=>new Lazy<Index>(()=>new Index(l)));
        static string Sounds(string s,string lang){
            if(lang=="en"&&(s.StartsWith("kn",StringComparison.Ordinal)||s.StartsWith("wr",StringComparison.Ordinal)||s.StartsWith("gn",StringComparison.Ordinal)))s=s.Substring(1);
            if(lang=="en")s=s.Replace("ower","our").Replace("ow","ou").Replace("ph","f").Replace("ght","t").Replace("ck","k").Replace("sh","š").Replace("ch","č").Replace("th","θ").Replace("wh","w").Replace("qu","kw").Replace("ce","se").Replace("ci","si").Replace('c','k').Replace('y','i');
            else s=s.Replace("ь","").Replace("ъ","").Replace("щ","шч").Replace('ё','о').Replace('я','а').Replace('ю','у').Replace('є','е').Replace('ї','і').Replace('ы','и').Replace('і','и');
            var b=new StringBuilder();char last='\0';
            foreach(var c in s){
                if(!Char.IsLetter(c))continue;
                char v=c;
                int pos="бвгдзжbdgz".IndexOf(c);
                if(pos>=0)v="пфктсшptks"[pos];
                if(last!=v)b.Append(v);last=v;
            }
            return b.ToString();
        }
        static bool Vowel(char c){return "aeiouаеиоуэ".IndexOf(c)>=0;}
        static string Skeleton(string s){return new string(s.Where(c=>!Vowel(c)).ToArray());}
        static double Cost(string a,string b,double[] row){
            row[0]=0;
            for(int j=1;j<=b.Length;j++)row[j]=row[j-1]+(Vowel(b[j-1])?.5:1);
            for(int i=1;i<=a.Length;i++){
                double prev=row[0];bool v=Vowel(a[i-1]);row[0]+=v?.5:1;
                for(int j=1;j<=b.Length;j++){
                    double old=row[j];bool u=Vowel(b[j-1]);
                    row[j]=Math.Min(prev+(a[i-1]==b[j-1]?0:v&&u?.4:1),Math.Min(old+(v?.5:1),row[j-1]+(u?.5:1)));
                    prev=old;
                }
            }
            return row[b.Length];
        }
        static readonly Regex Definition=new Regex(@"\b(що таке|что такое|что означает|що означає|определение|визначення|define|what is|what does)\s+(?:an? |the )?$",RegexOptions.IgnoreCase);
        static readonly Regex Noun=new Regex(@"(ина|ість|ость|ика|іка|мент|логія|логия|ція|ция|ання|ення|ение|ство|изм|ізм|tion|ity|ness|ment)$");
        internal static string[] Find(Correction t,string lang){
            string w=t.Word.ToLowerInvariant();
            if(w.Length<3||w.Length>32||!w.Any(Char.IsLetter))return new string[0];
            if(w.All(c=>c<128))lang="en";
            else if(lang!="uk"&&lang!="ru")lang=Language.Guess(t.Original)=="uk"?"uk":"ru";
            var idx=All[lang].Value;
            string sound=Sounds(w,lang),stem=Skeleton(sound);
            var keys=new List<string>{"="+stem,":"+w.Substring(0,2)};
            if(stem.Length>=2)keys.Add("~"+stem.Substring(0,2));
            bool definition=Definition.IsMatch(t.Original.Substring(0,t.Offset));
            var context=t.Original.ToLowerInvariant();
            var scores=new Dictionary<Entry,double>();
            var row=new double[80];
            foreach(var key in keys){
                List<Entry> list;if(!idx.Buckets.TryGetValue(key,out list))continue;
                foreach(var e in list){
                    if(e.Word==w||Math.Abs(e.Word.Length-w.Length)>3||scores.ContainsKey(e))continue;
                    double dist=Cost(sound,e.Sound,row);
                    if(dist>Math.Min(3,Math.Max(1.2,w.Length*.36)))continue;
                    double score=dist+(e.Stem==stem?-.65:0)+(w[0]==e.Word[0]?-.38:0)+Math.Log(1+e.Rank)*.048;
                    if(definition&&Noun.IsMatch(e.Word))score-=1.15;
                    if(e.Word.Length>3&&context.Contains(e.Word))score-=.75;
                    scores[e]=score;
                }
            }
            return t.Choices(scores.OrderBy(k=>k.Value).Select(k=>k.Key.Word)).Take(8).ToArray();
        }
    }
}
