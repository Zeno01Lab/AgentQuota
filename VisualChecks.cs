using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AgentQuota
{
    // Compiled only into CheckWindow. Fixture values cannot be selected in AgentQuota.
    internal static class VisualChecks
    {
        internal static void Load(Meter m,long t,bool old)
        {
            m.Clock=t;m.Busy=false;m.AutoPage=true;m.Startup=LoginState.On;
            m.Code=new Snapshot{Seen=t-18,Source="Codex CLI",Items={
                new Limit{Group="Codex",Label="7 天",Left=79,Reset=t+2*86400+9*3600+1500}}};
            m.Desktop=new Snapshot{Plan="Team",Seen=old?t-2088:t-65,Source=old?"桌面 Team · 上次读数":"Claude 桌面 · 用量页",Items={
                new Limit{Group=TeamUsage.Group,Label=TeamUsage.Session,Left=27,Reset=t+6725},
                new Limit{Group=TeamUsage.Group,Label=TeamUsage.Week,Left=71,Reset=t+2*86400+8*3600},
                new Limit{Group=TeamUsage.Group,Label=TeamUsage.Fable,Left=18,Reset=t+2*86400+8*3600}}};
            m.Claude=Readers.ShowClaude("API Key",null);
            m.LayoutMeter();
        }
        internal static List<ResetStory> Inbox(Meter m,long t)
        {
            m.News=new ResetDesk(null,true,t);
            var posts=new FeedResult{Feed=new ResetFeed("tibo","X","",300)};
            posts.Stories.Add(new ResetStory{Feed="tibo",At=t-230,Product="Codex",Kind="hint",
                Link="https://x.com/thsottiaux/status/1000000000000000011",Note="提到重置按钮，未承诺重置或给出时间"});
            posts.Stories.Add(new ResetStory{Feed="tibo",At=t-800000,Product="Codex",Kind="plan",Until=t-750000,
                Link="https://x.com/thsottiaux/status/1000000000000000012",Note="帖文预告次日重置，请核对适用范围"});
            var track=new FeedResult{Feed=new ResetFeed("track","Tracker","",900)};
            track.Stories.Add(new ResetStory{Feed="track",At=t-590,Product="Claude",Kind="card",Until=t+36000,
                Link="https://x.com/claudeai/status/1000000000000000013",Note="符合条件的用户可手动使用一次重置，请到 Usage 核对。"});
            track.Stories.Add(new ResetStory{Feed="track",At=t-210000,Product="ChatGPT",Kind="report",
                Link="https://x.com/OpenAI/status/1000000000000000014",Note="公开报道提到调整，请核对自己的额度。"});
            return m.News.Accept(new[]{posts,track},t,false);
        }
        static byte[] Png(DrawingVisual visual,int width,int height,double scale)
        {
            var img=new RenderTargetBitmap((int)Math.Round(width*scale),(int)Math.Round(height*scale),96*scale,96*scale,PixelFormats.Pbgra32);
            img.Render(visual);
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(img));
            using(var data=new MemoryStream()){enc.Save(data);return data.ToArray();}
        }
        internal static void Icon(string name)
        {
            using(var stream=File.Create(name))
            using(var writer=new BinaryWriter(stream))
            {
                int[] sizes={16,24,32,48,64,128,256};
                writer.Write((short)0);writer.Write((short)1);writer.Write((short)sizes.Length);
                int offset=6+16*sizes.Length;
                var bytes=new List<byte[]>();
                foreach(var n in sizes)
                {
                    var v=new DrawingVisual();
                    using(var dc=v.RenderOpen())
                    {
                        dc.DrawEllipse(Art.B("#0A1D2B"),null,new Point(32,32),31,31);
                        Art.OrbMark(dc,32,32,23.5);
                    }
                    byte[] b=Png(v,64,64,n/64d);
                    writer.Write((byte)(n%256));writer.Write((byte)(n%256));
                    writer.Write((short)0);writer.Write((short)1);writer.Write((short)32);
                    writer.Write(b.Length);writer.Write(offset);offset+=b.Length;bytes.Add(b);
                }
                foreach(var a in bytes)writer.Write(a);
            }
        }
        static void Paint(DrawingContext d,Meter m,Surface v,double x,double y)
        {
            m.View=v;m.LayoutMeter();d.PushTransform(new TranslateTransform(x,y));m.Draw(d);d.Pop();
        }
        // Read-only rendering of the public news views. --live requests public feeds with no user cache.
        internal static void RenderPublic(string file,double scale,string inbox)
        {
            Art.Dpi=scale;
            var visual=new DrawingVisual();var m=new Meter();
            long t=Data.Now();m.Clock=t;
            bool requestPublic=inbox=="--live";
            using(var desk=new ResetDesk(requestPublic?null:inbox,true,t))
            using(var d=visual.RenderOpen())
            {
                if(requestPublic)
                {
                    var batch=System.Threading.Tasks.Task.WhenAll(ResetFeed.Create(t).Select(x=>
                        NewsRead.Fetch(x,System.Threading.CancellationToken.None))).GetAwaiter().GetResult();
                    t=Data.Now();m.Clock=t;desk.Accept(batch,t,true);
                    Console.WriteLine(desk.Summary(t));
                    if(desk.Forecast!=null)Console.WriteLine(desk.Forecast.Tip(t));
                }
                m.News=desk;m.NewsFilter=1;
                if(desk.Forecast==null)throw new InvalidOperationException("No available forecast in the supplied public inbox.");
                d.DrawRectangle(Art.Grad("#081420","#142941",15),null,new Rect(0,0,790,544));
                Art.Label(d,"Codex 重置预测",28,32,19,Art.Ink,0,true);
                Art.Label(d,"未确认   /   "+ResetForecast.Local(t)+"  本地快照",760,33,12.5,Art.Warn,2,true);
                Art.Label(d,"01    重置消息  ·  GPT",28,68,13,Art.Code,0,true);
                Art.Label(d,"02    预测依据  ·  在悬浮球中点日期查看 X 原帖",420,68,13,Art.Code,0,true);
                Paint(d,m,Surface.News,18,82);m.ForecastDetail=true;
                Paint(d,m,Surface.News,410,82);
            }
            File.WriteAllBytes(file,Png(visual,790,544,scale));
        }
        internal static void Render(string file,double scale)
        {
            Art.Dpi=scale;
            var visual=new DrawingVisual();var m=new Meter();
            long t=new DateTimeOffset(2034,8,24,9,0,0,TimeZoneInfo.Local.GetUtcOffset(new DateTime(2034,8,24))).ToUnixTimeSeconds();
            using(var d=visual.RenderOpen())
            {
                d.DrawRectangle(Art.B("#DEE8F1"),null,new Rect(0,0,1287,726));
                d.DrawRectangle(Art.Grad("#182D40","#09121F",82),null,new Rect(0,0,179,726));
                Art.Label(d,"悬浮球",89,24,14,Art.Ink,1,true);
                Load(m,t,false);Paint(d,m,Surface.Orb,23,55);
                Art.Label(d,"用量页已打开",89,201,12,Art.Soft,1);
                Load(m,t,true);var list=Inbox(m,t);Paint(d,m,Surface.Orb,23,241);
                Art.Label(d,"离页后标记旧值",89,390,12,Art.Soft,1);
                Art.Label(d,"开启后的读数",204,24,14,"#183245",0,true);
                Art.Label(d,"默认设置",565,24,14,"#183245",0,true);
                m.TeamSync=true;m.NextTeam=t+235;m.Desktop.Seen=t-65;m.Desktop.Source=TeamProbe.Source;
                Paint(d,m,Surface.Panel,190,39);
                m.TeamSync=false;m.NextTeam=0;
                Paint(d,m,Surface.Settings,554,39);
                Art.Label(d,"重置消息",932,24,14,"#183245",0,true);
                Paint(d,m,Surface.News,918,39);
                Art.Label(d,"界面测试图，数字与消息仅用于检查排版。",929,599,11.5,"#476579");
                d.PushTransform(new TranslateTransform(190,545));new NewsNotice(list).Paint(d);d.Pop();
                d.PushTransform(new TranslateTransform(554,545));new NewsNotice(new List<ResetStory>{list[0]}).Paint(d);d.Pop();
                Art.Label(d,"单击进入消息页，右上角可直接关闭提醒。",934,528,12.5,"#1F435B",0,true);
                Art.Label(d,"提前线索只提醒一次，不会改写实际额度。",934,553,12.5,"#1F435B");
            }
            File.WriteAllBytes(file,Png(visual,1287,726,scale));
        }
    }
}
