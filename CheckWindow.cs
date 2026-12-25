using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Threading.Tasks;
using Forms=System.Windows.Forms;

namespace AgentQuota
{
    internal static class CheckWindow
    {
        static int checks;
        static void Verify(bool test,string label)
        {
            if(!test)throw new InvalidOperationException(label);
            checks++;Console.WriteLine("OK "+label);
        }
        // Passive health check for our own installed tool window. Never enumerates another app's controls.
        delegate bool EnumWindow(IntPtr window,IntPtr param);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool EnumThreadWindows(int threadId,EnumWindow visit,IntPtr param);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool IsWindowVisible(IntPtr window);
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct NativeBounds {internal int Left,Top,Right,Bottom;}
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr window,out NativeBounds rect);
        [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="GetWindowLongW")]
        static extern int WindowStyleOf(IntPtr window,int index);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern uint GetDpiForWindow(IntPtr window);
        static void InspectOwnWindow()
        {
            string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs","AgentQuota","AgentQuota.exe");
            int instances=0,windows=0;
            foreach(var process in System.Diagnostics.Process.GetProcessesByName("AgentQuota"))
            using(process)
            {
                if(!String.Equals(process.MainModule.FileName,path,StringComparison.OrdinalIgnoreCase))continue;
                instances++;
                foreach(System.Diagnostics.ProcessThread thread in process.Threads)
                using(thread)
                {
                    EnumThreadWindows(thread.Id,(h,p)=>{
                        if(!IsWindowVisible(h))return true;
                        int flags=WindowStyleOf(h,-20);
                        if((flags&0x08000088)!=0x08000088)return true; // topmost, tool window, no activate
                        NativeBounds raw;
                        if(!GetWindowRect(h,out raw))return true;
                        var actual=System.Drawing.Rectangle.FromLTRB(raw.Left,raw.Top,raw.Right,raw.Bottom);
                        var display=Forms.Screen.FromHandle(h);
                        double scale=GetDpiForWindow(h)/96d;
                        var logical=actual.Width/scale;
                        bool inBounds=display.WorkingArea.Contains(actual);
                        bool orb=Math.Abs(logical-Meter.OrbSize)<2;
                        bool pane=Math.Abs(logical-Meter.PanelSize)<2;
                        bool notification=Math.Abs(logical-354)<2&&(Math.Abs(actual.Height/scale-112)<2||Math.Abs(actual.Height/scale-158)<2);
                        if(notification)Verify(inBounds,"notice is inside the monitor work area");
                        Console.WriteLine("Own window px="+actual+" scale="+scale+" contained="+inBounds+" layout="+(orb?"orb":pane?"panel":notification?"notice":"unexpected"));
                        if(inBounds&&(orb||pane)&&actual.Height>=130*scale)windows++;
                        return true;
                    },IntPtr.Zero);
                }
            }
            Verify(instances==1&&windows==1,"installed single visible on-screen raised widget, non-activating");
        }
        static void CheckPlacement()
        {
            int n=0;
            foreach(var r in new[]{new Rect(0,0,2560,1528),new Rect(2560,0,1920,1032),
                new Rect(-1920,-57,1920,1032),new Rect(50,10,1260,700)})
            foreach(var scale in new[]{1d,1.25,1.5,2.0})
            foreach(double x in new[]{0,.1,.5,.87,1.0})
            foreach(double y in new[]{0,.4,1.0})
            foreach(var size in new[]{new Size(132,132),new Size(360,384),new Size(360,492),new Size(360,438),new Size(360,446),new Size(360,494)})
            {
                var bounds=Placement.Bounds(r,scale,size.Width,size.Height,x,y);
                if(!r.Contains(bounds))throw new InvalidOperationException("screen containment");
                var pos=Placement.Fraction(r,bounds,scale);
                var again=Placement.Bounds(r,scale,size.Width,size.Height,pos.X,pos.Y);
                if(!r.Contains(again)||Double.IsNaN(pos.X)||Double.IsNaN(pos.Y))throw new InvalidOperationException("reposition");
                n++;
            }
            Verify(n==1440,"orb and panel placement in "+n+" display/scale cases");
            var p=Placement.Fraction(new Rect(0,0,1920,1032),new Rect(1779,6,132,132),1);
            Verify(p.X==1&&p.Y==0,"edge snap");
            Verify(Placement.Display("Missing display").Primary,"missing monitor returns to primary");
            foreach(var screen in Forms.Screen.AllScreens)
                Console.WriteLine("Display "+screen.WorkingArea+" scale="+Placement.Scale(screen));
        }
        static void TempSettings()
        {
            string folder=Path.Combine(Path.GetTempPath(),"quota-window-tests-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var f=Path.Combine(folder,"position.json");
            var shortcut=new LoginShortcut(folder,System.Reflection.Assembly.GetExecutingAssembly().Location);
            try
            {
                var prefs=Preferences.Read(f);
                Verify(!prefs.OpenPanel&&prefs.AutoPage&&prefs.X==1&&!prefs.TeamSync&&prefs.NewsEnabled,"ball and no background Team requests by default");
                File.WriteAllText(f,"{\"screen\":\"One\",\"x\":0.42,\"y\":0.5,\"refresh\":false,\"panel\":true}");
                var v4=Preferences.Read(f);
                Verify(v4.ShowClaude&&!v4.TeamSync&&v4.NewsEnabled&&v4.OpenPanel&&!v4.AutoPage&&v4.X==.42,"v4 preferences do not opt in");
                File.WriteAllText(f,"{\"teamSync\":\"true\"}");
                Verify(!Preferences.Read(f).TeamSync,"opt-in must be boolean");
                prefs.TeamSync=true;prefs.NewsEnabled=false;prefs.ShowClaude=false;
                prefs.X=.741;prefs.Y=.123;prefs.OpenPanel=true;prefs.AutoPage=false;prefs.Monitor="display-test";
                Verify(prefs.Write(f),"save local preferences");
                var saved=Preferences.Read(f);
                Verify(saved.Monitor==prefs.Monitor&&saved.X==.741&&saved.Y==.123&&saved.OpenPanel&&!saved.AutoPage,"restore position and choices");
                Verify(saved.TeamSync&&!saved.NewsEnabled&&!saved.ShowClaude,"explicit opt-in survives relaunch");
                saved.TeamSync=false;
                Verify(saved.Write(f)&&!Preferences.Read(f).TeamSync,"opt-out survives relaunch");
                File.WriteAllText(f,"invalid");
                Verify(!Preferences.Read(f).OpenPanel&&!Preferences.Read(f).TeamSync,"damaged file falls back safely");
                Verify(shortcut.State()==LoginState.Off,"isolated shortcut starts absent");
                Verify(shortcut.Set(true)==LoginState.On&&shortcut.State()==LoginState.On,"create and re-read launch shortcut in test folder");
                Verify(shortcut.Set(true)==LoginState.On&&Directory.GetFiles(folder,"*.lnk").Length==1,"idempotent registration");
                var other=new LoginShortcut(folder,Path.Combine(folder,"other.exe"));
                Verify(other.State()==LoginState.Conflict&&other.Set(false)==LoginState.Conflict&&File.Exists(shortcut.FileName),"unrelated link untouched");
                Verify(shortcut.Set(false)==LoginState.Off&&!File.Exists(shortcut.FileName),"disable just our shortcut");
            }
            finally
            {
                if(File.Exists(shortcut.FileName))File.Delete(shortcut.FileName);
                if(File.Exists(f))File.Delete(f);
                if(Directory.GetFileSystemEntries(folder).Length==0)Directory.Delete(folder,false);
            }
        }
        static void LocalUi(Viewer w,Meter m)
        {
            Verify(w.Topmost&&!w.ShowActivated&&!w.ShowInTaskbar,"no activation or taskbar entry");
            Verify(m.View==Surface.Orb && m.Height==132 && m.Width==132,"compact circular layout");
            Verify(!w.Started&&m.Code.Items.Count==0&&m.Desktop.Items.Count==0,"initial state has no made-up percentages");
            Verify(m.Hit(new Point(66,66))=="orb"&&m.Hit(new Point(2,2))=="","orb hit area");
            w.Command("orb");Verify(m.View==Surface.Panel && m.Width==360,"click opens data panel");
            Verify(m.Hit(new Point(238,30))=="refresh"&&m.Hit(new Point(270,30))=="settings"&&m.Hit(new Point(302,30))=="collapse"&&m.Hit(new Point(334,30))=="exit","four header buttons");
            Verify(m.Hit(new Point(170,29))=="news","public messages have a separate entry");
            w.Command("news");Verify(m.View==Surface.News&&m.Height==438,"open messages from panel");
            Verify(m.Hit(new Point(38,72))=="all"&&m.Hit(new Point(79,72))=="gpt"&&m.Hit(new Point(142,72))=="claude","news filters");
            Verify(m.Hit(new Point(290,75))=="health"&&m.Hit(new Point(270,30))=="back"&&m.Hit(new Point(81,395))=="credit","health and sources");
            Verify(m.Hit(new Point(177,30))=="xsearch"&&Viewer.SearchLink(0).StartsWith("https://x.com/search?q=")&&
                Viewer.SearchLink(1).Contains("ChatGPT")&&Viewer.SearchLink(2).Contains("Claude")&&
                !Viewer.SearchLink(2).Contains("ChatGPT")&&Viewer.SearchLink(0).EndsWith("&f=live"),"optional X search has only preset terms");
            w.Command("refresh");Verify(!m.News.Busy&&!m.News.Enabled&&w.TeamStarts==0,"test viewer does not query news or Team");
            w.Command("back");Verify(m.View==Surface.Panel,"back from news");
            w.Command("settings");Verify(m.View==Surface.Settings&&m.Height==492,"settings page");
            Verify(m.Hit(new Point(80,91))=="startup"&&m.Hit(new Point(90,207))=="auto"&&m.Hit(new Point(84,267))=="openPanel","login, Desktop refresh and open mode are separate");
            Verify(m.Hit(new Point(90,151))=="teamSync"&&m.Hit(new Point(317,150))=="teamSync"&&!m.TeamSync,"opt-in row and switch hit area");
            Verify(m.Hit(new Point(70,453))=="home"&&m.Hit(new Point(254,453))=="back","settings footer targets");
            Verify(m.Hit(new Point(95,334))=="resetNews","news switch hit area");
            Verify(m.ShowClaude&&m.Hit(new Point(85,390))=="showClaude","Claude row can be hidden");
            w.Command("showClaude");w.Command("back");
            Verify(!m.ShowClaude&&m.Height==m.TeamTop+13 && m.Hit(new Point(85,m.TeamTop+1))=="" &&
                !m.Hint("orb").Contains("Claude") && w.TeamStarts==0,"Codex alone has no hidden row, countdown or tooltip");
            w.Command("settings");w.Command("showClaude");
            Verify(m.ShowClaude&&!m.TeamSync,"restoring Claude keeps user choices without new opt-in");
            w.Command("resetNews");Verify(m.News.Enabled&&!m.TeamSync&&!m.News.Busy,"news and Team opt-in are independent");
            w.Command("resetNews");Verify(!m.News.Enabled&&!m.News.Busy,"switch off stops news");
            w.Command("teamSync");Verify(m.TeamSync&&!m.SyncBusy&&w.TeamStarts==0,"select sync in unstarted window has no side effects");
            w.Command("teamSync");Verify(!m.TeamSync&&m.SyncError=="","opt-out clears status");
            bool before=m.AutoPage;w.Command("auto");Verify(m.AutoPage!=before,"change page refresh");
            w.Command("auto");w.Command("openPanel");Verify(m.OpenPanel,"option for expanded startup");
            w.Command("back");w.Command("collapse");Verify(m.View==Surface.Orb,"collapse restores orb");
            w.Command("teamSync");Verify(!m.TeamSync,"no opt-in outside settings");
            w.Command("settings");w.Command("home");Verify(m.View==Surface.Orb,"return to primary");
            var list=VisualChecks.Inbox(m,Data.Now());
            Verify(list.Count==2&&m.News.Unread&&m.Hit(new Point(109,24))=="news","unread dot opens the inbox");
            w.Command("news");Verify(!m.News.Unread&&m.Pages==2&&m.Hit(new Point(320,405))=="next","open marks read and lists pages");
            Verify(m.Hit(new Point(110,112))=="forecast"&&m.Hint("forecast").Contains("未确认")&&m.Hint("forecast").Contains("本地"),"pinned prediction labelled unconfirmed and local");
            Verify(m.Hit(new Point(110,202)).StartsWith("item:")&&m.Hint(m.Hit(new Point(110,202))).Contains("原文"),"story tooltip");
            w.Command("forecast");Verify(m.Hit(new Point(80,209)).StartsWith("item:")&&m.Hit(new Point(283,402))=="list","local prediction details and safe link");
            w.Command("list");Verify(m.Hit(new Point(110,112))=="forecast","return to forecast card");
            w.Command("collapse");Verify(m.Hit(new Point(109,24))=="news"&&m.Hint("orb").Contains("未确认"),"reading the alert keeps the forecast reachable");
            var account=m.Code;
            w.Command("orb");Verify(m.Hit(new Point(56,85))=="forecast"&&m.Hit(new Point(50,142))=="code"&&
                Object.ReferenceEquals(m.Code,account)&&m.Code.Items.Count==0,"separate prediction strip without rewriting the account");
            Verify(m.Hit(new Point(273,74))=="credit"&&m.Hit(new Point(270,99))=="forecast","panel source links separately from evidence");
            w.Command("forecast");Verify(m.View==Surface.News&&m.Hit(new Point(280,400))=="list","strip opens the explanation");
            w.Command("back");Verify(m.View==Surface.News&&m.Hit(new Point(110,112))=="forecast","back returns to inbox first");
            w.Command("next");Verify(m.NewsPage==1&&m.Hit(new Point(239,405))=="prev","next and previous targets");
            w.Command("gpt");Verify(m.NewsFilter==1&&m.Pages==1&&m.NewsPage==0,"GPT and Codex filter");
            w.Command("claude");Verify(m.NewsFilter==2&&m.Hit(new Point(42,135)).StartsWith("item:"),"Claude filter");
            w.Command("collapse");
            var notice=new NewsNotice(list);
            Verify(notice.Credit(new Point(248,139))&&!notice.Credit(new Point(66,60)),"notice attribution separated from body");
            Verify(notice.Height==158&&notice.Dismiss(new Point(323,23))&&!notice.Dismiss(new Point(62,40)),"notification can be closed separately");
            foreach(double dpi in new[]{1,1.25,1.5,2})
            {
                var area=new Rect(-2200,-510,1920,1080);
                foreach(var r in new[]{new Rect(-2200,-510,132*dpi,132*dpi),new Rect(-280-132*dpi,570-132*dpi,132*dpi,132*dpi)})
                {
                    var n=Viewer.NoticeBounds(area,r,dpi,354,158);
                    Verify(area.Contains(n)&&!n.IntersectsWith(r),"notification respects scale and negative monitor origin");
                }
            }
            var dial=new Meter();VisualChecks.Load(dial,Data.Now(),true);
            Verify(Meter.Primary(dial.Desktop,false).Label==TeamUsage.Session&&Meter.Primary(dial.Code,true).Label=="7 天","distinct main quota windows");
            Verify(dial.Claude.Message=="API Key"&&dial.Claude.Items.Count==0,"CLI never replaces Team");
            Verify(dial.StateOf(dial.Desktop).Contains("上次") && dial.Desktop.Stale(dial.Clock),"dated desktop snapshot is visible");
            dial.TeamSync=true;dial.Desktop.Source=TeamProbe.Source;dial.Desktop.Seen=dial.Clock;
            Verify(dial.StateOf(dial.Desktop).Contains("后台")&&dial.Hint("team").Contains("每 5 分钟"),"clear source and frequency");
            dial.SyncError="CLI 未返回额度";
            Verify(dial.Hint("team").Contains("桌面来源"),"background failure is explicit");
            dial.View=Surface.Panel;dial.LayoutMeter();
            Verify(dial.Height==384&&dial.TeamTop==148&&dial.CliTop==339,"three desktop windows do not overlap CLI");
            var when=dial.Clock;
            var hintDial=new Meter{Clock=when,News=dial.News};
            hintDial.Desktop=new Snapshot{Plan="Ultra",Seen=when,Source="Claude Code 状态行",Items={new Limit{Group=TeamUsage.Group,Label=TeamUsage.Week,Left=32}}};
            Verify(Meter.Primary(hintDial.Desktop,false).Label==TeamUsage.Week && hintDial.Hint("orb").Contains("Ultra"),"weekly-only plan does not invent a short window");
            hintDial.Desktop.Items.Insert(0,new Limit{Group=TeamUsage.Group,Label=TeamUsage.Opus,Left=7});
            Verify(Meter.Primary(hintDial.Desktop,false).Label==TeamUsage.Week,"all-model week wins even if a model is listed first");
            hintDial.Desktop.Items.RemoveAt(1);
            Verify(Meter.Primary(hintDial.Desktop,false)==null,"scoped weekly cap is never the main Claude balance");
            hintDial.Desktop=ClaudePlan.Empty("Free");
            Verify(Meter.Primary(hintDial.Desktop,false)==null&&hintDial.Hint("orb").Contains("Free"),"unmetered account has no ghost percentage");
            hintDial.Desktop=ClaudePlan.Empty("Enterprise");
            Verify(hintDial.Hint("orb").Contains("未提供固定额度"),"spend-only plan explains missing windows");
            dial.Clock+=7607;
            Verify(Meter.Primary(dial.Desktop,false).Remaining(dial.Clock)=="—"&&!dial.Desktop.Items[1].Expired(dial.Clock),"no substitution at reset");
            dial.View=Surface.Orb;dial.LayoutMeter();dial.Measure(new Size(132,132));dial.Arrange(new Rect(0,0,132,132));dial.UpdateLayout();
            var image=new RenderTargetBitmap(132,132,96,96,PixelFormats.Pbgra32);image.Render(dial);
            var bytes=new byte[132*132*4];image.CopyPixels(bytes,132*4,0);
            Verify(bytes[3]==0&&bytes[4*(66*132+66)+3]>230&&bytes.Count(b=>b>150)>10500,"transparent corners, opaque core and real WPF paint");
            VisualChecks.Load(dial,Data.Now(),false);
            dial.Code.Items.Add(new Limit{Label="5 小时",Group="Codex",Left=0});
            Verify(Meter.Primary(dial.Code,true).Left==0,"prefer the short window even at zero");
        }
        [STAThread]
        public static void Main(string[] args)
        {
            Console.OutputEncoding=new System.Text.UTF8Encoding(false);
            if(args.Length==1 && args[0]=="--installed"){try{InspectOwnWindow();}catch(Exception ex){Console.WriteLine(ex.Message);Environment.ExitCode=2;}return;}
            if(args.Length==2 && args[0]=="--icon"){VisualChecks.Icon(args[1]);return;}
            if(args.Length==4&&args[0]=="--public-visual")
            {
                try{VisualChecks.RenderPublic(args[1],Double.Parse(args[2],System.Globalization.CultureInfo.InvariantCulture),args[3]);}
                catch(Exception ex){Console.WriteLine(ex.Message);Environment.ExitCode=2;}
                return;
            }
            if(args.Length==3 && args[0]=="--visual"){VisualChecks.Render(args[1],Double.Parse(args[2],System.Globalization.CultureInfo.InvariantCulture));return;}
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var w=new Viewer(false,true);var hwnd=new WindowInteropHelper(w).EnsureHandle();
            var m=(Meter)w.Content;
            Verify(hwnd!=IntPtr.Zero,"WPF handle");
            if(args.Contains("--read"))
            {
                app.Startup+=async(s,e)=>{
                    try
                    {
                        w.BeginRead();
                        for(int i=0;i<320&&(m.Busy||w.PagePending);i++)await Task.Delay(100);
                        Verify(w.Started&&!m.Busy&&!w.PagePending,"readers ready");
                        Verify(m.Code.Items.Count>0&&Meter.Primary(m.Code,true)!=null,"Codex account windows available");
                        Verify(m.Desktop.Items.Count>=2&&Meter.Primary(m.Desktop,false)!=null,"Claude Desktop Team windows available");
                        Verify(m.Claude.Message!="正在检查" && !String.IsNullOrEmpty(m.Claude.Source),"CLI state is independent");
                        if(m.Claude.Message=="API Key")Verify(m.Claude.Items.Count==0,"API key notification only");
                        Console.WriteLine("Codex windows="+m.Code.Items.Count+", Desktop windows="+m.Desktop.Items.Count+", source="+m.Desktop.Source);
                        w.Command("orb");Verify(m.View==Surface.Panel && m.CliTop>240,"live panel");
                        w.Command("collapse");Verify(m.View==Surface.Orb,"return to live dial");
                        Verify(!m.TeamSync&&!m.SyncBusy&&w.TeamStarts==0,"startup does not query subscription via Claude Code");
                        if(args.Contains("--team-sync"))
                        {
                            var page=m.Desktop;
                            Console.WriteLine("Desktop source before opt-in: "+page.Source);
                            w.Command("settings");w.Command("teamSync");w.Command("collapse");
                            Verify(m.TeamSync&&m.SyncBusy&&w.TeamStarts==1,"explicit opt-in immediately starts one query");
                            for(int i=0;i<390&&m.SyncBusy;i++)await Task.Delay(100);
                            Verify(!m.SyncBusy && m.TeamSync && m.SyncError=="","live Team response: "+m.SyncError);
                            var original=m.Desktop;
                            Verify(Meter.Kind(original)=="后台"&&original.Items.All(item=>item.Left.HasValue),"independent source and valid percentages");
                            Verify(new[]{TeamUsage.Session,TeamUsage.Week,TeamUsage.Fable}.All(label=>
                                original.Items.Any(item=>item.Label==label&&item.Reset.HasValue)),"all three Team reset timestamps");
                            foreach(var item in original.Items)
                                Console.WriteLine("Team "+item.Label+" used="+item.Used(m.Clock)+" reset="+item.LocalTime(m.Clock));
                            Verify(m.View==Surface.Orb&&m.NextTeam>m.Clock&&m.NextTeam-m.Clock<=300,"background sync scheduled while collapsed");
                            w.Command("refresh");
                            Verify(w.TeamStarts==1&&!m.SyncBusy,"manual refresh cannot cause an immediate duplicate");
                            if(args.Contains("--cycle"))
                            {
                                Console.WriteLine("First read "+original.Seen+" next "+m.NextTeam);
                                int pollsBefore=w.Polls;long due=m.NextTeam;
                                for(int i=0;i<715&&(w.TeamStarts<2||m.SyncBusy);i++)await Task.Delay(500);
                                Verify(w.TeamStarts==2&&!m.SyncBusy&&m.SyncError=="","automatic second query succeeded");
                                Verify(w.Polls>pollsBefore&&m.View==Surface.Orb&&Meter.Kind(m.Desktop)=="后台"&&
                                       m.Desktop.Seen>=due&&m.Desktop.Seen>original.Seen,"collapsed widget updated without opening Usage");
                                Console.WriteLine("Elapsed between Team observations "+(m.Desktop.Seen-original.Seen)+" seconds");
                                foreach(var item in m.Desktop.Items)
                                    Console.WriteLine("Next Team "+item.Label+" used="+item.Used(m.Clock)+" reset="+item.LocalTime(m.Clock));
                            }
                            int after=w.TeamStarts;
                            w.Command("settings");w.Command("teamSync");w.Command("collapse");
                            Verify(!m.TeamSync&&!m.SyncBusy&&Meter.Kind(m.Desktop)!="后台","off returns to Desktop only");
                            if(Meter.Kind(page)=="上次"&&Meter.Kind(m.Desktop)=="上次")
                                Verify(page.Seen==m.Desktop.Seen,"desktop history not overwritten by CLI data");
                            w.Command("refresh");
                            for(int i=0;i<250&&(m.Busy||w.PagePending);i++)await Task.Delay(100);
                            Verify(w.TeamStarts==after&&Meter.Kind(m.Desktop)!="后台","opt-out prevents further manual Team queries");
                        }
                        if(args.Contains("--watch"))
                        {
                            var original=m.Desktop;long previous=m.Clock;int polls=w.Polls;
                            for(int i=0;i<230&&polls==w.Polls;i++)await Task.Delay(100);
                            Verify(w.Polls>polls && m.Clock-previous>=10,"compact view stays connected");
                            if(Meter.Kind(original)=="上次" && Meter.Kind(m.Desktop)=="上次")
                                Verify(original.Seen==m.Desktop.Seen&&original.Items[0].Reset==m.Desktop.Items[0].Reset,"freshness and reset stay anchored");
                        }
                    }
                    catch(Exception ex){Console.WriteLine(ex.Message);Environment.ExitCode=2;}
                    finally{w.Close();app.Shutdown();}
                };
                app.Run();
            }
            else
            {
                try{LocalUi(w,m);CheckPlacement();TempSettings();}
                catch(Exception ex){Console.WriteLine("Failed "+ex.Message);Environment.ExitCode=2;}
                finally{w.Close();app.Shutdown();}
            }
            Console.WriteLine("Passed: "+checks);
        }
    }
}
