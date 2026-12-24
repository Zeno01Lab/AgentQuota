using System;
using System.Linq;
using System.Diagnostics;

namespace AgentQuota
{
    internal static class CheckDesktop
    {
        [MTAThread]
        public static int Main(string[] args)
        {
            Console.OutputEncoding=new System.Text.UTF8Encoding(false);
            if(args.Length>0&&args[0]=="--forecast-cache")
            {
                using(var desk=new ResetDesk(args.Length>1?args[1]:ResetDesk.DefaultFile,true,Data.Now()))
                {
                    var f=desk.Forecast;
                    Console.WriteLine("Inbox "+desk.Stories.Count+" entries, unread="+desk.Unread);
                    if(f!=null)
                    {
                        Console.WriteLine(f.Tip(Data.Now()));
                        Console.WriteLine("First="+f.First.When+" Latest="+f.Last.When+" Reference="+f.Focus.Link);
                        Console.WriteLine("Hint pairs="+f.HintCount+" median="+ResetForecast.Duration(f.TypicalHint)+
                            "; Plan pairs="+f.PlanCount+" median="+ResetForecast.Duration(f.TypicalPlan));
                    }
                    else Console.WriteLine("No active or recently expired prediction.");
                }
                return 0;
            }
            if(args.Length>0 && args[0]=="--news")
            {
                var active=ResetFeed.Create(Data.Now()).Where(f=>args.Length==1||args.Skip(1).Contains(f.Key)).ToArray();
                var all=System.Threading.Tasks.Task.WhenAll(active.Select(f=>NewsRead.Fetch(f,System.Threading.CancellationToken.None))).GetAwaiter().GetResult();
                foreach(var result in all)
                {
                    Console.WriteLine(result.Feed.Key+" / "+(result.Error!=""?result.Error:result.Stale?"delayed":"live")+" / "+result.Stories.Count+" "+result.Diagnostic);
                    foreach(var story in result.Stories.Take(8))
                        Console.WriteLine("  "+story.When+" "+story.Product+" "+story.Kind+" "+story.Source+" "+story.Eligible(Data.Now())+" "+story.Note.Substring(0,Math.Min(61,story.Note.Length)));
                }
                using(var desk=new ResetDesk(null,true,Data.Now()))
                {
                    var alerts=desk.Accept(all,Data.Now(),false);
                    Console.WriteLine("Inbox "+desk.Stories.Count+", alerts "+alerts.Count+" / "+desk.Summary(Data.Now()));
                    foreach(var e in alerts.Take(6))
                        Console.WriteLine("  + "+e.Product+" "+e.Badge+" "+e.Source+" "+e.DateNote(Data.Now()));
                    if(desk.Forecast!=null)Console.WriteLine("Prediction: "+desk.Forecast.Tip(Data.Now()));
                    Console.WriteLine("Same input again: "+desk.Accept(all,Data.Now(),false).Count+" notifications");
                }
                return all.Any(r=>r.Error==""&&!r.Stale)?0:3;
            }
            var reader=new DesktopReader(args.Contains("--capture")||args.Contains("--restore")?TeamCache.DefaultFile:null);
            long now=Data.Now();
            var timer=Stopwatch.StartNew();
            var identity=ActiveProfile.Read();
            if(identity==null){Console.WriteLine("Cannot confirm an active profile");return 2;}
            if(args.Length==1 && args[0]=="--team"){
                using(var query=new Readers()){
                    var result=query.ReadTeam(identity.Scope);
                    Console.WriteLine("Team query: "+(result.Failed?result.Message:"matched")+" ("+timer.ElapsedMilliseconds+" ms)");
                    foreach(var item in result.Items)
                        Console.WriteLine(item.Label+" used "+item.Used(result.Seen)+", left "+item.Remaining(result.Seen)+" until "+item.LocalTime(result.Seen));
                    return result.Failed?7:0;
                }
            }
            if(args.Contains("--eligibility"))
            {
                var probe=DesktopPage.Read();
                bool ok=probe.CanRefresh(false);
                Console.WriteLine("State="+probe.Status+", unique Refresh + adjacent timestamp + action pattern="+ok+" (no action)");
                return ok?0:6;
            }
            var s=args.Contains("--history")?identity.History(now):args.Contains("--restore")?TeamCache.Load(TeamCache.DefaultFile,identity.Scope,now):reader.Read();
            if(s==null){Console.WriteLine("No saved reading for this profile");return 3;}
            Console.WriteLine("Source "+s.Source+" "+s.Message+" (read "+timer.ElapsedMilliseconds+" ms)");
            Console.WriteLine("Observed "+DateTimeOffset.FromUnixTimeSeconds(s.Seen).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz")+
                ", stale="+s.Stale(now)+", cache="+reader.Saved);
            foreach(var v in s.Items)
                Console.WriteLine(v.Label+" used "+(100-v.Left)+"%, left "+v.Remaining(now)+" until "+v.LocalTime(now));
            if(args.Contains("--capture") && !reader.Saved)return 4;
            return s.Items.Count>0?0:5;
        }
    }
}
