using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartMesher
{
    internal sealed partial class Perimeter
    {
        // A shared vertex object lets both incident grid directions turn at
        // once. Projections run on private copies. A fixed vertex never moves.
        sealed class Vertex
        {
            public Joint Joint;
            public double X,Y;
            public void Shift(double x,double y)
            {
                if(Joint==null)return;
                if(!Joint.HoldU)X+=x;
                Y+=y;
                double u=X-Joint.U,v=Y-Joint.V,r=.40*Joint.Radius;
                if(u*u+v*v>r*r)
                {
                    double f=r/Math.Sqrt(u*u+v*v);
                    X=Joint.U+u*f;Y=Joint.V+v*f;
                }
            }
        }
        sealed class Block
        {
            public int I,J;
            public Cell Old;
            public Vertex[] P;
            public double Ratio,Angle,SinLimit;
            // Project the relative bearing of the two edges onto the target
            // angular interval using the derivatives of their polar angles.
            void Orient(int k,double limit,double weight)
            {
                var a=P[k];var b=P[(k+1)%4];var d=P[(k+3)%4];
                double x=b.X-a.X,y=b.Y-a.Y,u=d.X-a.X,v=d.Y-a.Y;
                double ab=x*x+y*y,ad=u*u+v*v,dot=x*u+y*v;
                if(ab<1e-16 || ad<1e-16)return;
                double error=dot/Math.Sqrt(ab*ad);
                if(Math.Abs(error)<=limit)return;
                double bx=-y/ab,by=x/ab,dx=v/ad,dy=-u/ad,ax=-bx-dx,ay=-by-dy;
                double norm=(a.Joint==null?0:ax*ax+ay*ay)+(b.Joint==null?0:1/ab)+(d.Joint==null?0:1/ad);
                if(norm<1e-20)return;
                double scale=-weight*(error-Math.Sign(error)*limit)/norm;
                a.Shift(scale*ax,scale*ay);b.Shift(scale*bx,scale*by);d.Shift(scale*dx,scale*dy);
            }
            void Length(int k,double amount)
            {
                var a=P[k];var b=P[(k+1)%4];
                double t=a.Joint!=null && b.Joint!=null?.5:1;
                double x=(b.X-a.X)*amount*t,y=(b.Y-a.Y)*amount*t;
                a.Shift(-x,-y);b.Shift(x,y);
            }
            public void Project(double aim,double strength,double step)
            {
                if(strength>0)
                    for(int i=0;i<4;i++)Orient(i,Old.Border?aim:.25,Old.Border?strength:strength*.20);
                for(int i=0;i<4;i++)Orient(i,SinLimit,1);
                int longest=0,shortest=0;
                double max=0,min=double.MaxValue;
                for(int i=0;i<4;i++)
                {
                    var a=P[i];var b=P[(i+1)%4];
                    double x=b.X-a.X,y=b.Y-a.Y,s=x*x+y*y;
                    if(s>max){max=s;longest=i;}
                    if(s<min){min=s;shortest=i;}
                }
                if(min<1e-16)return;
                if(max>step*step)Length(longest,step/Math.Sqrt(max)-1);
                double excess=Math.Sqrt(max/min)/(Ratio-.00005)-1;
                if(excess<=0)return;
                double f=Math.Min(.05,excess*.46);
                Length(longest,-f);Length(shortest,f);
            }
        }
        sealed class Fit
        {
            public int Rim,Span;
            public double Cost;
            public Cell[] Cells;
            public bool Better(Fit b)
            {
                return Rim!=b.Rim?Rim<b.Rim:Span!=b.Span?Span<b.Span:Cost<b.Cost-Eps;
            }
        }
        Fit Inspect(List<Block> blocks,double fraction)
        {
            var fit=new Fit{Cells=new Cell[blocks.Count]};
            int n=0;
            foreach(var b in blocks)
            {
                var c=b.Old;
                var p=new double[4][];
                for(int k=0;k<4;k++)
                {
                    var a=b.P[k];var j=a.Joint;
                    p[k]=j==null?new[]{a.X,a.Y}:new[]{j.X+fraction*(a.X-j.X),j.Y+fraction*(a.Y-j.Y)};
                }
                var t=new Cell{Border=c.Border,Id=c.Id,Shape=c.Shape};
                if(!Local.Measure(t,p,floor.Step,120) || t.MinAngle<60-Eps || t.Ratio>b.Ratio+Eps ||
                    Deviation(t)>b.Angle+Eps || (t.Review && !c.Review))return null;
                if(t.Review){if(t.Border)fit.Rim++;else fit.Span++;}
                fit.Cost+=Energy(t);fit.Cells[n++]=t;
            }
            return fit;
        }
        void FitPatch(List<Joint> patch,HashSet<int> moved)
        {
            var vertices=new Dictionary<int,Vertex>();
            foreach(var j in patch)vertices.Add(j.Node,new Vertex{Joint=j,X=j.X,Y=j.Y});
            var blocks=new List<Block>();
            var seen=new HashSet<int>();
            foreach(var j in patch)
                for(int k=0;k<4;k++)
                {
                    int u=j.I+Du[k],v=j.J+Dv[k];
                    var c=floor.Map[u,v];
                    if(!seen.Add(c.Id))continue;
                    var p=c.Points();
                    var nodes=floor.Result.Elements[c.Id-1].Nodes;
                    var b=new Block{Old=c,I=u,J=v,Ratio=j.Ratios[k],Angle=j.Angles[k],P=new Vertex[4]};
                    for(int i=0;i<4;i++)
                    {
                        int id=nodes[Order[i]];
                        Vertex pt;
                        if(!vertices.TryGetValue(id,out pt))
                            vertices.Add(id,pt=new Vertex{X=p[i][0],Y=p[i][1]});
                        b.P[i]=pt;
                    }
                    blocks.Add(b);
                }
            var basis=Inspect(blocks,0);
            if(basis==null)return;
            Fit best=basis;
            // Leave a small margin during projection. Apply the original
            // element limits without rounding when checking the final patch.
            foreach(var b in blocks)
                b.SinLimit=Math.Sin((Math.Min(b.Angle,b.Old.Review?30:15)-.005)*Math.PI/180);
            foreach(double target in new[]{.14,.235})
            {
                foreach(var j in patch){vertices[j.Node].X=j.X;vertices[j.Node].Y=j.Y;}
                for(int pass=0;pass<360;pass++)
                {
                    double force=pass<45?.75:pass<80?.25:0;
                    for(int i=0;i<blocks.Count;i++)
                        blocks[pass%2==0?i:blocks.Count-1-i].Project(target,force,floor.Step);
                }
                foreach(double part in new[]{1,.95,.85,.7,.5})
                {
                    var f=Inspect(blocks,part);
                    if(f!=null && f.Better(best) && f.Cost<basis.Cost && f.Span<=basis.Span)best=f;
                }
            }
            if(best==basis)return;
            for(int i=0;i<blocks.Count;i++)
            {
                var b=blocks[i];var c=best.Cells[i];
                floor.Map[b.I,b.J]=floor.Cells[c.Id-floor.Cells[0].Id]=c;
            }
            foreach(var j in patch)
            {
                var p=floor.Map[j.I,j.J].Points()[0];
                if(p[0]==j.X && p[1]==j.Y)continue;
                j.X=p[0];j.Y=p[1];
                moved.Add(j.Node);
                floor.Result.Nodes[j.Node-1]=floor.Input.World(j.X,j.Y);
                if(!owner.ContainsKey(j.Node))owner.Add(j.Node,j.Run);
            }
        }
        void FitCorners(List<Joint> points,HashSet<int> moved)
        {
            var pending=points.ToDictionary(j=>j.Node);
            foreach(var point in points)
            {
                if(!pending.Remove(point.Node))continue;
                var patch=new List<Joint>{point};
                for(int i=0;i<patch.Count;i++)
                    for(int k=0;k<8;k++)
                    {
                        int id=ids[patch[i].I+Dx[k],patch[i].J+Dy[k]];
                        Joint next;
                        if(pending.TryGetValue(id,out next)){patch.Add(next);pending.Remove(id);}
                    }
                FitPatch(patch,moved);
            }
        }
    }
}
