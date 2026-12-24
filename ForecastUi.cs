using System;
using System.Windows;
using System.Windows.Media;
using A=AgentQuota.Art;

namespace AgentQuota
{
    internal sealed partial class Meter
    {
        internal bool ForecastDetail;
        internal const string Violet="#D0BDFF";
        static readonly Brush forecastPanel=A.Grad("#2B2D50","#17293E",10);
        static readonly Brush forecastHot=A.Grad("#363861","#20384F",10);
        static void PredictionMark(DrawingContext d,double x,double y,double r)
        {
            var c=new Point(x,y);
            d.DrawEllipse(A.B("#343459"),A.P(Violet,1),c,r,r);
            d.DrawEllipse(null,A.P("#A599DD",.9),c,r*.58,r*.58);
            A.Rule(d,Violet,x,y,x+r*.67,y-r*.67,1.4);
            A.Dot(d,"#FAEAFF",x+r*.67,y-r*.67,1.45);
        }
        void PredictionBase(DrawingContext d,double top,double height,bool hot)
        {
            d.DrawRoundedRectangle(hot?forecastHot:forecastPanel,A.P(hot?"#908EC6":"#494B72",.9),
                new Rect(18,top,324,height),12,12);
            PredictionMark(d,36,top+16,6.6);
            A.Label(d,"Codex 重置预测",50,top+16,12.4,Violet,0,true);
            A.Box(d,"#483845",145,top+7,51,18,7);
            A.Label(d,"未确认",170.5,top+16,10.8,"#FFD099",1,true);
        }
        void PaintStrip(DrawingContext d,ResetForecast f)
        {
            PredictionBase(d,59,51,hover=="forecast");
            A.Label(d,"Data: codex-reset.com  ↗",327,75,10.4,hover=="credit"?A.Code:A.Soft,2,false,125);
            A.Label(d,f.State(Clock)+" · 本地",310,95,10.4,A.Soft,2,false,91);
            A.Label(d,f.Range,32,95,14.7,A.Ink,0,true,185);
            A.Rule(d,Violet,320,91,324,95,1.35);A.Rule(d,Violet,324,95,320,99,1.35);
        }
        void ForecastCard(DrawingContext d,ResetForecast f,double y,bool details)
        {
            PredictionBase(d,y,85,!details&&hover=="forecast");
            A.Label(d,"Tibo  ·  "+f.State(Clock)+"  ·  本地",327,y+16,11.1,!f.Active||f.Cached?A.Warn:A.Soft,2,false,125);
            A.Label(d,f.Range,32,y+41,16.3,f.Active?A.Ink:A.Soft,0,true,296);
            string detail=!f.Active?"窗口已过，尚未见公开确认":f.Cached?"上次推算，等待核对最新消息":
                f.Explicit?"Tibo 在 X 提供了时间":f.Watch<f.From?ResetForecast.Local(f.Watch)+" 起可先留意":
                f.DayBound?"按美西日期缩小范围":"参考过往观测时间";
            A.Label(d,detail,32,y+66,11.1,A.Soft,0,false,213);
            A.Label(d,details?"仅供参考":"查看依据  ›",326,y+66,11.4,Violet,2,true);
        }
        void EvidenceLink(DrawingContext d,ResetStory e,string title,double y)
        {
            bool hot=hover=="item:"+e.Id;
            A.Label(d,title,32,y,11.7,hot?A.Code:A.Ink,0,true,147);
            A.Label(d,e.When,309,y,11.8,hot?A.Code:A.Soft,2);
            A.Rule(d,A.Code,319,y+3,326,y-4,1.1);A.Rule(d,A.Code,320,y-4,326,y-4,1.1);A.Rule(d,A.Code,326,y-4,326,y+2,1.1);
        }
        void ForecastEvidence(DrawingContext d,ResetForecast f)
        {
            ForecastCard(d,f,96,true);
            A.Box(d,"#122B3D",18,189,324,178,12);
            bool updated=f.First.Id!=f.Last.Id;
            EvidenceLink(d,f.First,f.First.Kind=="plan"?"Tibo · 首次预告":"Tibo · 最初线索",207);
            if(updated)EvidenceLink(d,f.Focus==f.First?f.Last:f.Focus,f.Focus==f.First?"最新帖文":"本次时间依据",230);
            else A.Label(d,f.Focus.Note,32,230,11.4,A.Soft,0,false,296);
            A.Rule(d,A.Line,32,245,327,245);
            A.Label(d,"历史中位间隔",32,261,11,Violet,0,true);
            A.Label(d,"到公开观测",326,261,10.7,A.Soft,2);
            A.Label(d,"相似暗示  ·  "+f.HintCount+" 次",32,282,11.5,A.Soft);
            A.Label(d,ResetForecast.Duration(f.TypicalHint),326,282,12.2,A.Ink,2,true);
            A.Label(d,"明确预告  ·  "+f.PlanCount+" 次",32,303,11.5,A.Soft);
            A.Label(d,f.PlanCount>0?ResetForecast.Duration(f.TypicalPlan):"—",326,303,12.2,A.Ink,2,true);
            A.Label(d,f.Basis,32,327,11.6,Violet,0,true,296);
            A.Label(d,"仅统计有后续的样本，不能据此判断是否会重置",32,349,10.9,A.Soft,0,false,296);
            A.Box(d,hover=="list"?"#274B62":"#193748",235,388,103,31,10);
            A.Label(d,"‹  返回消息",286.5,403,12,A.Code,1,true);
        }
        string HitEvidence(Point p)
        {
            var f=News.Forecast;
            if(p.X>=18&&p.X<=342)
            {
                if(p.Y>=191&&p.Y<219)return "item:"+f.First.Id;
                if(p.Y>=219&&p.Y<=244&&f.First.Id!=f.Last.Id)return "item:"+(f.Focus==f.First?f.Last:f.Focus).Id;
                if(p.Y>=379&&p.Y<=425)return p.X>=224?"list":p.X<=163?"credit":"";
            }
            return "";
        }
    }
}
