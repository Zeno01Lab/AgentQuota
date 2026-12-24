using System;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace AgentQuota
{
    // End-to-end public feed -> inbox. Never contact X or a personal account.
    internal static class ForecastChecks
    {
        const string Origin="https://x.com/thsottiaux/status/";
        static long At(string s){return NewsRules.Time(s);}
        static readonly long Start=At("2026-12-24T00:24:54Z");
        static string Stamp(long t){return DateTimeOffset.FromUnixTimeSeconds(t).ToString("o");}
        static string Id(long t){return (((t*1000)-1288834974657L)<<22).ToString();}
        static object Post(long at,string body,string kind="other",long parent=0)
        {
            return new {url=Origin+Id(at),id=Id(at),at=Stamp(at),text=body,kind=kind,is_reply=parent>0,
                in_reply_to_tweet_id=parent==0?null:Id(parent)};
        }
        static FeedResult Feed(long t,params object[] posts){return Read(t,posts,new object[0]);}
        static FeedResult Read(long t,object[] posts,object[] events)
        {
            string json=new JavaScriptSerializer().Serialize(new{version=1,profile=new{handle="thsottiaux"},stale=false,
                fetched_at=Stamp(t),tweets=posts,events=events});
            return NewsRead.Parse(ResetFeed.Create(t).Single(f=>f.Key=="tibo"),json,t);
        }
        static object Observed(long announced,long seen,string group="reset")
        {
            return new{id=Id(announced),url=Origin+Id(announced),group=group,type=group,scope="global",preview=false,
                source="operator-observed",announcement_state="announced",observation_result="reset_observed",
                observed_at=Stamp(seen),summary="Global reset landing tomorrow."};
        }
        internal static void Test(Action<bool,string> check)
        {
            var hint=Post(Start,"Making a sound for my reset button.");
            long t=At("2026-12-24T21:30:00Z");
            using(var desk=new ResetDesk(null,true,t))
            {
                var rows=desk.Accept(new[]{Feed(t,hint)},t,false);
                var f=desk.Forecast;
                check(rows.Count==1 && f!=null && f.Active && f.Title.Contains("未确认") &&
                    f.From==At("2026-12-25T04:00:00Z") && f.To==At("2026-12-25T08:30:00Z") &&
                    f.Watch==At("2026-12-24T22:30:00Z"),"published holiday estimate from Tibo post, not from polling time");
            }
            using(var desk=new ResetDesk(null,true,t))
            {
                desk.Accept(new[]{Feed(t,hint)},t,false);
                var echo=Post(t,"Maybe another reset?");
                var again=desk.Accept(new[]{Feed(t+120,echo,hint)},t+120,false);
                check(again.Count==0&&desk.Forecast.First.At==Start,"more vague posts do not restart the clock or ring again");
                var plan=Post(t+300,"Reset landing tomorrow by 4pm PST.","signal");
                var changed=desk.Accept(new[]{Feed(t+400,plan,echo,hint)},t+400,false);
                check(changed.Count==1&&desk.Forecast.To==At("2026-12-26T00:00:00Z")&&
                    desk.Forecast.Title.Contains("未确认"),"Pacific-time announcement replaces estimate and stays unconfirmed");
                var next=Post(t+600,"Update: reset will land within the next 45 minutes.");
                check(desk.Accept(new[]{Feed(t+620,next,plan,hint)},t+620,false).Count==1 &&
                    desk.Forecast.To==t+3300,"time revision overrides previous deadline");
                desk.Order(t+3301);
                check(desk.Forecast==null||!desk.Forecast.Active,"missed deadline must not roll forward");
            }
            foreach(string line in new[]{"No reset tonight.","We're cancelling the Codex reset.","Just kidding about the reset button.",
                "Not a global reset, only a banked reset card.","Reset landed.","All Codex limits have been reset."})
            using(var desk=new ResetDesk(null,true,t))
            {
                desk.Accept(new[]{Feed(t,hint)},t,false);
                var follow=Post(t+30,line);
                var batch=desk.Accept(new[]{Feed(t+60,follow,hint)},t+60,false);
                check(desk.Forecast==null && batch.Count==1 && !batch[0].Pending &&
                    desk.Accept(new[]{Feed(t+70,follow,hint)},t+70,false).Count==0,"resolve once: "+line);
            }
            using(var desk=new ResetDesk(null,true,t))
            {
                var fresh=Feed(t,hint);
                desk.Accept(new[]{fresh},t,false);
                var delayed=Feed(t+60,Post(t+50,"Reset landed."));delayed.Stale=true;
                desk.Accept(new[]{delayed},t+60,false);
                check(desk.Forecast!=null&&desk.Forecast.Cached,"never resolve from a stale mirror");
                var noise=Feed(t+100,Post(t+80,"ChatGPT reset landed."),Post(t+90,"We just reset the database."),hint);
                desk.Accept(new[]{noise},t+100,false);
                check(desk.Forecast!=null&&desk.Forecast.Active,"different service and technical reset do not retire Codex");
            }
            check(NewsRules.Deadline("Reset lands by 8pm PST.",At("2026-12-11T21:00:18Z"))==At("2026-12-12T04:00:00Z") &&
                NewsRules.Deadline("Global reset tomorrow around 4pm PST.",At("2026-12-01T06:13:09Z"))==At("2026-12-02T00:00:00Z"),
                "actual December phrasings, including around and a local day rollover");
            check(NewsRules.Deadline("Today at 1:30am PT",At("2026-11-01T07:12:00Z"))==0 &&
                NewsRules.Deadline("Tomorrow at 2:30am PT",At("2027-03-13T21:00:00Z"))==0 &&
                NewsRules.Deadline("Tonight at 8pm",t)==0 && NewsRules.Deadline("By 1pm PT",t)==0,
                "DST folds, DST gaps, zone-free and past clocks are not moved to tomorrow");
            using(var desk=new ResetDesk(null,true,t))
            {
                desk.Accept(new[]{Feed(t,hint)},t,false);
                var reply=Post(t+160,"Actually, by 8pm PT.", "other",Start);
                var alerts=desk.Accept(new[]{Feed(t+300,reply)},t+300,false);
                check(alerts.Count==1&&desk.Forecast.To==At("2026-12-25T04:00:00Z")&&desk.Forecast.First.At==Start,
                    "time-only reply linked to the existing hint supersedes historical timing");
                desk.Accept(new[]{Feed(t+600,Post(t+450,"At 10pm PT.","other",Start-50))},t+600,false);
                check(desk.Forecast.To==At("2026-12-25T04:00:00Z"),"unrelated short reply ignored");
                desk.Accept(new[]{Feed(t+900,Post(t+710,"Postponed, no ETA.","other",t+160))},t+900,false);
                check(desk.Forecast==null,"temporary withdrawal on linked delay");
            }
            string file=Path.Combine(Path.GetTempPath(),"forecast-"+Guid.NewGuid().ToString("N")+".json");
            long planAt=t+1800,seenAt=Start+27*3600;
            var announced=Post(planAt,"Global reset landing tomorrow.","signal");
            try
            {
                using(var desk=new ResetDesk(file,true,t))
                {
                    desk.Accept(new[]{Feed(t,hint)},t,false);
                    desk.Accept(new[]{Read(planAt,new[]{announced,hint},new[]{Observed(planAt,seenAt)})},planAt,false);
                    check(desk.Forecast!=null&&desk.Forecast.PlanCount==4,"future observation never leaks into an earlier forecast");
                    desk.Accept(new[]{Read(seenAt,new[]{announced,hint},new[]{Observed(planAt,seenAt,"credits")})},seenAt,false);
                    check(desk.Forecast!=null,"credits metadata is not a verified global observation");
                    var result=Read(seenAt,new[]{announced,hint},new[]{Observed(planAt,seenAt),Observed(planAt+50,seenAt+1)});
                    var landed=desk.Accept(new[]{result},seenAt+2,false);
                    check(desk.Forecast==null&&landed.Count==1&&landed[0].Kind=="report"&&
                        desk.Accept(new[]{result},seenAt+3,false).Count==0,"one observed event retires the prediction once, including same post ID");
                }
                long later=seenAt+20*86400;
                using(var again=new ResetDesk(file,true,later))
                {
                    again.Accept(new[]{Feed(later,Post(later,"Reset button?"))},later,false);
                    var n=again.Forecast;
                    check(n!=null&&n.HintCount==3&&n.PlanCount==5&&n.TypicalHint==27*3600&&n.TypicalPlan>16*3600&&n.TypicalPlan<17*3600,
                        "matched public record survives cache expiry and updates only the next event");
                }
            }
            finally{if(File.Exists(file))File.Delete(file);}
            foreach(string line in new[]{"Who says it won't reset in a while?", "Good service includes the occasional reset",
                "It has been a while without resets. Maybe it's time.", "Should we reset Codex usage again?"})
            using(var desk=new ResetDesk(null,true,t))
            {
                var alerts=desk.Accept(new[]{Feed(t,Post(t,line))},t,false);
                check(alerts.Count==1 && desk.Forecast!=null && desk.Forecast.Focus.Kind=="hint","recognize earlier teasing style: "+line);
            }
            using(var desk=new ResetDesk(null,true,t))
            {
                var early=Post(t,"Fun fact: the resets hit harder. Reset lands by 8pm PST.");
                desk.Accept(new[]{Feed(t,hint,early)},t,false);
                check(desk.Forecast.Explicit&&desk.Forecast.To==At("2026-12-25T04:00:00Z"),"read through an unrelated sentence to a time commitment");
                var anew=Post(t+1800,"All done. Tomorrow, we reset again by EOD.");
                desk.Accept(new[]{Feed(t+2000,anew,early,hint)},t+2000,false);
                check(desk.Forecast.First.At==t+1800&&desk.Forecast.Focus.At==t+1800&&desk.Forecast.To>t+12*3600,
                    "completion and new promise can coexist in the same post");
            }
            using(var desk=new ResetDesk(null,true,t))
            {
                desk.Accept(new[]{Feed(t,Post(t,"Reset lands soon. Pressed the reset button just now."))},t,false);
                check(desk.Forecast==null,"already pressed is not a fresh hint");
            }
            // A tracker may reuse the announcement URL for the later completed event.
            using(var desk=new ResetDesk(null,true,t))
            {
                var main=Feed(t,hint);
                desk.Accept(new[]{main},t,false);
                string tracker=new JavaScriptSerializer().Serialize(new{source="https://reset-tracker.com",checkedAt=Stamp(t+300),
                    events=new[]{new{provider="codex",type="reset",source=Origin+Id(Start),summary="Public reset announcement.",
                        announcedAt=Stamp(Start),completedAt=Stamp(t+125)}}});
                var done=NewsRead.Parse(ResetFeed.Create(t).Single(x=>x.Key=="track"),tracker,t+300);
                var alerts=desk.Accept(new[]{done},t+300,false);
                check(desk.Forecast==null&&alerts.Count==1&&alerts[0].Kind=="report","a completed tracker record takes precedence even when the URL is unchanged");
            }
            using(var desk=new ResetDesk(null,true,t))
            {
                var late=Feed(t,hint);late.Stale=true;
                desk.Accept(new[]{late},t,false);
                check(desk.Forecast==null,"stale-only hint never starts prediction");
                desk.Accept(new[]{Feed(t,hint)},t,false);
                var follow=Feed(t+1,Post(t+1,"No reset tonight."));
                follow.Stale=true;desk.Accept(new[]{follow},t+1,false);
                check(desk.Forecast!=null,"stale-only denial cannot cancel");
                desk.Accept(new[]{Feed(t+20,Post(t+18,"Claude reset landed."),hint)},t+20,false);
                check(desk.Forecast!=null,"Claude-related Tibo comment is not a Codex completion");
                desk.Enable(false);
                check(desk.Forecast==null&&!desk.Due(t+301,false),"disabling reminders also hides the estimate");
            }
            using(var desk=new ResetDesk(null,true,t))
            {
                var stamp=Stamp(t);
                var json=new JavaScriptSerializer().Serialize(new{version=1,profile=new{handle="thsottiaux"},stale=false,
                    fetched_at=stamp,tweets=new[]{new{url=Origin+Id(t),id=Id(t),at=stamp,text="I demand a reset",kind="signal",
                        is_reply=true,replying_to="theo",tease_classification=new{teasing=true}}}});
                var unrelated=NewsRead.Parse(ResetFeed.Create(t).Single(x=>x.Key=="tibo"),json,t);
                desk.Accept(new[]{unrelated},t,false);
                check(desk.Forecast==null,"asking another vendor for a reset is not an offer");
            }
            using(var desk=new ResetDesk(null,true,t))
            {
                var before=Post(t,"Codex reset today by 8pm PT.");
                var moved=Post(t+90,"Reset has been postponed until tomorrow.");
                desk.Accept(new[]{Feed(t,before)},t,false);
                var next=desk.Accept(new[]{Feed(t+120,moved,before)},t+120,false);
                check(desk.Forecast!=null&&next.Count==1&&desk.Forecast.Focus.At==t+90&&desk.Forecast.DayBound&&
                    desk.Forecast.From>=At("2026-12-25T08:00:00Z"),"a new day supersedes an obsolete exact hour");
                var old=desk.Forecast.From;
                desk.Order(t+5000);
                check(old==desk.Forecast.From,"date-bound estimate remains anchored across updates");
            }
            using(var desk=new ResetDesk(null,true,t))
            {
                desk.Accept(new[]{Feed(t,hint)},t,false);
                var rumor=Post(t+100,"Maybe another reset tonight?");
                desk.Accept(new[]{Feed(t+110,rumor,hint)},t+110,false);
                check(desk.Forecast.DayBound&&desk.Forecast.Focus.Kind=="hint"&&desk.Forecast.To<=At("2026-12-25T08:00:00Z"),
                    "evening hint narrows the range without claiming a scheduled event");
                var mixed=Post(t+200,"We will reset by 5pm PT or by 10pm ET.");
                desk.Accept(new[]{Feed(t+210,mixed,rumor,hint)},t+210,false);
                check(!desk.Forecast.Explicit,"two alternate clocks cannot be displayed as one commitment");
            }
            string legacy=Path.Combine(Path.GetTempPath(),"forecast-v6-"+Guid.NewGuid().ToString("N")+".json");
            try
            {
                var previous=Feed(t,hint).Stories.Single();
                var known=new System.Collections.Generic.Dictionary<string,long>();
                known[previous.Id]=t-1000;
                File.WriteAllText(legacy,new JavaScriptSerializer().Serialize(new {
                    Format=1,Unread=false,History=new[]{new{Product="Codex",Kind="hint",Note="reset button",
                    Link=previous.Link,Feed="tibo",At=Start,Until=0,Current=true}},Notified=known}));
                using(var upgraded=new ResetDesk(legacy,true,t))
                {
                    check(upgraded.Forecast!=null && upgraded.Forecast.Cached&&!upgraded.Unread,"existing v6 hint immediately available as cache");
                    check(upgraded.Accept(new[]{Feed(t,hint)},t,false).Count==0&&!upgraded.Forecast.Cached&&!upgraded.Unread,
                        "v6 notification IDs survive migration without replaying the alert");
                    upgraded.Order(Start+25*3600);
                    check(upgraded.Forecast!=null&&upgraded.Forecast.Active,"forecast outlives the 24-hour alert TTL");
                    upgraded.Order(At("2026-12-25T08:30:00Z"));
                    check(upgraded.Forecast!=null&&!upgraded.Forecast.Active,"exact boundary expires and stops the orb");
                    upgraded.Order(At("2026-12-25T20:30:00Z"));
                    check(upgraded.Forecast==null,"expired pinned card retires after twelve hours");
                }
                using(var passive=new ResetDesk(legacy,false,t))
                    check(passive.Forecast==null&&!passive.Due(t+100000,true),"passive or disabled launch is quiet");
            }
            finally{if(File.Exists(legacy))File.Delete(legacy);}
            using(var desk=new ResetDesk(null,true,t))
            {
                var predictions=desk.Accept(new[]{Feed(t,hint)},t,false);
                check(predictions.Single().Outlook!=null&&predictions[0].Outlook.Range.Length>20,"alert receives the same local range as the panel");
                var other=Feed(t+100,Post(t+80,"There is no reset button in this game."));
                desk.Accept(new[]{other},t+100,false);
                check(desk.Forecast!=null&&desk.Forecast.First.At==Start,"a game UI reset button does not cancel the Codex event");
            }
            using(var desk=new ResetDesk(null,true,t))
            {
                desk.Accept(new[]{Feed(t,hint)},t,false);
                var revised=Post(t+30,"We'll reset Codex in 30 minutes.");
                desk.Accept(new[]{Feed(t+50,revised,hint)},t+50,false);
                var echo=Post(t+60,"Who is ready for a reset?");
                desk.Accept(new[]{Feed(t+85,echo,revised,hint)},t+85,false);
                check(desk.Forecast!=null&&desk.Forecast.To==t+1830&&desk.Forecast.Last.At==t+60&&desk.Forecast.Focus.At==t+30,
                    "later ambiguous reactions cannot displace the dated source");
                desk.Accept(new[]{Feed(t+3600,Post(t+3500,"I pressed the reset button."),revised,hint)},t+3600,false);
                check(desk.Forecast==null,"later confirmation closes expired card as well");
            }
            using(var desk=new ResetDesk(null,true,t))
            {
                var thread=Post(t,"Should we reset Codex today?");
                var joke=Post(t+100,"Just kidding, not happening.","other",t);
                desk.Accept(new[]{Feed(t+200,joke,thread)},t+200,false);
                var wrong=Post(t+600,"By 9pm PT","other",t);
                var unrelated=desk.Accept(new[]{Feed(t+720,wrong,joke,thread)},t+720,false);
                check(desk.Forecast==null&&unrelated.Count==0,"time-only replies cannot reopen a cancelled thread");
            }
        }
    }
}
