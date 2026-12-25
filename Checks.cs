using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using Obj=System.Collections.Generic.Dictionary<string,object>;

namespace AgentQuota
{
    internal static class Checks
    {
        static int count;
        static void Assert(bool ok,string name)
        {
            if(!ok) throw new Exception("Failed: "+name);
            count++;
            Console.WriteLine("OK "+name);
        }
        static void PathChecks()
        {
            // Empty marker files only. This test never launches any of them.
            var temp=Path.GetTempPath();
            var basePath=AppDomain.CurrentDomain.BaseDirectory;
            if(basePath.Length<temp.Length)temp=basePath;
            var root=Path.Combine(temp,"aq-"+Guid.NewGuid().ToString("N").Substring(0,12));
            string npm=Path.Combine(root,"n p");
            string exe=Path.Combine(npm,@"node_modules\@openai\codex\node_modules\@openai\codex-win32-x64\vendor\x86_64-pc-windows-msvc\bin\codex.exe");
            string cmd=Path.Combine(npm,"codex.cmd"), decoy=Path.Combine(npm,"codex.exe");
            string bundled=Path.Combine(root,@"WindowsApps\OpenAI.Codex_1.2.3.0_x64__example\app\resources\codex.exe");
            Func<string,string,string,string> find=(forced,prefix,search)=>Readers.LocateCodex(root,root,root,forced,prefix,search);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(exe));
                Directory.CreateDirectory(Path.GetDirectoryName(bundled));
                File.WriteAllText(decoy,"");File.WriteAllText(cmd,"");File.WriteAllText(bundled,"");
                Assert(find(null,"",npm)==null,"ignore arbitrary direct executables and script shims");
                File.WriteAllText(exe,"");
                Assert(find(null,null,";\""+npm+"\";")==exe,"portable npm installation discovered from PATH");
                Assert(find(null,npm,"")==exe,"explicit npm prefix");
                Assert(find(null,null,Path.GetDirectoryName(bundled))==bundled,"store app resources layout");
                Assert(find(decoy,"","")==decoy,"user configured local Codex path");
                Assert(find(cmd,npm,npm)==null&&find("codex.exe",npm,npm)==null,"misconfigured override cannot execute a script or fall through");
                Assert(find(@"\\example.invalid\share\codex.exe",null,null)==null,"network path rejected");
            }
            finally
            {
                foreach(var file in new[]{exe,cmd,decoy,bundled})if(File.Exists(file))File.Delete(file);
                foreach(var file in new[]{exe,bundled})
                {
                    var dir=Path.GetDirectoryName(file);
                    while(dir.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)&&Directory.Exists(dir)&&
                          !Directory.EnumerateFileSystemEntries(dir).Any())
                    {Directory.Delete(dir);dir=Path.GetDirectoryName(dir);}
                }
                if(Directory.Exists(root)&&!Directory.EnumerateFileSystemEntries(root).Any())Directory.Delete(root);
            }
        }
        public static void Main(string[] args)
        {
            Console.OutputEncoding=new System.Text.UTF8Encoding(false);
            if (args.Contains("--forecast"))
            {
                try{ForecastChecks.Test(Assert);Console.WriteLine("Passed: "+count);}
                catch(Exception ex){Console.WriteLine(ex);Environment.ExitCode=1;}
                return;
            }
            if (args.Contains("--read"))
            {
                using(var readers=new Readers())
                {
                    var sw=Stopwatch.StartNew();
                    var snap=readers.ReadCodex();
                    Console.WriteLine("Codex ms="+sw.ElapsedMilliseconds+" windows="+snap.Items.Count+" "+snap.Message);
                    foreach(var q in snap.Items)
                        Console.WriteLine(q.Label+" left="+q.Remaining(Data.Now())+" reset(local)="+q.LocalTime(Data.Now()));
                    Console.WriteLine("Claude Code mode only: "+readers.ReadClaudeMode());
                    if(snap.Items.Count==0) Environment.ExitCode=2;
                }
                return;
            }
            long t=Data.Now();
            var a=Data.Codex(Data.Parse(@"{""rateLimitsByLimitId"":{""codex"":{""primary"":{""windowDurationMins"":10080,""usedPercent"":27,""resetsAt"":2000000000},""secondary"":null}},""rateLimits"":{""primary"":{""usedPercent"":0,""windowDurationMins"":300}}}"),t);
            Assert(a.Items.Count==1 && a.Items[0].Label=="7 天" && a.Items[0].Left==73,"weekly primary + legacy deduplication");
            Assert(a.Items[0].Remaining(2000000000)=="—" && a.Items[0].Countdown(2000000001)=="待确认","do not invent a refill");
            Assert(a.Items[0].Countdown(1999999999)=="00:00:01","local countdown");
            var b=Data.Codex(Data.Parse(@"{""rateLimits"":{""primary"":{""windowDurationMins"":300,""usedPercent"":0},""secondary"":{""windowDurationMins"":10080,""usedPercent"":100}}}"),t);
            Assert(b.Items.Count==2 && b.Items[0].Remaining(t)=="100%" && b.Items[1].Remaining(t)=="0%","both windows, genuine 0 and 100");
            Assert(b.Items[0].Countdown(t)=="时间未知","no reset timestamp");
            var c=Data.Codex(Data.Parse(@"{""rateLimitsByLimitId"":{""codex"":{""primary"":{""resetsAt"":2000000000}}, ""other"":{""primary"":{""usedPercent"":52,""resetsAt"":2000000000000,""windowDurationMins"":45}}}}"),t);
            Assert(c.Items.Count==2 && c.Items[0].Label=="周期未知" && !c.Items[0].Left.HasValue,"missing percentage and duration");
            Assert(c.Items[1].Label=="45 分" && c.Items[1].Group=="other" && c.Items[1].Reset==null,"nonstandard bucket and malformed milliseconds");
            Assert(Data.Codex(Data.Parse("{}"),t).Items.Count==0,"empty reply");
            Assert(!a.Stale(t+599) && a.Stale(t+600),"stale after ten minutes");
            var e=Snapshot.KeepOnFailure(a,Snapshot.Info("failed","stub",true));
            Assert(e.Seen==a.Seen && e.Items.Count==1 && e.Stale(t),"failed refresh keeps dated value");
            Assert(Data.ClaudeMode(Data.Parse(@"{""loggedIn"":true,""authMethod"":""api_key""}"))=="API Key","API key is a CLI mode only");
            Assert(Data.ClaudeMode(Data.Parse(@"{""loggedIn"":true,""authMethod"":""api_key"",""subscriptionType"":""team""}"))=="API Key","CLI auth is not a desktop plan");
            Assert(Data.ClaudeMode(Data.Parse(@"{""loggedIn"":true,""authMethod"":""console""}"))=="Console","console login distinct from key");
            string team=Data.ClaudeMode(Data.Parse(@"{""loggedIn"":true,""authMethod"":""claude.ai"",""apiProvider"":""firstParty"",""subscriptionType"":""team""}"));
            Assert(team=="Team · 用量待核对","Team login does not promise statusLine limits");
            string max=Data.ClaudeMode(Data.Parse(@"{""loggedIn"":true,""authMethod"":""claude.ai"",""apiProvider"":""firstParty"",""subscriptionType"":""max""}"));
            Assert(max=="Max" && Readers.ShowClaude(max,null).Message=="Max · 已登录","personal subscriber sees their plan before any data arrives");
            Assert(Data.ClaudeMode(Data.Parse(@"{""loggedIn"":false}"))=="登录待确认","no sign-in");
            Assert(Data.ClaudeMode(Data.Parse(@"{""loggedIn"":true,""authMethod"":""claude.ai"",""apiProvider"":""firstParty""}"))=="subscription","subscription detected");
            Assert(Data.ClaudeMode(Data.Parse(@"{""loggedIn"":true,""authMethod"":""oauth""}"))!="subscription","unverified login cannot enable subscription");
            Assert(!RefreshPolicy.Due(110,100,220,101,0) && RefreshPolicy.Due(130,100,220,101,0),"active refresh throttled to 30 seconds");
            Assert(!RefreshPolicy.Due(130,100,220,0,0) && RefreshPolicy.Due(220,100,220,0,0),"idle periodic refresh");
            Assert(!RefreshPolicy.Due(139,100,340,127,1) && RefreshPolicy.Delay(1)==240 && RefreshPolicy.Delay(3)==900,"events respect failure backoff");
            Assert(RefreshPolicy.Due(10,100,220,0,0),"wall clock correction");
            string input=@"{""session_id"":""canary"",""cost"":{""total_cost_usd"":42.03},""rate_limits"":{""five_hour"":{""used_percentage"":0,""resets_at"":2000000000,""x"":""canary""},""seven_day"":{""used_percentage"":99.9}}}";
            string safe=Exchange.Filter(Data.Parse(input));
            Assert(!safe.Contains("canary") && !safe.Contains("42.03") && !safe.Contains("cost"),"allow-list excludes unrelated fields");
            Assert(Exchange.Filter(Data.Parse(@"{""rate_limits"":{""five_hour"":{""used_percentage"":null}}}"))=="","absent Claude data stays unknown");
            Assert(Exchange.Filter(Data.Parse(@"{""rate_limits"":{""seven_day"":{""used_percentage"":108}}}"))=="","invalid input");
            string id=Guid.NewGuid().ToString("N");
            string name=@"Local\QuotaPreviewTest_"+id;
            using(var host=new Exchange(true,name))
            {
                Assert(host.Read()==null,"empty transient mapping");
                using(var writer=new Exchange(false,name))
                {
                    writer.Put(safe,t-100);
                    writer.Put(safe,t);
                    var s=host.Read();
                    Assert(s.Seen==t-100 && s.Items.Count==2 && s.Items[1].Remaining(t)=="<1%","duplicate callbacks do not make old data new");
                    Assert(Readers.ShowClaude("API Key",host).Items.Count==0,"API mode hides old subscription values");
                    Assert(Readers.ShowClaude(team,host).Items.Count==0,"Team does not inherit past personal percentages");
                    Assert(Readers.ShowClaude("subscription",host).Items.Count==2,"subscription sees samples");
                    var shown=Readers.ShowClaude("Max",host);
                    Assert(shown.Items.Count==2&&shown.Plan=="Max"&&shown.Items[1].Label==TeamUsage.Week,"Max bridge presents an identifiable weekly window");
                    host.Clear();
                    Assert(host.Read()==null,"clear when switching mode");
                    string program=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"QuotaLine.exe");
                    var meta=FileVersionInfo.GetVersionInfo(program);
                    Assert(meta.ProductName=="Agent Quota Status Line" && meta.FileVersion==typeof(Checks).Assembly.GetName().Version.ToString() &&
                        meta.FileVersion!="0.0.0.0","status line ships with a distinct name and matching release version");
                    var helper=new ProcessStartInfo(program,"--fixture "+id) {
                        UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true
                    };
                    using(var p=Process.Start(helper))
                    {
                        p.StandardInput.WriteLine(input);p.StandardInput.Close();
                        if(!p.WaitForExit(5000)) {p.Kill();throw new TimeoutException();}
                        var line=p.StandardOutput.ReadToEnd();
                        Assert(p.ExitCode==0 && line.Contains("5h 100%") && line.Contains("7d <1%") &&
                            !line.Contains("canary") && !line.Contains("42.03"),"stdin to filtered status line");
                    }
                    var arriving=host.Read();
                    Assert(arriving!=null && arriving.Items.Count==2 && arriving.Items[1].Left<1,"separate CLI process to viewer memory");
                }
            }
            using(var host=new Exchange(true,name)) Assert(host.Read()==null,"no persistent quota log");
            try{PathChecks();}catch(Exception ex){Console.Error.WriteLine("Path check failed: "+ex.GetType().Name+" "+ex.Message);Environment.ExitCode=1;return;}
            TeamChecks.Test(Assert);
            ProbeChecks.Test(Assert);
            NewsChecks.Test(Assert);
            ForecastChecks.Test(Assert);
            Console.WriteLine("Passed: "+count);
        }
    }
}
