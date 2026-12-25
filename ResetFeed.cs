using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using System.Web.Script.Serialization;
using Obj=System.Collections.Generic.Dictionary<string,object>;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace AgentQuota
{
    internal sealed class ResetFeed
    {
        internal readonly string Key,Title,Url;
        internal readonly int Interval;
        internal int Failures;
        internal long Next,Checked,Success;
        internal string Status="等待查询";
        internal ResetFeed(string key,string title,string url,int interval)
        {
            Key=key;Title=title;Url=url;Interval=interval;
        }
        internal static readonly string[] Names={"tibo","dune","track","ann","forum","zh","en","gpt","claude"};
        internal static ResetFeed[] Create(long now)
        {
            string search="https://news.google.com/rss/search?q=";
            var feeds=new List<ResetFeed>{
                new ResetFeed("tibo","X · Tibo","https://codex-reset.com/api/feed?locale=zh",300),
                new ResetFeed("dune","X · ToolDune","https://tooldune.com/api/chatgpt-reset",900),
                new ResetFeed("track","Reset Tracker","https://reset-tracker.com/api/v1/resets.json",900),
                new ResetFeed("ann","OpenAI 公告区","https://community.openai.com/c/announcements/6.rss",1200),
                new ResetFeed("forum","Codex 社区","https://community.openai.com/c/codex/37.rss",900),
                new ResetFeed("zh","中文新闻",search+Uri.EscapeDataString("(Codex OR ChatGPT OR GPT OR Claude) (重置 OR 回满 OR 重置卡) when:7d")+"&hl=zh-CN&gl=CN&ceid=CN:zh-Hans",1800),
                new ResetFeed("gpt","GPT 专项新闻",search+Uri.EscapeDataString("(\"ChatGPT\" OR \"GPT\") (\"resetting limits\" OR \"usage reset\" OR \"rate limits\" OR \"free reset\" OR \"limits reset\") when:7d")+"&hl=en-US&gl=US&ceid=US:en",1800),
                new ResetFeed("en","英文新闻",search+Uri.EscapeDataString("(\"Codex\" OR \"ChatGPT\" OR \"Claude\") (\"usage reset\" OR \"limits reset\" OR \"quota reset\" OR \"resetting limits\" OR \"limit resets\" OR \"rate limit reset\" OR \"reset credits\" OR \"reset usage\") when:7d")+"&hl=en-US&gl=US&ceid=US:en",1800)
            };
            // The current promotion has a fixed deadline. Stop checking it afterwards.
            if(now>=NewsRules.PromoExpiry-4*86400&&now<=NewsRules.PromoExpiry)
                feeds.Add(new ResetFeed("claude","Claude 活动",NewsRules.PromoUrl,21600));
            return feeds.ToArray();
        }
        internal bool Due(long now,bool manual)
        {
            if(Key=="claude"&&now>NewsRules.PromoExpiry)return false;
            if(Checked==0||now<Checked-120)return true;
            if(now>=Next)return true;
            return manual && Failures==0 && now>=Checked+Math.Min(Interval,300);
        }
        internal void Finish(FeedResult r,long now)
        {
            Checked=now;
            if(r.Error!="")
            {
                Failures=Math.Min(4,Failures+1);
                Next=now+Math.Max(r.Wait,Math.Min(21600,Interval*(1<<Failures)));
                Status=r.Error;return;
            }
            Next=now+Interval;Failures=0;Success=now;
            Status=r.Stale?"来源延迟":"已连接";
        }
    }

    internal sealed class FeedResult
    {
        internal ResetFeed Feed;
        internal long Wait;
        internal bool Stale;
        internal string Error="",Diagnostic="";
        internal readonly List<ResetObservation> Observations=new List<ResetObservation>();
        internal List<ResetStory> Stories=new List<ResetStory>();
    }

    internal static class NewsRead
    {
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        static readonly HttpClient Client=MakeClient();
        static readonly SemaphoreSlim Slots=new SemaphoreSlim(4);
        static HttpClient MakeClient()
        {
            // Use the operating system TLS policy in GUI and diagnostic processes alike.
            ServicePointManager.SecurityProtocol=SecurityProtocolType.SystemDefault;
            var handler=new HttpClientHandler{UseCookies=false,AllowAutoRedirect=false,UseDefaultCredentials=false,
                AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate};
            var c=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(16)};
            c.DefaultRequestHeaders.UserAgent.ParseAdd("AgentQuota/7.1.0 (Windows desktop reset notifier)");
            c.DefaultRequestHeaders.Accept.ParseAdd("application/json, application/rss+xml, application/xml, text/xml, text/html");
            return c;
        }
        internal static async Task<FeedResult> Fetch(ResetFeed feed,CancellationToken stopped)
        {
            var failed=new FeedResult{Feed=feed,Error="暂不可用"};
            try
            {
                await Slots.WaitAsync(stopped).ConfigureAwait(false);
                try
                {
                    using(var cts=CancellationTokenSource.CreateLinkedTokenSource(stopped))
                    {
                        cts.CancelAfter(16000);
                        var ct=cts.Token;
                        using(var r=await Client.GetAsync(feed.Url,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false))
                        {
                            if(!r.IsSuccessStatusCode)
                            {
                                failed.Error=(int)r.StatusCode==429?"请求受限":"HTTP "+(int)r.StatusCode;
                                var retry=r.Headers.RetryAfter;
                                if(retry!=null)
                                {
                                    var wait=retry.Delta??((retry.Date??DateTimeOffset.UtcNow)-DateTimeOffset.UtcNow);
                                    failed.Wait=Math.Max(0,(long)Math.Ceiling(wait.TotalSeconds));
                                }
                                return failed;
                            }
                            if(r.Content.Headers.ContentLength>1048576)throw new InvalidDataException();
                            using(var stream=await r.Content.ReadAsStreamAsync().ConfigureAwait(false))
                            using(var stop=ct.Register(()=>{try{stream.Dispose();}catch(Exception){}}))
                            using(var bytes=new MemoryStream())
                            {
                                byte[] buf=new byte[16384];int n;
                                while((n=await stream.ReadAsync(buf,0,buf.Length,ct).ConfigureAwait(false))>0)
                                {
                                    if(bytes.Length+n>1048576)throw new InvalidDataException();
                                    bytes.Write(buf,0,n);
                                }
                                string body=Utf8.GetString(bytes.ToArray()).TrimStart('\ufeff',' ','\r','\t','\n');
                                var data=Parse(feed,body,Data.Now());
                                var age=r.Headers.Age;
                                if(age.HasValue&&age.Value.TotalHours>3)data.Stale=true;
                                if(data.Stale)foreach(var item in data.Stories)item.Current=false;
                                return data;
                            }
                        }
                    }
                }
                finally{Slots.Release();}
            }
            catch(OperationCanceledException){failed.Error="查询超时";}
            catch(InvalidDataException){failed.Error="数据已变更";}
            catch(XmlException){failed.Error="订阅格式变化";}
            catch(Exception ex)
            {
                failed.Error="读取失败";
                for(var e=ex;e!=null;e=e.InnerException)failed.Diagnostic+=e.GetType().Name+" "+e.HResult+" "+(e is WebException?((WebException)e).Status.ToString():"")+" ";
            }
            return failed;
        }
        static string S(Obj obj,string key){return Data.Get(obj,key) as string??"";}
        static bool Yes(Obj obj,string key){return Object.Equals(Data.Get(obj,key),true);}
        static bool Aged(string value,long now,long age)
        {
            long t=NewsRules.Time(value);
            return t<now-age||t>now+180;
        }
        static IEnumerable<Obj> Rows(Obj obj,string field)
        {
            object[] rows=Data.Get(obj,field) as object[];
            if(rows==null||rows.Length>800)throw new InvalidDataException();
            return rows.OfType<Obj>();
        }
        static void Add(FeedResult result,long now,string product,string kind,string text,string link,long at,long until=0,string timing="",string parent="",bool nextRound=false,bool observed=false)
        {
            string url=NewsRules.Safe(link);
            if(url==null||product==null||kind==null||at>now+120||at<now-14*86400||String.IsNullOrWhiteSpace(text))return;
            if(until<at||until>at+32*86400)until=0;
            var e=new ResetStory{Feed=result.Feed.Key,Product=product,Kind=kind,Note=NewsRules.Clean(text,180),Link=url,
                At=at,Until=until,Current=!result.Stale,Timing=timing,InReplyTo=parent,StartsNext=nextRound,Observed=observed};
            if(e.Note.Length>0&&!result.Stories.Any(x=>x.Id==e.Id))result.Stories.Add(e);
        }
        static void Tibo(FeedResult result,Obj row,long now)
        {
            bool main=result.Feed.Key=="tibo";
            var link=NewsRules.Safe(S(row,main?"url":"source_url"));
            if(link==null||!link.StartsWith("https://x.com/thsottiaux/status/",StringComparison.OrdinalIgnoreCase)||
                NewsRules.Id(link)!="x"+S(row,"id"))return;
            string body=S(row,"text"),type=S(row,"kind");
            if(!Regex.IsMatch(body,@"\bcodex\b",RegexOptions.IgnoreCase))
            {
                if(Regex.IsMatch(body,@"\b(?:claude|anthropic|cursor|gemini|copilot|deepseek|T3 Connect)\b",RegexOptions.IgnoreCase))return;
                if(Yes(row,"is_reply")&&Regex.IsMatch(body,@"\b(?:i demand|give me|i need|can i (?:get|have)|please give (?:me|us))\s+(?:a |another )?reset\b",RegexOptions.IgnoreCase))return;
            }
            bool tease=Yes(Data.Child(row,"tease_classification"),"teasing");
            string kind=NewsRules.Classify(body,true,true,tease,type);
            long at=NewsRules.Time(S(row,main?"at":"posted_at"));
            if(at<=0)return;
            string timing="",parent="";
            long until=NewsRules.Deadline(body,at,out timing);
            string shortReply=NewsRules.Clean(body,240).ToLowerInvariant();
            if(kind==null&&main&&Yes(row,"is_reply")&&Regex.IsMatch(S(row,"in_reply_to_tweet_id"),@"^\d{15,22}$")&&
                shortReply.Length<160&&!Regex.IsMatch(shortReply,@"[?]|password|game|database|cache|settings|context|chatgpt|claude|launch|meeting|stream"))
            {
                parent="x"+S(row,"in_reply_to_tweet_id");
                if(Regex.IsMatch(shortReply,@"\b(?:cancelled|canceled|scratch that|just kidding|not happening|called off)\b"))kind="withdraw";
                else if(Regex.IsMatch(shortReply,@"\b(?:banked|reset card|credits only)\b"))kind="card";
                else if(Regex.IsMatch(shortReply,@"\b(?:all done|done|landed|back to 100%)\W*$"))kind="report";
                else if(until>at)kind="plan";
                else if(Regex.IsMatch(shortReply,@"\b(?:delayed|postponed|no eta|running late)\b"))kind="delay";
            }
            if(kind==null)return;
            if(kind!="plan"){until=0;timing="";}
            if(until==0&&(kind=="plan"||kind=="hint"))
            {
                timing=NewsRules.RelativeDay(NewsRules.Clean(body,850));
                string tagged=S(Data.Child(row,"tease_classification"),"day");
                if(timing==""&&tease&&(tagged=="tomorrow"||tagged=="tonight"||tagged=="today"))timing=tagged;
            }
            if(!main&&kind=="plan"&&until==0&&(Data.Get(row,"alternatives") as object[]??new object[0]).Length==0)
                until=NewsRules.Time(S(row,"ends_at"));
            string service=body.IndexOf("ChatGPT",StringComparison.OrdinalIgnoreCase)>=0&&body.IndexOf("Codex",StringComparison.OrdinalIgnoreCase)<0?"ChatGPT":"Codex";
            Add(result,now,service,kind,NewsRules.Summary(body,kind,S(row,"localized_text")),link,at,until,timing,parent,kind=="plan"&&NewsRules.NextRound(shortReply));
        }
        internal static FeedResult Parse(ResetFeed feed,string document,long now)
        {
            var r=new FeedResult{Feed=feed};
            if(String.IsNullOrEmpty(document)||document.Length>1048576)throw new InvalidDataException();
            if(feed.Key=="claude")
            {
                if(now>NewsRules.PromoExpiry)return r;
                if(!document.Contains("Use your reset by December 24 at 11:59pm PT")||!document.Contains("December 21, 2026")||
                    !document.Contains("Team")||!document.Contains("It expires if you don"))throw new InvalidDataException();
                Add(r,now,"Claude","card","符合条件的 Team 可在 Usage 手动重置一次",
                    NewsRules.PromoUrl,NewsRules.Time("2026-12-21T19:00:00Z"),NewsRules.PromoExpiry);
                return r;
            }
            if(feed.Key=="forum"||feed.Key=="ann"||feed.Key=="zh"||feed.Key=="en"||feed.Key=="gpt")
            {
                var xml=new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=1048576};
                using(var reader=XmlReader.Create(new StringReader(document),xml))
                {
                    var doc=XDocument.Load(reader,LoadOptions.None);
                    XElement c=doc.Root==null?null:doc.Root.Element("channel");
                    if(c==null||c.Element("title")==null)throw new InvalidDataException();
                    bool forum=feed.Key=="forum"||feed.Key=="ann";
                    if(!forum)r.Stale=Aged((string)c.Element("lastBuildDate"),now,4*3600);
                    foreach(var entry in c.Elements("item").Take(150))
                    {
                        string title=NewsRules.Clean((string)entry.Element("title"),240);
                        string link=NewsRules.Safe((string)entry.Element("link"));
                        if(link==null||!link.StartsWith(forum?"https://community.openai.com/t/":"https://news.google.com/rss/articles/",StringComparison.Ordinal))continue;
                        string tip=forum?NewsRules.Clean((string)entry.Element("description"),260):"";
                        string product=NewsRules.ProductOf(title)??(feed.Key=="forum"?"Codex":NewsRules.ProductOf(tip));
                        if(product==null||(feed.Key=="gpt"&&product=="Claude"))continue;
                        string k=NewsRules.Classify(title,false,false,false,"");
                        if(k==null && feed.Key=="ann" && tip.Length>0)
                            k=NewsRules.Classify(title+" "+tip,false,false,false,"");
                        if(k==null)continue;
                        long at=NewsRules.Time((string)entry.Element("pubDate"));
                        Add(r,now,product,k,title,link,at);
                    }
                }
                return r;
            }
            var data=Data.Parse(document);
            if(feed.Key=="tibo")
            {
                if(!Object.Equals(Data.Get(data,"version"),1)||S(Data.Child(data,"profile"),"handle")!="thsottiaux")throw new InvalidDataException();
                r.Stale=!Object.Equals(Data.Get(data,"stale"),false)||Aged(S(data,"fetched_at"),now,3600);
                foreach(var row in Rows(data,"tweets"))Tibo(r,row,now);
                // The public feed already carries the operator's timeline. Its announced_at
                // can be the observation time, so derive the actual posting time from the ID.
                var events=Data.Get(data,"events") as object[];
                if(events!=null&&!r.Stale)foreach(var row in events.OfType<Obj>().Take(150))
                {
                    if(S(row,"group")!="reset"||S(row,"type")!="reset"||S(row,"scope")!="global"||
                        S(row,"source")!="operator-observed"||S(row,"announcement_state")!="announced"||
                        S(row,"observation_result")!="reset_observed"||!Object.Equals(Data.Get(row,"preview"),false)||
                        Yes(row,"banked_grant")||NewsRules.Safe(S(row,"url"))!="https://x.com/thsottiaux/status/"+S(row,"id"))continue;
                    var sample=new ResetObservation{Post=S(row,"id"),Seen=NewsRules.Time(S(row,"observed_at"))};
                    if(!sample.Valid(now))continue;
                    sample.IsPlan=NewsRules.Classify(S(row,"summary"),true,true,false,"")=="plan";
                    r.Observations.Add(sample);
                }
            }
            else if(feed.Key=="dune")
            {
                r.Stale=!String.IsNullOrWhiteSpace(S(data,"error"))||Aged(S(data,"successful_at"),now,7200);
                foreach(var row in Rows(data,"events"))Tibo(r,row,now);
            }
            else if(feed.Key=="track")
            {
                if(S(data,"source")!="https://reset-tracker.com")throw new InvalidDataException();
                r.Stale=Aged(S(data,"checkedAt"),now,7200);
                foreach(var row in Rows(data,"events"))
                {
                    string service=S(row,"provider")=="codex"?"Codex":S(row,"provider")=="claude"?"Claude":null;
                    var link=NewsRules.Safe(S(row,"source"));
                    if(service==null||link==null||!link.StartsWith("https://x.com/",StringComparison.Ordinal))continue;
                    string body=S(row,"summary"),type=S(row,"type");
                    long at=NewsRules.Time(S(row,"announcedAt"));
                    long completed=NewsRules.Time(S(row,"completedAt"));
                    string k=type=="banked"?"card":type=="reset"?(completed>0&&completed<=now?"report":
                        NewsRules.Classify(body,false,true,false,"")??"hint"):null;
                    bool finished=service=="Codex"&&k=="report"&&completed>at&&at>0&&completed<=now&&completed-at<=7*86400;
                    if(k!=null)Add(r,now,service,k,NewsRules.Summary(body,k,""),link,finished?completed:at,
                        k=="plan"?NewsRules.Deadline(body,at):0,observed:finished);
                }
            }
            else throw new InvalidDataException();
            return r;
        }
    }
}
