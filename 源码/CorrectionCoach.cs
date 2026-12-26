using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using Windows.Data.Text;

namespace Shuobei {
    // This lease is acquired only when the caret is immediately after our exact insertion.
    // Offsets are UIA character units. Text outside the insertion is never requested.
    internal sealed class DictatedRange {
        const int Limit=4096;
        const TextPatternRangeEndpoint Start=TextPatternRangeEndpoint.Start,End=TextPatternRangeEndpoint.End;
        readonly Desktop.Target target;
        readonly Desktop.InputField field;
        readonly int prefix,suffix,originalUnits,rawLength;
        readonly string original;
        internal static string Normalize(string s){return s.Replace("\r\n","\n").Replace('\r','\n').Replace('\u00a0',' ');}
        DictatedRange(Desktop.Target target,Desktop.InputField field,int prefix,int suffix,string original,int originalUnits,int rawLength){
            this.target=target;this.field=field;this.prefix=prefix;this.suffix=suffix;this.original=original;
            this.originalUnits=originalUnits;this.rawLength=rawLength;
        }
        static TextPattern Pattern(Desktop.Target target,Desktop.InputField field){
            if(!target.StillCurrent() || field==null || field.Identity==null)return null;
            var e=Desktop.FocusedField(field);object p;
            if(e==null || e.Current.IsPassword || !e.Current.IsEnabled || !e.TryGetCurrentPattern(TextPattern.Pattern,out p))return null;
            return (TextPattern)p;
        }
        static int Offset(TextPatternRange document,TextPatternRange span,TextPatternRangeEndpoint edge){
            int direction=edge==Start?1:-1;
            if(document.CompareEndpoints(edge,span,edge)==0)return 0;
            // Chromium can move an endpoint past its own editor when walking backwards.
            // Measure from the editor's known boundary and compare positions without reading text.
            int low=0,high=1;
            while(high<=32768){
                var probe=document.Clone();
                int moved=probe.MoveEndpointByUnit(edge,TextUnit.Character,direction*high);
                int order=Math.Sign(probe.CompareEndpoints(edge,span,edge))*direction;
                if(order==0 && Math.Abs(moved)==high)return high;
                if(order>=0 || Math.Abs(moved)!=high)break;
                low=high;high*=2;
            }
            if(high>32768)return -1;
            while(high-low>1){
                int mid=low+(high-low)/2;var probe=document.Clone();
                int moved=probe.MoveEndpointByUnit(edge,TextUnit.Character,direction*mid);
                int order=Math.Sign(probe.CompareEndpoints(edge,span,edge))*direction;
                if(order==0 && Math.Abs(moved)==mid)return mid;
                if(order<0 && Math.Abs(moved)==mid)low=mid;else high=mid;
            }
            return -1;
        }
        internal static DictatedRange Capture(Desktop.Target target,Desktop.InputField field,string original){
            if(original.Length<2 || original.Length>Limit || field==null || !target.StillCurrent())return null;
            bool native=field.Native;
            if(native){
                var e=AutomationElement.FocusedElement;
                if(e==null || e.Current.IsPassword || e.Current.NativeWindowHandle!=target.Focus.ToInt64())return null;
                field=new Desktop.InputField{Identity=e.GetRuntimeId()};
            }
            var pattern=Pattern(target,field);if(pattern==null)return null;
            var selection=pattern.GetSelection();if(selection.Length!=1)return null;
            var range=selection[0].Clone();
            if(range.CompareEndpoints(Start,range,End)!=0)return null;
            int count=new System.Globalization.StringInfo(original).LengthInTextElements;
            range.MoveEndpointByUnit(Start,TextUnit.Character,-count);
            int breaks=original.Count(ch=>ch=='\n');
            string captured=range.GetText(original.Length+breaks+1);
            string normalized=Normalize(captured);
            // Native EDIT counts CR and LF separately. Only extend an exact suffix by
            // the extra CRs we have actually observed inside the inserted range.
            if(native && breaks>0 && normalized!=original && captured.Contains("\r\n") &&
                original.EndsWith(normalized,StringComparison.Ordinal) && target.StillCurrent()){
                int extra=captured.Length-normalized.Length;
                if(extra>breaks || extra!=original.Length-normalized.Length ||
                    range.MoveEndpointByUnit(Start,TextUnit.Character,-extra)!=-extra)return null;
                count+=extra;
                captured=range.GetText(original.Length+breaks+1);
                normalized=Normalize(captured);
            }
            if(normalized!=original || !target.StillCurrent())return null;
            var document=pattern.DocumentRange;
            int prefix=Offset(document,range,Start),suffix=Offset(document,range,End);
            if(prefix<0 || suffix<0)return null;
            var lease=new DictatedRange(target,field,prefix,suffix,original,count,captured.Length);
            return lease.Read()==original?lease:null;
        }
        internal string Read(){
            var pattern=Pattern(target,field);if(pattern==null)return null;
            var range=pattern.DocumentRange.Clone();
            if(prefix!=0 && range.MoveEndpointByUnit(Start,TextUnit.Character,prefix)!=prefix)return null;
            if(suffix!=0 && range.MoveEndpointByUnit(End,TextUnit.Character,-suffix)!=-suffix)return null;
            var selected=pattern.GetSelection();if(selected.Length!=1 || selected[0].CompareEndpoints(Start,range,Start)<0 ||
                selected[0].CompareEndpoints(End,range,End)>0 || !target.StillCurrent())return null;
            // If the original prefix is intact and there is more text, this is a continuation.
            var leading=range.Clone();leading.MoveEndpointByRange(End,range,Start);
            leading.MoveEndpointByUnit(End,TextUnit.Character,originalUnits);
            if(leading.CompareEndpoints(End,range,End)<0 && Normalize(leading.GetText(rawLength+2))==original)return null;
            var value=Normalize(range.GetText(rawLength+32));
            return value.Length==0 || value.Length>original.Length+24 || !target.StillCurrent()?null:value;
        }
    }

    internal sealed class SpellingChange {
        internal readonly string From,To;
        SpellingChange(string from,string to){From=from;To=to;}
        static bool Han(char c){return c>='\u3400' && c<='\u9fff';}
        static bool Term(string s){return s.Length>=2 && s.Length<=20 && s.All(c=>Char.IsLetter(c)||c=='-'||c=='_') && s.Any(Char.IsLetter);}
        static bool Bounds(string value,int first,int last,WordsSegmenter words,ref int left,ref int right){
            int count=0;
            foreach(var token in words.GetTokens(value)){
                int a=(int)token.SourceTextSegment.StartPosition,b=a+(int)token.SourceTextSegment.Length;
                if(a<last && b>first){
                    if(++count>1)return false;
                    left=Math.Max(left,first-a);right=Math.Max(right,b-last);
                }
            }
            return count==1;
        }
        internal static SpellingChange Find(string before,string after){
            if(before==after || String.IsNullOrEmpty(after) || String.IsNullOrEmpty(before))return null;
            int left=0,match=Math.Min(before.Length,after.Length);
            while(left<match && before[left]==after[left])left++;
            int a=before.Length,b=after.Length;
            while(a>left && b>left && before[a-1]==after[b-1]){a--;b--;}
            if(left==a || left==b || a-left>16 || b-left>16)return null;
            int padLeft=0,padRight=0;
            var words=new WordsSegmenter("zh-Hans");
            if(!Bounds(before,left,a,words,ref padLeft,ref padRight) || !Bounds(after,left,b,words,ref padLeft,ref padRight))return null;
            int start=left-padLeft;
            if(start<0 || a+padRight>before.Length || b+padRight>after.Length)return null;
            a+=padRight;b+=padRight;
            // A one-character noun suffix can be a separate token in the Windows dictionary.
            if(a<before.Length && b<after.Length && before[a]==after[b] && "图表稿库层码版型".IndexOf(before[a])>=0 &&
                Han(before[a-1]) && Han(after[b-1])){a++;b++;}
            string from=before.Substring(start,a-start),to=after.Substring(start,b-start);
            if(!Term(from) || !Term(to))return null;
            if(from.Any(Han) && to.All(c=>c>='a' && c<='z'))return null; // unfinished phonetic input
            if(from.Any(Han) && (from.Length>6 || to.Count(Han)>6))return null;
            if(start==0 && a==before.Length && !from.Any(c=>to.IndexOf(c)>=0))return null;
            return new SpellingChange(from,to);
        }
        internal bool Conflicts(string vocab){
            return Vocabulary.Words(vocab).Contains(To,StringComparer.OrdinalIgnoreCase);
        }
        internal string AddTo(string vocab){
            return Conflicts(vocab)?null:Vocabulary.Save(vocab,To,heard:From);
        }
    }

    // Runs on the UI synchronization context. Slow UIA providers never block dictation.
    internal sealed class CorrectionCoach {
        readonly Indicator indicator;
        readonly Func<string> words;
        readonly Action<string> save;
        readonly Stopwatch age=Stopwatch.StartNew();
        Desktop.Target target;
        int generation;
        bool active,accept;
        SpellingChange offered;
        internal CorrectionCoach(Indicator indicator,Func<string> words,Action<string> save){
            this.indicator=indicator;this.words=words;this.save=save;
            indicator.RememberRequested+=delegate{accept=offered!=null;};
            indicator.IgnoreRequested+=Stop;
        }
        internal void Stop(){
            active=false;generation++;accept=false;offered=null;indicator.HideCorrection();
        }
        internal void CheckFocus(){if(active && (age.ElapsedMilliseconds>=45000 || !target.StillCurrent()))Stop();}
        internal Action<string,string,string> LearnLayout;
        internal async void Watch(Desktop.Target destination,Desktop.InputField field,string text,string scene=""){
            Stop();target=destination;age.Restart();active=true;int session=generation;
            string original=DictatedRange.Normalize(text);
            try{
                if(field==null || (!field.Native && field.Identity==null))return;
                DictatedRange range=null;
                for(int attempt=0;attempt<5 && range==null;attempt++){
                    if(attempt>0)await Task.Delay(100);
                    if(session!=generation || !active || !destination.StillCurrent())return;
                    range=await Task.Run(()=>DictatedRange.Capture(destination,field,original));
                }
                if(range==null)return;
                string previous=original;var stable=Stopwatch.StartNew();bool evaluated=true;
                while(active && session==generation && age.ElapsedMilliseconds<45000 && destination.StillCurrent()){
                    await Task.Delay(260);
                    if(!active || session!=generation || !destination.StillCurrent())break;
                    string current=await Task.Run(()=>range.Read());
                    if(current==null || !active || session!=generation || !destination.StillCurrent() || age.ElapsedMilliseconds>=45000)break;
                    if(current!=previous){
                        accept=false;offered=null;indicator.HideCorrection();
                        previous=current;stable.Restart();evaluated=current==original;continue;
                    }
                    if(accept && offered!=null){
                        string updated=offered.AddTo(words());if(updated!=null){save(updated);Notify("已记住，可在词典中修改",destination);}
                        break;
                    }
                    if(!evaluated && stable.ElapsedMilliseconds>=1200){
                        evaluated=true;
                        var change=await Task.Run(()=>SpellingChange.Find(original,current));
                        if(session!=generation || !destination.StillCurrent())break;
                        if(LearnLayout!=null && new WritingProfile().Updated(original,current)!=null){
                            // Ignore transient edits, undo, focus changes and later typing.
                            await Task.Delay(850);
                            if(session==generation && active && destination.StillCurrent() && await Task.Run(()=>range.Read())==current &&
                                session==generation && active && destination.StillCurrent())LearnLayout(scene,original,current);
                            break;
                        }
                        if(change!=null && !change.Conflicts(words())){
                            offered=change;indicator.Suggest(change.From,change.To,destination.Window);
                        }
                    }
                }
            }catch(Exception ex){
                if(session==generation && accept)Notify(ex is InvalidOperationException && ex.Message.StartsWith("词典已满")?ex.Message:"词条保存失败",destination);
            }finally{if(session==generation)Stop();}
        }
        internal event Action<string,IntPtr> Feedback;
        void Notify(string message,Desktop.Target destination){if(Feedback!=null)Feedback(message,destination.Window);}
    }
}
