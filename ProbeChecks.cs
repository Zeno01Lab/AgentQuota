using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Obj=System.Collections.Generic.Dictionary<string,object>;

namespace AgentQuota
{
    // No real account, external program, network, or user preferences in these checks.
    internal static class ProbeChecks
    {
        static Obj Frame(Obj limits)
        {
            return new Obj{{"type","control_response"},{"response",new Obj{
                {"request_id","widget-usage"},{"subtype","success"},
                {"response",new Obj{{"subscription_type","team"},{"rate_limits_available",true},{"rate_limits",limits}}}}}};
        }
        static Obj Row(string kind,object pc,object reset,string model=null)
        {
            return new Obj{{"kind",kind},{"percent",pc},{"resets_at",reset},
                {"scope",new Obj{{"model",new Obj{{"display_name",model}}}}}};
        }
        static Obj Modern(params Obj[] rows){return Frame(new Obj{{"limits",rows}});}
        static void Parsing(Action<bool,string> check,long t)
        {
            // Fixed synthetic fixtures with a non-whole-hour offset and matching UTC data.
            var five=Row("session",22,"2034-08-24T10:45:00.000000+05:30");
            var week=Row("weekly_all",67,"2034-08-27T06:45:00Z");
            var fable=Row("weekly_scoped",81,"2034-08-27T06:45:00+00:00","Fable");
            var other=Row("weekly_scoped",47,t+86400,"unexpected import");
            var promo=Row("extra_usage",15,t+50);
            var modern=Modern(other,fable,week,promo,five);
            var s=TeamProbe.Decode(modern,t);
            check(!s.Failed&&s.Source==TeamProbe.Source&&s.Seen==t&&s.Items.Count==3,"Team query keeps only verified window types");
            check(s.Items[0].Label==TeamUsage.Session&&s.Items[0].Left==78&&s.Items[0].Reset==t+8100,"session percent, offset and microseconds");
            check(s.Items[1].Label==TeamUsage.Week&&s.Items[1].Left==33&&s.Items[1].Reset==t+272700,"weekly all, UTC reset and sorting");
            check(s.Items[2].Label==TeamUsage.Fable&&s.Items[2].Left==19&&s.Items[2].Reset==s.Items[1].Reset,"Fable is distinct");
            check(s.Items[0].Remaining(t+8100)=="—"&&!s.Items[2].Expired(t+8100),"expiration hides only that window");
            var sc=TeamProbe.Decode(Modern(five,Row("weekly_scoped",3,t+1200,"Claude Sonnet"),Row("weekly_scoped",85,t+1200,"Opus")),t);
            check(sc.Items.Count==3&&sc.Items[1].Label==TeamUsage.Sonnet&&sc.Items[2].Label==TeamUsage.Opus,"known scoped variations");
            var old=new Obj{{"five_hour",new Obj{{"utilization",16.5},{"resets_at",t+900}}},
                {"seven_day",new Obj{{"utilization",55},{"resets_at",t+5000}}},
                {"seven_day_opus",new Obj{{"utilization",3},{"resets_at",t+5700}}}};
            var legacy=TeamProbe.Decode(Frame(old),t);
            check(legacy.Items.Count==3&&legacy.Items[0].Left==83.5&&legacy.Items[2].Label==TeamUsage.Opus,"legacy utilization and epoch fields");
            old["limits"]=new[]{five,week};
            check(TeamProbe.Decode(Frame(old),t).Items.Count==2&&TeamProbe.Decode(Frame(old),t).Items[0].Left==78,"modern response takes priority without mixing sources");
            check(TeamProbe.Decode(Modern(five,five),t).Failed,"duplicate window fails closed");
            check(TeamProbe.Decode(Modern(fable,other,promo),t).Failed,"scoped-only response cannot masquerade as main quota");
            check(TeamProbe.Decode(Modern(Row("session",0,null)),t).Items[0].Left==100,"explicit zero usage allowed without guessing reset");
            check(TeamProbe.Decode(Modern(Row("session",100,t+132)),t).Items[0].Left==0,"100 percent used is zero remaining");
            check(TeamProbe.Decode(Modern(Row("session",92,t-100)),t).Items[0].Expired(t),"expired quota remains unconfirmed");
            foreach(var value in new object[]{"16",null,-1,101,double.NaN,double.PositiveInfinity,true})
                check(TeamProbe.Decode(Modern(Row("session",value,t+20)),t).Failed,"reject invalid percentage "+(value??"null"));
            foreach(var value in new object[]{"2034-08-24T05:15:00","yesterday",t+604800,t*1000,0})
                check(TeamProbe.Decode(Modern(Row("session",33,value)),t).Failed,"reject impossible or unzoned reset");
            check(TeamProbe.Decode(Frame(null),t).Failed,"null rate_limits is a failure, never zero");
            var answer=Data.Child(modern,"response");var root=Data.Child(answer,"response");
            root["rate_limits_available"]=false;
            check(TeamProbe.Decode(modern,t).Failed,"unavailable limits cannot display numbers");
            root["rate_limits_available"]=true;root["subscription_type"]="pro";
            var pro=TeamProbe.Decode(modern,t);
            check(!pro.Failed&&pro.Items[0].Left==78,"Pro background response exposes the real session limit");
            check(pro.Plan=="Pro" && TeamProbe.DecodeFor(modern,t,"Team").Failed,"response must agree with verified subscription");
            foreach(var plan in new[]{"Pro","Max","Ultra","Enterprise","Team"})
            {
                var reply=Modern(week);
                Data.Child(Data.Child(reply,"response"),"response")["subscription_type"]=plan.ToLowerInvariant();
                var only=TeamProbe.DecodeFor(reply,t,plan);
                check(only.Plan==plan && only.Items.Count==1 && only.Items[0].Label==TeamUsage.Week && only.Items[0].Left==33,
                    plan+" weekly window is independently usable");
            }
            var plain=Frame(new Obj{{"five_hour",new Obj{{"used_percentage",19},{"resets_at",t+5}}}});
            check(TeamProbe.DecodeFor(plain,t,"Team").Items[0].Left==81,"alternate used_percentage response");
            var spendOnly=Frame(new Obj{{"spend_limit",new Obj{{"used_usd",21},{"limit_usd",95}}}});
            Data.Child(Data.Child(spendOnly,"response"),"response")["subscription_type"]="enterprise";
            check(TeamProbe.DecodeFor(spendOnly,t,"Enterprise").Items.Count==0,"organization spend never becomes a window");
            check(TeamProbe.DecodeFor(spendOnly,t,"Pro").Plan=="","enterprise spend metadata from another plan is discarded");
            using(var enterprise=new TeamChannel())
            {
                enterprise.Bind(true,"cli/fixture","Enterprise");
                var op=enterprise.Begin(t,false);
                var view=TeamProbe.DecodeFor(spendOnly,t,"Enterprise");
                enterprise.Complete(op,view,t+1);
                var idle=Snapshot.Info("","",true);
                var shown=enterprise.Choose(idle,t+1);
                check(shown.Plan=="Enterprise"&&shown.Items.Count==0&&shown.Source.Contains("支出"),
                    "verified standalone Enterprise without windows gets a spend hint, not a prompt to turn on sync again");
                var desktop=new Snapshot{Plan="Enterprise",Seen=t+5,Items={new Limit{Left=69}}};
                check(enterprise.Choose(desktop,t+6)==desktop,"valid desktop quota wins over empty background data");
                enterprise.Bind(true,"cli/other","Enterprise");
                check(enterprise.Choose(idle,t+2)==idle,"organization change clears Enterprise status");
            }
            root["subscription_type"]="free";
            check(TeamProbe.Decode(modern,t).Failed,"Free cannot inherit valid-looking paid limits");
            root["subscription_type"]="unknown";
            check(TeamProbe.Decode(modern,t).Failed,"unknown plan is not displayed");
            answer["subtype"]="error";answer["error"]="private diagnostic";
            check(!TeamProbe.Decode(modern,t).Message.Contains("private"),"provider errors are not echoed");
            answer["request_id"]="different";
            check(TeamProbe.Decode(modern,t)==null,"other request ID ignored");
            check(TeamProbe.Decode(new Obj{{"type","system"}},t)==null,"non-response events ignored");
            var request=Data.Parse(TeamProbe.Request);
            check(request.Count==3&&Object.Equals(request["type"],"control_request")&&
                Object.Equals(Data.Get(Data.Child(request,"request"),"subtype"),"get_usage")&&
                Object.Equals(Data.Get(Data.Child(request,"request"),"skip_behaviors"),true),"only usage control frame, no model input");
            check(new[]{"--safe-mode","--restricted","--strict-mcp-config","--tools \"\"","--no-session-persistence","--no-chrome"}.All(switchName=>
                TeamProbe.Args.Contains(switchName)),"isolated CLI invocation");
        }
        static void Identity(Action<bool,string> check)
        {
            string org=Guid.NewGuid().ToString("D"),user=Guid.NewGuid().ToString("D"),other=Guid.NewGuid().ToString("D");
            var profile=ActiveProfile.FromSettings(new Obj{{"lastKnownAccountUuid",user},{"lastActiveOrgUuid",org}},"");
            Func<string,string,string> read=(a,b)=>{
                var str="{\"other\":{\"nested\":[1,2]},\"oauthAccount\":{\"accountUuid\":\""+a+"\",\"organizationUuid\":\""+b+"\",\"irrelevant\":\"n\"}}";
                using(var ms=new MemoryStream(Encoding.UTF8.GetBytes(str)))return CliIdentity.ScopeFrom(ms);
            };
            check(read(user,org)==profile.Scope,"CLI metadata matches exact desktop pair");
            check(read(other,org)!=profile.Scope,"same org, different user");
            check(read(user,other)!=profile.Scope,"same user, different org");
            check(read(user,"malformed")==null,"invalid organization ID");
            var status=new Obj{{"loggedIn",true},{"authMethod","claude.ai"},{"apiProvider","firstParty"},
                {"subscriptionType","team"},{"orgId",org}};
            check(TeamProbe.AcceptLogin(status,profile),"same logged-in Team");
            status["apiKeySource"]="ANTHROPIC_API_KEY";
            check(!TeamProbe.AcceptLogin(status,profile)&&Data.ClaudeMode(status)=="API Key","API source wins over auth label");
            status.Remove("apiKeySource");status["orgId"]=other;
            check(!TeamProbe.AcceptLogin(status,profile),"auth status after workspace switch");
            status["orgId"]=org;status["loggedIn"]=false;
            check(!TeamProbe.AcceptLogin(status,profile),"logged-out CLI rejected");
            status["loggedIn"]=true;status["subscriptionType"]="enterprise";
            check(TeamProbe.AcceptLogin(status,profile),"enterprise login may return actual fixed windows");
            foreach(var plan in new[]{"pro","max","ultra"})
            {
                status["subscriptionType"]=plan;
                check(TeamProbe.AcceptLogin(status,profile),"verified personal login "+plan);
            }
            foreach(var p in new[]{"free","unrecognized",""})
            {
                status["subscriptionType"]=p;
                check(!TeamProbe.AcceptLogin(status,profile),"unmetered or unknown login denied "+p);
            }
            status["subscriptionType"]="team";status["apiProvider"]="proxy";
            check(!TeamProbe.AcceptLogin(status,profile),"provider mismatch rejected");
            status["apiProvider"]="firstParty";status["subscriptionType"]="pro";
            var verified=CliIdentity.Key.Create(user,org);var alien=CliIdentity.Key.Create(other,org);
            var login=ClaudeLogin.From(status,Data.ClaudeMode(status),verified);
            string standalone=login.Target(null,true);
            check(standalone=="cli/"+profile.Scope && login.Target(null,false)==null,"only absent Desktop can route to a standalone CLI");
            check(TeamProbe.MatchProfile(standalone,null,true,verified)!=null &&
                TeamProbe.MatchProfile(standalone,null,false,verified)==null &&
                TeamProbe.MatchProfile(standalone,profile,false,verified)==null &&
                TeamProbe.MatchProfile(standalone,null,true,alien)==null,"a configured or changed identity blocks the standalone route");
            check(TeamProbe.MatchProfile(profile.Scope,profile,false,verified)!=null &&
                TeamProbe.MatchProfile(profile.Scope,profile,false,alien)==null,"same organization and different user cannot share readings");
            var oldPage=new Snapshot{Plan="Pro",Source="桌面 Pro · 上次读数",Seen=100,Items={new Limit{Left=70,Label=TeamUsage.Week}}};
            var callback=new Snapshot{Plan="Pro",Source="Claude Code 状态行",Seen=200,Items={new Limit{Left=25,Label=TeamUsage.Week,Reset=600}}};
            var selected=login.Choose(oldPage,callback,profile.Scope,false,220);
            check(selected.Plan=="Pro"&&selected.Items[0].Left==25 && selected.Items[0].Group==TeamUsage.Group,"verified newer status line can fill the orb");
            check(login.Choose(oldPage,callback,alien.Scope,false,220)==oldPage &&
                login.Choose(oldPage,callback,null,false,220)==oldPage,"no cross-account or uncertain status line fallback");
            check(login.Choose(oldPage,callback,profile.Scope,false,850)==oldPage,"expired status line is ignored");
            check(login.Choose(oldPage,callback,profile.Scope,false,620)==oldPage,"elapsed status window will not replace a valid prior reading");
            check(login.Choose(oldPage,callback,profile.Scope,false,220).Items.Count==1&&callback.Items[0].Group==null,"selection never mutates the independent status snapshot");
            oldPage.Plan="Team";oldPage.Source="Claude 桌面 · 用量页";
            check(login.Choose(oldPage,callback,profile.Scope,false,220)==oldPage,"status line cannot displace another plan");
            var idle=Snapshot.Info("","",true);
            check(login.Choose(idle,callback,null,true,220).Items[0].Left==25,"personal subscribers can use the optional status line without Desktop");
            check(login.Choose(idle,null,null,true,220).Plan=="Pro" && login.Choose(idle,null,null,true,220).Items.Count==0,"login is a plan hint, never an invented balance");
            check(Exchange.ChannelFor(verified.Scope)!=Exchange.ChannelFor(alien.Scope),"separate memory channels per identity");
            status["authMethod"]="api_key";
            var keyMode=ClaudeLogin.From(status,Data.ClaudeMode(status),verified);
            check(keyMode.Scope==null&&keyMode.Target(null,true)==null,"an API-only CLI cannot opt into standalone usage");
            var child=new ProcessStartInfo();child.EnvironmentVariables.Clear();
            child.EnvironmentVariables["ANTHROPIC_API_KEY"]="test-only";
            child.EnvironmentVariables["CLAUDE_CODE_OAUTH_TOKEN"]="test-only";
            child.EnvironmentVariables["ANTHROPIC_AUTH_TOKEN"]="test-only";
            child.EnvironmentVariables["KEEP"]="yes";
            TeamProbe.Prepare(child);
            check(child.EnvironmentVariables.Count==1&&child.EnvironmentVariables["KEEP"]=="yes","only query child drops API overrides");
            foreach(var name in new[]{"CLAUDE_CONFIG_DIR","ANTHROPIC_BASE_URL","CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC"})
            {
                child.EnvironmentVariables[name]="1";bool rejected=false;
                try{TeamProbe.Prepare(child);}catch(NotSupportedException){rejected=true;}
                check(rejected&&child.EnvironmentVariables[name]=="1","respect explicit "+name);
                child.EnvironmentVariables.Remove(name);
            }
            check(!ClaudeBinary.Signed(System.Reflection.Assembly.GetExecutingAssembly().Location),"unsigned helper never used instead of signed provider");
        }
        static void Scheduling(Action<bool,string> check,long t)
        {
            var d=new Snapshot{Seen=t-600,Source="桌面 Team · 上次读数",Items={new Limit{Label=TeamUsage.Session,Left=64}}};
            Func<long,Snapshot> live=when=>TeamProbe.Decode(Modern(Row("session",33,when+3600)),when);
            using(var startup=new TeamChannel())
            {
                startup.Bind(true,"A");var token=startup.Begin(t,false);
                startup.Bind(true,"A","Team");
                check(startup.Complete(token,live(t+1),t+1) && startup.Starts==1 && startup.Latest!=null,
                    "first login information does not abort a matching in-flight desktop query");
            }
            using(var c=new TeamChannel())
            {
                c.Bind(false,"A");check(c.Begin(t,true)==null&&c.Begin(t,false)==null,"default off blocks manual and scheduled queries");
                c.Bind(true,null);check(c.Begin(t,true)==null&&c.Choose(d,t)==d,"unknown workspace blocks requests");
                c.Bind(true,"A");var first=c.Begin(t,false);
                check(first!=null&&c.Busy&&c.Begin(t+61,true)==null,"concurrent queries are coalesced");
                c.Bind(false,"A");check(!c.Busy&&c.Choose(d,t)==d&&!c.Complete(first,live(t),t),"late reply after off is discarded");
                c.Bind(true,"A");check(c.Begin(t+25,true)==null,"repeated toggles cannot flood");
                var old=c.Begin(t+60,false);
                c.Bind(true,"B");check(!c.Complete(old,live(t+62),t+62)&&c.Latest==null,"late reply after org switch discarded");
                var b=c.Begin(t+120,false);var fresh=live(t+122);
                check(c.Complete(b,fresh,t+122)&&c.Next==t+422&&c.Choose(d,t+122)==fresh,"five-minute polling independent from Desktop");
                var differentPlan=new Snapshot{Seen=t-10,Plan="Pro",Source="Claude 桌面 · 用量页",Items={new Limit{Left=77}}};
                check(c.Choose(differentPlan,t+122)==differentPlan,"different live Desktop plan cannot show a newer background response for the previous plan");
                check(d.Seen==t-600&&d.Items[0].Left==64,"Desktop cache remains separate");
                var newer=new Snapshot{Seen=t+180,Items={new Limit{Left=32}}};
                check(c.Choose(newer,t+182)==newer,"newer live Desktop replaces entire query snapshot");
                check(c.Begin(t+421,false)==null&&c.Begin(t+422,false)!=null,"timer boundary respected");
                c.Bind(false,null);check(c.Choose(d,t+425)==d&&c.Latest==null&&c.Begin(t+1000,true)==null,"opt-out forgets in-memory result");
                c.Bind(true,"B");var near=c.Begin(t+600,false);
                var early=TeamProbe.Decode(Modern(Row("session",97,t+730)),t+600);
                c.Complete(near,early,t+600);
                check(c.Next==t+733&&c.Begin(t+659,true)==null,"reset accelerates check but keeps cooldown");
                var manual=c.Begin(t+660,true);check(manual!=null,"manual update after one minute");
                c.Complete(manual,TeamProbe.Error("未确认 Team 登录"),t+661);
                check(c.Choose(d,t+663)==d&&c.Latest==null&&c.Error!=""&&c.Next==t+961,"error visibly returns to Desktop only");
                var second=c.Begin(t+961,false);c.Complete(second,null,t+963);
                check(c.Next==t+1563,"second failure backs off to ten minutes");
                var third=c.Begin(t+1563,false);c.Complete(third,null,t+1565);
                check(c.Next==t+2465,"third failure capped at fifteen minutes");
                var recovered=c.Begin(t+2465,false);c.Complete(recovered,live(t+2466),t+2466);
                check(c.Error==""&&c.Next==t+2766,"recovery restores schedule");
                c.Bind(true,"C");check(c.Latest==null&&c.Choose(d,t+2466)==d,"changing identity drops successful result too");
                c.Bind(true,"C","Pro");var firstPersonal=c.Begin(t+2550,false);
                c.Bind(true,"C","Max");
                check(!c.Complete(firstPersonal,live(t+2551),t+2551)&&c.Latest==null,"late response after plan switch is discarded");
                var secondPersonal=c.Begin(t+2611,false);
                check(c.Complete(secondPersonal,live(t+2612),t+2612)&&c.Latest==null&&c.Error=="套餐不一致","same account response for different plan remains hidden");
            }
        }
        internal static void Test(Action<bool,string> check)
        {
            long t=new DateTimeOffset(2034,8,24,3,0,0,TimeSpan.Zero).ToUnixTimeSeconds();
            Parsing(check,t);Identity(check);Scheduling(check,t);
        }
    }
}
