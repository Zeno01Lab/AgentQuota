using System;
using System.Linq;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using A=AgentQuota.Art;

namespace AgentQuota
{
    internal enum Surface { Orb, Panel, Settings, News }
    internal sealed partial class Meter:FrameworkElement
    {
        public const double OrbSize=132,PanelSize=360;
        public Snapshot Code=Snapshot.Info("正在读取","Codex CLI"),Desktop=Snapshot.Info("正在读取","Claude 桌面端"),
            Claude=Snapshot.Info("正在检查","Claude Code");
        public string Notice="";
        public Surface View=Surface.Orb;
        public LoginState Startup=LoginState.Off;
        public bool OpenPanel,AutoPage=true,Busy,PageRefreshFailed;
        public bool TeamSync,SyncBusy,ShowClaude=true;
        public string SyncError="";
        public long NextTeam;
        public long Clock=Data.Now();
        public Action<string> Command;
        public Action<Point> StartDrag;
        public Action<bool> FinishDrag;
        public Action Drag;
        public bool Moving {get;private set;}
        string hover="",pressed="";
        Point down;
        static readonly Brush edge=A.Grad("#98CDDB","#183146",62);
        static readonly Brush caseBody=A.Grad("#223F50","#08141F",67);
        static readonly Brush lens=A.Glass("#1C3F54","#0E2232","#06111D",new Point(.33,.05),.94);
        static readonly Brush body=A.Grad("#102536","#0B1725",69);
        static readonly Brush rim=A.Grad("#456578","#254153",45);
        static readonly Brush reflection=A.Grad("#154ACBFF","#000D3950",90);
        static readonly Brush blueBar=A.Grad("#228ABF","#64EEFF",0);
        static readonly Brush orangeBar=A.Grad("#BF6037","#FFBC82",0);
        static readonly string[] Actions={"refresh","settings","collapse","exit"};
        public Meter()
        {
            UseLayoutRounding=true;Focusable=false;SnapsToDevicePixels=false;
            TextOptions.SetTextRenderingMode(this,TextRenderingMode.Grayscale);
            TextOptions.SetTextFormattingMode(this,TextFormattingMode.Ideal);
            ToolTipService.SetInitialShowDelay(this,450);
            ToolTipService.SetShowDuration(this,16000);
            MouseMove+=Motion;
            MouseLeave+=(s,e)=>{if(hover!=""){hover="";InvalidateVisual();}};
            MouseRightButtonUp+=(s,e)=>{if(!Moving&&Command!=null)Command("settings");e.Handled=true;};
            MouseLeftButtonDown+=Begin;
            MouseLeftButtonUp+=End;
            LostMouseCapture+=(s,e)=>{if(pressed!=""){pressed="";if(Moving&&FinishDrag!=null)FinishDrag(false);Moving=false;}};
            LayoutMeter();
        }
        internal static string Age(long seconds)
        {
            if(seconds<0)return "时间异常";
            if(seconds<60)return "刚刚";
            if(seconds<3600)return (seconds/60)+" 分钟前";
            if(seconds<86400)return (seconds/3600)+" 小时前";
            return (seconds/86400)+" 天前";
        }
        internal static string Kind(Snapshot s)
        {
            if(s.Source==TeamProbe.Source)return "后台";
            if(s.Source=="Claude Code 状态行")return "状态行";
            if(s.Source.Contains("上次读数"))return "上次";
            if(s.Source.Contains("用量页"))return "用量页";
            return "";
        }
        internal static Limit Primary(Snapshot s,bool code)
        {
            var main=s.Items.Where(v=>code?v.Group=="Codex":v.Group==TeamUsage.Group).ToList();
            if(main.Count==0)return code?s.Items.FirstOrDefault():null;
            return main.FirstOrDefault(v=>v.Label==TeamUsage.Session)??(code?main[0]:main.FirstOrDefault(v=>v.Label==TeamUsage.Week));
        }
        internal static string RowName(Limit v)
        {
            if(v.Group==TeamUsage.Group)
            {
                if(v.Label==TeamUsage.Session)return "本轮 5 小时";
                if(v.Label==TeamUsage.Week)return "全模型周";
                return v.Label;
            }
            return v.Group=="Codex"||v.Group=="Claude Code"?v.Label:v.Group+" "+v.Label;
        }
        internal string StateOf(Snapshot s)
        {
            if(s.Items.Count==0)return s.Message;
            if(s.Source.Contains("更新时间未知"))return "更新时间未知";
            string which=Kind(s);
            string f=which=="上次"?"上次 ":s.Failed?"查询失败 ":which=="用量页"?"用量页 ":which=="后台"?"后台同步  ":which=="状态行"?"状态行  ":"";
            if(s.Stale(Clock))f=which=="上次"?"上次同步  ":s.Failed?"读取失败  ":"旧值  ";
            return f+Age(Clock-s.Seen);
        }
        internal static int Rows(Snapshot s){return Math.Max(1,Math.Min(5,s.Items.Count));}
        internal double HeightOf(Snapshot s){return 41+Rows(s)*48+6;}
        internal bool HasForecast {get{return News.Enabled&&News.Forecast!=null&&News.Forecast.Active;}}
        internal double CodeTop{get{return HasForecast?115:53;}}
        internal double TeamTop{get{return CodeTop+HeightOf(Code);}}
        internal double CliTop{get{return TeamTop+HeightOf(Desktop);}}
        internal void LayoutMeter()
        {
            Width=View==Surface.Orb?OrbSize:PanelSize;
            Height=View==Surface.Orb?OrbSize:View==Surface.Settings?492:View==Surface.News?438:
                !ShowClaude?TeamTop+13:CliTop+(Claude.Items.Count==0||Kind(Desktop)=="状态行"?45:HeightOf(Claude)+7);
            if(!String.IsNullOrEmpty(hover))ToolTip=Hint(hover);
            InvalidateVisual();
        }
        public string Hit(Point p)
        {
            if(View==Surface.Orb)
            {
                if((News.Unread||HasForecast)&&(p-new Point(109,24)).Length<11)return "news";
                return (p-new Point(66,66)).Length<=61?"orb":"";
            }
            if(p.Y>=9 && p.Y<50)
            {
                if(p.X>=222 && p.X<350)
                {
                    int i=(int)((p.X-222)/32);
                    if((View==Surface.Settings||View==Surface.News) && i==1)return "back";
                    return Actions[i];
                }
                if(View==Surface.Panel&&p.X>=142&&p.X<222)return "news";
                if(View==Surface.News&&p.X>=145&&p.X<220)return "xsearch";
                if(p.X<222)return "move";
            }
            if(View==Surface.News)return HitNews(p);
            if(View==Surface.Settings)
            {
                if(p.Y>=62&&p.Y<122)return "startup";
                if(p.Y>=122&&p.Y<182)return "teamSync";
                if(p.Y>=182&&p.Y<242)return "auto";
                if(p.Y>=242&&p.Y<302)return "openPanel";
                if(p.Y>=302&&p.Y<362)return "resetNews";
                if(p.Y>=362&&p.Y<422)return "showClaude";
                if(p.Y>=430&&p.Y<=479)return p.X<180?"home":"back";
                return "";
            }
            if(HasForecast&&p.Y>=63&&p.Y<84&&p.X>=206&&p.X<=334)return "credit";
            if(HasForecast&&p.Y>=58&&p.Y<CodeTop&&p.X>=17&&p.X<=343)return "forecast";
            if(p.Y>=CodeTop&&p.Y<(ShowClaude?CliTop:TeamTop))return p.Y<TeamTop?"code":"team";
            return "";
        }
        internal string Hint(string action)
        {
            if(action.StartsWith("item:"))return StoryTip(action.Substring(5));
            if(action=="refresh"&&View==Surface.News)return "只刷新公开重置消息，不查个人额度。各源最短间隔 5 分钟。";
            switch(action)
            {
                case "forecast":return News.Forecast==null?"":News.Forecast.Tip(Clock)+"\n点击查看预测依据与原帖";
                case "list":return "返回重置消息";
                case "news":return HasForecast?News.Forecast.Tip(Clock)+"\n点击查看重置消息":News.Unread?"有新的重置消息，单击查看":"查看重置线索、时效和原帖";
                case "resetNews":return "在悬浮球运行时查询公开消息，包括未确认的传闻。\n结合 Tibo 的公开帖文与历史数据推算重置时间。\n使用 X 公开转录、OpenAI 社区、重置记录与中英文新闻。\n停止后不再发起消息查询，不影响账号读数。";
                case "health":return News.Health;
                case "xsearch":return "在默认浏览器查看 X 的最新重置讨论，可能需要登录。\n只发送选定产品的固定检索词，不包含用量或账号。";
                case "credit":return "数据来源 · 点击在浏览器打开 codex-reset.com";
                case "prev":return "上一页";
                case "next":return "下一页";
                case "orb":return (HasForecast?News.Forecast.Tip(Clock)+"\n\n":"")+(News.Unread?"有新的重置消息，点亮点查看\n":"")+"剩余额度\n"+Short(Code,true)+(ShowClaude?"\n"+Short(Desktop,false)+"\n底部显示两行中更早的重置倒计时。":"")+"\n单击展开，拖动移位，右键设置";
                case "refresh":return "重新读取用量。Codex 每 30 秒最多查询一次。"+
                    (TeamSync&&ShowClaude?"\nClaude 每分钟最多查询一次。":"");
                case "settings":return "设置";
                case "collapse":return "收起为悬浮球";
                case "move":return "拖动窗口，单击收起";
                case "exit":return "退出本次运行";
                case "startup":return "登录 Windows 后自动打开悬浮球";
                case "teamSync":return "通过官方 Claude Code 读取订阅额度，自动识别套餐。\n"+
                    "有桌面账号时须匹配同一工作区。没装 Desktop 可单用 CLI。\n"+
                    "不会发送模型消息或更改 API 配置。"+SyncDetails();
                case "showClaude":return "关闭后仅显示 Codex，暂停 Claude 账号和桌面读取。公开消息由「重置提醒」单独控制。";
                case "auto":return "仅在受支持的 Claude Desktop 订阅用量页尝试刷新";
                case "openPanel":return "切换下次启动时的显示形式";
                case "home":return "移回主屏右上角";
                case "back":return "返回额度面板";
                case "team":return Desktop.Source+Stamp(Desktop)+(TeamSync?SyncDetails():
                    "\n可打开桌面端 Settings → Usage，或在悬浮球设置中开启「Claude 后台同步」。");
                case "code":return Code.Source+Stamp(Code)+"\n数字显示剩余比例，右侧为倒计时和本机重置时刻。";
            }
            return null;
        }
        string SyncDetails()
        {
            if(!TeamSync)return "";
            if(SyncBusy)return "\n正在查询当前订阅用量…";
            string detail=SyncError!=""?"\n"+SyncError+"，回到可用的桌面来源或状态行。":"\n已开启后台同步，每 5 分钟查询一次。";
            if(NextTeam>Clock)detail+=" 下次约在 "+DateTimeOffset.FromUnixTimeSeconds(NextTeam).ToLocalTime().ToString("HH:mm:ss")+"。";
            return detail;
        }
        static string Stamp(Snapshot s)
        {
            return s.Items.Count>0&&s.Seen>0?"   "+DateTimeOffset.FromUnixTimeSeconds(s.Seen).ToLocalTime().ToString("MM/dd HH:mm"):"";
        }
        string Short(Snapshot s,bool code)
        {
            var v=Primary(s,code);
            return (code?"Codex":"Claude"+(s.Plan==""?"":" "+s.Plan))+(v!=null?"   "+RowName(v)+"   "+v.Remaining(Clock)+"   "+v.Countdown(Clock):"")+"   "+StateOf(s);
        }
        void Begin(object sender,MouseButtonEventArgs e)
        {
            down=e.GetPosition(this);pressed=Hit(down);Moving=false;
            if(pressed=="")return;
            CaptureMouse();
            if((pressed=="orb"||pressed=="move") && StartDrag!=null) StartDrag(down);
            e.Handled=true;
        }
        void Motion(object sender,MouseEventArgs e)
        {
            Point point=e.GetPosition(this);
            if(pressed!=""&&e.LeftButton==MouseButtonState.Pressed && (pressed=="orb"||pressed=="move"))
            {
                if(!Moving && (point-down).Length>=5){Moving=true;ToolTip=null;Cursor=Cursors.SizeAll;}
                if(Moving&&Drag!=null)Drag();
                return;
            }
            string k=Hit(point);
            if(k!=hover)
            {
                hover=k;Cursor=k=="move"?Cursors.SizeAll:k==""||k=="team"||k=="code"?Cursors.Arrow:Cursors.Hand;
                ToolTip=Hint(k);InvalidateVisual();
            }
        }
        void End(object sender,MouseButtonEventArgs e)
        {
            string k=pressed;pressed="";bool moved=Moving;Moving=false;
            string hit=Hit(e.GetPosition(this));
            ReleaseMouseCapture();
            if(moved){if(FinishDrag!=null)FinishDrag(true);}
            else if(k!=""&&hit==k&&Command!=null&&k!="team"&&k!="code")Command(k);
            hover="";ToolTip=null;InvalidateVisual();e.Handled=true;
        }
        static void SmallClock(DrawingContext d,double x,double y,string color)
        {
            d.DrawEllipse(null,A.P(color,1.1),new Point(x,y),4.3,4.3);
            A.Rule(d,color,x,y,x,y-2.6,1.05);A.Rule(d,color,x,y,x+2,y+1,1.05);
        }
        string ColorFor(Snapshot s,Limit l,bool blue)
        {
            if(l==null||!l.Left.HasValue||l.Expired(Clock))return A.Muted;
            if(s.Stale(Clock))return blue?"#90BED4":"#DAAE95";
            if(l.Left<=5)return A.Risk;
            return blue?A.Code:A.Team;
        }
        void Ring(DrawingContext d,Snapshot s,bool blue)
        {
            var l=Primary(s,blue);
            bool valid=l!=null&&l.Left.HasValue&&!l.Expired(Clock);
            string color=ColorFor(s,l,blue);
            double ratio=valid?Math.Max(0,Math.Min(1,l.Left.Value/100d)):0;
            double r=blue?54.5:47.8;
            const double start=116,span=308;
            if(!s.Stale(Clock) && ratio>0)
                A.Arc(d,A.P(blue?"#2044D7FF":"#1EFF994D",8),66,66,r,start,span*ratio);
            if(blue)
            {
                for(int i=0;i<52;i++)
                {
                    double a=start+(i+.5)*span/52;
                    double len=(i%5)==0?5.1:3.7;
                    bool lit=ratio*52>i;
                    d.DrawLine(A.P(lit?color:"#294457",2.15),A.Polar(66,66,r-len/2,a),A.Polar(66,66,r+len/2,a));
                }
            }
            else
            {
                A.Arc(d,A.P("#2D4052",3.3),66,66,r,start,span);
                if(ratio>0)A.Arc(d,A.P(color,3.3),66,66,r,start,span*ratio);
                if(ratio>0&&!s.Stale(Clock))d.DrawEllipse(A.B("#FFF4DC"),null,A.Polar(66,66,r,start+span*ratio),1.75,1.75);
            }
            if(blue&&!ShowClaude)
            {
                A.Mark(d,true,45,42,6.2,color);
                A.Label(d,"Codex",72,42,11.5,A.Ink,1,true);
                string one=valid?l.Remaining(Clock):"—";
                A.Label(d,one,66,64,one.Length>3?21:26,valid?A.Ink:A.Soft,1,true,79,true);
                string period=l==null?"剩余":l.Label+"剩余";
                A.Label(d,s.Stale(Clock)?"上次读数":period,66,82,10.6,A.Soft,1,false,69);
                return;
            }
            double y=blue?53.2:79;
            A.Mark(d,blue,39.5,y,6.15,color);
            string val=valid?l.Remaining(Clock):"—";
            A.Label(d,val,66,y+.3,val.Length>3?16:19.5,valid?A.Ink:A.Soft,1,true,40,true);
            string id=(l==null?"":l.Label);
            string unit=id=="5 小时"?"5h":id=="7 天"||id==TeamUsage.Week?"7d":"";
            if(!valid&&l!=null&&l.Expired(Clock))unit="待";
            else if(valid && s.Stale(Clock))unit="旧";
            if(valid && Kind(s)=="上次"&&!s.Stale(Clock))SmallClock(d,92,y,color);
            else A.Label(d,unit,93,y,10,unit=="旧"?A.Warn:color,1,true,15);
        }
        internal void PaintOrb(DrawingContext d)
        {
            var c=new Point(66,66);
            for(int i=0;i<4;i++)d.DrawEllipse(A.B("#16000000"),null,new Point(66,67.5),64-i,64-i);
            d.DrawEllipse(edge,null,c,61,61);
            d.DrawEllipse(caseBody,null,c,60,60);
            d.DrawEllipse(A.B("#071420"),A.P("#526E83",.65),c,58.4,58.4);
            d.DrawEllipse(lens,A.P("#2C4C5F",.9),c,43.5,43.5);
            A.Arc(d,A.P("#534DD9FF",.85),66,66,43.4,203,127);
            if(ShowClaude)
            {
                A.Rule(d,A.Line,32,66,100,66,.8);
                A.Label(d,"剩余",66,34.1,10.6,A.Soft,1);
                Ring(d,Desktop,false);
            }
            Ring(d,Code,true);
            bool on=hover=="orb";
            DrawNext(d);
            string chevron=on?A.Code:"#AACCDD";
            A.Rule(d,chevron,61,115,66,119,1.7);A.Rule(d,chevron,66,119,71,115,1.7);
            if(on)d.DrawEllipse(null,A.P("#995FE6FF",1.4),c,61.5,61.5);
            if(News.Unread)
            {
                A.Dot(d,"#0B1822",109,24,8.7);A.Dot(d,"#FEBA63",109,24,6.2);
                A.Dot(d,"#FFF2CC",108,22.8,2.1);
            }
            else if(HasForecast)
            {
                A.Dot(d,"#0B1822",109,24,9.4);
                PredictionMark(d,109,24,6.3);
            }
        }
        void DrawNext(DrawingContext d)
        {
            var a=Primary(Code,true);var b=ShowClaude?Primary(Desktop,false):null;
            long ca=a==null||!a.Reset.HasValue||a.Expired(Clock)?long.MaxValue:a.Reset.Value;
            long cb=b==null||!b.Reset.HasValue||b.Expired(Clock)?long.MaxValue:b.Reset.Value;
            long first=Math.Min(ca,cb);
            if(first==long.MaxValue)
            {
                A.Label(d,Busy||SyncBusy?"读取中":"待同步",66,98,9.5,A.Muted,1);return;
            }
            var t=TimeSpan.FromSeconds(first-Clock);
            string value=t.TotalDays>=1?t.Days+"d "+t.Hours.ToString("00")+"h":t.TotalHours>=1?
                t.Hours+"h "+t.Minutes.ToString("00")+"m":Math.Max(1,(int)Math.Ceiling(t.TotalMinutes))+"m";
            string col=ca<=cb?ColorFor(Code,a,true):ColorFor(Desktop,b,false);
            A.Label(d,value,66,98,11.2,col,1,true,54,true);
        }
        static void Progress(DrawingContext d,Limit item,bool code,bool old,long t,double x,double y,double width)
        {
            var bounds=new Rect(x,y-2.3,width,4.6);
            d.DrawRoundedRectangle(A.B(A.Track),null,bounds,2.3,2.3);
            if(item.Expired(t)||!item.Left.HasValue||item.Left<=0)return;
            Brush fill=old?A.B(code?"#729FB8":"#BB9683"):item.Left<=5?A.B(A.Risk):(code?blueBar:orangeBar);
            double w=Math.Min(width,Math.Max(2,width*item.Left.Value/100.0));
            d.DrawRoundedRectangle(fill,null,new Rect(x,y-2.3,w,4.6),2.3,2.3);
            for(int i=1;i<10;i++)A.Rule(d,"#CF0D1D2C",x+width*i/10,y-2.4,x+width*i/10,y+2.4,1);
        }
        string When(Limit v)
        {
            if(v.Expired(Clock))return "等待确认新额度";
            if(!v.Reset.HasValue)return "重置时间未知";
            var local=DateTimeOffset.FromUnixTimeSeconds(v.Reset.Value).ToLocalTime();
            var today=DateTimeOffset.FromUnixTimeSeconds(Clock).ToLocalTime().Date;
            string day=local.Date==today?"今天":local.Date==today.AddDays(1)?"明天":
                local.ToString("MM/dd ddd",CultureInfo.GetCultureInfo("zh-CN"));
            return (v.Approximate?"约 ":"")+day+" "+local.ToString("HH:mm");
        }
        void Section(DrawingContext d,Snapshot s,int which,double y)
        {
            bool code=which==0;
            string col=code?A.Code:A.Team;
            double center=y+19;
            A.Mark(d,code,31,center,8.6,col);
            A.Label(d,code?"Codex":which==1?"Claude":"Claude Code CLI",49,center-.4,15,A.Ink,0,true);
            if(which==1)
            {
                string plan=s.Plan!=""?s.Plan:TeamSync?"待核对":"桌面端";
                A.Label(d,plan,106,center+1,11.5,col,0,true,69);
            }
            bool old=s.Stale(Clock);
            string state=s.Items.Count>5?"另有 "+(s.Items.Count-5)+" 个窗口":StateOf(s);
            bool failedPage=which==1&&PageRefreshFailed&&Kind(s)=="用量页";
            bool failedSync=which==1&&TeamSync&&SyncError!=""&&!SyncBusy;
            if(failedPage)state="请在用量页点刷新";
            if(failedSync)state=s.Items.Count>0?(Kind(s)=="状态行"?"状态行 · ":"桌面读数 · ")+Age(Clock-s.Seen):SyncError;
            if(which==1&&SyncBusy)state="正在查询额度…";
            if(which==1&&s.Plan=="Free")state="无可核验的订阅额度";
            A.Label(d,state,335,center,11.5,(old||s.Failed||failedPage||failedSync)?A.Warn:A.Soft,2,false,which==1?154:172);
            if(s.Items.Count==0)
            {
                string cue=SyncBusy?"正在通过 Claude Code 读取订阅额度":
                    s.Plan!=""||s.Message=="API Key"||s.Message=="Console"?s.Source:
                    failedSync?"请核对登录账号、工作区及用量页":"打开 Claude 桌面端 Settings → Usage 同步";
                A.Label(d,which==1?cue:s.Source,25,y+57,12,A.Soft,0,false,280);
                A.Label(d,"—",335,y+57,17,A.Muted,2);
            }
            for(int i=0;i<Math.Min(s.Items.Count,5);i++)
            {
                var v=s.Items[i];double row=y+50+48*i;
                string color=ColorFor(s,v,code);
                A.Label(d,RowName(v),25,row,13,A.Ink,0,false,110);
                A.Label(d,"已用 "+v.Used(Clock),25,row+18,11.5,A.Muted);
                A.Label(d,v.Remaining(Clock),214,row-1,19.5,color,2,true,72,true);
                Progress(d,v,code,old,Clock,122,row+18,92);
                A.Label(d,v.Countdown(Clock),335,row,v.Expired(Clock)?13:15.5,v.Expired(Clock)?A.Warn:A.Ink,2,true,108,true);
                A.Label(d,When(v),335,row+18,11.2,A.Soft,2,false,115);
            }
        }
        void Toggle(DrawingContext d,string name,double y,string title,string sub,bool yes,bool enabled=true)
        {
            if(hover==name)A.Box(d,"#1C3446",16,y-26,328,53,10);
            A.Label(d,title,26,y-9,13.5,A.Ink,0,true);
            A.Label(d,sub,26,y+12,11.5,enabled?A.Soft:A.Warn,0,false,250);
            A.Box(d,yes?"#19667E":"#344A5E",298,y-10,36,20,10);
            A.Dot(d,yes?A.Code:A.Soft,yes?324:308,y,7);
        }
        void Options(DrawingContext d)
        {
            bool on=Startup==LoginState.On;
            string start=on?"登录此 Windows 账户时自动打开":
                Startup==LoginState.Off?"登录时不自动启动":Startup==LoginState.Blocked?"已在 Windows 启动应用中禁用":
                Startup==LoginState.Conflict?"同名快捷方式指向其他程序，未改动":"无法访问启动文件夹";
            Toggle(d,"startup",91,"开机自启",start,on,Startup==LoginState.On||Startup==LoginState.Off);
            string syncText=!ShowClaude?"Claude 已隐藏，暂停查询":!TeamSync?"开启后约每 5 分钟查询，无需打开用量页":
                SyncBusy?"正在核对账号和套餐…":
                SyncError!=""?SyncError+" · 请查看用量页":
                NextTeam>Clock?"每 5 分钟查询 · 下次约 "+DateTimeOffset.FromUnixTimeSeconds(NextTeam).ToLocalTime().ToString("HH:mm"):
                "通过 Claude Code 查询订阅额度";
            Toggle(d,"teamSync",151,"Claude 后台同步",syncText,TeamSync,SyncError==""||SyncBusy);
            Toggle(d,"auto",211,"刷新 Claude 用量页",ShowClaude?"仅在桌面用量页打开时，每 5 分钟尝试刷新":"Claude 已隐藏，暂停刷新",AutoPage);
            Toggle(d,"openPanel",271,"启动时展开",OpenPanel?"下次直接显示详细额度":"下次以悬浮球显示",OpenPanel);
            Toggle(d,"resetNews",331,"重置提醒",News.Enabled?"含 Tibo 时间预测 · 未确认线索提醒一次":"关闭联网检查及弹窗，已读记录保留",News.Enabled);
            Toggle(d,"showClaude",391,"显示 Claude",ShowClaude?"自动识别套餐，关闭后仅显示 Codex":"已暂停读取，开启后恢复原设置",ShowClaude);
            A.Rule(d,A.Line,25,424,335,424);
            A.Box(d,hover=="home"?"#234258":"#172F43",23,436,150,34,10);
            A.Box(d,hover=="back"?"#225568":"#174152",185,436,151,34,10);
            A.Label(d,"移回主屏",98,453,12.5,A.Soft,1,true);
            A.Label(d,"返回额度面板",260,453,12.5,A.Code,1,true);
        }
        internal void PaintPanel(DrawingContext d)
        {
            var frame=new Rect(6,5,348,Height-12);
            for(int j=0;j<4;j++)d.DrawRoundedRectangle(A.B("#15000000"),null,new Rect(1+j,2+j,358-2*j,Height-3-j*2),25-j,25-j);
            d.DrawRoundedRectangle(body,new Pen(rim,1.1),frame,20,20);
            d.PushClip(new RectangleGeometry(frame,20,20));
            d.DrawRectangle(reflection,null,new Rect(6,5,348,48));d.Pop();
            A.OrbMark(d,33,29.5,9);
            bool set=View==Surface.Settings,inbox=View==Surface.News;
            A.Label(d,set?"悬浮球设置":inbox?"重置消息":"剩余额度",52,29,15.5,A.Ink,0,true);
            if(!set&&!inbox)NewsButton(d);
            if(inbox)
            {
                A.Box(d,hover=="xsearch"?"#21445A":"#163444",148,16,68,27,12);
                A.Label(d,"搜 X",176,29,12,A.Code,1,true);
                A.Rule(d,A.Code,194,33,201,26,1);A.Rule(d,A.Code,195,26,201,26,1);A.Rule(d,A.Code,201,26,201,32,1);
            }
            for(int i=0;i<Actions.Length;i++)
            {
                string k=(set||inbox)&&i==1?"back":Actions[i];double x=238+32*i;
                if(k=="refresh"&&(inbox?News.Busy:Busy||SyncBusy))
                {
                    for(int j=-1;j<=1;j++)A.Dot(d,A.Code,x+j*5,30,1.35);
                }
                else A.ButtonIcon(d,k,x,30,k==hover);
            }
            A.Rule(d,"#315166",22,52.5,338,52.5);
            if(set)Options(d);
            else if(inbox)PaintNews(d);
            else
            {
                if(HasForecast)PaintStrip(d,News.Forecast);
                Section(d,Code,0,CodeTop);
                if(ShowClaude)
                {
                A.Rule(d,A.Line,25,TeamTop,335,TeamTop);
                Section(d,Desktop,1,TeamTop);A.Rule(d,A.Line,25,CliTop,335,CliTop);
                if(Claude.Items.Count==0||Kind(Desktop)=="状态行")
                {
                    A.Label(d,"Claude Code CLI",25,CliTop+18,12,A.Soft,0,true);
                    string name=Kind(Desktop)=="状态行"?Desktop.Plan+" · 状态行已连接":Claude.Message=="API Key"?"API Key  ·  仅命令行":
                        Kind(Desktop)=="后台"&&Desktop.Plan!=""?Desktop.Plan+" · 已同步":Claude.Message;
                    A.Label(d,name,335,CliTop+18,11.8,A.Soft,2,false,193);
                }
                else Section(d,Claude,2,CliTop);
                }
            }
            if(!String.IsNullOrEmpty(Notice))
            {
                A.Box(d,"#102C3C",14,10,205,36,10);
                A.Label(d,Notice,25,28.5,12,A.Code,0,true,181);
            }
        }
        internal void Draw(DrawingContext d)
        {
            if(View==Surface.Orb)PaintOrb(d);else PaintPanel(d);
        }
        protected override void OnRender(DrawingContext d)
        {
            A.Dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;Draw(d);
        }
    }
}
