using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Forms=System.Windows.Forms;

namespace AgentQuota
{
    internal sealed partial class Viewer
    {
        Window notice;
        long hideAt;
        internal static string SearchLink(int filter)
        {
            string product=filter==2?"(Claude OR Anthropic)":"(Codex OR ChatGPT OR GPT)";
            string query=product+" (\"limit reset\" OR \"limits reset\" OR \"usage reset\" OR \"reset button\" OR \"resetting limits\" OR \"reset card\" OR 额度重置 OR 重置额度 OR 额度回满 OR 重置卡) -password -密码 -filter:retweets";
            return "https://x.com/search?q="+Uri.EscapeDataString(query)+"&src=typed_query&f=live";
        }
        internal bool NewsAction(string cmd)
        {
            if(String.IsNullOrEmpty(cmd))return false;
            if(cmd=="news"){meter.ForecastDetail=false;SetView(Surface.News);return true;}
            if(cmd=="forecast"&&meter.News.Forecast!=null)
            {
                SetView(Surface.News);meter.ForecastDetail=true;meter.NewsPage=0;meter.InvalidateVisual();return true;
            }
            if(meter.View==Surface.News&&(cmd=="list"||cmd=="back"&&meter.ForecastDetail))
            {
                meter.ForecastDetail=false;meter.NewsPage=0;meter.InvalidateVisual();return true;
            }
            if(cmd=="resetNews")
            {
                if(meter.View!=Surface.Settings)return true;
                prefs.NewsEnabled=!meter.News.Enabled;
                meter.News.Enable(prefs.NewsEnabled);
                if(!meter.News.Enabled)DismissNews();
                Hint(meter.News.Enabled?"重置提醒已开启":"已暂停公开消息查询");
                Save();meter.InvalidateVisual();
                if(started&&operational&&meter.News.Enabled)FetchNews(false);
                return true;
            }
            if(cmd=="credit")
            {
                if(operational)try{Process.Start(new ProcessStartInfo("https://codex-reset.com/"){UseShellExecute=true});}
                catch(Exception){Hint("无法打开来源");}
                return true;
            }
            if(meter.View!=Surface.News)return false;
            if(cmd=="refresh")
            {
                if(!meter.News.Enabled)Hint("请先在设置中开启重置提醒");
                else if(meter.News.Busy)Hint("正在检查公开消息");
                else if(!meter.News.Due(Data.Now(),true))Hint("已检查 · 最短间隔 5 分钟");
                else if(operational)FetchNews(true);
                return true;
            }
            if(cmd=="all"||cmd=="gpt"||cmd=="claude")
            {
                meter.ForecastDetail=false;meter.NewsFilter=cmd=="gpt"?1:cmd=="claude"?2:0;
                meter.NewsPage=0;meter.InvalidateVisual();return true;
            }
            if(cmd=="prev"||cmd=="next")
            {
                meter.NewsPage=Math.Min(meter.Pages-1,Math.Max(0,meter.NewsPage+(cmd=="next"?1:-1)));
                meter.InvalidateVisual();return true;
            }
            if(cmd=="xsearch"||cmd.StartsWith("item:",StringComparison.Ordinal))
            {
                if(!operational)return true;
                var story=cmd.StartsWith("item:",StringComparison.Ordinal)?meter.FindStory(cmd.Substring(5)):null;
                string url=cmd=="xsearch"?SearchLink(meter.NewsFilter):story==null?null:NewsRules.Safe(story.Link);
                if(url==null){Hint("来源已变更，请重新查看");return true;}
                try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
                catch(Exception){Hint("无法打开来源");}
                return true;
            }
            return false;
        }
        async void FetchNews(bool manual)
        {
            if(closed||!operational||!meter.News.Enabled||meter.News.Busy)return;
            try
            {
                var task=meter.News.Check(manual,()=>meter.View==Surface.News&&meter.NewsFilter==0&&meter.NewsPage==0);
                meter.InvalidateVisual();
                var alerts=await task;
                if(closed||!meter.News.Enabled||alerts==null)return;
                if(alerts.Count>0)ShowNews(alerts);
                if(manual&&meter.View==Surface.News)Hint(meter.News.Good>0?"已检查公开消息":"暂时无法获取新消息");
                if(meter.News.Forecast==null)meter.ForecastDetail=false;
                meter.NewsPage=Math.Min(meter.NewsPage,meter.Pages-1);
                UpdateCard();
            }
            catch(Exception){if(!closed&&manual)Hint("消息读取失败，请稍后再试");}
        }
        void DismissNews()
        {
            Window old=notice;notice=null;
            if(old!=null)try{old.Close();}catch(InvalidOperationException){}
        }
        internal static Rect NoticeBounds(Rect work,Rect widget,double dpi,double width,double height)
        {
            double w=Math.Min(work.Width,Math.Round(dpi*width)),h=Math.Min(work.Height,Math.Round(dpi*height));
            double gap=6*dpi;
            double x=widget.Left-w-gap,y=widget.Top;
            if(x<work.Left)
            {
                x=widget.Right+gap;
                if(x+w>work.Right){x=widget.Left;y=widget.Bottom+h+gap<=work.Bottom?widget.Bottom+gap:widget.Top-h-gap;}
            }
            return new Rect(Math.Max(work.Left,Math.Min(work.Right-w,x)),
                Math.Max(work.Top,Math.Min(work.Bottom-h,y)),w,h);
        }
        void ShowNews(List<ResetStory> items)
        {
            if(closed||!IsVisible||hwnd==IntPtr.Zero||items.Count==0)return;
            DismissNews();
            var body=new NewsNotice(items);
            var popup=new Window{Owner=this,ShowActivated=false,ShowInTaskbar=false,Topmost=true,
                WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,
                WindowStartupLocation=WindowStartupLocation.Manual,Left=Left,Top=Top,
                Background=Brushes.Transparent,Width=body.Width,Height=body.Height,Content=body,Title="重置消息"};
            notice=popup;hideAt=Data.Now()+16;
            Action place=()=>{
                NativeRect w;
                if(!GetWindowRect(hwnd,out w))return;
                var screen=Forms.Screen.FromHandle(hwnd);
                var rect=NoticeBounds(Placement.Area(screen),new Rect(w.Left,w.Top,w.Right-w.Left,w.Bottom-w.Top),
                    Placement.Scale(screen),body.Width,body.Height);
                var h=new WindowInteropHelper(popup).Handle;
                SetWindowPos(h,IntPtr.Zero,(int)rect.Left,(int)rect.Top,(int)rect.Width,(int)rect.Height,0x0004|0x0010|0x0200);
            };
            popup.SourceInitialized+=(s,e)=>{
                var handle=new WindowInteropHelper(popup).Handle;
                SetStyle(handle,-20,GetStyle(handle,-20)|0x08000000|0x80);place();
            };
            popup.Loaded+=(s,e)=>place();
            popup.MouseLeftButtonUp+=(s,e)=>{
                var hit=e.GetPosition(body);
                bool view=!body.Dismiss(hit);DismissNews();
                if(!closed&&body.Credit(hit)){NewsAction("credit");return;}
                if(view&&!closed){meter.NewsPage=0;meter.NewsFilter=0;meter.ForecastDetail=false;SetView(Surface.News);}
            };
            popup.Closed+=(s,e)=>{if(notice==popup)notice=null;};
            try{popup.Show();}
            catch(Exception){DismissNews();}
        }
    }
}
