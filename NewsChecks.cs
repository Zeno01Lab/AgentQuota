using System;
using System.IO;
using System.Linq;
using System.Xml;
using System.Web.Script.Serialization;

namespace AgentQuota
{
    // No network, desktop account, startup shortcut, or production cache is used by these checks.
    internal static class NewsChecks
    {
        const string Link="https://x.com/thsottiaux/status/1000000000000000001";
        const string Stamp="2026-12-24T17:30:00Z";
        static readonly long T=NewsRules.Time(Stamp);
        static ResetFeed F(string k){return ResetFeed.Create(T).Single(f=>f.Key==k);}
        static string Json(object o){return new JavaScriptSerializer().Serialize(o);}
        static string Rss(string title,string link)
        {
            return "<rss><channel><title>Test</title><lastBuildDate>Thu, 24 Dec 2026 17:30:00 GMT</lastBuildDate><item>"+
                "<title>"+title+"</title><link>"+link+"</link><pubDate>Thu, 24 Dec 2026 17:20:00 GMT</pubDate></item></channel></rss>";
        }
        static FeedResult One(string feed,string kind,int id,long at)
        {
            var r=new FeedResult{Feed=F(feed)};
            r.Stories.Add(new ResetStory{Product="Codex",Kind=kind,Link=Link+id,Note=kind+" #"+id,At=at,Feed=feed});
            return r;
        }
        static bool Rejects(string feed,string value)
        {
            try{NewsRead.Parse(F(feed),value,T);return false;}
            catch(InvalidDataException){return true;}
            catch(XmlException){return true;}
        }
        internal static void Test(Action<bool,string> check)
        {
            Func<string,string> tibo=s=>NewsRules.Classify(s,true,true,false,"");
            Func<string,string> press=s=>NewsRules.Classify(s,false,false,false,"");
            check(tibo("Generating a sound for my reset button")=="hint","button tease remains unconfirmed");
            check(tibo("Should we reset Codex tomorrow?")=="hint","question is not a commitment");
            check(NewsRules.Classify("Make some room.",true,true,true,"signal")=="hint","structured early hint without the word reset");
            check(NewsRules.Classify("Reset",true,true,true,"signal")=="hint","teasing tag alone cannot promise a reset");
            check(NewsRules.Classify("Reset",true,true,false,"signal")=="hint"&&tibo("Maybe another reset?")=="hint","vague signal stays unconfirmed");
            check(tibo("Back to 100%. What will you do this weekend?")=="report","completed reset is not a new forecast");
            check(tibo("We just reset Codex. We will reset again tomorrow.")=="plan","a new announced reset is preserved");
            check(tibo("Reset landing tomorrow by 4pm PST.")=="plan","source with explicit scheduled reset");
            check(tibo("We might reset Codex tomorrow")=="hint","uncertain verb");
            check(press("传闻 OpenAI 明天将为全体 GPT 用户重置限额")=="hint","Chinese rumor");
            check(press("OpenAI 将重置全部用户的 Codex 额度")=="hint","press preview is unconfirmed");
            check(press("ChatGPT Plus may get a free reset")=="card","distinguish a redeemable offer");
            check(press("传闻 Codex 已重置额度")=="hint","uncertain completion");
            check(NewsRules.ProductOf("OpenAI Codex")=="Codex"&&NewsRules.ProductOf("GPT-6")=="ChatGPT"&&
                NewsRules.ProductOf("Anthropic")=="Claude"&&NewsRules.ProductOf("Other")==null,"product separation");
            foreach(string s in new[]{"How often does ChatGPT reset?","Codex resets every 5 hours","ChatGPT password reset tomorrow",
                "Codex API key reset for all users","no plans to reset Codex tomorrow","When do limits reset?",
                "Reset my weekly quota tomorrow","I am waiting for a reset","Claude 今天不会重置","如何重置 GPT 额度",
                "我的额度已重置","ChatGPT 重置记忆功能明天上线","OpenAI 没有宣布重置","Codex 暂不重置",
                "ChatGPT weekly reset time explained","Claude context window reset soon","Codex 额度重置教程","OpenAI released a feature"})
                check(press(s)==null,"reject unrelated or routine: "+s);
            long at=NewsRules.Time("2026-12-19T05:41:00Z");
            check(NewsRules.Deadline("Reset landing tomorrow by 4pm PST.",at)==NewsRules.Time("2026-12-20T00:00:00Z"),
                "tomorrow is based on US Pacific posting date, not local date");
            check(NewsRules.Deadline("within the next 45 minutes",at)==at+2700,"relative deadline anchored to post");
            check(NewsRules.Deadline("today by 8pm PDT",at)==0&&NewsRules.Deadline("tomorrow at 8pm",at)==0&&
                NewsRules.Deadline("in 127 hours",at)==0,"no invented zone, DST mismatch or distant window");
            check(NewsRules.Time("2026-12-24T17:30:00")==0&&NewsRules.Time("Thu, 24 Dec 2026 17:30:00 GMT")==T,"require a zone");
            check(NewsRules.Safe(Link.Replace("x.com","twitter.com")+"?s=20")==Link&&NewsRules.Id(Link)==NewsRules.Id(Link+"?q=2"),"canonical post id");
            foreach(string link in new[]{"file:///C:/sample","https://x.com.attacker.net/","https://user@x.com/thsottiaux/status/1000000000000000001",
                Link.Replace("thsottiaux","someoneelse"),Link.Replace("https:","http:"),Link+"\\evil",Link+"\n",Link+"/abc",
                "https://community.openai.com/t/a/12345?redir=abc","https://news.google.com/rss/articles/test?next=evil"})
                check(NewsRules.Safe(link)==null,"block unsafe or non-source links");
            check(NewsRules.Clean("<b>Codex</b> &amp; \u202e GPT\nhttps://example.org",80)=="Codex & GPT","plain text only");
            string primary=Json(new {version=1,profile=new{handle="thsottiaux"},stale=false,fetched_at=Stamp,
                tweets=new[]{new {url=Link,id="1000000000000000001",text="Reset button",kind="signal",at=Stamp,tease_classification=new{teasing=true}}}});
            var main=NewsRead.Parse(F("tibo"),primary,T);
            check(main.Stories.Count==1&&main.Stories[0].Badge=="未确认"&&main.Stories[0].Eligible(T),"Tibo live feed");
            check(NewsRead.Parse(F("tibo"),primary.Replace("status/1","status/9"),T).Stories.Count==0,"mismatch in post id is ignored");
            check(NewsRead.Parse(F("tibo"),primary,T+4000).Stale&&NewsRead.Parse(F("tibo"),primary,T-300).Stories.Count==0,"delayed or future source");
            check(Rejects("tibo",primary.Replace("thsottiaux","abc"))&&Rejects("track","{}"),"refuse unexpected source format");
            string secondary=Json(new {successful_at=Stamp,error="unavailable",events=new[]{
                new {source_url=Link,id="1000000000000000001",text="Reset button",kind="ambiguous",posted_at=Stamp}}});
            var mirror=NewsRead.Parse(F("dune"),secondary,T);
            check(mirror.Stale&&!mirror.Stories.Single().Eligible(T),"upstream error excludes mirror alerts");
            string tracked=Json(new {source="https://reset-tracker.com",checkedAt=Stamp,events=new[]{
                new {provider="claude",type="banked",source=Link.Replace("thsottiaux","ClaudeDevs"),summary="a new credit",announcedAt=Stamp}}});
            check(NewsRead.Parse(F("track"),tracked,T).Stories.Single().Kind=="card","banked is not an automatic reset");
            string google="https://news.google.com/rss/articles/ab-33_cd?oc=5";
            var zh=NewsRead.Parse(F("zh"),Rss("传闻 Codex 明日重置",google),T);
            var en=NewsRead.Parse(F("gpt"),Rss("ChatGPT limits reset tomorrow",google.Replace("33","44")),T);
            check(zh.Stories.Single().Badge=="未确认"&&en.Stories.Single().Product=="ChatGPT","Chinese and GPT-focused feed");
            check(NewsRead.Parse(F("gpt"),Rss("Claude gets a free reset",google),T).Stories.Count==0,"GPT search must mention its target");
            check(NewsRead.Parse(F("en"),Rss("All Codex limits were reset",google),T).Stories.Single().Badge=="未确认","third-party report marked unconfirmed");
            check(NewsRead.Parse(F("forum"),Rss("Codex limits will be reset soon","https://community.openai.com/t/test/123456"),T).Stories.Single().ThirdParty,"community post is unverified");
            check(NewsRead.Parse(F("forum"),Rss("Codex limits reset tomorrow",google),T).Stories.Count==0,"no cross-domain item substitution");
            check(Rejects("zh","<!DOCTYPE rss [<!ENTITY e 'abc'>]>"+Rss("&e;",google))&&Rejects("en",new string('a',1048577)),"DTD and size guards");
            string promo="December 21, 2026 Team Use your reset by December 24 at 11:59pm PT It expires if you don't use it";
            var card=NewsRead.Parse(F("claude"),promo,T).Stories.Single();
            check(card.Eligible(T)&&!card.Eligible(NewsRules.PromoExpiry+1)&&card.Until==NewsRules.Time("2026-12-25T07:59:00Z"),"offer deadline and card expiry");
            check(!F("claude").Due(NewsRules.PromoExpiry+1,true)&&!ResetFeed.Create(NewsRules.PromoExpiry+1).Any(f=>f.Key=="claude")&&
                Rejects("claude","missing conditions"),"stop after expiration and require direct evidence");
            var reprint=NewsRead.Parse(F("en"),Rss("Claude doubles usage and offers one free reset",google),T);
            check(reprint.Stories.Single().Holiday&&!reprint.Stories.Single().Eligible(NewsRules.PromoExpiry+1),"dated offer stays expired even when reposted");
            using(var special=new ResetDesk(null,true,T))
            {
                var rows=special.Accept(new[]{reprint,NewsRead.Parse(F("claude"),promo,T)},T,false);
                check(rows.Count==1&&rows[0].Feed=="claude"&&special.Stories.Count==1,"prefer the actual offer to its reprints");
                int active=special.Count;special.Order(NewsRules.PromoExpiry+1);
                check(special.Count==active-1&&!special.Unread,"expire the temporary feed and its unread marker");
            }
            using(var live=new ResetDesk(null,true,T))
            {
                var delayed=One("dune","report",4,T);
                delayed.Stale=true;
                check(live.Accept(new[]{delayed,One("tibo","plan",1,T-90)},T,false).Single().Kind=="plan",
                    "a delayed mirror cannot invalidate a fresh preview");
            }
            var schedule=F("tibo");
            schedule.Finish(main,T);
            check(!schedule.Due(T+299,true)&&schedule.Due(T+300,false),"avoid repeat network requests");
            schedule.Finish(new FeedResult{Feed=schedule,Error="请求受限",Wait=960},T);
            check(!schedule.Due(T+959,true)&&schedule.Due(T+960,false),"honor server backoff");
            check(ResetFeed.Create(T).All(f=>f.Interval>=300&&f.Url.StartsWith("https://")&&!f.Url.Contains("@")),"fixed public HTTPS endpoints");
            using(var desk=new ResetDesk(null,true,T))
            {
                check(desk.Accept(new[]{mirror},T,false).Count==0&&!desk.Unread,"stale first run is quiet");
                check(desk.Accept(new[]{main,mirror,zh},T,false).Count==1&&desk.Stories.Count==1&&desk.Unread,"cross-feed deduplication and unread marker");
                check(desk.Accept(new[]{main},T+1,false).Count==0,"no repeat on direct refresh");
                desk.MarkRead();check(!desk.Unread,"mark as read");
                var next=One("tibo","plan",2,T+1);
                check(desk.Accept(new[]{next},T+1,false).Single().Kind=="plan","new explicit announcement allowed");
                var report=One("tibo","report",3,T+5);
                check(desk.Accept(new[]{next,report},T+5,false).Single().Kind=="report"&&
                    desk.Stories.First().Kind=="report"&&desk.Stories.Any(x=>x.Superseded),"a later report retires a teaser");
                var old=One("tibo","plan",4,T-3600);old.Stories[0].Until=T-10;
                check(desk.Accept(new[]{old,One("tibo","hint",9,T-90000)},T+6,false).Count==0,"ignore expired deadlines and old hints");
                desk.MarkRead();
                check(desk.Accept(new[]{en},T+7,true).Count==0&&!desk.Unread&&desk.Accept(new[]{en},T+8,false).Count==0,"seen in the inbox without another popup");
                desk.Enable(false);
                check(!desk.Due(T+100000,true)&&desk.Accept(new[]{One("tibo","hint",7,T+8)},T+8,false).Count==0,"switch off prevents checking and alerts");
            }
            string folder=Path.Combine(Path.GetTempPath(),"agent-news-"+Guid.NewGuid().ToString("N"));
            string path=Path.Combine(folder,"check.json");
            try
            {
                using(var first=new ResetDesk(path,true,T))
                {
                    var results=ResetFeed.Create(T).Select(f=>new FeedResult{Feed=f}).ToArray();
                    results[0]=main;
                    check(first.Accept(results,T,false).Count==1&&File.Exists(path)&&!first.SaveFailed,"save bounded public inbox");
                }
                using(var again=new ResetDesk(path,true,T+20))
                {
                    check(again.Unread&&!again.Stories.Single().Current&&!again.Due(T+21,true)&&again.Due(T+300,false),"restart preserves unread and throttles query");
                    check(again.Accept(new[]{main},T+300,false).Count==0,"one reminder across restarts");
                    again.MarkRead();
                }
                using(var off=new ResetDesk(path,false,T+301))
                    check(!off.Unread&&!off.Due(T+9000,true),"read state and disable survive relaunch");
                File.WriteAllText(path,File.ReadAllText(path).Replace("https://x.com/","file:///"));
                using(var invalid=new ResetDesk(path,true,T+302))
                    check(invalid.Stories.Count==0,"untrusted local links dropped");
                File.WriteAllText(path,"not JSON");
                using(var broken=new ResetDesk(path,true,T+304))
                    check(broken.Stories.Count==0&&broken.Due(T+304,false),"broken cache safely refetches");
            }
            finally
            {
                if(File.Exists(path))File.Delete(path);
                if(Directory.Exists(folder)&&Directory.GetFileSystemEntries(folder).Length==0)Directory.Delete(folder);
            }
        }
    }
}
