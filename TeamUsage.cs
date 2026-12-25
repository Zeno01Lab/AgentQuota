using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Text.RegularExpressions;

namespace AgentQuota
{
    // Parse only the bounded set of labels in a Claude Desktop Usage dialog.
    // Keep provider timestamps in UTC and format them in the user's local zone.
    internal static class TeamUsage
    {
        internal const string Session="5 小时", Week="全模型周", Fable="Fable 周", Sonnet="Sonnet 周", Opus="Opus 周";
        internal const string Group="Claude 订阅";
        internal const string History="桌面历史";
        internal static readonly string[] Labels={Session,Week,Fable,Sonnet,Opus};
        static readonly string[] Days={"sun","mon","tue","wed","thu","fri","sat"};
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        const RegexOptions I=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
        static readonly Regex Used=new Regex(@"^(?:(?<num>\d{1,3}(?:\.\d{1,2})?)\s*%\s*used|(?:已用|已使用)\s*(?<num>\d{1,3}(?:\.\d{1,2})?)\s*%)$",I);
        static readonly Regex Age=new Regex(@"^(?:last updated|更新于|上次更新|最后更新)\s*[:：]?\s*(?<age>.+)$",I);
        static readonly Regex Relative=new Regex(@"^(?<d>\d+\s*(?:days?|d|天))?\s*(?<h>\d+\s*(?:hours?|hrs?|h|小时))?\s*(?<m>\d+\s*(?:minutes?|mins?|m|分钟|分))?\s*(?<s>\d+\s*(?:seconds?|secs?|s|秒))?$",I);
        static readonly Regex Wall=new Regex(@"^(?:(?<day>sun(?:day)?|mon(?:day)?|tue(?:sday)?|wed(?:nesday)?|thu(?:rsday)?|fri(?:day)?|sat(?:urday)?|today|tomorrow|今天|明天|(?:星期|周)[一二三四五日天])[, ]*\s*)?(?:at\s+)?(?<zh>上午|下午)?\s*(?<hh>\d{1,2})(?:[:：](?<mm>\d{2}))?\s*(?<mer>am|pm)?$",I);
        internal static bool In(string s,params string[] names) { return names.Any(n=>String.Equals(s,n,StringComparison.OrdinalIgnoreCase)); }
        static long Duration(string text)
        {
            var match=Relative.Match(text);
            if(text.Length==0 || !match.Success)return -1;
            long t=0;
            foreach(var item in new[]{new {k="d",v=86400},new {k="h",v=3600},new {k="m",v=60},new {k="s",v=1}})
            {
                var g=match.Groups[item.k];
                if(!g.Success)continue;
                int n;
                if(!Int32.TryParse(Regex.Match(g.Value,@"^\d+").Value,out n) || n>691200)return -1;
                t+=n*(long)item.v;
            }
            return t;
        }
        internal static long? PageAge(string text)
        {
            var m=Age.Match(text);
            if(!m.Success)return null;
            var s=m.Groups["age"].Value.Trim().ToLowerInvariant();
            if(In(s,"just now","now","a few seconds ago","刚刚","刚才"))return 0;
            if(!s.EndsWith(" ago") && !s.EndsWith("前"))return null;
            s=Regex.Replace(s,@"(?: ago|前)$","").Trim();
            s=Regex.Replace(s,@"^(?:a|an) ","1 ");
            var seconds=Duration(s);
            return seconds>=0 && seconds<86400 ? (long?)seconds:null;
        }
        internal static long? ResetAt(string label,long observed,bool session,TimeZoneInfo zone,out bool relative)
        {
            relative=false;
            if(String.IsNullOrWhiteSpace(label)||label.Length>86)return null;
            string text=label.Trim().Replace('\u202f',' ').Replace('\u00a0',' ').ToLowerInvariant();
            long max=session?5*3600+120:7*86400+3600+120;
            if(text.StartsWith("resets in ") || text.EndsWith("后重置"))
            {
                var value=Regex.Replace(text,@"^resets in |后重置$","").Trim();
                var secs=Duration(value);
                if(secs<0 || secs>max)return null;
                relative=true;
                return observed+secs;
            }
            if(!text.StartsWith("resets ") && !text.Contains("重置"))return null;
            text=Regex.Replace(text,@"^resets (?:on )?|^重置(?:时间)?\s*[:：]?\s*|^将?于\s*|\s*重置$","").Trim();
            var wall=Wall.Match(text);
            if(!wall.Success)return null;
            string d=wall.Groups["day"].Value,am=wall.Groups["mer"].Value+wall.Groups["zh"].Value;
            int h=Int32.Parse(wall.Groups["hh"].Value,Inv);
            int min=wall.Groups["mm"].Success ? Int32.Parse(wall.Groups["mm"].Value,Inv):0;
            if(min>59||h>23||(am==""&&!wall.Groups["mm"].Success))return null;
            if(am!="")
            {
                if(h<1||h>12||!In(am,"am","pm","上午","下午"))return null;
                h=h%12+(In(am,"pm","下午")?12:0);
            }
            var local=TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(observed),zone).DateTime;
            var at=DateTime.SpecifyKind(local.Date.AddHours(h).AddMinutes(min),DateTimeKind.Unspecified);
            int weekday=-1;
            if(In(d,"tomorrow","明天"))at=at.AddDays(1);
            else if(d=="" && at.AddMinutes(1)<=local)at=at.AddDays(1);
            else if(d!=""&&!In(d,"today","今天"))
            {
                if(d.StartsWith("周")||d.StartsWith("星期")) weekday="日一二三四五六".IndexOf(d.Last()=='天'?'日':d.Last());
                else if(d.Length>=3)weekday=Array.IndexOf(Days,d.Substring(0,3));
                if(weekday<0)return null;
                at=at.AddDays((weekday-(int)local.DayOfWeek+7)%7);
                if(at.AddMinutes(1)<=local)at=at.AddDays(7);
            }
            if(zone.IsInvalidTime(at)||zone.IsAmbiguousTime(at))return null;
            long valueAt=new DateTimeOffset(at,zone.GetUtcOffset(at)).ToUnixTimeSeconds();
            if(valueAt-observed>max || valueAt<observed-60)return null;
            return valueAt;
        }
        static string Bucket(string name,bool weekly)
        {
            if(!weekly && In(name,"Current session","当前会话","本次会话"))return Session;
            if(!weekly)return null;
            if(In(name,"All models","所有模型","全部模型"))return Week;
            if(In(name,"Fable","Fable only"))return Fable;
            if(In(name,"Sonnet","Sonnet only"))return Sonnet;
            if(In(name,"Opus","Opus only"))return Opus;
            return null;
        }
        static readonly Regex Title=new Regex(@"^(?:(?:your|plan) usage limits|你的使用限额|你的用量限额|使用量上限|计划用量限额|方案用量限制)(?:\s*[:：·]\s*|\s+|(?=[A-Z]))(?<plan>[^\r\n]{1,36})$",I);
        internal static bool BareTitle(string s)
        {
            return In(s,"Your usage limits","Plan usage limits","你的使用限额","你的用量限额","使用量上限","计划用量限额","方案用量限制");
        }
        internal static bool IsTitle(string s){return !String.IsNullOrWhiteSpace(s)&&(BareTitle(s)||Title.IsMatch(s));}
        internal static string PlanOf(System.Collections.Generic.IList<string> lines)
        {
            if(lines==null || lines.Count<1 || String.IsNullOrEmpty(lines[0]))return "";
            if(BareTitle(lines[0]))return lines.Count>=2?ClaudePlan.Name(lines[1]):"";
            var head=Title.Match(lines[0]);
            return head.Success?ClaudePlan.Name(head.Groups["plan"].Value):"";
        }
        internal static Snapshot Parse(string[] lines,long now,TimeZoneInfo zone)
        {
            if(lines==null || lines.Length<3 || lines.Length>64)return null;
            var plan=PlanOf(lines);
            if(!ClaudePlan.Windows(plan))return null;
            var stamp=lines.LastOrDefault(x=>Age.IsMatch(x));
            long? age=PageAge(stamp??"");
            long seen=now-(age??0);
            var page=new Snapshot{Plan=plan,Seen=seen,Source=age.HasValue?"Claude 桌面 · 用量页":"桌面用量页 · 更新时间未知",Failed=!age.HasValue};
            string bucket=null, reset=null;
            bool weekly=false;
            foreach(string line in lines.Skip(BareTitle(lines[0])?2:1))
            {
                if(IsTitle(line)||ClaudePlan.Name(line)!="")return null;
                if(In(line,"Usage we’re covering for you","Usage we're covering for you","Extra usage","Usage credits","Limit resets","Spend limit","Spending limits","额外用量","用量积分","支出上限") || Age.IsMatch(line))break;
                if(In(line,"Weekly limits","每周限额","每周限制")){weekly=true;bucket=null;reset=null;continue;}
                var id=Bucket(line,weekly);
                if(id!=null){bucket=id;reset=null;continue;}
                if(bucket==null)continue;
                if(line.StartsWith("Resets ",StringComparison.OrdinalIgnoreCase)||line.Contains("重置"))
                {reset=line;continue;}
                var used=Used.Match(line);
                if(!used.Success)continue;
                double percent=Double.Parse(used.Groups["num"].Value,Inv);
                if(percent>100 || page.Items.Any(x=>x.Label==bucket))return null;
                bool rel;
                var at=ResetAt(reset,seen,bucket==Session,zone,out rel);
                page.Items.Add(new Limit{Group=Group,Label=bucket,Left=100-percent,Reset=at,Approximate=rel});
                bucket=null;reset=null;
            }
            if(!page.Items.Any(x=>x.Label==Session||x.Label==Week))return null;
            return page;
        }
    }
}
