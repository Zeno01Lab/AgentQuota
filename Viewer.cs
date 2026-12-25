using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

[assembly: AssemblyTitle("Agent Quota")]
[assembly: AssemblyProduct("Agent Quota")]

namespace AgentQuota
{
    internal sealed partial class Viewer:Window
    {
        [DllImport("user32.dll", EntryPoint="GetWindowLongW")]
        static extern int GetStyle(IntPtr h,int n);
        [DllImport("user32.dll", EntryPoint="SetWindowLongW")]
        static extern int SetStyle(IntPtr h,int n,int mask);
        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int width,int height,uint flags);
        [DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr h,out NativeRect rect);
        [StructLayout(LayoutKind.Sequential)]
        struct NativeRect {internal int Left,Top,Right,Bottom;}

        internal const string Instance=@"Local\AgentQuota_Live_v4";
        const string Raise=@"Local\AgentQuota_Open_v4";
        readonly Meter meter=new Meter();
        readonly Readers reads=new Readers();
        readonly DesktopReader team=new DesktopReader(TeamCache.DefaultFile);
        readonly TeamChannel sync=new TeamChannel();
        Snapshot page=Snapshot.Info("正在读取","Claude 桌面端");
        string pageScope;
        readonly DispatcherTimer timer=new DispatcherTimer();
        readonly Preferences prefs;
        readonly bool operational;
        readonly EventWaitHandle raise;
        readonly bool atLogin;
        LoginShortcut login;
        Exchange link;
        FileSystemWatcher activity;
        IntPtr hwnd;
        long changed,nextDesktop,lastAttempt,next,hintUntil;
        int failures;
        bool pagePending,started,closed,pendingLayout;
        ClaudeLogin cli=new ClaudeLogin("正在检查");
        bool cliOnly;
        int displayGeneration;
        long lastLine;
        string lineScope;
        bool cliPending;
        Point grip;
        Surface previous=Surface.Panel;
        internal bool PagePending{get{return pagePending;}}
        internal bool Started{get{return started;}}
        internal int Polls{get;private set;}
        internal int TeamStarts{get{return sync.Starts;}}
        void MarkDirty(object sender,FileSystemEventArgs ignored)
        {
            System.Threading.Interlocked.Exchange(ref changed,Data.Now());
        }
        void StopWatching()
        {
            if(activity!=null){activity.Dispose();activity=null;}
            System.Threading.Interlocked.Exchange(ref changed,0);
        }
        void StartWatching()
        {
            StopWatching();
            try {
                string root=Environment.GetEnvironmentVariable("CODEX_HOME");
                if(String.IsNullOrWhiteSpace(root))
                    root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");
                if(!Path.IsPathRooted(root) || root.StartsWith(@"\\")) return;
                var folder=Path.Combine(root,"sessions");
                if (!Directory.Exists(folder)) return;
                activity=new FileSystemWatcher(folder,"*.jsonl") {
                    IncludeSubdirectories=true,NotifyFilter=NotifyFilters.LastWrite | NotifyFilters.Size
                };
                activity.Changed+=MarkDirty;
                activity.EnableRaisingEvents=true;
            } catch(Exception) {StopWatching();}
        }
        internal Viewer(bool useProfile=false,bool passive=false,bool loginRun=false,EventWaitHandle opened=null)
        {
            operational=useProfile;atLogin=loginRun;raise=opened;
            prefs=useProfile?Preferences.Read(Preferences.PathName):new Preferences();
            Title="Agent 额度悬浮球";
            WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;
            WindowStartupLocation=WindowStartupLocation.Manual;
            Topmost=true;ShowInTaskbar=false;ShowActivated=false;AllowsTransparency=true;
            Background=null;
            Content=meter;meter.AutoPage=!passive&&prefs.AutoPage;meter.OpenPanel=prefs.OpenPanel;meter.TeamSync=!passive&&prefs.TeamSync;
            meter.News=new ResetDesk(useProfile?ResetDesk.DefaultFile:null,useProfile&&!passive&&prefs.NewsEnabled,Data.Now());
            meter.ShowClaude=prefs.ShowClaude;
            meter.Command=Command;
            meter.View=prefs.OpenPanel?Surface.Panel:Surface.Orb;
            meter.StartDrag=p=>{grip=new Point(p.X/meter.Width,p.Y/meter.Height);};
            meter.Drag=DragWidget;meter.FinishDrag=FinishDrag;
            meter.LayoutMeter();Width=meter.Width;Height=meter.Height;
            Left=SystemParameters.WorkArea.Right-Width-10;Top=SystemParameters.WorkArea.Top+70;
            SourceInitialized+=(s,e)=>{
                hwnd=new WindowInteropHelper(this).Handle;
                SetStyle(hwnd,-20,GetStyle(hwnd,-20)|0x08000000|0x80);
                HwndSource.FromHwnd(hwnd).AddHook(OnNative);
                Reposition();
            };
            timer.Interval=TimeSpan.FromSeconds(1);timer.Tick+=(s,e)=>Tick();
            Loaded+=(s,e)=>{Reposition();if(operational)BeginRead();};
            Closed+=(s,e)=>{closed=true;timer.Stop();DismissNews();meter.News.Dispose();StopWatching();sync.Dispose();reads.Dispose();if(link!=null)link.Dispose();};
        }
        internal void BeginRead()
        {
            if(closed||started)return;
            started=true;timer.Start();StartWatching();RefreshDesktop();Refresh();
            if(operational)FetchNews(false);
        }
        IntPtr OnNative(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled)
        {
            if(msg==0x007E || msg==0x02E0 || msg==0x001A)
            {
                if(!pendingLayout)
                {
                    pendingLayout=true;
                    Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(()=>{
                        pendingLayout=false;if(!closed && !meter.Moving)Reposition();
                    }));
                }
            }
            return IntPtr.Zero;
        }
        void Place(Rect r)
        {
            if(hwnd==IntPtr.Zero||closed)return;
            SetWindowPos(hwnd,IntPtr.Zero,(int)Math.Round(r.X),(int)Math.Round(r.Y),(int)Math.Round(r.Width),(int)Math.Round(r.Height),
                         0x0004|0x0010|0x0200);
        }
        internal void Reposition()
        {
            if(hwnd==IntPtr.Zero||meter.Moving||closed)return;
            var screen=Placement.Display(prefs.Monitor);
            Place(Placement.Bounds(Placement.Area(screen),Placement.Scale(screen),meter.Width,meter.Height,prefs.X,prefs.Y));
        }
        void DragWidget()
        {
            if(hwnd==IntPtr.Zero)return;
            var cursor=Forms.Cursor.Position;var screen=Forms.Screen.FromPoint(cursor);
            double dpi=Placement.Scale(screen),w=meter.Width*dpi,h=meter.Height*dpi;
            Place(new Rect(cursor.X-grip.X*w,cursor.Y-grip.Y*h,w,h));
        }
        void FinishDrag(bool commit)
        {
            NativeRect r;
            if(commit && GetWindowRect(hwnd,out r))
            {
                var screen=Forms.Screen.FromPoint(Forms.Cursor.Position);
                var pos=Placement.Fraction(Placement.Area(screen),new Rect(r.Left,r.Top,r.Right-r.Left,r.Bottom-r.Top),Placement.Scale(screen));
                prefs.Monitor=screen.DeviceName;prefs.X=pos.X;prefs.Y=pos.Y;
                Save();
            }
            Reposition();
        }
        void Save()
        {
            if(operational&&!prefs.Write(Preferences.PathName))Hint("本次位置或设置未能保存");
        }
        void UpdateCard(bool force=false)
        {
            double w=Width,h=Height;
            meter.LayoutMeter();
            if(w!=meter.Width||h!=meter.Height||force)
            {
                Width=meter.Width;Height=meter.Height;
                Reposition();
            }
        }
        void Hint(string value)
        {
            meter.Notice=value;hintUntil=Data.Now()+3;meter.InvalidateVisual();
        }
        internal void SetView(Surface view)
        {
            if(view==Surface.Settings && meter.View!=view)
            {
                previous=meter.View;
                if(operational)
                {
                    try{login=new LoginShortcut();meter.Startup=login.State();}
                    catch(Exception){meter.Startup=LoginState.Error;}
                }
            }
            if(view==Surface.News)
            {
                if(meter.View!=view){meter.NewsFilter=0;meter.NewsPage=0;meter.ForecastDetail=false;}
                DismissNews();meter.News.MarkRead();meter.News.Order(Data.Now());
            }
            meter.View=view;meter.Notice="";UpdateCard(true);
        }
        internal void Command(string cmd)
        {
            if(closed)return;
            if(NewsAction(cmd))return;
            switch(cmd)
            {
                case "exit":Close();return;
                case "orb":case "back":SetView(Surface.Panel);return;
                case "collapse":case "move":SetView(Surface.Orb);return;
                case "settings":SetView(meter.View==Surface.Settings?previous:Surface.Settings);return;
                case "showClaude":
                    if(meter.View!=Surface.Settings)return;
                    prefs.ShowClaude=meter.ShowClaude=!meter.ShowClaude;displayGeneration++;
                    SetLogin(new ClaudeLogin("正在检查"));
                    pageScope=null;cliOnly=false;page=Snapshot.Info("正在读取","Claude 桌面端");
                    sync.Bind(false,null);meter.PageRefreshFailed=false;
                    nextDesktop=0;Save();PresentTeam();
                    Hint(meter.ShowClaude?"已恢复 Claude":"已隐藏并暂停读取");
                    if(started&&meter.ShowClaude){RefreshDesktop();RefreshLogin();}
                    return;
                case "teamSync":
                    if(meter.View!=Surface.Settings)return;
                    if(!meter.ShowClaude){Hint("请先开启「显示 Claude」");return;}
                    prefs.TeamSync=meter.TeamSync=!meter.TeamSync;
                    BindSource();
                    PresentTeam();
                    Hint(meter.TeamSync?"已开启 · 每 5 分钟查询":"已关闭后台查询");
                    Save();
                    if(started&&meter.TeamSync)RefreshTeam(false);
                    return;
                case "auto":
                    if(!meter.ShowClaude){Hint("请先开启「显示 Claude」");return;}
                    prefs.AutoPage=meter.AutoPage=!meter.AutoPage;
                    meter.PageRefreshFailed=false;Save();meter.InvalidateVisual();
                    if(started&&meter.AutoPage)RefreshDesktop();
                    return;
                case "openPanel":prefs.OpenPanel=meter.OpenPanel=!meter.OpenPanel;Save();meter.InvalidateVisual();return;
                case "startup":
                    if(!operational || login==null || meter.View!=Surface.Settings)return;
                    if(meter.Startup==LoginState.Blocked){Hint("请在 Windows 设置中启用");return;}
                    if(meter.Startup==LoginState.Conflict){Hint("已保留现有快捷方式");return;}
                    meter.Startup=login.Set(meter.Startup!=LoginState.On);
                    Hint(meter.Startup==LoginState.On?"已开启登录自启":meter.Startup==LoginState.Off?"已关闭登录自启":"请检查 Windows 启动设置");
                    return;
                case "home":prefs.Monitor="";prefs.X=1;prefs.Y=.12;Save();SetView(Surface.Orb);return;
                case "refresh":
                    if(!started)return;
                    RefreshDesktop();
                    if(meter.TeamSync&&meter.ShowClaude)
                    {
                        RefreshTeam(true);
                        if(sync.Busy)Hint("正在查询订阅额度");
                        else if(String.IsNullOrEmpty(sync.Scope))Hint("请核对订阅登录");
                        else Hint("查询间隔至少 1 分钟");
                    }
                    if(meter.Busy){if(!meter.TeamSync)Hint("正在读取");return;}
                    if(Data.Now()-lastAttempt<30){if(!meter.TeamSync)Hint("已重读桌面，Codex 稍后更新");return;}
                    Refresh();return;
            }
        }
        void Tick()
        {
            long now=Data.Now(),prior=meter.Clock;meter.Clock=now;
            if(operational&&meter.News.Due(now,false))FetchNews(false);
            if(notice!=null&&now>=hideAt)DismissNews();
            if(raise!=null && raise.WaitOne(0)&&!meter.Moving)SetView(Surface.Panel);
            if(now>=hintUntil && meter.Notice!=""){meter.Notice="";meter.InvalidateVisual();}
            if(meter.ShowClaude&&!pagePending&&(now>=nextDesktop||nextDesktop>now+65))RefreshDesktop();
            if(meter.ShowClaude && meter.TeamSync && !pagePending && !sync.Busy && (now>=sync.Next||now<sync.Attempt-60))
                RefreshTeam(false);
            if(meter.ShowClaude&&link!=null)
            {
                var sample=Readers.ShowClaude(cli.Mode,link);
                long stamp=sample.Items.Count>0?sample.Seen:0;
                if(stamp!=lastLine || (lastLine>0&&now-lastLine>=600 && prior-lastLine<600))
                {
                    lastLine=stamp;meter.Claude=sample;PresentTeam();
                }
            }
            if(!meter.Busy && RefreshPolicy.Due(now,lastAttempt,next,Interlocked.Read(ref changed),failures))Refresh();
            // The compact dial shows minute granularity. An expired reset still clears on time.
            if(now/60!=prior/60||now<prior||meter.News.Forecast!=null&&meter.News.Forecast.Active&&now>=meter.News.Forecast.To)
            {
                meter.News.Order(now);
                UpdateCard();
            }
            if(meter.View==Surface.Panel || now/60!=prior/60 || now<prior ||
                meter.Code.Items.Concat(meter.Desktop.Items).Any(l=>l.Reset.HasValue&&l.Reset.Value>prior&&l.Reset.Value<=now))
                meter.InvalidateVisual();
        }
        void SetLogin(ClaudeLogin nextLogin)
        {
            cli=nextLogin;
            string desired=meter.ShowClaude&&ClaudePlan.Personal(cli.Plan)?cli.Scope:null;
            if(lineScope!=desired || (link!=null && meter.Claude.Plan!="" && meter.Claude.Plan!=cli.Plan))
            {
                if(link!=null){link.Dispose();link=null;}
                lastLine=0;lineScope=desired;
            }
            if(desired!=null && link==null)
                try{link=new Exchange(true,Exchange.ChannelFor(desired));}catch(Exception){}
            meter.Claude=Readers.ShowClaude(cli.Mode,link);
            lastLine=meter.Claude.Items.Count>0?meter.Claude.Seen:0;
        }
        void BindSource()
        {
            var target=cli.Target(pageScope,cliOnly);
            bool active=page.Plan!="" && !page.Source.Contains("上次读数");
            string expected=active?page.Plan:cli.SameAs(target)?cli.Plan:"";
            sync.Bind(meter.ShowClaude&&meter.TeamSync && page.Plan!="Free",target,expected);
        }
        async void RefreshLogin()
        {
            if(!started||closed||!meter.ShowClaude||cliPending)return;
            int version=displayGeneration;
            cliPending=true;
            try
            {
                var account=await Task.Run(()=>reads.ReadClaudeLogin());
                if(closed||version!=displayGeneration||!meter.ShowClaude)return;
                SetLogin(account);BindSource();PresentTeam();RefreshTeam(false);
            }
            finally
            {
                cliPending=false;
                if(!closed && version!=displayGeneration && meter.ShowClaude)RefreshLogin();
            }
        }
        void PresentTeam()
        {
            meter.Clock=Data.Now();
            var preferred=sync.Choose(page,meter.Clock);
            meter.Desktop=meter.ShowClaude?cli.Choose(preferred,meter.Claude,pageScope,cliOnly,meter.Clock):Snapshot.Info("已隐藏","");
            if(meter.Desktop.Plan=="Free" && meter.Desktop.Items.Count==0)sync.Bind(false,null);
            meter.SyncBusy=sync.Busy;
            meter.SyncError=sync.Error??"";
            meter.NextTeam=sync.Next;
            UpdateCard();
        }
        async void RefreshTeam(bool manual)
        {
            if(!started||closed||!meter.TeamSync||!meter.ShowClaude)return;
            var token=sync.Begin(Data.Now(),manual);
            if(token==null)return;
            string scope=sync.Scope;
            PresentTeam();
            Snapshot result;
            try{result=await Task.Run(()=>token.ReadTeam(scope));}
            catch(Exception){result=TeamProbe.Error("CLI 查询失败");}
            if(closed||!sync.Complete(token,result,Data.Now()))return;
            PresentTeam();
        }
        async void RefreshDesktop()
        {
            if(!started||pagePending||closed||!meter.ShowClaude)return;
            pagePending=true;
            try
            {
                bool allow=meter.AutoPage;
                int version=displayGeneration;
                var previous=cli;
                bool changedLogin=false;
                var snapshot=await Task.Run(()=>{
                    var value=team.Read(allow);
                    if(previous.Scope!=null)
                    {
                        var current=CliIdentity.Current();
                        changedLogin=current==null||current.Scope!=previous.Scope;
                    }
                    return value;
                });
                if(closed||version!=displayGeneration||!meter.ShowClaude)return;
                if(changedLogin&&cli==previous)
                {
                    SetLogin(new ClaudeLogin("账号待核对"));
                    RefreshLogin();
                }
                cliOnly=team.NoDesktop;
                meter.Clock=Data.Now();page=snapshot;pageScope=team.VerifiedScope;Polls++;
                BindSource();
                nextDesktop=meter.Clock+(team.RefreshRequested?3:12);
                if(team.RefreshUnavailable)meter.PageRefreshFailed=true;
                if(!meter.AutoPage || (!snapshot.Stale(meter.Clock)&&meter.Clock-snapshot.Seen<300) || Meter.Kind(snapshot)!="用量页")
                    meter.PageRefreshFailed=false;
                PresentTeam();
                if(meter.TeamSync)RefreshTeam(false);
            }
            finally{pagePending=false;}
        }
        async void Refresh()
        {
            if(!started||meter.Busy||closed)return;
            Interlocked.Exchange(ref changed,0);
            meter.Busy=true;meter.Clock=lastAttempt=Data.Now();meter.InvalidateVisual();
            var c=Task.Run(()=>reads.ReadCodex());
            var auth=displayGeneration;
            bool include=meter.ShowClaude&&!cliPending;
            var a=include?Task.Run(()=>reads.ReadClaudeLogin()):Task.FromResult<ClaudeLogin>(null);
            await Task.WhenAll(c,a);
            if(closed)return;
            meter.Busy=false;meter.Clock=Data.Now();
            meter.Code=Snapshot.KeepOnFailure(meter.Code,c.Result);
            if(include && meter.ShowClaude && auth==displayGeneration)
            {
                SetLogin(a.Result);BindSource();PresentTeam();RefreshTeam(false);
            }
            failures=c.Result.Failed?Math.Min(failures+1,3):0;
            next=meter.Clock+(atLogin&&failures==1?30:RefreshPolicy.Delay(failures));
            foreach(var w in meter.Code.Items)
                if(!c.Result.Failed&&w.Reset.HasValue&&w.Reset.Value>meter.Clock)
                    next=Math.Min(next,Math.Max(meter.Clock+30,w.Reset.Value+2));
            UpdateCard();
        }
        [STAThread]
        public static int Main(string[] args)
        {
            if(args.Length==1 && (args[0]=="--enable-startup"||args[0]=="--disable-startup"||args[0]=="--startup-status"))
            {
                try
                {
                    var shortcut=new LoginShortcut();
                    LoginState result=args[0]=="--startup-status"?shortcut.State():shortcut.Set(args[0]=="--enable-startup");
                    if(result==(args[0]=="--disable-startup"?LoginState.Off:LoginState.On))return 0;
                    return 10+(int)result;
                }
                catch(Exception){return 14;}
            }
            if(args.Any(arg=>arg!="--login" && arg!="--passive"))return 2;
            bool loginRun=args.Contains("--login");
            using(var single=new Mutex(false,Instance))
            using(var show=new EventWaitHandle(false,EventResetMode.AutoReset,Raise))
            {
                bool own=false;
                try{own=single.WaitOne(0);}catch(AbandonedMutexException){own=true;}
                if(!own){if(!loginRun)show.Set();return 0;}
                try{return new Application().Run(new Viewer(true,args.Contains("--passive"),loginRun,show));}
                finally{single.ReleaseMutex();}
            }
        }
    }
}
