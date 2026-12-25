using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using Obj=System.Collections.Generic.Dictionary<string,object>;

namespace AgentQuota
{
    internal static class TeamChecks
    {
        static readonly TimeZoneInfo UTC=TimeZoneInfo.Utc;
        static long At(int day,int hour,int minute=0)
        {
            // Synthetic UTC calendar. The 24th is Thursday, the 28th is Monday.
            return new DateTimeOffset(2034,8,day,hour,minute,0,TimeSpan.Zero).ToUnixTimeSeconds();
        }
        static DesktopPage Fixture(string age="just now")
        {
            var p=new DesktopPage{Status="usage"};
            p.Lines.AddRange(new[]{"Your usage limits Team","Current session","Resets at 8:45 AM","23% used",
                "Weekly limits","All models","Resets Mon 5:45 AM","61% used",
                "Fable","Resets Mon 5:45 AM","87% used","Usage we’re covering for you",
                "24-hour limit","Resets at 9:55 AM","73% used","Limit resets","Reset for free","Last updated: "+age});
            return p;
        }
        static long? Parse(string when,long now,bool session)
        {
            bool relative;return TeamUsage.ResetAt(when,now,session,UTC,out relative);
        }
        internal static void Test(Action<bool,string> check)
        {
            long t=At(24,6,30);
            var input=Fixture("3 minutes ago");
            var page=TeamUsage.Parse(input.Lines.ToArray(),t,UTC);
            check(page!=null && page.Items.Count==3 && page.Seen==t-180,"Team view with age and separate covered credits");
            check(page.Items[0].Used(t)=="23%"&&page.Items[0].Remaining(t)=="77%"&&page.Items[0].Reset==At(24,8,45),"session to used, left and local deadline");
            check(page.Items[1].Label==TeamUsage.Week && page.Items[1].Reset==At(28,5,45) && page.Items[1].Left==39,"weekly all models to next Monday");
            check(page.Items[2].Label==TeamUsage.Fable && page.Items[2].Left==13 && page.Items[2].Reset==At(28,5,45),"independent Fable weekly");
            check(page.Items[0].Used(At(24,8,45))=="—" && page.Items[0].Countdown(At(24,8,45))=="待确认","no invented refill at reset");
            check(Parse("Resets at 12:12 AM",At(24,23,22),true)==At(25,0,12),"midnight session rollover");
            check(Parse("Resets at 12:02 PM",At(24,10),true)==At(24,12,2),"noon");
            check(Parse("Resets at 23:20",At(24,19),true)==At(24,23,20),"24 hour clock");
            check(Parse("Resets at 1:15 PM",t,true)==null,"reject implausible session deadline");
            check(Parse("Resets Fri 12:10 AM",At(24,23),false)==At(25,0,10),"weekday crossing midnight");
            check(Parse("Resets on Monday at 5:45 AM",t,false)==At(28,5,45),"full weekday");
            check(Parse("Resets Mon 5:45 AM",At(21,8),false)==At(28,5,45),"same weekday next week");
            check(Parse("Resets in 4 hr 3 min",t,true)==t+14580 && Parse("Resets in 1 day 1 hour",t,false)==t+90000,"relative duration labels");
            check(Parse("Resets in 9 days",t,false)==null && Parse("Resets at 13:82 PM",t,true)==null && Parse("No usage yet",t,true)==null,"bad or missing times stay blank");
            check(Parse("于周一 05:45 重置",t,false)==At(28,5,45) && Parse("2 小时 3 分钟后重置",t,true)==t+7380,"Chinese times");
            var zone=TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
            bool approx;
            long spring=new DateTimeOffset(2026,3,8,5,1,0,TimeSpan.Zero).ToUnixTimeSeconds();
            long autumn=new DateTimeOffset(2026,11,1,4,1,0,TimeSpan.Zero).ToUnixTimeSeconds();
            check(!TeamUsage.ResetAt("Resets at 2:30 AM",spring,true,zone,out approx).HasValue &&
                !TeamUsage.ResetAt("Resets at 1:30 AM",autumn,true,zone,out approx).HasValue,"DST gap and duplicate local time rejected");
            check(TeamUsage.ResetAt("Resets at 3:30 AM",spring,true,zone,out approx)==spring+8940,"DST offset taken at deadline");
            check(TeamUsage.PageAge("Last updated: 1 hour ago")==3600 && TeamUsage.PageAge("Last updated: just now")==0 &&
                TeamUsage.PageAge("上次更新：2 分钟前")==120,"page age, no clock substitution");
            var stale=TeamUsage.Parse(Fixture("15 minutes ago").Lines.ToArray(),t,UTC);
            check(stale.Stale(t) && stale.Seen==t-900,"old page marked stale");
            var unknown=TeamUsage.Parse(Fixture("unknown").Lines.ToArray(),t,UTC);
            check(unknown.Stale(t) && unknown.Failed,"unknown page age flagged");
            var nonTeam=Fixture();nonTeam.Lines[0]="Your usage limits Max";
            var personal=TeamUsage.Parse(nonTeam.Lines.ToArray(),t,UTC);
            check(personal!=null && personal.Items[0].Left==77 && personal.Items[1].Left==39,"Max reads both windows from the desktop Usage page");
            var blank=Fixture();blank.Lines.RemoveAt(2);blank.Lines[2]="0% used";
            var noReset=TeamUsage.Parse(blank.Lines.ToArray(),t,UTC);
            check(noReset.Items[0].Left==100 && !noReset.Items[0].Reset.HasValue,"zero usage can have no running session");
            var skip=Fixture();skip.Lines[3]="101% used";
            check(TeamUsage.Parse(skip.Lines.ToArray(),t,UTC)==null,"reject invalid percentage");
            var partial=Fixture();partial.Lines.RemoveRange(1,3);
            check(TeamUsage.Parse(partial.Lines.ToArray(),t,UTC).Items.Count==2,"weekly-only plan");
            var empty=Fixture();empty.Lines.RemoveRange(1,11);
            check(TeamUsage.Parse(empty.Lines.ToArray(),t,UTC)==null,"never parse non-quota credits");
            var id1=Guid.NewGuid().ToString("D");var id2=Guid.NewGuid().ToString("D");
            var acct=Guid.NewGuid().ToString("D");
            var cfg=new Obj{{"lastActiveOrgUuid",id1},{"lastKnownAccountUuid",acct}};
            var a=ActiveProfile.FromSettings(cfg,"");cfg["lastActiveOrgUuid"]=id2;
            var b=ActiveProfile.FromSettings(cfg,"");cfg["lastKnownAccountUuid"]=Guid.NewGuid().ToString("D");
            var c=ActiveProfile.FromSettings(cfg,"");
            check(a.Scope!=b.Scope && b.Scope!=c.Scope && !a.Scope.Contains(acct),"scope includes account and active organization");
            cfg.Remove("lastKnownAccountUuid");
            check(ActiveProfile.FromSettings(cfg,"")==null,"missing active account rejected");
            var hist=new Obj{{"version",2},{"samples",new object[]{
                new Obj{{"org",id1},{"t",t*1000},{"u",new Obj{{"fh",31},{"sd",62}}}},
                new Obj{{"org",id2},{"t",(t+1)*1000},{"u",new Obj{{"fh",91},{"sd",98}}}},
                new Obj{{"org",id1},{"t",(t-200)*1000},{"u",new Obj{{"fh",12},{"sd",24}}}},
                new Obj{{"org",id1},{"t",(t+86400)*1000},{"u",new Obj{{"fh",99}}}}}}};
            var h=ActiveProfile.FromHistory(hist,id1,t);
            check(h.Items.Count==2 && h.Items[0].Left==69 && h.Items[1].Left==38 && h.Items[1].Reset==null,"unsorted history, same workspace, no invented times");
            check(ActiveProfile.FromHistory(hist,acct,t)==null,"no fallback to another org");
            check(ActiveProfile.FromHistory(hist,id1,t+20000).Items.Count==1,"old unanchored session suppressed");
            hist["version"]=4;
            check(ActiveProfile.FromHistory(hist,id1,t)==null,"unknown history format fails closed");
            var retained=DesktopReader.Last(page,t);
            check(retained.Items.Count==3 && retained.Items[0].Left==77 && retained.Items[2].Left==13,"desktop-only preserves entire last page, no partial history overwrite");
            check(DesktopReader.Last(page,t+8*86400).Items.Count==0,"discard snapshots older than one week");
            check(!DesktopReader.Last(noReset,t+18001).Items[0].Left.HasValue,"unanchored session cannot live forever");
            check(DesktopPage.SafePair("Refresh","Last updated: 5 minutes ago") && DesktopPage.SafePair("刷新","上次更新：5 分钟前"),"explicit refresh plus exact timestamp");
            check(!DesktopPage.SafePair("Reset for free","Last updated: just now") &&
                !DesktopPage.SafePair("Full reset","Last updated: just now") &&
                !DesktopPage.SafePair("Refresh","Fable reset") && !DesktopPage.SafePair("Refresh now","Last updated: just now"),
                "reset verbs and unrelated refresh controls rejected");
            check(!DesktopReader.Due(false,t,0,600,true) && !DesktopReader.Due(true,t,0,600,false) &&
                !DesktopReader.Due(true,t,0,null,true),"no optional refresh by default, off-page, or missing timestamp");
            check(!DesktopReader.Due(true,t,0,299,true) && !DesktopReader.Due(true,t,t-299,360,true) &&
                DesktopReader.Due(true,t,t-300,300,true),"five-minute age and retry threshold");
            check(!DesktopPage.OfficialPath(@"C:\Temp\Claude.exe") && !DesktopPage.OfficialPath(@"C:\Windows\notepad.exe"),"reject impostor processes");
            h.Seen=t-600;
            var reader=new DesktopReader(null);
            var original=reader.Resolve(a.Scope,Fixture(),t,UTC);
            var unchanged=reader.Resolve(a.Scope,Fixture(),t+800,UTC);
            check(unchanged.Seen==original.Seen && unchanged.Stale(t+800),"reading a frozen page never rejuvenates it");
            reader.Resolve(a.Scope,Fixture("14 minutes ago"),t+840,UTC);
            var refreshed=reader.Resolve(a.Scope,Fixture(),t+900,UTC);
            check(refreshed.Seen==t+900,"a new provider update resets age");
            var closed=reader.Resolve(a.Scope,new DesktopPage(),t+950,UTC);
            check(closed.Items.Count==3 && closed.Seen==t+900 && closed.Source.Contains("上次"),"retains anchored deadlines on leaving Settings");
            check(reader.Resolve(b.Scope,new DesktopPage(),t+951,UTC).Items.Count==0,"workspace switch never inherits snapshot");
            var swap=new DesktopReader(null);
            var before=swap.Resolve(a.Scope,Fixture(),t,UTC);
            var after=swap.Resolve(a.Scope,nonTeam,t+3,UTC);
            var inactive=swap.Resolve(a.Scope,new DesktopPage(),t+4,UTC);
            check(before.Plan=="Team" && after.Plan=="Max" && inactive.Plan=="Max" && inactive.Items[0].Left==77,"switching plan and leaving Usage preserves the new plan, not the old badge");
            var free=Fixture();free.Lines[0]="Your usage limits Free";
            var limited=swap.Resolve(a.Scope,free,t+7,UTC);
            check(limited.Plan=="Free"&&limited.Items.Count==0&&swap.Resolve(a.Scope,new DesktopPage(),t+8,UTC).Items.Count==0,"Free clears paid limits without inventing a percentage");
            foreach(string p in new[]{"Pro","Max","Max 5x","Max 20×","Max (5x)","Max (20x)","Ultra","Team","Enterprise"})
            {
                string expected=p.StartsWith("Max")?"Max":p;
                var observed=new DesktopPage();
                observed.Collect(new[]{"Settings","irrelevant","Plan usage limits "+p}.Concat(Fixture().Lines.Skip(1)));
                var observedPage=TeamUsage.Parse(observed.Lines.ToArray(),t,UTC);
                check(observed.Status=="usage"&&observedPage!=null&&observedPage.Plan==expected&&observedPage.Items.Count==3,p+" presentation through desktop label filter");
                observed.Collect(new[]{"你的用量限额",p,"每周限额","全部模型","周一 上午5:45 重置","已用 61%","上次更新：刚刚"});
                observedPage=TeamUsage.Parse(observed.Lines.ToArray(),t,UTC);
                check(observedPage!=null&&observedPage.Plan==expected&&observedPage.Items.Count==1&&observedPage.Items[0].Left==39 &&
                    observedPage.Items[0].Reset==At(28,5,45),p+" Chinese split label and weekly-only display");
            }
            var heading=new DesktopPage();
            heading.Collect(new[]{"Plan usage limits · Pro plan","Current session","23% used","Last updated: just now"});
            check(TeamUsage.PlanOf(heading.Lines)=="Pro","supported display punctuation and plan suffixes");
            heading.Collect(new[]{"Plan usage limits Pro Plus","Current session","23% used","Last updated: just now"});
            check(heading.Status=="other-plan" && heading.Lines.Count==0,"never match an unknown plan by partial name");
            var unknownPage=new DesktopPage();
            unknownPage.Collect(new[]{"Plan usage limits","Private experimental plan","Team","Current session","52% used"});
            check(unknownPage.Lines.Count==0&&unknownPage.Status=="other-plan","unknown plan cannot adopt an unrelated Team label");
            unknownPage.Collect(new[]{"Your usage limits Team","Current session","12% used","Plan usage limits Pro","Weekly limits","All models","15% used"});
            check(unknownPage.Status=="format"&&unknownPage.Lines.Count==0,"never merge conflicting plans");
            unknownPage.Collect(new[]{"Plan usage limits Enterprise","Spend limit","$30 / $50","64% used","Last updated: just now"});
            var spend=swap.Resolve(a.Scope,unknownPage,t+20,UTC);
            check(spend.Plan=="Enterprise"&&spend.Items.Count==0,"Enterprise spend is not percent of a session");
            var path=Path.Combine(Path.GetTempPath(),"agent-quota-fixture-"+Guid.NewGuid().ToString("N")+".dat");
            try
            {
                if(TeamCache.Save(path,a.Scope,page))
                {
                    var restored=TeamCache.Load(path,a.Scope,t+30);
                    check(restored!=null && restored.Items[2].Left==13 && restored.Seen==t-180,"DPAPI restart and recovery");
                    check(TeamCache.Load(path,b.Scope,t)==null && TeamCache.Load(path,a.Scope,t+8*86400)==null,"other workspace or expired cache rejected");
                    check(!Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains("windows"),"no cleartext snapshot");
                    check(TeamCache.Save(path,a.Scope,refreshed) && TeamCache.Load(path,a.Scope,t+901).Seen==t+900,"atomic replacement of one saved reading");
                    var persist=new DesktopReader(path);
                    persist.Resolve(a.Scope,nonTeam,t+1000,UTC);
                    check(TeamCache.Load(path,a.Scope,t+1001).Plan=="Max","protected cache records explicit plan on switch");
                    persist.Resolve(a.Scope,free,t+1200,UTC);
                    check(TeamCache.Load(path,a.Scope,t+1201)==null,"detected Free cannot revive a paid reading on restart");
                    File.WriteAllText(path,"invalid test data");
                    check(TeamCache.Load(path,a.Scope,t)==null,"corrupt cache ignored");
                }
                else Console.WriteLine("SKIP: DPAPI unavailable in this session, use current-user live checks.");
            }
            finally {if(File.Exists(path))File.Delete(path);}
        }
    }
}
