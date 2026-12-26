using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.VisualBasic.FileIO;

namespace Shuobei {
    internal static class HistoryItems {
        internal static readonly string[] Policies={"最近 50 条","7 天","30 天","永久","不保存"};
        internal static string Policy(Settings s){
            return !s.KeepHistory?"不保存":Policies.Take(4).Contains(s.HistoryPolicy)?s.HistoryPolicy:Policies[0];
        }
        internal static bool DateLegacy(List<Entry> rows,DateTime now){
            // Older builds saved only month, day and time, newest first.
            bool changed=false;DateTime before=now.AddMinutes(1);
            foreach(var row in rows){
                if(row.CreatedUtcTicks>0){before=LocalDate(row);continue;}
                DateTime stamp;
                for(int year=before.Year;year>=Math.Max(1,before.Year-4);year--){
                    if(!DateTime.TryParseExact(year+"-"+row.When,"yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out stamp) || stamp>before)continue;
                    row.CreatedUtcTicks=stamp.ToUniversalTime().Ticks;before=stamp;changed=true;break;
                }
            }
            return changed;
        }
        internal static DateTime LocalDate(Entry row){
            return row.CreatedUtcTicks>0 && row.CreatedUtcTicks<=DateTime.MaxValue.Ticks?new DateTime(row.CreatedUtcTicks,DateTimeKind.Utc).ToLocalTime():DateTime.MinValue;
        }
        internal static List<Entry> Retained(IEnumerable<Entry> rows,string policy,DateTime now){
            if(policy=="不保存")return new List<Entry>();
            if(policy==Policies[0])return rows.Take(50).ToList();
            if(policy=="7 天" || policy=="30 天"){
                DateTime cutoff=now.AddDays(policy=="7 天"?-7:-30);
                return rows.Where(r=>r.CreatedUtcTicks<=0 || LocalDate(r)>=cutoff).ToList();
            }
            return rows.ToList();
        }
    }

    internal sealed class Vocabulary {
        internal string Word,Heard,Note;
        // Older versions stored spelling pairs and optional context in a single line.
        internal static Vocabulary Parse(string line){
            var halves=line.Split(new[]{"→","->","≈"},2,StringSplitOptions.None);
            if(halves.Length==2){
                var target=halves[1].Split(new[]{'｜','|'},2);
                if(halves[0].Trim().Length>0 && target[0].Trim().Length>0)
                    return new Vocabulary{Word=target[0].Trim(),Heard=halves[0].Trim(),Note=target.Length==2?target[1].Trim():""};
            }
            return new Vocabulary{Word=line.Trim(),Heard="",Note=""};
        }
        internal static List<string> Lines(string words){
            return (words??"").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Where(s=>!String.IsNullOrWhiteSpace(s)).ToList();
        }
        internal static List<string> Words(string stored){
            return Lines(stored).Select(line=>Parse(line).Word).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        internal static bool Same(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
        static string CheckWord(string value){
            string word=(value??"").Trim();
            if(word.Length==0)throw new ArgumentException("请填写词语。");
            if(word.Length>150)throw new ArgumentException("词语最多可输入 150 个字符。");
            if(word.IndexOfAny(new[]{'→','≈','｜','|','\r','\n'})>=0 || word.Contains("->"))throw new ArgumentException("请每次输入一个词。");
            return word;
        }
        static string Line(string word,string heard,string note){
            return String.IsNullOrWhiteSpace(heard) || Same(word,heard)?word:heard+" ≈ "+word+(note.Length==0?"":"｜"+note);
        }
        internal static string Save(string stored,string word,string previous=null,string heard=null){
            word=CheckWord(word);
            var lines=Lines(stored);var names=Words(stored);
            if(previous!=null && !names.Contains(previous,StringComparer.OrdinalIgnoreCase))throw new ArgumentException("词典已更新，请重新打开词条。");
            if(!Same(previous,word) && names.Contains(word,StringComparer.OrdinalIgnoreCase))throw new ArgumentException("词典里已有这个词。");
            if(previous==null)lines.Insert(0,Line(word,heard==null?null:CheckWord(heard),""));
            else for(int i=0;i<lines.Count;i++){
                var entry=Parse(lines[i]);
                if(Same(entry.Word,previous))lines[i]=Line(word,entry.Heard,entry.Note);
            }
            string result=String.Join("\n",lines);
            if(result.Length>8000)throw new InvalidOperationException("词典已满，请先整理词条。");
            return result;
        }
        internal static string Remove(string stored,string word){
            return String.Join("\n",Lines(stored).Where(line=>!Same(Parse(line).Word,word)));
        }
        internal static string[] ContextHints(string transcript,string stored,out string glossary){
            var entries=Lines(stored).Select(Parse).ToArray();
            glossary=String.Join("\n",entries.Select(e=>e.Word).Distinct(StringComparer.OrdinalIgnoreCase));
            return entries.Where(e=>e.Heard.Length>0 && (transcript.IndexOf(e.Heard,StringComparison.OrdinalIgnoreCase)>=0 ||
                transcript.IndexOf(e.Word,StringComparison.OrdinalIgnoreCase)>=0))
                .Select(e=>e.Heard+" / "+e.Word+(e.Note.Length==0?"":"："+e.Note)).Distinct().ToArray();
        }
        internal static List<string> ImportTerms(TextReader reader,string existing){
            var known=new HashSet<string>(Words(existing),StringComparer.OrdinalIgnoreCase);
            var added=new List<string>();int length=(existing??"").Length;
            using(var csv=new TextFieldParser(reader)){
                csv.SetDelimiters(",");csv.HasFieldsEnclosedInQuotes=true;
                while(!csv.EndOfData){
                    long line=csv.LineNumber;string[] cells;
                    try{cells=csv.ReadFields();}catch(MalformedLineException){throw new InvalidDataException("第 "+line+" 行的 CSV 引号格式有误。");}
                    if(cells==null || cells.Length!=1)throw new InvalidDataException("第 "+line+" 行有多列，请每行填写一个词。");
                    if(String.IsNullOrWhiteSpace(cells[0]))continue;
                    string term=CheckWord(cells[0]);if(!known.Add(term))continue;
                    length+=term.Length+(length==0?0:1);
                    if(length>8000)throw new InvalidDataException("导入后超过词典的 8000 字符容量，请减少词条。");
                    added.Add(term);
                }
            }
            return added;
        }
    }
}
