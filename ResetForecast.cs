using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AgentQuota
{
    // Public event times only. A forecast never creates or updates a Limit or Snapshot.
    internal sealed class ResetObservation
    {
        public string Post {get;set;}
        public long Seen {get;set;}
        public long Hint {get;set;}
        public bool IsPlan {get;set;}
        internal bool Valid(long now)
        {
            return Posted>=NewsRules.Time("2026-12-19T21:56:02Z")&&Seen>Posted&&Seen<=now&&Seen-Posted<=48*3600&&
                (Hint==0||Hint<=Posted&&Hint>=Seen-48*3600);
        }
        internal long Posted {get{return PostedAt(Post);}}
        internal static long PostedAt(string post)
        {
            long value;
            if(post==null || post.Length!=19 || !Int64.TryParse(post,NumberStyles.None,CultureInfo.InvariantCulture,out value))return 0;
            return ((value>>22)+1288834974657L)/1000;
        }
    }

    internal sealed class ResetForecast
    {
        const long Hour=3600,Step=1800;
        // Audited historical endpoints from the 2026-12-24 study. Keep the two
        // meter checks distinct from the July announcement and the December plans.
        static readonly long[] HintLags={
            NewsRules.Time("2026-09-08T01:28:48Z")-ResetObservation.PostedAt("2096692394435752258"),
            NewsRules.Time("2026-09-12T08:12:46Z")-ResetObservation.PostedAt("2098300424520687965")
        };
        static readonly long JulyPostLag=ResetObservation.PostedAt("2077607697487188198")-ResetObservation.PostedAt("2077271889626706300");
        static readonly long PriorHoliday=ResetObservation.PostedAt("2004100061933064395");
        static readonly ResetObservation[] Plans={
            new ResetObservation{Post="2127647342405054646",Seen=NewsRules.Time("2026-12-02T04:46:02Z")},
            new ResetObservation{Post="2127987172976529572",Seen=NewsRules.Time("2026-12-03T07:27:55Z")},
            new ResetObservation{Post="2131494304573215049",Seen=NewsRules.Time("2026-12-12T04:00:02Z")},
            new ResetObservation{Post="2134162240869916889",Seen=NewsRules.Time("2026-12-19T21:56:02Z")}
        };
        internal long From,To,Watch;
        internal bool Active,Holiday;
        internal int HintCount,PlanCount,Nights;
        internal ResetStory First,Focus,Last;
        internal long TypicalHint,TypicalPlan;
        internal bool Cached {get{return !Focus.Current;}}
        internal bool Explicit {get{return Focus.Until>Focus.At;}}
        internal string Title {get{return "Codex 重置预测 · 未确认";}}
        internal static string Local(long t)
        {
            return DateTimeOffset.FromUnixTimeSeconds(t).ToLocalTime().ToString("MM/dd HH:mm",CultureInfo.InvariantCulture);
        }
        internal static string Duration(long seconds)
        {
            long m=(seconds+30)/60;
            return (m/60)+" 小时 "+(m%60).ToString("00")+" 分";
        }
        internal string Range
        {
            get
            {
                if(!Explicit)return Local(From)+" – "+Local(To);
                return (Focus.Timing=="at"?"预告时间  ":Focus.Timing=="around"?"大约  ":"预计最晚  ")+Local(To);
            }
        }
        internal string State(long now)
        {
            if(!Active)return "窗口已过";
            if(Cached)return "缓存待核";
            if(Explicit)return Focus==First?"帖文预告":"时间更新";
            if(now>=From)return "窗口内";
            if(now>=Watch)return "可先留意";
            return "低置信度";
        }
        internal string Basis
        {
            get
            {
                if(!Active)return "未见重置确认，原窗口不再顺延";
                if(Explicit)return "采用帖文时间，仍需核实实际回满";
                if(DayBound)return "日期按美西推算，具体时刻未明";
                if(Focus.Kind=="plan")return "按过往预告到观测的间隔估算";
                if(Holiday)return "结合近期夜间分布与去年圣诞公告";
                if(Nights>=3&&Nights*2>PlanCount&&UsedNight)return "参考近期美东夜间的集中时段";
                return "按相近暗示到公开观测的间隔估算";
            }
        }
        internal bool UsedNight;
        internal string Tip(long now)
        {
            return Title+" · "+State(now)+"\n"+Range+"  本地时间\n"+Basis+
                (Active&&Watch<From?"\n"+Local(Watch)+" 起可先留意":"")+
                "\n仅供安排工作，不代表个人额度已恢复。\nData: codex-reset.com  ·  消息页可查看来源";
        }
        static long Floor(long t){return t/Step*Step;}
        static long Ceil(long t){return Floor(t+Step-1);}
        static long Median(long[] sorted){return (sorted[(sorted.Length-1)/2]+sorted[sorted.Length/2])/2;}
        static DateTime Wall(long t,TimeZoneInfo zone)
        {
            return TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(t),zone).DateTime;
        }
        // Reuse a night cluster only if a majority of recent observed events supports it
        // and it intersects the lag window. All windows are fixed to the post, never 'now'.
        void NightBand(ResetObservation[] seen)
        {
            TimeZoneInfo east;
            try{east=TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");}
            catch(TimeZoneNotFoundException){return;}
            catch(InvalidTimeZoneException){return;}
            var clocks=seen.Select(r=>Wall(r.Seen,east).TimeOfDay.TotalSeconds)
                .Select(v=>v>=23*Hour?v-24*Hour:v).Where(v=>v>=-Hour&&v<=3.5*Hour).OrderBy(v=>v).ToArray();
            Nights=clocks.Length;
            if(Nights<3||Nights*2<=seen.Length)return;
            var day=Wall((From+To)/2,east).AddHours(12).Date;
            var lo=day.AddSeconds(clocks.First());
            var hi=day.AddSeconds(clocks.Last());
            if(lo>Wall(To,east)||hi<Wall(From,east))return;
            // Only extend a matching next-year calendar night with the prior holiday's
            // public post. It is neither a meter reading nor an assumed recurring event.
            var holiday=Wall(PriorHoliday,east).AddYears(1);
            if(holiday.Date==day&&holiday>hi){hi=holiday;Holiday=true;}
            if(east.IsAmbiguousTime(lo)||east.IsInvalidTime(lo)||east.IsAmbiguousTime(hi)||east.IsInvalidTime(hi))return;
            UsedNight=true;
            From=Math.Max(From,Floor(new DateTimeOffset(lo,east.GetUtcOffset(lo)).ToUnixTimeSeconds()));
            To=Math.Max(To,Ceil(new DateTimeOffset(hi,east.GetUtcOffset(hi)).ToUnixTimeSeconds()));
        }
        internal bool DayBound;
        void ApplyDay()
        {
            string word=Focus.Timing;
            if(Explicit||word!="tomorrow"&&word!="tonight"&&word!="today")return;
            TimeZoneInfo pt;
            try{pt=TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time");}
            catch(TimeZoneNotFoundException){return;}
            catch(InvalidTimeZoneException){return;}
            var day=Wall(Focus.At,pt).Date.AddDays(word=="tomorrow"?1:0);
            var lo=day.AddHours(word=="tonight"?18:0);
            var hi=day.AddDays(1);
            long a=Math.Max(Focus.At,new DateTimeOffset(lo,pt.GetUtcOffset(lo)).ToUnixTimeSeconds());
            long b=new DateTimeOffset(hi,pt.GetUtcOffset(hi)).ToUnixTimeSeconds();
            if(From>=b||To<=a){From=a;To=b;}
            else {From=Math.Max(a,From);To=Math.Min(b,To);}
            Watch=Math.Min(From,Math.Max(a,Watch));DayBound=true;
        }
        internal static bool IsTibo(ResetStory x)
        {
            return x.Product=="Codex" && (x.Feed=="tibo"||x.Feed=="dune") &&
                x.Link.StartsWith("https://x.com/thsottiaux/status/",StringComparison.OrdinalIgnoreCase);
        }
        internal static ResetForecast Build(List<ResetStory> rows,long now,List<ResetObservation> learned)
        {
            ResetStory first=null,focus=null,last=null;
            long cutoff=learned.Where(o=>o.Seen<=now).Select(o=>o.Seen).DefaultIfEmpty().Max();
            var sources=rows.Where(x=>x.At>cutoff && x.Product=="Codex" && (x.SeenLive||x.Current) && x.At<=now &&
                    (IsTibo(x)||x.Feed=="track"&&(x.Kind=="report"||x.Kind=="card")))
                .OrderBy(x=>x.At).ThenBy(x=>x.Feed=="tibo"?0:1).GroupBy(x=>x.Id).Select(g=>g.First());
            foreach(var x in sources)
            {
                if(!x.Pending){first=focus=last=null;continue;}
                if(first==null||x.StartsNext||x.At>=Math.Max(first.At+48*Hour,focus.Until))
                {
                    first=focus=last=x;
                    continue;
                }
                last=x;
                if(x.Until>x.At||x.Kind=="plan"&&focus.Kind!="plan"||
                    !String.IsNullOrEmpty(x.Timing)&&x.Timing!=focus.Timing&&
                        (x.Kind=="plan"||focus.Kind=="hint"&&focus.Until==0))focus=x;
            }
            if(first==null||now>=Math.Max(first.At+60*Hour,focus.Until+12*Hour))return null;
            var before=learned.Where(o=>o.Seen<first.At).OrderByDescending(o=>o.Seen).ToList();
            var seen=before.Where(o=>o.IsPlan).Concat(Plans.Reverse()).Where(o=>o.Seen<first.At).Take(12).ToArray();
            var lag=before.Where(o=>o.Hint>0).Select(o=>o.Seen-o.Hint).Concat(HintLags).Take(12).OrderBy(x=>x).ToArray();
            var planned=seen.Select(r=>r.Seen-r.Posted).OrderBy(x=>x).ToArray();
            var f=new ResetForecast{First=first,Focus=focus,Last=last,HintCount=lag.Length,PlanCount=seen.Length,
                TypicalHint=Median(lag),TypicalPlan=planned.Length>0?Median(planned):0,
                Watch=Floor(first.At+Math.Min(JulyPostLag,lag.First())),
                From=Floor(first.At+lag.First()),To=Ceil(first.At+lag.Last())};
            if(f.Explicit)
            {
                f.Watch=focus.At;f.From=focus.At;f.To=focus.Until;
            }
            else if(focus.Kind=="plan"&&planned.Length>0)
            {
                f.Watch=f.From=Floor(focus.At+planned.First());f.To=Ceil(focus.At+planned.Last());
                if(focus!=first)
                {
                    f.From=Math.Min(f.From,Floor(first.At+lag.First()));
                    f.To=Math.Min(f.To,Ceil(first.At+lag.Last()));
                    f.Watch=Math.Min(f.From,Floor(first.At+JulyPostLag));
                }
            }
            else f.NightBand(seen);
            f.ApplyDay();
            if(now>=f.To+12*Hour)return null;
            f.Active=now<f.To;
            return f;
        }
    }
}
