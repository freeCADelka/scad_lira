using System;
using System.Collections.Generic;
using System.Linq;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Perimeter
    {
        readonly Dictionary<int,EdgeRun> owner=new Dictionary<int,EdgeRun>();
        public int FirstPass,Steered;
        public HashSet<int> FirstFlags;
        sealed class Joint
        {
            public int I,J,Node;
            public double U,V,Radius,X,Y;
            public EdgeRun Run;
            public bool HoldU;
            public double[] Ratios=new double[4],Angles=new double[4];
        }

        // Counterclockwise cells around an interior point. Within each cell the
        // point is corner 0,1,2,3 respectively in counterclockwise order.
        static readonly int[] Du={0,-1,-1,0},Dv={0,0,-1,-1};
        static readonly int[] Dx={1,0,-1,0,1,-1,-1,1},Dy={0,1,0,-1,1,1,-1,-1};

        // Use all four corner errors. At a fixed polygon vertex the largest
        // error may be immutable while the other three can still improve.
        static double Energy(Cell c)
        {
            double cost=0;
            var p=c.Points();
            for(int i=0;i<4;i++)
            {
                var a=p[i];var b=p[(i+1)%4];var d=p[(i+3)%4];
                double x=b[0]-a[0],y=b[1]-a[1],u=d[0]-a[0],v=d[1]-a[1];
                double shear=(x*u+y*v)/(x*v-y*u);
                double excess=Math.Max(0,Math.Abs(shear)-.24);
                cost+=shear*shear+16*excess*excess;
            }
            double ratio=c.Ratio-1;
            return (cost+.18*ratio*ratio)*(c.Border?8:1);
        }

        bool Move(Joint j,double step)
        {
            double initial=0;
            for(int k=0;k<4;k++)
            {
                var c=floor.Map[j.I+Du[k],j.J+Dv[k]];
                initial+=Energy(c);
            }
            double best=initial;
            Cell[] chosen=null;
            double[] point=null;
            var trial=new Cell[4];
            for(int dir=0;dir<Dx.Length;dir++)
            {
                double d=step*j.Radius*(dir<4?1:.7071067811865476);
                double x=Math.Round(j.X+Dx[dir]*d,8),y=Math.Round(j.Y+Dy[dir]*d,8);
                if(j.HoldU && x!=j.U)continue;
                double tx=x-j.U,ty=y-j.V;
                if(tx*tx+ty*ty>.16*j.Radius*j.Radius)continue;
                var candidate=new[]{x,y};
                int k=0;
                double cost=0;
                for(;k<4;k++)
                {
                    var c=floor.Map[j.I+Du[k],j.J+Dv[k]];
                    var p=(double[][])c.Points().Clone();
                    p[k]=candidate;
                    var t=new Cell{Border=c.Border,Shape=c.Shape,Id=c.Id};
                    if(!Local.Measure(t,p,floor.Step,120) || t.MinAngle<60-Eps ||
                        t.Ratio>j.Ratios[k]+Eps || Deviation(t)>j.Angles[k]+Eps || (t.Review && !c.Review))break;
                    cost+=Energy(t);
                    if(cost>=best-1e-10)break;
                    trial[k]=t;
                }
                if(k!=4)continue;
                best=cost;point=candidate;
                chosen=(Cell[])trial.Clone();
            }
            if(chosen==null)return false;
            for(int k=0;k<4;k++)
            {
                var t=chosen[k];
                floor.Map[j.I+Du[k],j.J+Dv[k]]=floor.Cells[t.Id-floor.Cells[0].Id]=t;
            }
            j.X=point[0];j.Y=point[1];
            floor.Result.Nodes[j.Node-1]=floor.Input.World(j.X,j.Y);
            if(!owner.ContainsKey(j.Node))owner.Add(j.Node,j.Run);
            return true;
        }

        void Align(EdgeRun[] runs,HashSet<int> patches)
        {
            FirstFlags=new HashSet<int>(floor.Cells.Where(c=>c.Border && c.Review).Select(c=>c.Id));
            FirstPass=FirstFlags.Count;
            if(FirstPass==0)return;
            var bounds=new Dictionary<int,double[]>();
            foreach(var run in runs)
                foreach(var c in run.Cells)
                {
                    double[] cap;
                    if(!bounds.TryGetValue(c.Id,out cap))bounds[c.Id]=cap=new[]{1.8,30.0};
                    cap[0]=Math.Min(cap[0],run.Quality.Ratio);
                    cap[1]=Math.Min(cap[1],Math.Max(3,run.Quality.Angle));
                }
            double spanRatio=Math.Min(2,floor.Cells.Max(c=>c.Ratio));
            double maxAngle=Math.Min(30,floor.Cells.Max(c=>Deviation(c)));
            var points=new List<Joint>();
            var seen=new HashSet<int>();
            foreach(var run in runs)
                foreach(var old in run.Cells)
                {
                    var cell=floor.Cells[old.Id-floor.Cells[0].Id];
                    if(!cell.Review)continue;
                    int a=Array.BinarySearch(floor.Us,cell.Shape.L),b=Array.BinarySearch(floor.Vs,cell.Shape.B);
                    for(int i=Math.Max(1,a-3);i<=Math.Min(floor.Nx-1,a+4);i++)
                        for(int j=Math.Max(1,b-3);j<=Math.Min(floor.Ny-1,b+4);j++)
                        {
                            int node=ids[i,j];
                            if(node<=floor.Input.Original.Nodes.Count || !seen.Add(node))continue;
                            var joint=new Joint{I=i,J=j,Node=node,Run=run};
                            int k=0;
                            for(;k<4;k++)
                            {
                                var c=floor.Map[i+Du[k],j+Dv[k]];
                                if(c==null || c.Support || patches.Contains(c.Id))break;
                                joint.Ratios[k]=c.Border?bounds[c.Id][0]:spanRatio;
                                joint.Angles[k]=c.Border?bounds[c.Id][1]:Math.Max(15,Math.Min(maxAngle,Deviation(c)+3));
                            }
                            if(k!=4)continue;
                            double u=floor.Us[i],v=floor.Input.Map(u,floor.Vs[j]);
                            double width=Math.Min(u-floor.Us[i-1],floor.Us[i+1]-u);
                            double height=Math.Min(v-floor.Input.Map(u,floor.Vs[j-1]),floor.Input.Map(u,floor.Vs[j+1])-v);
                            var p=floor.Map[i,j].Points()[0];
                            joint.U=u;joint.V=v;joint.Radius=Math.Min(width,height);
                            joint.X=p[0];joint.Y=p[1];
                            // Two inclined facets can impose opposed bounds on
                            // the same interior ray. Keep its original bearing
                            // at a crest or valley, allowing a change of depth.
                            for(int side=-1;side<=1;side+=2)
                            {
                                int r=j+side;
                                if(r>0 && r<floor.Ny && (floor.Map[i-1,side>0?r:r-1]!=null ||
                                    floor.Map[i,side>0?r:r-1]!=null))continue;
                                double y=floor.Input.Map(u,floor.Vs[r]);
                                double l=floor.Input.Map(floor.Us[i-1],floor.Vs[r])-y;
                                double h=floor.Input.Map(floor.Us[i+1],floor.Vs[r])-y;
                                if(l*h>1e-14 && p[0]==u)joint.HoldU=true;
                            }
                            points.Add(joint);
                        }
                }
            var moved=new HashSet<int>();
            FitCorners(points,moved);
            foreach(double step in new[]{.08,.045,.025,.014,.008,.004,.002})
            {
                for(int pass=0;pass<2;pass++)
                    for(int n=0;n<points.Count;n++)
                    {
                        var j=points[pass==0?n:points.Count-1-n];
                        if(Move(j,step))moved.Add(j.Node);
                    }
            }
            if(moved.Count==0)return;
            foreach(var j in points)
                if(j.X==j.U && j.Y==j.V)owner.Remove(j.Node);
            Steered=moved.Count;
            Moved=owner.Count;
            var counts=owner.Values.GroupBy(r=>r).ToDictionary(a=>a.Key,a=>a.Count());
            var oldRows=rows.ToArray();
            rows.Clear();prior.Clear();Changed=0;
            for(int i=0;i<runs.Length;i++)
            {
                var r=runs[i];
                int n;
                counts.TryGetValue(r,out n);
                bool changed=n>0 || r.Cells.Any(c=>floor.Cells[c.Id-floor.Cells[0].Id]!=c);
                var final=r.Cells.Select(c=>floor.Cells[c.Id-floor.Cells[0].Id]).ToArray();
                bool improved=changed && (final.Count(c=>c.Review)<r.Quality.Flags ||
                    final.Average(c=>Score(c))<r.Cells.Average(c=>Score(c))-Eps);
                if(improved)Changed++;
                Record(r,improved?"improved":changed?"adjusted":oldRows[i].Split(',')[5],n);
            }
        }
    }
}
