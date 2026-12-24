using System;
using System.Collections.Generic;
using System.Linq;
using ScadLira;

namespace SmartMesher
{
    // Sweep a simple outline into vertical strips. Flatten only runs separated
    // by vertical returns. Restore each inclined run by piecewise linear mapping.
    internal sealed class Polygon : Boundary
    {
        sealed class Rail
        {
            public double Y,Min,Max;
            public double[] X,V;
            public Rail(double y){Y=Min=Max=y;}
            public double At(double u)
            {
                if(X==null)return Y;
                int k=Array.BinarySearch(X,u);
                if(k>=0)return V[k];
                k=~k;
                if(k==0)return V[0];
                if(k==X.Length)return V[k-1];
                return V[k-1]+(V[k]-V[k-1])*(u-X[k-1])/(X[k]-X[k-1]);
            }
        }
        public bool Steep;
        double[] lines;
        Rail[] rails;

        public static void Attach(Plan p,double[] vertices)
        {
            Plan.Check(p.Tiles.Count==0 && p.Outline==null,"Use polygon alone, without slab or outline records.");
            Plan.Check(vertices.Length>=8 && vertices.Length<=1024 && vertices.Length%2==0,"Polygon requires 4 to 512 ordered U V pairs.");
            var poly=new Polygon();
            poly.Build(p,vertices);
            p.Outline=poly;
        }
        void Build(Plan p,double[] vertices)
        {
            int n=vertices.Length/2;
            var u=new double[n];var v=new double[n];
            for(int i=0;i<n;i++){u[i]=Plan.Key(vertices[2*i]);v[i]=Plan.Key(vertices[2*i+1]);}
            Top=v.Max();Bottom=v.Min();
            var fixedY=new SortedDictionary<double,Rail>();
            foreach(double y in p.V)fixedY.Add(y,new Rail(y));
            var flat=new double[n];
            int start=-1;
            for(int i=0;i<n;i++)
            {
                int j=(i+1)%n;
                double du=u[j]-u[i],dv=v[j]-v[i];
                Plan.Check(du!=0 || dv!=0,"Duplicate polygon vertex. Omit the repeated closing point.");
                if(du==0)start=j;
                else if(Math.Abs(dv/du)>Math.Tan(Math.PI/6)+1e-10)
                {
                    Plan.Check(n>=5 && Math.Abs(dv/du)<=Math.Tan(40*Math.PI/180)+1e-10,
                        "Polygon edges beyond 30 degrees require a segmented run within 40 degrees of U.");
                    Steep=true;
                }
                Area+=(u[i]-u[0]+u[j]-u[0])*dv*.5;
                Length+=Math.Sqrt(du*du+dv*dv);
            }
            Area=Math.Abs(Area);
            Plan.Check(start>=0 && Area>0,"Polygon needs vertical returns and nonzero area.");
            int first=start;
            do
            {
                int k=first;
                var run=new List<int>{k};
                int dir=Math.Sign(u[(k+1)%n]-u[k]);
                Plan.Check(dir!=0,"Merge consecutive vertical polygon edges.");
                while(u[(k+1)%n]!=u[k])
                {
                    int next=(k+1)%n;
                    Plan.Check(dir==Math.Sign(u[next]-u[k]),"A polygon run folds back without a vertical return.");
                    run.Add(next);k=next;
                }
                if(run.Count==2)Plan.Check(Math.Abs((v[run[1]]-v[run[0]])/(u[run[1]]-u[run[0]]))<=Math.Tan(Math.PI/6)+1e-10,
                    "An unsegmented polygon edge must stay within 30 degrees of U.");
                if(dir<0)run.Reverse();
                double lo=run.Min(i=>v[i]),hi=run.Max(i=>v[i]);
                double y=Math.Round((lo+hi)*.5,8);
                foreach(int i in run)flat[i]=y;
                Rail old;
                Plan.Check(!fixedY.TryGetValue(y,out old) || (old.X==null && lo==hi),"Inclined polygon runs need separate V bands.");
                var rail=new Rail(y){Min=lo,Max=hi};
                if(lo!=hi)
                {
                    rail.X=run.Select(i=>u[i]).ToArray();
                    rail.V=run.Select(i=>v[i]).ToArray();
                }
                fixedY[y]=rail;
                first=(k+1)%n;
            }while(first!=start);

            // Protect complete feature extents, plus an undeformed row outside each guide.
            var features=p.Guides.Concat(p.Openings).ToArray();
            foreach(var r in fixedY.Values.Where(r=>r.X!=null))
                Plan.Check(features.All(b=>b.T<r.Min || b.B>r.Max),"A guide or opening crosses an inclined polygon band.");
            var ordered=fixedY.Values.ToArray();
            for(int i=1;i<ordered.Length;i++)
            {
                var a=ordered[i-1];var b=ordered[i];
                double gap=b.Min-a.Max;
                Plan.Check(gap>0,"Polygon runs overlap in V. Use separate bands or rotate the frame.");
                if((a.X==null)==(b.X==null))continue;
                double d=Math.Min(Steep?.16:.40,gap*.18);
                double guard=Math.Round(a.X==null?a.Y+d:b.Y-d,8);
                Plan.Check(guard>a.Y && guard<b.Y,"Polygon transition too short.");
                fixedY.Add(guard,new Rail(guard));
                p.V.Add(guard);
            }
            rails=fixedY.Values.ToArray();lines=fixedY.Keys.ToArray();
            var edges=new List<Box>();
            for(int i=0;i<n;i++)
            {
                int j=(i+1)%n;
                var e=new Box(u[i],flat[i],u[j],flat[j]);
                for(int k=0;k<edges.Count;k++)
                    if(k!=i-1 && !(i==n-1 && k==0))
                        Plan.Check(!e.Intersects(edges[k]),"Polygon self-intersection or point contact.");
                Plan.Check(!p.Openings.Any(o=>o.Intersects(e)),"Polygon openings must be strictly internal.");
                edges.Add(e);
            }
            var stations=u.Distinct().OrderBy(x=>x).ToArray();
            for(int i=1;i<stations.Length;i++)
            {
                double l=stations[i-1],r=stations[i];
                var hits=edges.Where(e=>e.L<=l && e.R>=r).Select(e=>e.B).OrderBy(y=>y).ToArray();
                Plan.Check(hits.Length>0 && hits.Length%2==0,"Invalid polygon crossing count.");
                for(int j=0;j<hits.Length;j+=2)p.Add(new Box(l,hits[j],r,hits[j+1]),p.Tiles);
            }
        }

        public override double Map(double x,double y)
        {
            int k=Array.BinarySearch(lines,y);
            if(k>=0)return rails[k].At(x);
            k=~k;
            Plan.Check(k>0 && k<lines.Length,"Outside polygon V range.");
            var a=rails[k-1];var b=rails[k];
            if(a.X==null && b.X==null)return y;
            double v=a.At(x);
            return v+(b.At(x)-v)*(y-a.Y)/(b.Y-a.Y);
        }

        public override void Factors(double x0,double x1,double y0,double y1,out double min,out double max,out double stretch)
        {
            double a=Map(x0,y0),b=Map(x1,y0),c=Map(x0,y1),d=Map(x1,y1);
            min=Math.Min(c-a,d-b)/(y1-y0);
            max=Math.Max(c-a,d-b)/(y1-y0);
            double slope=Math.Max(Math.Abs(a-b),Math.Abs(c-d))/(x1-x0);
            stretch=Math.Sqrt(1+slope*slope);
            Plan.Check(min>0 && max<=min*(Steep?2.5:2),"Insufficient transition space along the polygon. Increase clearance to guides.");
        }
    }
}
