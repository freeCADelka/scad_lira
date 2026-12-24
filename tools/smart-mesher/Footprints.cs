using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        // A face is a physical plan trace. It prescribes stations, never a restraint.
        readonly List<Face> footprints=new List<Face>();
        public bool HasFaces {get{return footprints.Count!=0;}}
        public IEnumerable<double[][]> FaceContours
        {
            get{return footprints.Select(f=>f.Corners.Select(v=>v.Pair()).ToArray());}
        }
        sealed class Face
        {
            public int Id;
            public string Kind;
            public V Center,Half;
            readonly double cosine,sine;
            public V[] Corners;
            public double Twist;
            public bool AlongX;
            public Box Bounds;
            public Face(string kind,double[] a)
            {
                Plan.Check(a.Length==6 && a[0]>=1 && a[0]<=int.MaxValue && a[0]==Math.Truncate(a[0]),
                    "Specify a positive face ID and five geometry values.");
                Kind=kind.Split('-')[0];Id=(int)a[0];
                double angle,L,W;
                V e;
                if(Kind=="wall")
                {
                    V p=new V(a[1],a[2]),q=new V(a[3],a[4]);
                    Center=(p+q)*.5;L=(q-p).Len;W=a[5];
                    angle=Math.Atan2(q.y-p.y,q.x-p.x);
                }
                else
                {
                    Plan.Check(Math.Abs(a[5])<=360,"Use a face angle within +/-360 degrees.");
                    Center=new V(a[1],a[2]);L=a[3];W=a[4];angle=a[5]*Math.PI/180;
                }
                Plan.Check(L>=.005 && W>=.005 && L<=1e6 && W<=1e6,"Face dimensions must be at least 0.005 m.");
                e=new V(Math.Cos(angle),Math.Sin(angle));
                V u=e*(L/2),v=e.Normal*(W/2);
                Corners=new[]{Center-u-v,Center+u-v,Center+u+v,Center-u+v};
                Plan.Check(Corners.All(t=>Math.Abs(t.x)<=1e6 && Math.Abs(t.y)<=1e6),"Face outside coordinate limits.");
                Bounds=new Box(Corners.Min(t=>t.x),Corners.Min(t=>t.y),Corners.Max(t=>t.x),Corners.Max(t=>t.y));
                // Remove whole quarter turns before grading the surrounding rows.
                int turns=(int)Math.Round(angle*2/Math.PI);
                AlongX=turns%2==0;
                Twist=angle-turns*Math.PI/2;
                if(Math.Abs(Twist)<1e-13)Twist=0;
                cosine=Math.Cos(Twist);sine=Math.Sin(Twist);
                Half=turns%2==0?new V(L/2,W/2):new V(W/2,L/2);
            }
            public double Distance(V p)
            {
                V v=p-Center;
                double x=Math.Max(0,Math.Abs(cosine*v.x+sine*v.y)-Half.x);
                double y=Math.Max(0,Math.Abs(cosine*v.y-sine*v.x)-Half.y);
                return Math.Sqrt(x*x+y*y);
            }
        }
        internal void AddFace(string kind,double[] a)
        {
            var f=new Face(kind,a);
            Plan.Check(footprints.Count<500 && !footprints.Any(b=>b.Id==f.Id),"Use unique face IDs and at most 500 faces.");
            footprints.Add(f);
        }

        // Every wall centreline, end, column centre and physical face is a hard
        // station. Shared rows also cover T, L and crossing wall intersections.
        double[] FaceAxis(IEnumerable<double> limits,bool horizontal)
        {
            var cuts=new List<double>(limits);
            foreach(var f in footprints)
            {
                double c=horizontal?f.Center.x:f.Center.y,r=horizontal?f.Half.x:f.Half.y;
                cuts.Add(c-r);cuts.Add(c+r);
                if(f.Kind!="wall" || horizontal!=f.AlongX)cuts.Add(c);
            }
            cuts.Sort();
            var unique=new List<double>();
            foreach(double x in cuts)
                if(unique.Count==0 || x-unique.Last()>1e-9)unique.Add(x);
            double min=Enumerable.Range(1,unique.Count-1).Min(i=>unique[i]-unique[i-1]);
            Plan.Check(min>=.001-1e-10,"Conflicting face stations. Check offsets or orientation.");
            return unique.ToArray();
        }
        double[] FaceRows(double[] marks)
        {
            var result=new List<double>{marks[0]};
            for(int i=1;i<marks.Length;i++)
            {
                double len=marks[i]-marks[i-1];
                Plan.Check(len/h<=4000 && result.Count+len/h<=10000,"Contour station budget exceeded.");
                int n=Math.Max(1,(int)Math.Round(len/h));
                for(int j=1;j<=n;j++)result.Add(j==n?marks[i]:marks[i-1]+len*j/n);
            }
            return result.ToArray();
        }
        // Keep a full structured layer rigid around a rotated insert.
        // Taper the rotation in log radius so shear is bounded outside it.
        void RotateRows(bool flexible)
        {
            var locked=Enumerable.Repeat(true,nodes.Count).ToArray();
            foreach(var f in footprints.Where(t=>t.Twist!=0))
            {
                double inner=f.Half.Len+h;
                double outerRadius=inner*Math.Exp(Math.Abs(f.Twist)/.39);
                foreach(var ring in new[]{outer,hole}.Concat(caps))if(ring!=null)
                for(int k=0;k<ring.Length;k++)
                {
                    V a=ring[k],d=ring[(k+1)%ring.Length]-a;
                    double u=Math.Max(0,Math.Min(1,Dot(f.Center-a,d)/Dot(d,d)));
                    outerRadius=Math.Min(outerRadius,(a+d*u-f.Center).Len);
                }
                foreach(var b in footprints)if(b!=f)
                {
                    double distance=b.Twist==0?b.Distance(f.Center)-h:(b.Center-f.Center).Len*.5;
                    outerRadius=Math.Min(outerRadius,distance);
                }
                Plan.Check(outerRadius>inner*1.01,"Insufficient clearance for rotated face rows. Align the frame or reduce spacing.");
                for(int i=0;i<nodes.Count;i++)
                {
                    V d=nodes[i]-f.Center;double r=d.Len;
                    if(r>=outerRadius-1e-8)continue;
                    if(r>inner)locked[i]=false;
                    double angle=f.Twist*(r<=inner?1:Math.Log(outerRadius/r)/Math.Log(outerRadius/inner));
                    nodes[i]=f.Center+d*Math.Cos(angle)+d.Normal*Math.Sin(angle);
                }
            }
            if(flexible)
            {
                var count=new Dictionary<long,int>();
                foreach(var q in quads)for(int j=0;j<4;j++)
                {
                    long edge=Edge(q[j],q[(j+1)%4]);int n;count.TryGetValue(edge,out n);count[edge]=n+1;
                }
                for(int i=0;i<nodes.Count;i++)locked[i]=footprints.Any(f=>f.Distance(nodes[i])<=.60*h);
                foreach(var e in count)if(e.Value==1)locked[(int)(e.Key>>32)]=locked[(int)e.Key]=true;
                var p=nodes.ToArray();
                Settle(p,locked,Math.PI/6,1.96,1100);
                nodes=p.ToList();
                return;
            }
            if(locked.Any(x=>!x))
            {
                var p=nodes.ToArray();
                var priority=new HashSet<int[]>(quads.Where(q=>q.Any(i=>!locked[i]) && q.Any(i=>Near(p[i]))));
                Settle(p,locked,14.3*Math.PI/180,1.82,280,priority);
                Settle(p,locked);
                nodes=p.ToList();
            }
        }
        void Fit(Grid g)
        {
            // A narrow annulus at a rotated pier may invert a coarse
            // transition. Retry on new meshes, keeping all face stations.
            InvalidDataException failure=null;
            foreach(double step in new[]{g.Step,.85*g.Step,.68*g.Step,.52*g.Step})
            {
                if(step<.005)break;
                var trial=new Grid(g.Input,step,true,new Model());
                try
                {
                    FitOnce(trial,failure!=null);
                    g.Area=trial.Area;g.Rim=trial.Rim;g.Us=trial.Us;g.Vs=trial.Vs;
                    g.Result.Title=trial.Result.Title;g.Result.Scheme=trial.Result.Scheme;
                    g.Result.Properties.Add(1,trial.Result.Properties[1]);
                    g.Result.Nodes.AddRange(trial.Result.Nodes);g.Result.Elements.AddRange(trial.Result.Elements);
                    g.Cells.AddRange(trial.Cells);
                    if(step<g.Step)g.Result.Notes.Add("Fitted rows rebuilt at "+Numbers.F(step)+" m.");
                    return;
                }
                catch(InvalidDataException ex)
                {
                    if(!footprints.Any(f=>f.Twist!=0))throw;
                    if(failure==null)failure=ex;
                }
            }
            throw failure;
        }
        void FitOnce(Grid g,bool flexible)
        {
            var job=new Paving{outer=outer,hole=hole,h=g.Step};
            job.strips.AddRange(strips);
            job.footprints.AddRange(footprints);
            job.Core();
            job.RotateRows(flexible);
            job.CheckEdges();
            job.Finish(g,job.nodes.ToArray());
            InspectFaces(g,null,null,true);
        }

        // A fitted source keeps all original nodes. Propagate midpoints to the
        // opposite edge and through both directions at protected contacts.
        Paving RefineFaces(Grid source,HashSet<int> patch,double step)
        {
            InspectFaces(source,null,null,true);
            var split=new HashSet<long>();
            var next=new Dictionary<long,List<long>>();
            for(int i=0;i<quads.Count;i++)
            {
                var q=quads[i];
                var e=Enumerable.Range(0,4).Select(k=>Edge(q[k],q[(k+1)%4])).ToArray();
                if(q.Any(patch.Contains))split.UnionWith(e);
                for(int k=0;k<4;k++)
                {
                    if(!next.ContainsKey(e[k]))next.Add(e[k],new List<long>());
                    next[e[k]].Add(e[(k+2)%4]);
                    if(source.Cells[i].Support || source.Cells[i].Border || source.Cells[i].Ratio>1.24)
                        next[e[k]].Add(e[(k+1)%4]);
                }
            }
            var queue=new Queue<long>(split);
            while(queue.Count>0)foreach(long e in next[queue.Dequeue()])if(split.Add(e))queue.Enqueue(e);
            var result=new Paving{outer=outer,hole=hole,h=step,parents=new List<int>(),adjustable=new HashSet<int>()};
            result.footprints.AddRange(footprints);result.strips.AddRange(strips);
            for(int i=0;i<quads.Count;i++)
            {
                var q=quads[i];
                int nx=split.Contains(Edge(q[0],q[1]))?2:1,ny=split.Contains(Edge(q[1],q[2]))?2:1;
                Func<int,int,V> at=(u,v)=>At(At(nodes[q[0]],nodes[q[1]],(double)u/nx),
                    At(nodes[q[3]],nodes[q[2]],(double)u/nx),(double)v/ny);
                for(int u=0;u<nx;u++)for(int v=0;v<ny;v++)
                {
                    result.Quad(at(u,v),at(u+1,v),at(u+1,v+1),at(u,v+1));
                    result.parents.Add(i);
                }
            }
            result.finished=result.nodes.ToArray();
            result.CheckEdges();
            return result;
        }
    }
}
