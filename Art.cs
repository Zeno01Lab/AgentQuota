using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace AgentQuota
{
    internal static class Art
    {
        public const string Code="#61E7FF",Team="#FFA972",Ink="#F1FAFF",Soft="#ABBDCD",
            Muted="#92AABB",Line="#233D50",Track="#243D50",Warn="#FFC383",Risk="#FF8491";
        static readonly Dictionary<string,SolidColorBrush> colors=new Dictionary<string,SolidColorBrush>();
        static readonly Dictionary<string,Pen> pens=new Dictionary<string,Pen>();
        static readonly FontFamily east=new FontFamily("Microsoft YaHei UI, Microsoft YaHei, Segoe UI");
        static readonly FontFamily latin=new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI");
        static readonly FontFamily digits=new FontFamily("Bahnschrift, Segoe UI, Microsoft YaHei UI");
        static readonly CultureInfo zh=CultureInfo.GetCultureInfo("zh-CN");
        static readonly Dictionary<string,Typeface> fonts=new Dictionary<string,Typeface>();
        public static double Dpi=1;
        public static SolidColorBrush B(string value)
        {
            SolidColorBrush b;
            if(!colors.TryGetValue(value,out b))
            {
                b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));b.Freeze();colors[value]=b;
            }
            return b;
        }
        public static Pen P(string value,double width=1)
        {
            string id=value+"/"+width.ToString(CultureInfo.InvariantCulture);
            Pen pen;
            if(!pens.TryGetValue(id,out pen))
            {
                pen=new Pen(B(value),width){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
                pen.Freeze();pens.Add(id,pen);
            }
            return pen;
        }
        public static Brush Grad(string a,string b,double angle)
        {
            var x=new LinearGradientBrush(B(a).Color,B(b).Color,angle);x.Freeze();return x;
        }
        public static Brush Glass(string a,string b,string c,Point focus,double size)
        {
            var g=new RadialGradientBrush{Center=focus,GradientOrigin=focus,RadiusX=size,RadiusY=size};
            g.GradientStops.Add(new GradientStop(B(a).Color,0));
            g.GradientStops.Add(new GradientStop(B(b).Color,.56));
            g.GradientStops.Add(new GradientStop(B(c).Color,1));g.Freeze();return g;
        }
        public static void Rule(DrawingContext d,string color,double x,double y,double x2,double y2,double w=1)
        {
            d.DrawLine(P(color,w),new Point(x,y),new Point(x2,y2));
        }
        public static void Box(DrawingContext d,string color,double x,double y,double w,double h,double r)
        {
            d.DrawRoundedRectangle(B(color),null,new Rect(x,y,w,h),r,r);
        }
        public static void Dot(DrawingContext d,string color,double x,double y,double r)
        {
            d.DrawEllipse(B(color),null,new Point(x,y),r,r);
        }
        public static void Label(DrawingContext d,string text,double x,double y,double pt,string color,
            int anchor=0,bool bold=false,double limit=0,bool numeral=false)
        {
            if(String.IsNullOrWhiteSpace(text))return;
            var family=numeral?digits:text.Any(ch=>ch>=0x3400&&ch<=0x9fff)?east:latin;
            string id=family.Source+(bold?"b":"n");
            Typeface face;
            if(!fonts.TryGetValue(id,out face))
            {
                face=new Typeface(family,FontStyles.Normal,bold?FontWeights.SemiBold:FontWeights.Normal,FontStretches.Normal);fonts[id]=face;
            }
            var ft=new FormattedText(text,zh,FlowDirection.LeftToRight,face,pt,B(color),Dpi);
            if(limit>0&&ft.Width>limit){ft.MaxTextWidth=limit;ft.MaxLineCount=1;ft.Trimming=TextTrimming.CharacterEllipsis;}
            d.DrawText(ft,new Point(x-(anchor==1?ft.Width/2:anchor==2?ft.Width:0),y-ft.Height/2));
        }
        public static Point Polar(double x,double y,double radius,double degrees)
        {
            double a=degrees*Math.PI/180;
            return new Point(x+Math.Cos(a)*radius,y+Math.Sin(a)*radius);
        }
        public static void Arc(DrawingContext d,Pen p,double x,double y,double radius,double start,double sweep)
        {
            if(sweep<=.001)return;
            var geo=new StreamGeometry();
            using(var g=geo.Open())
            {
                g.BeginFigure(Polar(x,y,radius,start),false,false);
                g.ArcTo(Polar(x,y,radius,start+sweep),new Size(radius,radius),0,sweep>180,SweepDirection.Clockwise,true,false);
            }
            geo.Freeze();d.DrawGeometry(null,p,geo);
        }
        public static void Mark(DrawingContext d,bool code,double x,double y,double radius,string color)
        {
            if(code)
            {
                Rule(d,color,x-radius*.83,y-radius*.64,x-radius*.12,y, radius*.245);
                Rule(d,color,x-radius*.12,y,x-radius*.83,y+radius*.64,radius*.245);
                Rule(d,color,x+radius*.03,y+radius*.64,x+radius*.88,y+radius*.64,radius*.245);
            }
            else
            {
                for(int i=0;i<12;i++)
                {
                    var a=i*30+7;
                    d.DrawLine(P(color,radius*.205),Polar(x,y,radius*.11,a),Polar(x,y,radius*(i%3==0?.98:.88),a));
                }
            }
        }
        public static void OrbMark(DrawingContext d,double x,double y,double r)
        {
            Arc(d,P(Code,r*.175),x,y,r,126,286);
            Arc(d,P(Team,r*.17),x,y,r*.60,126,232);
            Dot(d,Ink,x,y,r*.145);
        }
        public static void ButtonIcon(DrawingContext d,string name,double x,double y,bool hot)
        {
            string color=hot?Ink:Soft;
            if(hot)Box(d,name=="exit"?"#612F3D":"#1D3B50",x-13,y-13,26,26,8);
            if(name=="refresh")
            {
                Arc(d,P(color,1.55),x,y,6,15,299);
                Rule(d,color,x+4.7,y-8.4,x+4.7,y-4,1.5);
                Rule(d,color,x+4.7,y-4,x+.35,y-4,1.5);
            }
            else if(name=="collapse")
            {
                d.DrawEllipse(null,P(color,1.45),new Point(x,y),6.5,6.5);
                Rule(d,color,x-3,y,x+3,y,1.4);
            }
            else if(name=="settings")
            {
                for(int j=0;j<2;j++)
                {
                    double k=y-3.5+j*7,b=x-2.5+j*5;
                    Rule(d,color,x-6.6,k,b-2.1,k,1.45);Rule(d,color,b+2.1,k,x+6.6,k,1.45);
                    d.DrawEllipse(null,P(color,1.4),new Point(b,k),2.05,2.05);
                }
            }
            else if(name=="back")
            {
                Rule(d,color,x-4,y,x+2,y-5.5,1.6);Rule(d,color,x-4,y,x+2,y+5.5,1.6);
            }
            else
            {
                Rule(d,color,x-4.7,y-4.7,x+4.7,y+4.7,1.6);
                Rule(d,color,x-4.7,y+4.7,x+4.7,y-4.7,1.6);
            }
        }
    }
}
