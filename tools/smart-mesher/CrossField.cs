using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        // Four directions are equivalent modulo 90 degrees. Represent a cross
        // by a point on the unit circle at four times the direction angle.
        internal sealed class CrossField
        {
            const double Deg=180/Math.PI;
            readonly Paving mesh;
            readonly Plan plan;
            readonly V[] start,p,field,grad;
            readonly int[][] q,adj,star;
            readonly double[] scale,angle,target;
            readonly bool[] fixedNode,major;
            readonly List<int> active=new List<int>();
            readonly List<int> work=new List<int>();
            readonly List<string> stats=new List<string>();
            readonly double[] initial;
            readonly double[] limit;
            readonly double[] originalRatio;
            readonly V[] rounded;
            readonly bool[] review,severe;
            readonly int[] allowed;
            static V Cross4(V d)
            {
                double r=4*Math.Atan2(d.y,d.x);
                return new V(Math.Cos(r),Math.Sin(r));
            }
            internal static double Wrap(double a){return a-Math.Round(a/(Math.PI/2))*(Math.PI/2);}
            // Polar rotation of the bilinear map at the element centre.
            V Axis(int k)
            {
                int[] t=q[k];V u=p[t[2]]-p[t[0]],v=p[t[3]]-p[t[1]];
                return u-v-(u+v).Normal;
            }
            static V Centre(V[] x,int[] t){return (x[t[0]]+x[t[1]]+x[t[2]]+x[t[3]])*.25;}
            static int[][] Lists(int n){return Enumerable.Range(0,n).Select(i=>new int[0]).ToArray();}
            static void Add(int[][] items,int i,int value)
            {
                int n=items[i].Length;Array.Resize(ref items[i],n+1);items[i][n]=value;
            }
            public CrossField(Grid g,HashSet<int> pins)
            {
                plan=g.Input;
                var src=plan.Paved;
                mesh=new Paving{outer=src.outer,hole=src.hole,h=g.Step};
                mesh.strips.AddRange(src.strips);mesh.footprints.AddRange(src.footprints);
                int n=g.Result.Nodes.Count,m=g.Cells.Count;
                originalRatio=g.Cells.Select(c=>c.Ratio).ToArray();
                q=new int[m][];p=new V[n];scale=Enumerable.Repeat(double.MaxValue,n).ToArray();
                limit=new double[n];grad=new V[n];fixedNode=new bool[n];rounded=new V[n];
                angle=new double[m];target=new double[m];field=new V[m];
                major=new bool[m];review=new bool[m];severe=new bool[m];allowed=new int[m];adj=Lists(m);star=Lists(n);
                var edge=new Dictionary<long,int>();
                for(int k=0;k<m;k++)
                {
                    var c=g.Cells[k];major[k]=c.Border || c.Support;
                    var ids=g.Result.Elements[k].Nodes;
                    var t=q[k]=new[]{ids[0]-1,ids[1]-1,ids[3]-1,ids[2]-1};
                    for(int j=0;j<4;j++)
                    {
                        int i=t[j],b=t[(j+1)%4];
                        p[i]=new V(c.Corners[j][0],c.Corners[j][1]);Add(star,i,k);
                        long key=Edge(i,b);int other;
                        if(edge.TryGetValue(key,out other))
                        {
                            Add(adj,k,other);Add(adj,other,k);edge.Remove(key);
                        }
                        else edge.Add(key,k);
                    }
                }
                start=(V[])p.Clone();mesh.quads=q.ToList();
                var anchors=new V[m];var weight=new double[m];
                foreach(var e in edge)
                {
                    int i=(int)(e.Key>>32),j=(int)(e.Key&0xffffffff);
                    fixedNode[i]=fixedNode[j]=true;
                    anchors[e.Value]+=Cross4(p[j]-p[i])*8;weight[e.Value]+=8;
                }
                for(int k=0;k<m;k++)
                {
                    var t=q[k];V center=Centre(p,t);
                    for(int j=0;j<4;j++)
                    {
                        int i=t[j];scale[i]=Math.Min(scale[i],(p[t[(j+1)%4]]-p[i]).Len);
                    }
                    // Finite segments prescribe a tangent. Circular point
                    // bearings have no preferred direction.
                    foreach(var s in src.strips)
                    {
                        V d=new V(s[2]-s[0],s[3]-s[1]);
                        if(d.Len<1e-8)continue;
                        double a=1-StripDistance(s,center)/s[4];
                        if(a>0){anchors[k]+=Cross4(d)*(2*a*a);weight[k]+=2*a*a;}
                    }
                    foreach(var f in src.footprints)if(f.Distance(center)<=1e-8)
                    {
                        anchors[k]+=Cross4(f.Corners[1]-f.Corners[0])*6;weight[k]+=6;
                    }
                    V axis=Axis(k);
                    angle[k]=Math.Atan2(axis.y,axis.x);
                    // Weak prior resolves opposite fourth powers at a 45 degree seam.
                    field[k]=Cross4(axis);anchors[k]+=field[k]*.018;weight[k]+=.018;
                }
                initial=(double[])angle.Clone();
                for(int pass=0;pass<140;pass++)
                {
                    double change=0;
                    for(int j=0;j<m;j++)
                    {
                        int k=pass%2==0?j:m-1-j;
                        V sum=anchors[k];
                        foreach(int i in adj[k])sum+=field[i];
                        V v=sum*(1/(adj[k].Length+weight[k]));
                        // Soft unit constraint keeps the field from vanishing
                        // across a right/diagonal transition. Leave true zeros free.
                        v=v*(1.0/Math.Sqrt(.85+.15*Dot(v,v)));
                        change=Math.Max(change,(v-field[k]).Len);field[k]=v;
                    }
                    if(change<1e-7)break;
                }
                for(int k=0;k<m;k++)
                    target[k]=field[k].Len<1e-6?angle[k]:.25*Math.Atan2(field[k].y,field[k].x);
                for(int i=0;i<n;i++)
                {
                    rounded[i]=Rounded(World(plan,p[i]));
                    fixedNode[i]|=pins.Contains(i) || src.footprints.Any(f=>f.Distance(p[i])<=1e-8);
                    if(fixedNode[i])continue;
                    double radius=.45*scale[i];
                    foreach(var s in src.strips)
                    {
                        double d=StripDistance(s,p[i]);
                        // Keep membership, exact axis nodes and bearing centres.
                        radius=Math.Min(radius,Math.Abs(d-s[4])*.98);
                        if(d<=s[4])radius=Math.Min(radius,Math.Min(.18*scale[i],d*.6));
                    }
                    foreach(var f in src.footprints)radius=Math.Min(radius,.95*f.Distance(p[i]));
                    limit[i]=radius;
                    if(radius<1e-8){fixedNode[i]=true;continue;}
                    if(star[i].Any(k=>Math.Abs(Wrap(angle[k]-target[k]))>.0005 ||
                        adj[k].Any(l=>Math.Abs(Wrap(angle[k]-angle[l]))>.0005)))active.Add(i);
                }
                work.AddRange(active.SelectMany(i=>star[i]).Distinct().OrderBy(i=>i));
                for(int k=0;k<m;k++)allowed[k]=Flags(k,out review[k],out severe[k]);
            }
            int Mask(int k,ShapeCheck a,ShapeCheck b)
            {
                return (a.Severe?1:0)+(b.Severe?2:0)+(a.Review(major[k])?4:0)+(b.Review(major[k])?8:0);
            }
            int Flags(int k,out bool flag,out bool bad)
            {
                ShapeCheck a,b=new ShapeCheck();
                Plan.Check(Measure(p,q[k],out a) && Measure(rounded,q[k],out b),"Invalid cell at solver precision.");
                flag=a.Review(major[k]) || b.Review(major[k]);bad=a.Severe || b.Severe;
                return Mask(k,a,b);
            }
            // Gradient of squared direction errors and jumps, plus a
            // scale-independent orthogonality penalty at the four corners.
            void Gradient()
            {
                Array.Clear(grad,0,grad.Length);
                foreach(int k in work)
                {
                    V d=Axis(k);angle[k]=Math.Atan2(d.y,d.x);
                }
                foreach(int k in work)
                {
                    double drift0=Wrap(angle[k]-target[k]);
                    double t=.5*field[k].Len*drift0/(1+2*Math.Abs(drift0));
                    foreach(int l in adj[k])
                    {
                        double drift=Wrap(angle[k]-angle[l]);
                        t+=drift+3.5*Math.Sign(drift)*Math.Max(0,Math.Abs(drift)-.40);
                    }
                    V d=Axis(k),r=d.Normal*(t/Dot(d,d));
                    int[] ids=q[k];
                    grad[ids[0]]-=r+r.Normal;grad[ids[2]]+=r+r.Normal;
                    grad[ids[1]]+=r-r.Normal;grad[ids[3]]-=r-r.Normal;
                    for(int j=0;j<4;j++)
                    {
                        int i=ids[j],a=ids[(j+1)%4],b=ids[(j+3)%4];
                        V u=p[a]-p[i],v=p[b]-p[i];
                        double skew=Math.Atan2(Dot(u,v),Cross(u,v));
                        double factor=.018*skew+Math.Sign(skew)*(.18*Math.Max(0,Math.Abs(skew)-.25)+
                            3*Math.Max(0,Math.Abs(skew)-.52));
                        double log=Math.Log(u.Len/v.Len);
                        double stretch=.015*log+.35*Math.Sign(log)*Math.Max(0,Math.Abs(log)-.44);
                        V da=u.Normal*(factor/Dot(u,u)),db=v.Normal*(-factor/Dot(v,v));
                        da+=u*(stretch/Dot(u,u));db-=v*(stretch/Dot(v,v));
                        grad[a]+=da;grad[b]+=db;grad[i]-=da+db;
                    }
                }
            }
            bool Allowed(int i)
            {
                foreach(int k in star[i])
                {
                    ShapeCheck a,b;
                    if(!Measure(p,q[k],out a) || !Measure(rounded,q[k],out b))return false;
                    if((Mask(k,a,b)&~allowed[k])!=0)return false;
                    if(a.Ratio>2.05 && a.Ratio>originalRatio[k]+1e-8)return false;
                }
                return true;
            }
            double[] Metrics(double[] angles)
            {
                double mismatch=0,jump=0,peak=0;int count=0;
                for(int k=0;k<q.Length;k++)
                {
                    double d=Wrap(angles[k]-target[k])*Deg;
                    mismatch+=field[k].Len*d*d;
                    foreach(int j in adj[k])if(j>k)
                    {
                        double a=Wrap(angles[k]-angles[j])*Deg;
                        jump+=a*a;count++;peak=Math.Max(peak,Math.Abs(a));
                    }
                }
                return new[]{Math.Sqrt(mismatch/Math.Max(1e-10,field.Sum(a=>a.Len))),Math.Sqrt(jump/Math.Max(count,1)),peak};
            }
            public Grid Run(Grid source,Paving owner)
            {
                double[] before=Metrics(initial),best=before;
                var saved=(V[])p.Clone();
                int prior=review.Count(x=>x),bad=severe.Count(x=>x);
                for(int pass=0;pass<65 && active.Count>0;pass++)
                {
                    Gradient();
                    foreach(int i in active)
                    {
                        V v=p[i];V step=grad[i]*(-.057*scale[i]*scale[i]);
                        V d=v+step-start[i];
                        if(d.Len>limit[i])step=start[i]+d*(limit[i]/d.Len)-v;
                        if(step.Len<1e-9)continue;
                        bool ok=false;
                        for(int j=0;j<5;j++)
                        {
                            p[i]=v+step;rounded[i]=Rounded(World(plan,p[i]));
                            if(Allowed(i)){ok=true;break;}
                            step=step*.4;
                        }
                        if(!ok){p[i]=v;rounded[i]=Rounded(World(plan,v));}
                    }
                    if(pass%8!=0)continue;
                    foreach(int k in work)
                    {
                        V d=Axis(k);angle[k]=Math.Atan2(d.y,d.x);
                    }
                    var score=Metrics(angle);
                    if(score[0]<=before[0]+1e-9 && score[1]<=before[1]+1e-9 && score[2]<=before[2]+1e-8 &&
                        score[0]+score[1]<best[0]+best[1]-1e-8)
                    {
                        best=score;Array.Copy(p,saved,p.Length);
                    }
                }
                Array.Copy(saved,p,p.Length);
                if(bad>0 && owner==null && !mesh.HasFaces)
                {
                    // A three-quad fan can need a simultaneous correction.
                    mesh.finished=(V[])p.Clone();
                    var trial=new Grid(plan,source.Step,true,new Model());
                    mesh.Finish(trial,p);
                    var check=mesh.Evaluate(trial,0,0,false);
                    if(mesh.RepairSpans(ref trial,ref check).Count>1)
                    {
                        Array.Copy(mesh.finished,p,p.Length);
                        for(int k=0;k<q.Length;k++)
                        {
                            V d=Axis(k);angle[k]=Math.Atan2(d.y,d.x);
                        }
                        var score=Metrics(angle);
                        if(score[0]<=before[0] && score[1]<=before[1] && score[2]<=before[2]+1e-8)
                        {best=score;Array.Copy(p,saved,p.Length);}
                        else Array.Copy(saved,p,p.Length);
                    }
                }
                if(source.WingStrategy=="structured")
                {
                    // Alignment must leave the structured mesh usable as L0.
                    mesh.finished=p;
                    try{mesh.GradeReport(plan,0,false);}
                    catch(InvalidDataException){Array.Copy(start,p,p.Length);best=before;}
                }
                int changed=Enumerable.Range(0,p.Length).Count(i=>(start[i]-p[i]).Len>1e-9);
                for(int i=0;i<p.Length;i++)rounded[i]=Rounded(World(plan,p[i]));
                for(int k=0;k<q.Length;k++)
                {
                    V d=Axis(k);angle[k]=Math.Atan2(d.y,d.x);
                    Flags(k,out review[k],out severe[k]);
                }
                stats.Add("stage,weighted_field_rms_deg,neighbor_rms_deg,worst_turn_deg,review,severe,moved_nodes");
                stats.Add("before,"+string.Join(",",before.Select(Numbers.F))+","+prior+","+bad+",0");
                stats.Add("after,"+string.Join(",",best.Select(Numbers.F))+","+review.Count(x=>x)+","+severe.Count(x=>x)+","+changed);
                var output=source;
                if(changed>0)
                {
                    mesh.nodes=p.ToList();mesh.CheckEdges();
                    output=new Grid(plan,source.Step,true,new Model());
                    mesh.Finish(output,p);
                    Plan.Check(output.Cells.Select((c,i)=>c.Support==source.Cells[i].Support && c.Border==source.Cells[i].Border).All(x=>x),
                        "Cross field changed a protected zone.");
                    if(mesh.HasFaces)mesh.InspectFaces(output,null,null,true);
                }
                if(output!=source)output.Result.Notes.AddRange(source.Result.Notes);
                output.Field=this;
                output.WingTrials=source.WingTrials;output.WingStrategy=source.WingStrategy;
                if(owner!=null)owner.finished=saved;
                output.Result.Notes.Add("Cross field in local axes. Fixed connectivity. See directions.csv and field-check.csv. Nodes moved: "+changed+".");
                return output;
            }
            public void Write(string dir)
            {
                File.WriteAllLines(Path.Combine(dir,"field-check.csv"),stats);
                using(var writer=new StreamWriter(Path.Combine(dir,"directions.csv")))
                {
                    writer.WriteLine("element,u_m,v_m,target_deg,confidence,before_deg,after_deg,mean_neighbor_turn_deg");
                    for(int k=0;k<q.Length;k++)
                    {
                        V v=Centre(p,q[k]);
                        double turn=adj[k].Length==0?0:adj[k].Average(i=>Math.Abs(Wrap(angle[k]-angle[i])))*Deg;
                        writer.WriteLine((k+1)+","+string.Join(",",new[]{v.x,v.y,Wrap(target[k])*Deg,field[k].Len,
                            Wrap(initial[k])*Deg,Wrap(angle[k])*Deg,turn}.Select(Numbers.F)));
                    }
                }
            }
            public double Target(int k){return target[k];}
            public string Describe(int k)
            {
                return Ui.F("FE {0}   /   target {1:0.0}°   /   mesh {2:0.0}°   /   misalignment {3:0.0}°",
                    k+1,Wrap(target[k])*Deg,Wrap(angle[k])*Deg,Math.Abs(Wrap(target[k]-angle[k]))*Deg);
            }
        }
        public static Grid Align(Grid g,Paving owner=null)
        {
            return new CrossField(g,owner==null?new HashSet<int>():owner.restrained).Run(g,owner);
        }
    }
}
