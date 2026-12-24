using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        bool blocks,smoothWing,splitCorners,alongSeam;
        double pitchScale=1,edgeLimit;
        bool cornerFan;
        // The pentagon A-B-C-D-E has seam A-B. Split the long side E-D
        // at F. Three patches meet at O with the same node count on each
        // shared row. Keep every actual seam station from the core.
        void BlockCap(V[] cap,V[] seam)
        {
            Plan.Check(cap.Length==5,"Three blocks need a five-sided cap.");
            V a=cap[0],b=cap[1],c=cap[2],d=cap[3],e=cap[4];
            int n=seam.Length-1,m=Math.Max(2,(int)Math.Round((c-b).Len/h));
            int k=Math.Max(2,(int)Math.Round(((d-c).Len+(e-a).Len)*.5/h));
            V f=At(e,d,(double)m/(m+n));
            V o=(a*(1.0/m)+c*(1.0/n)+f*(1.0/k))*(1.0/(1.0/m+1.0/n+1.0/k));
            Patch(a,b,c,o,n,m,seam);
            Patch(c,d,f,o,k,n,null);
            Patch(f,e,a,o,m,k,null);
        }
        void Patch(V a,V b,V c,V d,int nx,int ny,V[] bottom)
        {
            Plan.Check((long)nx*ny+quads.Count<=120000,"Contour cell budget exceeded.");
            Func<int,int,V> point=(i,j)=>At(bottom==null?At(a,b,(double)i/nx):bottom[i],
                At(d,c,(double)i/nx),(double)j/ny);
            for(int j=0;j<ny;j++)for(int i=0;i<nx;i++)
                Quad(point(i,j),point(i+1,j),point(i+1,j+1),point(i,j+1));
        }

        // Project each angle and side constraint onto the available
        // degrees of freedom. Only straight exterior runs may slide.
        void Slide(V[] p,bool[] rim,Dictionary<long,int> count)
        {
            var adj=p.Select(x=>new List<int>()).ToArray();
            foreach(var pair in count)if(pair.Value==1)
            {
                int i=(int)(pair.Key>>32),j=(int)(pair.Key&0xffffffff);
                adj[i].Add(j);adj[j].Add(i);
            }
            var initial=(V[])p.Clone();
            var fixedRing=new HashSet<int>();
            if(hole!=null)
            {
                var queue=new Queue<int>(Enumerable.Range(0,p.Length).Where(i=>rim[i] && hole.Any(v=>(v-p[i]).Len<1e-6)));
                while(queue.Count>0)
                {
                    int i=queue.Dequeue();
                    if(fixedRing.Add(i))foreach(int j in adj[i])queue.Enqueue(j);
                }
            }
            var tangent=new V[p.Length];
            for(int i=0;i<p.Length;i++)if(adj[i].Count==2)
            {
                V a=p[adj[i][0]]-p[i],b=p[adj[i][1]]-p[i];
                if(Dot(a,b)<0 && Math.Abs(Cross(a,b))<1e-10*a.Len*b.Len &&
                   !fixedRing.Contains(i))tangent[i]=a*(1/a.Len);
            }
            Func<int,V,V> project=(i,x)=>rim[i]?tangent[i]*Dot(tangent[i],x):x;
            var cells=bent?quads.ToArray():quads.Where(q=>{
                ShapeCheck s;return !Measure(p,q,out s) || s.Severe || s.Min<60.2 || s.Max>119.8 || s.Ratio>1.91;
            }).ToArray();
            var active=new HashSet<int>(cells.SelectMany(q=>q));
            for(int n=0;n<(edgeLimit>0?9:3);n++)active.UnionWith(quads.Where(q=>q.Any(active.Contains)).SelectMany(q=>q).ToArray());
            cells=quads.Where(q=>q.Any(active.Contains)).ToArray();
            if(edgeLimit>0)for(int i=0;i<rim.Length;i++)rim[i]|=!active.Contains(i);
            var preferred=new HashSet<int[]>(cells.Where(q=>q.Any(i=>rim[i] || Near(p[i]))));
            var degree=new int[p.Length];
            foreach(int[] q in quads)foreach(int i in q)degree[i]++;

            var pairs=new List<Tuple<int[],int[]>>();
            if(bent)
            {
                var other=new Dictionary<long,int[]>();
                foreach(var q in cells)for(int j=0;j<4;j++)
                {
                    long edge=Edge(q[j],q[(j+1)%4]);int[] prev;
                    if(other.TryGetValue(edge,out prev))pairs.Add(Tuple.Create(q,prev));
                    else other.Add(edge,q);
                }
            }
            var relaxed=new HashSet<int[]>(cells.Where(q=>q.Any(i=>!rim[i] && degree[i]==3)));
            for(int pass=0;pass<1260;pass++)
            {
                double worst=0;
                foreach(var pair in pairs)worst=Math.Max(worst,GradePair(p,pair.Item1,pair.Item2,rim,1.465,true));
                foreach(var q in cells)
                {
                    bool protect=preferred.Contains(q);
                    if(pass==75 || pass==155 || pass==245)
                    {
                        ShapeCheck m;Measure(p,q,out m);
                        double gap=pass==75?4:pass==155?1.5:.1;
                        if(m.Min<75-gap || m.Max>105+gap)relaxed.Add(q);
                    }
                    double bound=edgeLimit==0 && pass<400 && !relaxed.Contains(q)?(protect?14.6:14.8)*Math.PI/180:(bent || edgeLimit>0 && !cornerFan?29.4*Math.PI/180:Math.PI/6);
                    double hi=0,lo=double.MaxValue;int big=0,small=0;
                    for(int t=0;t<4;t++)
                    {
                        int i=q[t],a=q[(t+1)%4],b=q[(t+3)%4];
                        V u=p[a]-p[i],v=p[b]-p[i];
                        Plan.Check(u.Len>1e-9 && v.Len>1e-9,"Collapsed wing edge.");
                        if(u.Len>hi){hi=u.Len;big=t;}if(u.Len<lo){lo=u.Len;small=t;}
                        double skew=Math.Atan2(Dot(u,v),Cross(u,v));
                        double err=skew-Math.Min(bound,Math.Max(-bound,skew));
                        if(Math.Abs(err)<1e-8)continue;
                        V da=u.Normal*(-1/Dot(u,u)),db=v.Normal*(1/Dot(v,v)),di=project(i,(da+db)*(-1));
                        da=project(a,da);db=project(b,db);
                        double weight=Dot(da,da)+Dot(db,db)+Dot(di,di);
                        if(weight<1e-14)continue;
                        double scale=.94*err/weight;
                        p[a]+=da*scale;p[b]+=db*scale;p[i]+=di*scale;
                        worst=Math.Max(worst,Math.Abs(err));
                    }
                    if(edgeLimit>0 && hi>edgeLimit)
                    {
                        int m=q[big],n=q[(big+1)%4];
                        V d=(p[n]-p[m])*(.55*(hi-edgeLimit)/hi);
                        p[m]+=project(m,d);p[n]-=project(n,d);
                        worst=Math.Max(worst,(hi-edgeLimit)/hi);
                    }
                    double limit=edgeLimit>0?(protect?1.75:1.9):bent?1.57:pass<350 && protect?1.58:pass<680?1.99:2.43;
                    if(hi<=lo*limit)continue;
                    int s=q[small],t1=q[(small+1)%4],l=q[big],r=q[(big+1)%4];
                    double move=(hi-limit*lo)*.18;
                    V ds=(p[t1]-p[s])*(move/lo),dl=(p[r]-p[l])*(move/hi);
                    p[s]-=project(s,ds);p[t1]+=project(t1,ds);
                    p[l]+=project(l,dl);p[r]-=project(r,dl);
                    worst=Math.Max(worst,move/lo);
                }
                if(worst<1e-7)break;
            }
            for(int i=0;i<p.Length;i++)foreach(int j in adj[i])
                Plan.Check(Dot(initial[j]-initial[i],p[j]-p[i])>0,"Wing boundary order changed.");
        }

        Grid SelectWing(Grid g)
        {
            Grid best=null;int[] bestScore=null;string winner=null,failure=null;
            var rows=new List<string>();
            string[] names={"edge","corner","edge-plus38","edge-minus38","edge-plus65","denser","wider",
                "seam-plus22","seam-plus15","seam-minus15","seam-minus18","three-block","plain","structured",
                "fine-minus32","fine-plus42","wide-plus65","wide-minus32"};
            double[] phases={0,0,.38,-.38,.65,0,0,.22,.15,-.15,-.18,.5,0,0,-.32,.42,.65,-.32};
            double[] scales={1,1,1,1,1,.91,1.1,1,1,1,1,1,1,1,.9,.9,1.1,1.1};
            for(int pass=0;pass<names.Length;pass++)
            {
                // Reserve four additional seam layouts for unresolved distortions.
                if(pass>=14 && best!=null && bestScore[0]==0)break;
                var job=new Paving{outer=outer,hole=hole,h=g.Step,phase=phases[pass],blocks=pass==11,
                    alongSeam=pass>=7 && pass!=12,pitchScale=scales[pass],smoothWing=pass!=12,
                    splitCorners=pass>0 && pass!=12};
                job.strips.AddRange(strips);
                var trial=new Grid(g.Input,g.Step,true,new Model());
                try
                {
                    if(pass==13)
                    {
                        V[] bend;
                        if(!job.Bend(out bend))continue;
                        job.BendRows(bend,g.Step);
                        job.Finish(trial,job.finished);
                        job.GradeReport(g.Input,0,false);
                    }
                    else
                    {
                        job.Core();
                        job.Finish(trial);
                        if(job.caps.Count==0)return trial;
                    }
                    var grade=job.Evaluate(trial,0,0,false);
                    var rank=new[]{grade.Severity.Sum(),grade.Severity[0],grade.Severity[1],
                        8*grade.Review[0]+5*grade.Review[1]+grade.Review.Sum(),grade.Review[0],grade.Review.Sum(),trial.Cells.Count};
                    rows.Add(names[pass]+",valid,"+string.Join(",",rank));
                    if(best==null || BetterWing(rank,bestScore))
                    {
                        best=trial;bestScore=rank;winner=names[pass];
                    }
                }
                catch(InvalidDataException ex)
                {
                    if(pass!=13 && job.caps.Count==0)throw;
                    rows.Add(names[pass]+",invalid,,,,,,,");
                    if(failure==null)failure=ex.Message;
                }
            }
            Plan.Check(best!=null,failure);
            g.WingStrategy=winner;
            g.WingTrials=new List<string>{"selected,strategy,status,severe,rim_severe,bearing_only_severe,weighted_review,rim_review,review,quads"};
            foreach(string row in rows)g.WingTrials.Add((row.StartsWith(winner+",",StringComparison.Ordinal)?"1,":"0,")+row);
            return best;
        }
        static bool BetterWing(int[] a,int[] b)
        {
            for(int i=0;i<a.Length;i++)if(a[i]!=b[i])return a[i]<b[i];
            return false;
        }
    }
}
