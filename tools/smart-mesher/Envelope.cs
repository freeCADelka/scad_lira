using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartMesher
{
    internal abstract class Boundary
    {
        public double Area,Length,Bottom,Top;
        public abstract double Map(double x,double y);
        public abstract void Factors(double x0,double x1,double y0,double y1,out double min,out double max,out double stretch);
    }

    // One lower and one upper polyline. Shared U stations keep breakpoints exact.
    internal sealed class Envelope : Boundary
    {
        readonly double[] u,low,high;
        readonly double bottom,top;
        public double A,B;
        public double MinScale=1,MaxSlope;
        public Envelope(double[] points)
        {
            Plan.Check(points.Length>=8 && points.Length%2==0 && points.Length<=1024,"Outline requires 4 to 512 ordered U V pairs.");
            var a=new List<double[]>();var b=new List<double[]>();
            for(int i=0;i<points.Length;i+=2)
            {
                double x=Plan.Key(points[i]),y=Plan.Key(points[i+1]);
                if(b.Count==0 && (a.Count==0 || x>a.Last()[0]))a.Add(new[]{x,y});
                else
                {
                    Plan.Check(b.Count==0?x==a.Last()[0]:x<b.Last()[0],"Outline must follow increasing U, a vertical end and decreasing U.");
                    b.Add(new[]{x,y});
                }
            }
            Plan.Check(a.Count>=2 && b.Count>=2 && a[0][0]==b.Last()[0],"Outline needs vertical left and right ends. Omit the closing point.");
            b.Reverse();
            u=a.Concat(b).Select(v=>v[0]).Distinct().OrderBy(v=>v).ToArray();
            low=u.Select(x=>Interpolate(a,x)).ToArray();
            high=u.Select(x=>Interpolate(b,x)).ToArray();
            Bottom=bottom=low.Min();Top=top=high.Max();
            Plan.Check(low.Max()<high.Min(),"Outline requires a continuous interior band between the two chains.");
            Length=high[0]-low[0]+high.Last()-low.Last();
            for(int i=1;i<u.Length;i++)
            {
                double w=u[i]-u[i-1],s=low[i]-low[i-1],t=high[i]-high[i-1];
                MaxSlope=Math.Max(MaxSlope,Math.Max(Math.Abs(s),Math.Abs(t))/w);
                Length+=Math.Sqrt(w*w+s*s)+Math.Sqrt(w*w+t*t);
                Area+=.5*w*(high[i]-low[i]+high[i-1]-low[i-1]);
            }
            Plan.Check(MaxSlope<=Math.Tan(Math.PI/6)+1e-10,"Outline slope exceeds 30 degrees. Change the frame or split the plan.");
        }
        static double Interpolate(List<double[]> chain,double x)
        {
            int k=1;
            while(k<chain.Count-1 && chain[k][0]<x)k++;
            var p=chain[k-1];var q=chain[k];
            return p[1]+(x-p[0])/(q[0]-p[0])*(q[1]-p[1]);
        }
        double At(double x,double[] values)
        {
            int i=Array.BinarySearch(u,x);
            if(i>=0)return values[i];
            i=~i;
            Plan.Check(i>0 && i<u.Length,"Outside outline extent.");
            return values[i-1]+(x-u[i-1])/(u[i]-u[i-1])*(values[i]-values[i-1]);
        }
        public void Attach(Plan p)
        {
            Plan.Check(p.Tiles.Count==0,"Use either outline or slab records in a plan.");
            var fixedBoxes=p.Openings.Concat(p.Guides).ToArray();
            double mid=(low.Max()+high.Min())*.5;
            A=fixedBoxes.Length==0?mid:fixedBoxes.Min(v=>v.B);
            B=fixedBoxes.Length==0?mid:fixedBoxes.Max(v=>v.T);
            Plan.Check(fixedBoxes.All(v=>v.L>=u[0] && v.R<=u.Last()),"Feature outside the outline.");
            Plan.Check((bottom==low.Max()?A>=bottom:A>low.Max()) && (top==high.Min()?B<=top:B<high.Min()),
                "All guide and opening elevations must fit inside the straight interior band.");
            if(bottom<low.Max())
            {
                A=Math.Round(A-Math.Min(.35,(A-low.Max())*.18),8);
                MinScale=Math.Min(MinScale,(A-low.Max())/(A-bottom));
                p.V.Add(A);
            }
            if(top>high.Min())
            {
                B=Math.Round(B+Math.Min(.35,(high.Min()-B)*.18),8);
                MinScale=Math.Min(MinScale,(high.Min()-B)/(top-B));
                p.V.Add(B);
            }
            Plan.Check(MinScale>=.45,"Outline leaves too little transition space near a protected feature.");
            p.U.UnionWith(u);
            p.Add(new Box(u[0],bottom,u.Last(),top),p.Tiles);
            foreach(var o in p.Openings)
                Plan.Check(o.L>u[0] && o.R<u.Last() && o.B>bottom && o.T<top,"Outline openings must be internal.");
            for(int i=0;i<p.Openings.Count;i++)
                for(int j=0;j<i;j++)
                    Plan.Check(!p.Openings[i].Intersects(p.Openings[j]),"Outline openings must be separated.");
        }
        public override double Map(double x,double y)
        {
            if(y<A && A>bottom) return y+(At(x,low)-bottom)*(A-y)/(A-bottom);
            if(y>B && B<top) return y+(At(x,high)-top)*(y-B)/(top-B);
            return y;
        }
        public override void Factors(double x0,double x1,double y0,double y1,out double min,out double max,out double stretch)
        {
            double mid=(y0+y1)*.5;
            min=Math.Min(Compression(x0,mid),Compression(x1,mid));
            max=1;
            stretch=mid<A || mid>B?Math.Sqrt(1+MaxSlope*MaxSlope):1;
        }
        double Compression(double x,double y)
        {
            if(y<A && A>bottom)return (A-At(x,low))/(A-bottom);
            if(y>B && B<top)return (At(x,high)-B)/(top-B);
            return 1;
        }
    }
}
