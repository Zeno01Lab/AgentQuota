using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using A=AgentQuota.Art;

namespace AgentQuota
{
    internal sealed partial class Meter
    {
        internal ResetDesk News=new ResetDesk(null,false,Data.Now());
        internal int NewsPage,NewsFilter;
        const int PerPage=3;
        List<ResetStory> VisibleItems()
        {
            var items=News.Stories.Where(x=>NewsFilter==0||(NewsFilter==1?x.Product!="Claude":x.Product=="Claude")).ToList();
            var f=News.Forecast;
            if(NewsFilter!=2&&f!=null)
            {
                items.RemoveAll(x=>x.Id==f.Focus.Id);
                items.Insert(0,f.Focus);
            }
            return items;
        }
        internal int Pages {get{return Math.Max(1,(VisibleItems().Count+PerPage-1)/PerPage);}}
        internal ResetStory FindStory(string id)
        {
            var f=News.Forecast;
            if(f!=null)
            {
                if(f.Last.Id==id)return f.Last;
                if(f.Focus.Id==id)return f.Focus;
                if(f.First.Id==id)return f.First;
            }
            return News.Stories.FirstOrDefault(x=>x.Id==id);
        }
        internal static string Tint(ResetStory e)
        {
            if(e.Kind=="withdraw"||e.Kind=="delay")return "#F0B5BF";
            if(e.Kind=="hint"||e.ThirdParty)return "#FFC57D";
            return e.Kind=="card"?"#DBBDFF":e.Kind=="plan"?A.Code:"#75E1C2";
        }
        internal static string Head(ResetStory e)
        {
            return e.Product+"  ·  "+e.Badge;
        }
        static string Qualifier(ResetStory item,long now)
        {
            if(item.Superseded)return "有后续";
            if(!item.Current)return "缓存";
            if(item.Until!=0&&item.Until<now)return "已过期";
            if(!item.Eligible(now))return "历史";
            if(item.Kind=="hint"||item.ThirdParty)return "线索";
            return "新消息";
        }
        string StoryTip(string id)
        {
            var item=FindStory(id);
            if(item==null)return "";
            var content=item.Note;
            for(int i=36;i<content.Length;i+=37)content=content.Insert(i,"\n");
            return Head(item)+"   "+item.When+"  本地\n"+content+"\n"+item.DateNote(Clock)+
                "\n"+item.Source+" · "+(item.Feed=="tibo"?"codex-reset.com":item.Feed=="dune"?"ToolDune":item.Feed=="track"?"Reset Tracker":"查看来源")+
                "\n单击打开原文，不会替你执行重置。";
        }
        string HitNews(Point p)
        {
            if(p.Y>=56&&p.Y<=94)
            {
                if(p.X>=18&&p.X<62)return "all";
                if(p.X>=62&&p.X<111)return "gpt";
                if(p.X>=111&&p.X<172)return "claude";
                return "health";
            }
            if(ForecastDetail&&News.Forecast!=null&&NewsFilter!=2)return HitEvidence(p);
            if(p.Y>=96&&p.Y<375&&p.X>=17&&p.X<=343)
            {
                int i=(int)((p.Y-96)/93);
                if(p.Y>=96+93*i+86)return "";
                var s=VisibleItems().Skip(NewsPage*PerPage+i).FirstOrDefault();
                return s==null?"":News.Forecast!=null&&News.Forecast.Focus==s?"forecast":"item:"+s.Id;
            }
            if(p.Y>=379&&p.Y<=425)
            {
                if(p.X>301&&NewsPage+1<Pages)return "next";
                if(p.X>=221&&p.X<=260&&NewsPage>0)return "prev";
                if(p.X>=16&&p.X<=163)return "credit";
            }
            return "";
        }
        void NewsButton(DrawingContext d)
        {
            string color=News.Unread?A.Warn:News.Enabled?A.Code:A.Soft;
            A.Box(d,hover=="news"?"#21445A":News.Unread?"#3A322C":"#163444",144,16,73,27,12);
            A.Dot(d,color,155,29.5,News.Unread?3.6:2.25);
            A.Label(d,"重置消息",165,29,11.4,color,0,true);
        }
        void Tab(DrawingContext d,int i,double x,double w,string title)
        {
            bool chosen=i==NewsFilter;
            if(chosen)A.Box(d,"#1B4457",x,62,w,25,10);
            A.Label(d,title,x+w/2,74,11.8,chosen?A.Code:A.Soft,1,chosen);
        }
        internal void PaintNews(DrawingContext d)
        {
            NewsPage=Math.Max(0,Math.Min(NewsPage,Pages-1));
            Tab(d,0,19,42,"全部");Tab(d,1,62,45,"GPT");Tab(d,2,109,59,"Claude");
            A.Label(d,News.Summary(Clock),336,74,11.4,News.Enabled&&News.Good==0&&!News.Busy?A.Warn:A.Soft,2,false,160);
            var page=VisibleItems().Skip(NewsPage*PerPage).Take(PerPage).ToList();
            bool detailPage=ForecastDetail&&News.Forecast!=null&&NewsFilter!=2;
            if(detailPage){ForecastEvidence(d,News.Forecast);page.Clear();}
            if(page.Count==0&&!detailPage)
            {
                A.OrbMark(d,180,181,17);
                A.Label(d,!News.Enabled?"联网提醒已关闭":News.Busy?"正在查询公开来源":News.Good==0?"消息源暂不可用":"近两周未匹配到相关消息",
                    180,225,14,A.Ink,1,true);
                A.Label(d,!News.Enabled?"右击悬浮球可在设置中重新开启":"悬停右上角状态可查看各来源的检查结果",180,250,11.5,A.Soft,1);
            }
            for(int i=0;i<page.Count;i++)
            {
                var e=page[i];double y=96+i*93;
                if(News.Forecast!=null&&News.Forecast.Focus==e){ForecastCard(d,News.Forecast,y,false);continue;}
                string col=Tint(e),tag=Qualifier(e,Clock);
                bool hot=hover=="item:"+e.Id;
                A.Box(d,hot?"#1D394B":"#122B3D",18,y,324,85,12);
                A.Box(d,col,19,y+14,3,57,1.5);
                A.Label(d,Head(e),32,y+17,12.7,col,0,true,161);
                A.Label(d,tag+"   "+e.When,329,y+17,11.1,A.Soft,2,false,134);
                A.Label(d,e.Note,32,y+41,12.3,A.Ink,0,false,295);
                A.Label(d,e.Source,32,y+65,10.9,A.Soft,0,false,114);
                string detail=e.Kind=="withdraw"||e.Kind=="delay"?"已停止原预测":e.Until>0?e.DateNote(Clock):e.ThirdParty||e.Kind=="hint"?"待核实 · 查看来源":e.Kind=="card"?"需手动核对":e.Kind=="plan"?"未确认到账":"以个人用量为准";
                A.Label(d,detail,313,y+65,10.9,hot?A.Code:A.Soft,2,false,165);
                A.Rule(d,col,320,y+68,328,y+60,1.1);A.Rule(d,col,321,y+60,328,y+60,1.1);A.Rule(d,col,328,y+60,328,y+67,1.1);
            }
            A.Rule(d,A.Line,21,379,339,379);
            A.Label(d,"Data: codex-reset.com",24,396,11,hover=="credit"?A.Code:A.Soft);
            A.Label(d,"ToolDune · Reset Tracker · 新闻与社区",24,414,10.4,A.Muted,0,false,202);
            if(detailPage)return;
            for(int j=0;j<2;j++)
            {
                double x=j==0?240:318,dir=j==0?-1:1;
                bool ok=j==0?NewsPage>0:NewsPage+1<Pages;
                string color=ok?A.Code:"#456175";
                A.Box(d,hover==(j==0?"prev":"next")?"#224557":"#142C3E",x-14,390,28,28,9);
                A.Rule(d,color,x-dir*2,399,x+dir*2,404,1.6);A.Rule(d,color,x+dir*2,404,x-dir*2,409,1.6);
            }
            A.Label(d,(NewsPage+1)+"/"+Pages,279,404,11.5,A.Soft,1,true);
        }
    }

    // The body opens the inbox. The explicit attribution opens the fixed source URL.
    internal sealed class NewsNotice : FrameworkElement
    {
        readonly List<ResetStory> rows;
        internal NewsNotice(List<ResetStory> items)
        {
            rows=items;Width=354;Height=items.Count>1?158:112;Cursor=Cursors.Hand;
            TextOptions.SetTextRenderingMode(this,TextRenderingMode.Grayscale);
        }
        internal bool Credit(Point p){return p.Y>=Height-27&&p.Y<=Height-9&&p.X>=209&&p.X<=334;}
        internal bool Dismiss(Point p){return p.Y<42&&p.X>=303;}
        internal void Paint(DrawingContext d)
        {
            A.Box(d,"#47000B14",4,5,346,Height-6,17);
            d.DrawRoundedRectangle(A.B("#0D2030"),A.P("#456476",1),new Rect(5,3,344,Height-8),16,16);
            A.OrbMark(d,26,22,8);
            A.Label(d,"重置消息",42,22,13.3,A.Ink,0,true);
            A.Label(d,rows.Count+" 条  ·  点开核对来源",294,22,11.3,A.Soft,2);
            A.Rule(d,A.Soft,317,17,327,27,1.4);A.Rule(d,A.Soft,317,27,327,17,1.4);
            A.Rule(d,A.Line,21,39,332,39);
            for(int i=0;i<Math.Min(2,rows.Count);i++)
            {
                var x=rows[i];double y=54+47*i;
                if(x.Outlook!=null&&x.Outlook.Active)
                {
                    A.Label(d,"Codex 重置预测",22,y,12.7,Meter.Violet,0,true);
                    A.Label(d,"未确认",123,y,11.6,A.Warn,0,true);
                    A.Label(d,x.Outlook.Explicit?"Tibo · 时间更新":"Tibo · X 线索",329,y,10.9,A.Soft,2);
                    A.Label(d,x.Outlook.Range+"  ·  本地",22,y+20,13.3,A.Ink,0,true,305);
                    continue;
                }
                A.Label(d,Meter.Head(x),22,y,12.8,Meter.Tint(x),0,true,139);
                A.Label(d,x.Until>0?x.DateNote(Data.Now()):x.Source+"  "+x.When,329,y,10.7,A.Soft,2,false,168);
                A.Label(d,x.Note,22,y+20,12.1,A.Ink,0,false,305);
            }
            A.Label(d,"个人额度请看实际读数",23,Height-19,10.3,A.Muted);
            A.Label(d,"Data: codex-reset.com  ↗",329,Height-19,10.4,A.Code,2);
        }
        protected override void OnRender(DrawingContext d)
        {
            A.Dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;Paint(d);
        }
    }
}
