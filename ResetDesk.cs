using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace AgentQuota
{
    // One local inbox. No account information, credentials, quota snapshots, or unfiltered feed data.
    internal sealed class NewsState
    {
        public int Format {get;set;}
        public bool Unread {get;set;}
        public ResetStory[] History {get;set;}
        public ResetObservation[] Observations {get;set;}
        public Dictionary<string,long> Notified {get;set;}
        public Dictionary<string,long> LastChecks {get;set;}
        public Dictionary<string,long> RetryAt {get;set;}
    }
    internal sealed class ResetDesk : IDisposable
    {
        internal static string DefaultFile {get{return Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),"AgentQuota","reset-news-v6.json");}}
        readonly string path;
        ResetFeed[] feeds;
        readonly List<ResetObservation> evidence=new List<ResetObservation>();
        readonly List<ResetStory> history=new List<ResetStory>();
        readonly Dictionary<string,long> notified=new Dictionary<string,long>();
        CancellationTokenSource request;
        internal bool Enabled {get;private set;}
        internal bool Busy {get{return request!=null;}}
        internal bool Unread {get;private set;}
        internal bool SaveFailed {get;private set;}
        internal long LastAttempt {get;private set;}
        internal int Good {get{return feeds.Count(f=>f.Status=="已连接");}}
        internal int Count {get{return feeds.Length;}}
        internal string Summary(long now)
        {
            if(!Enabled)return "提醒已关闭";
            if(Busy)return "正在检查公开消息…";
            if(LastAttempt==0)return feeds.Any(f=>f.Checked>0)?"显示缓存 · 等待更新":"等待检查";
            if(Good==0)return "来源延迟或暂不可用";
            return DateTimeOffset.FromUnixTimeSeconds(LastAttempt).ToLocalTime().ToString("HH:mm")+
                " 检查  ·  "+Good+"/"+Count+" 正常";
        }
        internal string Health
        {
            get{return String.Join("\n",feeds.Select(f=>f.Title+"   "+f.Status+(f.Checked>0?
                "   "+DateTimeOffset.FromUnixTimeSeconds(f.Checked).ToLocalTime().ToString("HH:mm"):"")))+
                "\n时间为本机检查时间。延迟或缓存消息不会弹窗。"+(SaveFailed?"\n本地记录写入失败，重开时可能重复提醒。":"");}
        }
        internal List<ResetStory> Stories {get;private set;}
        internal ResetForecast Forecast {get;private set;}
        internal ResetDesk(string file,bool enabled,long now)
        {
            path=file;Enabled=enabled;feeds=ResetFeed.Create(now);Stories=new List<ResetStory>();
            Load(now);Order(now);
        }
        static bool Valid(ResetStory e,long now)
        {
            return e!=null&&NewsRules.Safe(e.Link)!=null&&e.Link==NewsRules.Safe(e.Link)&&e.At>=now-14*86400&&e.At<=now+120&&
                e.Until>=0&&e.Until<=e.At+32*86400&&ResetFeed.Names.Contains(e.Feed)&&
                new[]{"Codex","ChatGPT","Claude"}.Contains(e.Product)&&new[]{"hint","plan","card","report","withdraw","delay"}.Contains(e.Kind)&&
                (e.Timing==null||e.Timing.Length<=16)&&(e.InReplyTo==null||e.InReplyTo.Length<=24)&&
                (!e.Observed||e.Kind=="report"&&e.Product=="Codex"&&(e.Feed=="tibo"||e.Feed=="track"))&&
                !String.IsNullOrWhiteSpace(e.Note)&&e.Note.Length<=180;
        }
        void Load(long now)
        {
            try
            {
                if(String.IsNullOrEmpty(path)||!File.Exists(path)||new FileInfo(path).Length>280000||
                    (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return;
                var state=new JavaScriptSerializer{MaxJsonLength=280000,RecursionLimit=12}.Deserialize<NewsState>(File.ReadAllText(path,Encoding.UTF8));
                if(state==null||state.Format!=1)return;
                if(state.Observations!=null)foreach(var o in state.Observations.Take(32))
                    if(o!=null&&o.Valid(now)&&!Known(o))evidence.Add(o);
                if(state.History!=null)
                    foreach(var e in state.History.Take(80).Where(e=>Valid(e,now)))
                    {
                        e.SeenLive=e.SeenLive||e.Current;e.Current=false;e.Note=NewsRules.Clean(e.Note,180);
                        history.Add(e);
                    }
                if(state.Notified!=null)foreach(var pair in state.Notified.Take(600))
                    if(pair.Key.Length<96&&pair.Value>now-30*86400&&pair.Value<=now+120)notified[pair.Key]=pair.Value;
                if(state.LastChecks!=null)foreach(var f in feeds)
                {
                    long t;
                    if(!state.LastChecks.TryGetValue(f.Key,out t)||t>now)continue;
                    long retry=0;
                    if(state.RetryAt!=null&&state.RetryAt.TryGetValue(f.Key,out retry)&&retry>now&&retry<=t+7*86400)
                    {
                        f.Checked=t;f.Next=retry;f.Failures=1;f.Status="等待重试";continue;
                    }
                    if(t<now-f.Interval)continue;
                    f.Checked=t;f.Next=t+f.Interval;f.Status="缓存待核";
                }
                Unread=Enabled&&state.Unread&&history.Any(x=>x.At>now-86400||x.Until>now);
            }
            catch(Exception){history.Clear();notified.Clear();evidence.Clear();}
        }
        void Save()
        {
            if(String.IsNullOrEmpty(path))return;
            string temp=null;
            try
            {
                var folder=Path.GetDirectoryName(path);
                Directory.CreateDirectory(folder);
                if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0||
                    (File.Exists(path)&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0))throw new IOException();
                var state=new NewsState{Format=1,Unread=Unread,Observations=evidence.ToArray(),History=history.OrderByDescending(x=>x.At).Take(64).ToArray(),
                    Notified=notified.OrderByDescending(p=>p.Value).Take(500).ToDictionary(p=>p.Key,p=>p.Value),
                    RetryAt=feeds.Where(f=>f.Failures>0).ToDictionary(f=>f.Key,f=>f.Next),
                    LastChecks=feeds.Where(f=>f.Checked>0).ToDictionary(f=>f.Key,f=>f.Checked)};
                temp=Path.Combine(folder,"news-"+Guid.NewGuid().ToString("N")+".tmp");
                File.WriteAllText(temp,new JavaScriptSerializer().Serialize(state),new UTF8Encoding(false));
                if(File.Exists(path))File.Replace(temp,path,null);
                else File.Move(temp,path);
                temp=null;SaveFailed=false;
            }
            catch(Exception){SaveFailed=true;}
            finally{if(temp!=null)try{File.Delete(temp);}catch(Exception){}}
        }
        internal void MarkRead()
        {
            if(Unread){Unread=false;Save();}
        }
        internal void Enable(bool value)
        {
            Enabled=value;
            if(!Enabled)
            {
                Cancel();MarkRead();
                foreach(var x in history)x.Current=false;
            }
            Order(Data.Now());
        }
        void Cancel()
        {
            var old=request;request=null;
            if(old!=null)old.Cancel();
        }
        public void Dispose(){Enabled=false;Cancel();}
        static int Weight(ResetStory e)
        {
            return (e.Current?100:0)+(e.Feed=="claude"?55:e.Feed=="tibo"?50:e.Feed=="track"?45:
                e.Feed=="dune"?40:e.Feed=="ann"?30:e.Feed=="forum"?25:10)+(e.Until>0?2:0);
        }
        static bool Same(ResetStory a,ResetStory b)
        {
            if(a.Id==b.Id)return true;
            if(a.Product!=b.Product||a.Kind!=b.Kind)return false;
            if(a.Kind=="report"&&a.Product=="Codex"&&!a.ThirdParty&&!b.ThirdParty&&Math.Abs(a.At-b.At)<3600)return true;
            bool news=a.Feed=="en"||a.Feed=="zh"||a.Feed=="gpt"||b.Feed=="en"||b.Feed=="zh"||b.Feed=="gpt";
            // Combine press reprints of a single offer, but retain separate X hints / updates.
            if(a.Holiday||b.Holiday)return a.Holiday&&b.Holiday;
            if(news&&Math.Abs(a.At-b.At)<(a.Kind=="card"?36*3600:4*3600))return true;
            if(ResetForecast.IsTibo(a)&&ResetForecast.IsTibo(b))return false;
            return a.Note==b.Note&&Math.Abs(a.At-b.At)<86400;
        }
        internal void Order(long now)
        {
            if(now>NewsRules.PromoExpiry&&feeds.Any(f=>f.Key=="claude"))
                feeds=feeds.Where(f=>f.Key!="claude").ToArray();
            history.RemoveAll(x=>!Valid(x,now));
            var chosen=new List<ResetStory>();
            foreach(var e in history.OrderByDescending(Weight).ThenByDescending(e=>e.At))
                if(!chosen.Any(x=>Same(e,x)))chosen.Add(e);
            // A subsequent report retires the earlier preview, but never marks the user's quota as restored.
            foreach(var x in chosen)x.Superseded=Retired(x,history);
            Forecast=Enabled?ResetForecast.Build(history,now,evidence):null;
            foreach(var x in chosen)
            {
                x.Outlook=null;
                if(Forecast==null||!ResetForecast.IsTibo(x)||!x.Pending)continue;
                if(x.Id==Forecast.Focus.Id)x.Outlook=Forecast;
                else if(x.At>=Forecast.First.At&&x.At<=Forecast.Last.At)x.Superseded=true;
            }
            Stories=chosen.OrderByDescending(e=>e.Rank(now)).ThenByDescending(e=>e.At).Take(24).ToList();
            if(!Stories.Any(x=>!x.Superseded&&(x.Until>0?x.Until>=now:x.At>=now-86400)))Unread=false;
        }
        static bool Retired(ResetStory e,List<ResetStory> list)
        {
            return e.Pending&&list.Any(x=>x.Product==e.Product&&(x.Kind=="report"||x.Kind=="card"&&x.Product=="Codex"||x.Kind=="withdraw"||x.Kind=="delay")&&
                x.At>e.At&&(x.Current||x.SeenLive)&&
                (x.Feed=="track"||x.Feed=="dune"||x.Feed=="tibo"));
        }
        bool Known(ResetObservation sample)
        {
            return evidence.Any(o=>o.Post==sample.Post||Math.Abs(o.Seen-sample.Seen)<3600);
        }
        void Observe(ResetObservation sample,long now,List<ResetStory> incoming)
        {
            if(!sample.Valid(now))return;
            if(!Known(sample))
            {
                var matching=history.FirstOrDefault(x=>x.SeenLive&&x.Id=="x"+sample.Post&&ResetForecast.IsTibo(x));
                if(matching!=null)sample.IsPlan=matching.Kind=="plan";
                // Only link a hint actually seen in this public inbox, before this endpoint,
                // and never across a denial, card or intervening completion.
                var lead=ResetForecast.Build(history,sample.Seen-1,evidence);
                if(lead!=null&&lead.First.Kind=="hint"&&lead.First.At<=sample.Posted&&sample.Seen-lead.First.At<=48*3600)
                    sample.Hint=lead.First.At;
                evidence.Add(sample);evidence.Sort((a,b)=>b.Seen.CompareTo(a.Seen));
                if(evidence.Count>32)evidence.RemoveRange(32,evidence.Count-32);
            }
            if(sample.Seen<now-14*86400)return;
            var confirmed=evidence.FirstOrDefault(x=>x.Post==sample.Post);
            if(confirmed==null)return;
            var item=new ResetStory{Product="Codex",Kind="report",Observed=true,Feed="tibo",At=confirmed.Seen,
                Current=true,SeenLive=true,Link="https://x.com/thsottiaux/status/"+confirmed.Post,
                Note="公开追踪站观测到重置，个人是否回满请看额度面板"};
            history.RemoveAll(x=>x.Observed&&x.Feed=="tibo"&&x.Id==item.Id);
            history.Add(item);incoming.Add(item);
        }
        internal List<ResetStory> Accept(IEnumerable<FeedResult> results,long now,bool watching)
        {
            var observations=new List<ResetObservation>();
            var incoming=new List<ResetStory>();
            var alerts=new List<ResetStory>();
            if(!Enabled)return alerts;
            foreach(var r in results)
            {
                string key=r.Feed.Key;
                var feed=feeds.FirstOrDefault(f=>f.Key==key);
                if(feed==null)continue;
                feed.Finish(r,now);
                foreach(var old in history.Where(x=>x.Feed==key))old.Current=false;
                if(r.Error!="")continue;
                if(!r.Stale&&key=="tibo")observations.AddRange(r.Observations);
                foreach(var e in r.Stories.Where(e=>Valid(e,now)&&e.Feed==key).Take(40).OrderBy(e=>e.At))
                {
                    if(!String.IsNullOrEmpty(e.InReplyTo))
                    {
                        var parent=history.FirstOrDefault(x=>x.SeenLive&&ResetForecast.IsTibo(x)&&x.Id==e.InReplyTo&&
                            x.At<e.At&&x.At>=e.At-48*3600&&(x.Pending||x.Kind=="delay"));
                        if(parent==null||history.Any(x=>x.Product=="Codex"&&x.SeenLive&&(ResetForecast.IsTibo(x)||x.Feed=="track")&&
                            x.At>parent.At&&x.At<e.At&&(x.Kind=="withdraw"||x.Kind=="card"||x.Kind=="report")))continue;
                    }
                    if(r.Stale && history.Any(x=>x.Feed==key&&x.Id==e.Id&&x.SeenLive))continue;
                    e.Current=!r.Stale;e.SeenLive=e.Current;
                    history.RemoveAll(x=>x.Feed==key&&x.Id==e.Id);
                    history.Add(e);
                    incoming.Add(e);
                }
            }
            foreach(var o in observations.OrderBy(o=>o.Seen))Observe(o,now,incoming);
            LastAttempt=now;
            Order(now);
            foreach(var k in notified.Keys.Where(k=>notified[k]<now-30*86400).ToArray())notified.Remove(k);
            foreach(var e in Stories)
            {
                if(!e.Eligible(now)||!incoming.Any(x=>x.Current&&x.Id==e.Id))continue;
                if((e.Kind=="withdraw"||e.Kind=="delay")&&
                    !history.Any(x=>ResetForecast.IsTibo(x)&&x.SeenLive&&x.Pending&&x.At<e.At&&x.At>=e.At-48*3600))continue;
                string k=e.Id;
                bool repeat=notified.ContainsKey(k)||history.Any(x=>x.Id!=k&&Same(e,x)&&notified.ContainsKey(x.Id));
                if(!repeat)alerts.Add(e);
                notified[k]=now;
            }
            if(watching)Unread=false;
            else if(alerts.Count>0)Unread=true;
            Save();
            return watching?new List<ResetStory>():alerts;
        }
        internal bool Due(long now,bool manual)
        {
            return Enabled&&!Busy&&feeds.Any(f=>f.Due(now,manual));
        }
        internal async Task<List<ResetStory>> Check(bool manual,Func<bool> watching)
        {
            long now=Data.Now();
            if(!Due(now,manual))return null;
            var token=new CancellationTokenSource();request=token;
            try
            {
                var selected=feeds.Where(f=>f.Due(now,manual)).ToArray();
                var results=await Task.WhenAll(selected.Select(f=>NewsRead.Fetch(f,token.Token)));
                if(!Enabled||request!=token||token.IsCancellationRequested)return null;
                return Accept(results,Data.Now(),watching());
            }
            finally{if(request==token)request=null;token.Dispose();}
        }
    }
}
