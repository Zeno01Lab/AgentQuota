using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;
using Obj = System.Collections.Generic.Dictionary<string, object>;

[assembly: System.Reflection.AssemblyVersion("7.1.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("7.1.0.0")]
#if QUOTALINE
[assembly: System.Reflection.AssemblyTitle("Agent Quota Status Line")]
[assembly: System.Reflection.AssemblyProduct("Agent Quota Status Line")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
#endif

// Only quota metadata reaches the view. Account identity and raw responses stay out.
namespace AgentQuota
{
    internal sealed class Limit
    {
        public string Group, Label;
        public double? Left;
        public long? Reset;
        public bool Approximate=false;
        public bool Expired(long now) { return Reset.HasValue && Reset.Value <= now; }
        public string Used(long now)
        {
            if (Expired(now) || !Left.HasValue)return "—";
            double n=100.0-Left.Value;
            if(n>0&&n<1)return "<1%";
            if(n>99&&n<100)return ">99%";
            return Math.Round(n,0,MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture)+"%";
        }
        public string Remaining(long now)
        {
            if (Expired(now) || !Left.HasValue) return "—";
            double n = Left.Value;
            if (n > 0 && n < 1) return "<1%";
            if (n > 99 && n < 100) return ">99%";
            return Math.Round(n,0,MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture) + "%";
        }
        public string Countdown(long now)
        {
            if (!Reset.HasValue) return "时间未知";
            if (Expired(now)) return "待确认";
            var delta = TimeSpan.FromSeconds(Reset.Value-now);
            if (delta.TotalDays >= 1) return (Approximate?"≈":"")+delta.Days + "天 " + delta.Hours.ToString("00") + "时";
            if(Approximate)return "≈"+delta.ToString(@"hh\:mm");
            return delta.ToString(@"hh\:mm\:ss");
        }
        public string LocalTime(long now)
        {
            if (Expired(now)) return "到点待确认";
            if (!Reset.HasValue) return "未返回重置时间";
            var time=DateTimeOffset.FromUnixTimeSeconds(Reset.Value).ToLocalTime();
            if(Group=="Claude 订阅"||Group=="桌面历史")return (Approximate?"约 ":"")+time.ToString("MM/dd ddd HH:mm",CultureInfo.GetCultureInfo("zh-CN"));
            return time.ToString("MM/dd HH:mm:ss");
        }
    }

    internal sealed class Snapshot
    {
        public long Seen;
        public string Message = "", Source = "", Plan = "";
        public bool Failed;
        public List<Limit> Items = new List<Limit>();
        public bool Stale(long now)
        {
            return Items.Count>0 && (Failed || Seen <= 0 || Seen > now+60 || now-Seen >= 600);
        }
        public static Snapshot Info(string msg, string source, bool error=false)
        {
            return new Snapshot {Message=msg,Source=source,Failed=error,Seen=Data.Now()};
        }
        public static Snapshot KeepOnFailure(Snapshot old, Snapshot next)
        {
            if (next.Failed && old != null && old.Items.Count>0)
                return new Snapshot {Failed=true, Message=next.Message, Source=next.Source,
                                     Plan=old.Plan,Seen=old.Seen,Items=old.Items};
            return next;
        }
    }

    // Normalize only known plan labels, never echo arbitrary text from a provider.
    internal static class ClaudePlan
    {
        public static string Name(string raw)
        {
            string s=(raw??"").Trim().ToLowerInvariant().Replace('×','x');
            if(s.StartsWith("claude ",StringComparison.Ordinal))s=s.Substring(7).Trim();
            if(s.EndsWith(" plan",StringComparison.Ordinal))s=s.Substring(0,s.Length-5).Trim();
            switch(s)
            {
                case "pro":return "Pro";
                case "max":case "max 5x":case "max 20x":case "max 5 x":case "max 20 x":
                case "max (5x)":case "max (20x)":return "Max";
                case "ultra":return "Ultra";
                case "team":case "团队版":return "Team";
                case "enterprise":case "企业版":return "Enterprise";
                case "free":case "免费版":return "Free";
                default:return "";
            }
        }
        public static bool Personal(string plan){return plan=="Pro"||plan=="Max"||plan=="Ultra";}
        public static bool Windows(string plan){return Personal(plan)||plan=="Team"||plan=="Enterprise";}
        public static Snapshot Empty(string plan)
        {
            var s=Snapshot.Info(plan=="Free"?"无可核验的订阅额度":plan=="Enterprise"?"未提供固定额度":"等候用量数据",
                plan=="Free"?"请查看 Claude 的限额提示，可在设置隐藏":
                plan=="Enterprise"?"按量计费请查看组织用量与支出":"请在 Claude 的 Usage 页面确认",true);
            s.Plan=plan;return s;
        }
    }

    internal static class Data
    {
        public static long Now() { return DateTimeOffset.UtcNow.ToUnixTimeSeconds(); }
        public static Obj Parse(string s)
        {
            var parsed = new JavaScriptSerializer {MaxJsonLength=1048576, RecursionLimit=32}.DeserializeObject(s);
            return parsed as Obj ?? new Obj();
        }
        public static object Get(Obj d, string k)
        {
            object v; return d!=null && d.TryGetValue(k,out v) ? v : null;
        }
        public static Obj Child(Obj d,string k) { return Get(d,k) as Obj; }
        public static double? Number(Obj d, string k)
        {
            object x=Get(d,k);
            if (!(x is int || x is long || x is double || x is decimal)) return null;
            double v=Convert.ToDouble(x,CultureInfo.InvariantCulture);
            return double.IsInfinity(v) || double.IsNaN(v) ? (double?)null : v;
        }
        public static long? Epoch(Obj d,string k)
        {
            var t=Number(d,k);
            if(!t.HasValue || t<946684800 || t>4102444800 || Math.Floor(t.Value)!=t.Value) return null;
            return (long)t.Value;
        }
        static string Duration(double? m)
        {
            if (!m.HasValue || m <= 0 || m>525600 || Math.Floor(m.Value)!=m.Value) return "周期未知";
            int mins=(int)m.Value;
            if (mins % 1440 == 0) return (mins/1440)+" 天";
            if (mins % 60 == 0) return (mins/60)+" 小时";
            return mins+" 分";
        }
        static Limit Read(Obj row, string group, string label, bool isCodex)
        {
            if (row == null) return null;
            double? used=Number(row,isCodex?"usedPercent":"used_percentage");
            long? reset=Epoch(row,isCodex?"resetsAt":"resets_at");
            if (!used.HasValue && !reset.HasValue) return null;
            return new Limit {Group=group,Label=label,Left=used.HasValue && used>=0 ?
                (double?)Math.Max(0.0,100.0-used.Value):null, Reset=reset};
        }
        static void AddBucket(Snapshot dest,Obj bucket,string group)
        {
            foreach(string slot in new[]{"primary","secondary"})
            {
                Obj row=Child(bucket,slot);
                if (row==null) continue;
                var item=Read(row,group,Duration(Number(row,"windowDurationMins")),true);
                if (item!=null) dest.Items.Add(item);
            }
        }
        public static Snapshot Codex(Obj result,long observed)
        {
            var dest=new Snapshot {Source="Codex CLI",Seen=observed};
            var map=Child(result,"rateLimitsByLimitId");
            if (map!=null && map.Count>0)
            {
                foreach (var entry in map.OrderBy(e=>e.Key=="codex"?0:1).ThenBy(e=>e.Key))
                {
                    string key=entry.Key;
                    if (key.Length>36 || key.Any(c=>!Char.IsLetterOrDigit(c) && c!='-' && c!='_')) key="其他分组";
                    AddBucket(dest,entry.Value as Obj,key=="codex"?"Codex":key);
                }
            }
            else AddBucket(dest,Child(result,"rateLimits"),"Codex");
            if (dest.Items.Count==0) dest.Message="未返回额度窗口";
            return dest;
        }
        public static string ClaudeMode(Obj status)
        {
            if (!object.Equals(Get(status,"loggedIn"),true)) return "登录待确认";
            string mode=Get(status,"authMethod") as string;
            // CLI 2.1 can report claude.ai plus an overriding API key and no subscription.
            if (mode=="api_key" || mode=="apiKey" || mode=="api_key_helper" ||
                !String.IsNullOrWhiteSpace(Get(status,"apiKeySource") as string)) return "API Key";
            if (mode=="console") return "Console";
            if (mode=="claude.ai" && (Get(status,"apiProvider") as string)=="firstParty")
            {
                string plan=ClaudePlan.Name(Get(status,"subscriptionType") as string);
                if (ClaudePlan.Personal(plan)||plan=="Free") return plan;
                if (plan=="Team") return "Team · 用量待核对";
                if (plan=="Enterprise") return "Enterprise · 用量待核对";
                return "subscription";
            }
            return "登录方式待确认";
        }
        public static Snapshot Claude(Obj limits,long observed)
        {
            var dest=new Snapshot {Source="Claude Code 状态行",Seen=observed};
            foreach(string name in new[]{"five_hour","seven_day"})
            {
                var entry=Read(Child(limits,name),"Claude Code",name=="five_hour"?"5 小时":"7 天",false);
                if (entry!=null) dest.Items.Add(entry);
            }
            if (dest.Items.Count==0) dest.Message="等候订阅快照";
            return dest;
        }

    }

    internal static class RefreshPolicy
    {
        // File activity only shortens the delay. The number must still come from Codex.
        internal static bool Due(long now,long lastAttempt,long next,long changed,int failures)
        {
            if (now>=next || now<lastAttempt-60) return true;
            return failures==0 && changed>=lastAttempt && changed>0 && now-lastAttempt>=30;
        }
        internal static long Delay(int failures)
        {
            return Math.Min(900,120*(1<<Math.Min(failures,3)));
        }
    }
}
