using System;
using System.Collections.Generic;
using System.Linq;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        // Two adjacent 2x2 patches form a hexagon with one midpoint on
        // each side. Rotating its internal row changes four valences.
        sealed class Reroute
        {
            readonly Paving job;
            readonly Plan plan;
            readonly CrossField guide;
            readonly V[] p;
            readonly int[][] cells;
            readonly List<int>[] stars;
            readonly bool[] rim,locked;
            readonly V[] rounded;
            public readonly HashSet<int> Changed=new HashSet<int>();
            readonly V[] centres;
            public int Trials {get;private set;}
            readonly List<string> log=new List<string>{"step,old_row,new_row,support_nodes_before,support_nodes_after,support_review_before,support_review_after,span_review_before,span_review_after"};
            public Reroute(Paving mesh,Grid g)
            {
                job=mesh;plan=g.Input;guide=g.Field;
                p=(V[])job.finished.Clone();cells=mesh.quads.ToArray();
                centres=cells.Select(Centre).ToArray();
                stars=p.Select(x=>new List<int>()).ToArray();
                rounded=p.Select(v=>Rounded(World(plan,v))).ToArray();
                var edges=new HashSet<long>();
                rim=new bool[p.Length];locked=new bool[p.Length];
                for(int k=0;k<cells.Length;k++)
                for(int j=0;j<4;j++)
                {
                    int i=cells[k][j];stars[i].Add(k);
                    long e=Edge(i,cells[k][(j+1)%4]);
                    if(!edges.Add(e))edges.Remove(e);
                }
                foreach(long e in edges)rim[(int)(e>>32)]=rim[(int)(e&0xffffffff)]=true;
                for(int i=0;i<p.Length;i++)locked[i]=rim[i] || mesh.restrained.Contains(i) ||
                    mesh.strips.Any(s=>StripDistance(s,p[i])<1e-8);
            }
            int Next(int k,int i,int step)
            {
                int[] q=cells[k];
                return q[(Array.IndexOf(q,i)+step)%4];
            }
            // Trace four positively oriented cells around an interior centre.
            int[] Ring(int centre,int start)
            {
                if(stars[centre].Count!=4 || locked[centre])return null;
                int[] r=new int[8];int i=start;
                for(int j=0;j<8;j+=2)
                {
                    int k=stars[centre].FindIndex(id=>Next(id,centre,1)==i);
                    if(k<0)return null;
                    int face=stars[centre][k];
                    r[j]=i;r[j+1]=Next(face,centre,2);i=Next(face,centre,3);
                }
                return i==start?r:null;
            }
            sealed class Move
            {
                public int[] ids,loop;
                public int[][] old,replacement;
                public int shift;
                public string Row(int i){return (loop[i]+1)+" "+(loop[i+6]+1);}
            }
            IEnumerable<Move> Moves(int a)
            {
                foreach(int k in stars[a].ToArray())
                {
                    int m=Next(k,a,1),x=Next(k,a,2);
                    if(locked[m] || stars[m].Count!=4)continue;
                    int opposite=stars[m].FindIndex(j=>Next(j,m,1)==a);
                    if(opposite<0)continue;
                    int y=Next(stars[m][opposite],m,3);
                    var l=Ring(x,m);var r=Ring(y,m);
                    if(l==null || r==null || l[7]!=a || r[1]!=a || l[1]!=r[7])continue;
                    int[] loop=r.Skip(1).Take(6).Concat(l.Skip(1).Take(6)).ToArray();
                    var ids=stars[x].Concat(stars[y]).OrderBy(i=>i).ToArray();
                    if(loop.Where((id,n)=>n%2==1).Any(id=>stars[id].Count!=4) ||
                        loop.Concat(new[]{x,m,y}).Distinct().Count()!=15 || ids.Distinct().Count()!=8 ||
                        loop.Any(i=>rim[i] || job.restrained.Contains(i)) || stars[loop[6]].Count<4)continue;
                    foreach(int h in new[]{2,4})
                    {
                        if(stars[loop[h]].Count>4 || stars[loop[h+6]].Count>4 ||
                            Math.Min(stars[loop[h]].Count,stars[loop[h+6]].Count)!=3)continue;
                        var rows=new List<int[]>();
                        for(int side=0;side<2;side++)
                        {
                            int[] t=Enumerable.Range(0,7).Select(j=>loop[(j+h+side*6)%12]).Concat(new[]{m}).ToArray();
                            for(int j=0;j<8;j+=2)rows.Add(new[]{t[j],t[j+1],side==0?y:x,t[(j+7)%8]});
                        }
                        yield return new Move{ids=ids,loop=loop,shift=h,old=ids.Select(i=>cells[i]).ToArray(),replacement=rows.ToArray()};
                    }
                }
            }
            void Switch(Move move,bool forward)
            {
                for(int j=0;j<8;j++)
                {
                    int k=move.ids[j];
                    foreach(int i in cells[k])stars[i].Remove(k);
                    cells[k]=(forward?move.replacement:move.old)[j];
                    foreach(int i in cells[k])stars[i].Add(k);
                }
            }
            sealed class Score
            {
                public int wall,point,bear,total,bad,support,span;
                public int[] counts;
                public readonly HashSet<int> close=new HashSet<int>();
                public double fit;
            }
            V Centre(int[] q){return (p[q[0]]+p[q[1]]+p[q[2]]+p[q[3]])*.25;}
            Score Rate(int[] local,int[] vertices,int[] replaced)
            {
                var s=new Score{counts=new int[job.strips.Count]};
                foreach(int i in vertices)
                {
                    rounded[i]=Rounded(World(plan,p[i]));
                    if(double.IsNaN(p[i].Len) || double.IsInfinity(p[i].Len)){s.bad+=100;return s;}
                    if(rim[i] || stars[i].Count==4)continue;
                    s.total++;
                    bool wall=false,point=false;
                    double gap=double.MaxValue;
                    for(int j=0;j<job.strips.Count;j++)
                    {
                        var b=job.strips[j];
                        double dist=StripDistance(b,p[i])-b[4];
                        gap=Math.Min(gap,dist);
                        if(dist>0)continue;
                        s.counts[j]++;
                        if(b[0]==b[2] && b[1]==b[3])point=true;else wall=true;
                    }
                    double minGap=Math.Max(.00002,.12*stars[i].Min(k=>(p[Next(k,i,1)]-p[i]).Len));
                    if(gap>0 && gap<minGap)s.close.Add(i);
                    if(wall)s.wall++;if(point)s.point++;if(point || wall)s.bear++;
                }
                foreach(int k in local)
                {
                    int[] q=cells[k];ShapeCheck u,v;
                    if(!Measure(p,q,out u) || !Measure(rounded,q,out v)){s.bad+=100;continue;}
                    bool support=q.Any(i=>job.Near(p[i]));
                    if(u.Ratio>2.1 || v.Ratio>2.1)s.bad+=10;
                    if(u.Severe || v.Severe)s.bad++;
                    if(u.Review(support) || v.Review(support)){if(support)s.support++;else s.span++;}
                    V d=p[q[2]]-p[q[0]],e=p[q[3]]-p[q[1]],z=d-e-(d+e).Normal;
                    // Row rotation reuses element IDs. Compare against the
                    // nearest original cross in the block, not the old ID.
                    int target=k;
                    if(Array.IndexOf(replaced,k)>=0)
                    {
                        V centre=Centre(q);
                        target=replaced.OrderBy(id=>(centre-centres[id]).Len).First();
                    }
                    double diff=CrossField.Wrap(Math.Atan2(z.y,z.x)-guide.Target(target));
                    s.fit+=diff*diff;
                }
                return s;
            }
            // Search radially for clearance from all overlapping bearing bands.
            V Away(int i,double clearance,bool wide=false)
            {
                V x=p[i];
                if(!job.Near(x))return x;
                var bands=job.strips.Where(s=>StripDistance(s,x)<s[4]+1.5).ToArray();
                double step=stars[i].Average(k=>(p[Next(k,i,1)]-x).Len);
                for(int l=1;l<=(wide?55:30);l++)for(int j=0;j<32;j++)
                {
                    V v=x+new V(Math.Cos(j*Math.PI/16),Math.Sin(j*Math.PI/16))*(step*l*.1);
                    if(bands.All(s=>StripDistance(s,v)>s[4]+clearance*step))return v;
                }
                return x;
            }
            // Project the relative polar rotations at shared edges. A pair
            // of adjacent quads contributes to the same two corner nodes.
            V Axis(int k)
            {
                var t=cells[k];V u=p[t[2]]-p[t[0]],v=p[t[3]]-p[t[1]];
                return u-v-(u+v).Normal;
            }
            void Rotate(int k,V axis,double angle,HashSet<int> free)
            {
                var t=cells[k];V r=axis.Normal*angle;
                if(free.Contains(t[0]))p[t[0]]-=r+r.Normal;
                if(free.Contains(t[1]))p[t[1]]+=r-r.Normal;
                if(free.Contains(t[2]))p[t[2]]+=r+r.Normal;
                if(free.Contains(t[3]))p[t[3]]-=r-r.Normal;
            }
            void Smooth(List<Tuple<int,int>> pairs,HashSet<int> free,double threshold)
            {
                foreach(var pair in pairs)
                {
                    int i=pair.Item1,j=pair.Item2;
                    V a=Axis(i),b=Axis(j);
                    double d=CrossField.Wrap(Math.Atan2(Cross(a,b),Dot(a,b)));
                    if(Math.Abs(d)<threshold)continue;
                    double step=(d-Math.Sign(d)*threshold)*.045;
                    Rotate(i,a,step,free);Rotate(j,b,-step,free);
                }
            }
            void Relax(int[] local,int[] active,double clearance,int focus=-1,bool gradual=false)
            {
                var free=new HashSet<int>(active);
                if(focus<0)for(int pass=0;pass<12;pass++)
                foreach(int i in active)
                {
                    V sum=new V();
                    foreach(int k in stars[i])sum+=p[Next(k,i,1)];
                    p[i]=sum*(1.0/stars[i].Count);
                }
                V originTarget=new V();
                var safe=active.Where(i=>focus>=0 && stars[i].Count!=4 && (i==focus || !job.Near(p[i]))).ToArray();
                if(focus>=0)
                {
                    V origin=p[focus],delta=Away(focus,clearance,true)-origin;
                    originTarget=origin+delta;
                    double radius=stars[focus].Average(k=>(p[Next(k,focus,1)]-origin).Len)*7;
                    radius=Math.Min(radius,local.SelectMany(k=>cells[k]).Where(v=>!free.Contains(v)).Min(v=>(p[v]-origin).Len));

                    foreach(int i in active)
                    {
                        double u=Math.Min(1,(p[i]-origin).Len/radius);

                        p[i]+=delta*((1-u)*(1-u)*(1+2*u))*Math.Min(1,radius*.28/Math.Max(1e-9,delta.Len));
                    }
                }
                double[] limits=new double[local.Length],ratios=new double[local.Length];
                for(int n=0;n<local.Length;n++)
                {
                    int[] q=cells[local[n]];
                    limits[n]=(q.Any(i=>stars[i].Count==3)?30:14.8)*Math.PI/180;
                    ratios[n]=q.Any(i=>job.Near(p[i]))?1.565:1.96;
                }
                foreach(int i in active.Where(v=>stars[v].Count==5)){
                    foreach(int k in stars[i].OrderBy(id=>{
                        V u=p[Next(id,i,1)]-p[i],v=p[Next(id,i,3)]-p[i];
                        return Math.Atan2(Cross(u,v),Dot(u,v));
                    }).Take(2))limits[Array.IndexOf(local,k)]=Math.PI/6;
                }
                var aim=focus>=0?new Dictionary<int,V>{{focus,originTarget}}:active.Where(v=>clearance>0 && stars[v].Count!=4 && job.Near(p[v])).ToDictionary(i=>i,i=>Away(i,clearance));
                var edges=new Dictionary<long,int>();var pairs=new List<Tuple<int,int>>();
                foreach(int k in local)for(int j=0;j<4;j++)
                {
                    int l;long key=Edge(cells[k][j],cells[k][(j+1)%4]);
                    if(edges.TryGetValue(key,out l))pairs.Add(Tuple.Create(k,l));else edges[key]=k;
                }
                // Fade the separation and turn targets before the final pure
                // angle / aspect projections. Accept only the measured outcome.
                for(int pass=0;pass<(gradual?4000:focus>=0?1150:880);pass++)
                for(int n=0;n<local.Length;n++)
                {
                    int[] q=cells[local[n]];
                    if(n==0 && pass%5==0 && pass>=100 && !gradual && pass<(focus>=0?540:700))Smooth(pairs,free,(pass<420?26:31)*Math.PI/180);
                    if(n==0 && pass<(focus>=0?370:290))foreach(var entry in aim)p[entry.Key]=At(p[entry.Key],entry.Value,.06);
                    if(n==0 && focus>=0 && pass<(gradual?3490:815) && pass%(gradual?2:3)==0)foreach(int id in safe)
                    {
                        if(id==focus && pass<380)continue;
                        foreach(var band in job.strips)
                        {
                            V a=new V(band[0],band[1]),d=new V(band[2]-a.x,band[3]-a.y);
                            V normal=p[id]-a-d*Math.Max(0,Math.Min(1,Dot(p[id]-a,d)/Math.Max(Dot(d,d),1e-20)));
                            double gap=band[4]+(gradual?.22:.3)*stars[id].Min(k=>(p[Next(k,id,1)]-p[id]).Len)-normal.Len;
                            if(gap>0 && normal.Len>1e-8)p[id]+=normal*((gradual?.7:.35)*gap/normal.Len);
                        }
                    }
                    // Release one incompatible soft target per sweep while the
                    // fan moves. Keep enforcing the hard bounds on every quad.
                    if(gradual && n==0 && pass>=480 && pass<3450 && pass%150==0){
                        double max=0;int worst=-1;
                        for(int z=0;z<local.Length;z++){
                            ShapeCheck a;Measure(p,cells[local[z]],out a);
                            double e=Math.Max(limits[z]<.5?Math.Max(75-a.Min,a.Max-105):0,(a.Ratio-ratios[z]-.02)*20);
                            if(e>max){max=e;worst=z;}
                        }
                        if(worst>=0){limits[worst]=Math.PI/6;ratios[worst]=1.98;}
                    }
                    if(pass==(gradual?3500:focus>=0?590:470))
                    {
                        ShapeCheck a;
                        if(!Measure(p,q,out a)|| a.Min<74.95 || a.Max>105.05)limits[n]=Math.PI/6;
                        if(a.Ratio>ratios[n]+.02)ratios[n]=1.995;
                    }
                    double lo=double.MaxValue,hi=0;int small=0,big=0;
                    for(int j=0;j<4;j++)
                    {
                        int i=q[j],l=q[(j+1)%4],r=q[(j+3)%4];
                        V u=p[l]-p[i],v=p[r]-p[i];
                        double len=u.Len;
                        if(len<lo){lo=len;small=j;}if(len>hi){hi=len;big=j;}
                        if(lo<1e-8 || v.Len<1e-8)return;
                        double skew=Math.Atan2(Dot(u,v),Cross(u,v));
                        double err=skew-Math.Min(limits[n],Math.Max(-limits[n],skew));
                        if(Math.Abs(err)<1e-9)continue;
                        V dl=u.Normal*(-1/Dot(u,u)),dr=v.Normal*(1/Dot(v,v)),di=(dl+dr)*(-1);
                        double w=(free.Contains(l)?Dot(dl,dl):0)+(free.Contains(r)?Dot(dr,dr):0)+(free.Contains(i)?Dot(di,di):0);
                        if(w<1e-15)continue;
                        if(free.Contains(l))p[l]+=dl*(err/w);
                        if(free.Contains(r))p[r]+=dr*(err/w);
                        if(free.Contains(i))p[i]+=di*(err/w);
                    }
                    double step=(hi-ratios[n]*lo)*.21;
                    if(step<=0)continue;
                    int a0=q[small],a1=q[(small+1)%4],b0=q[big],b1=q[(big+1)%4];
                    V ds=(p[a1]-p[a0])*(step/lo),db=(p[b1]-p[b0])*(step/hi);
                    if(free.Contains(a0))p[a0]-=ds;if(free.Contains(a1))p[a1]+=ds;
                    if(free.Contains(b0))p[b0]+=db;if(free.Contains(b1))p[b1]-=db;
                }
            }
            // The fan constraints can sit exactly at 120 degrees. Reuse
            // the solver-precision polish on a compact copy of the patch.
            void PolishPatch(int[] local,int[] active,int[] vertices)
            {
                var idx=vertices.Select((v,i)=>new{v,i}).ToDictionary(t=>t.v,t=>t.i);
                var tmp=new Paving();
                tmp.strips.AddRange(job.strips);
                tmp.quads=local.Select(k=>cells[k].Select(i=>idx[i]).ToArray()).ToList();
                var pinned=vertices.Select(v=>true).ToArray();
                foreach(int i in active)pinned[idx[i]]=false;
                var points=vertices.Select(v=>p[v]).ToArray();
                tmp.Polish(plan,points,pinned,local.Select(k=>true).ToArray());
                foreach(int i in active)p[i]=points[idx[i]];
            }
            sealed class Pick
            {
                public Move move;
                public int[] ids;
                public V[] points;
                public Score before,after;
                public double Cost
                {
                    get{return (after.bear-before.bear)*1000+(after.support-before.support)*30+
                        (after.span-before.span)+2*(after.fit-before.fit);}
                }
            }
            Pick TryMove(Move move,int radius,double clearance)
            {
                var nodes=new HashSet<int>(move.old.SelectMany(q=>q));
                for(int j=0;j<radius;j++)
                {
                    nodes.UnionWith(nodes.SelectMany(v=>stars[v]).SelectMany(k=>cells[k]).ToArray());
                    if(nodes.Count>1600)return null;
                }
                // Freeze the full first row around both exterior and opening.
                int[] active=nodes.Where(v=>!locked[v] && !stars[v].Any(k=>cells[k].Any(t=>rim[t]))).OrderBy(v=>v).ToArray();
                var local=active.SelectMany(v=>stars[v]).Concat(move.ids).Distinct().OrderBy(k=>k).ToArray();
                var vertices=local.SelectMany(k=>cells[k]).Distinct().ToArray();
                V[] saved=active.Select(v=>p[v]).ToArray();
                var before=Rate(local,vertices,move.ids);
                Switch(move,true);
                Pick pick=null;
                Relax(local,active,clearance);
                var after=Rate(local,vertices,move.ids);
                if(after.bad>0 && after.bad<5 && after.bear<before.bear)
                {
                    PolishPatch(local,active,vertices);
                    after=Rate(local,vertices,move.ids);
                }
                if(after.bad==0 && after.bear<before.bear && after.total<=before.total &&
                    after.close.IsSubsetOf(before.close) && after.counts.Zip(before.counts,(a,b)=>a<=b).All(ok=>ok) &&
                    after.wall<=before.wall && after.point<=before.point && after.support<=before.support &&
                    after.support+after.span<=before.support+before.span)
                    pick=new Pick{move=move,ids=active,points=active.Select(v=>p[v]).ToArray(),before=before,after=after};
                Switch(move,false);
                for(int k=0;k<active.Length;k++)p[active[k]]=saved[k];
                return pick;
            }
            // Translate a residual fan and its neighbours with a cubic
            // falloff. Keep the topology, perimeter row and supports fixed.
            public List<string> Clear()
            {
                var audit=new List<string>{"node,local_transitions_before,local_transitions_after,bearing_checks_before,bearing_checks_after,span_checks_before,span_checks_after"};
                int trials=0;
                foreach(int i in Enumerable.Range(0,p.Length).Where(v=>!locked[v] && stars[v].Count!=4 && job.Near(p[v])).OrderBy(v=>stars[v].Count).ToArray())
                {
                    if(!job.Near(p[i]))continue;
                    var nodes=new HashSet<int>{i};
                    for(int j=0;j<8 && nodes.Count<=1600;j++)nodes.UnionWith(nodes.SelectMany(v=>stars[v]).SelectMany(k=>cells[k]).ToArray());
                    if(nodes.Count>1600)continue;
                    int[] active=nodes.Where(v=>!locked[v] && !stars[v].Any(k=>cells[k].Any(t=>rim[t]))).OrderBy(v=>v).ToArray();

                    if(!active.Contains(i))continue;
                    int[] local=active.SelectMany(v=>stars[v]).Distinct().OrderBy(k=>k).ToArray();
                    int[] vertices=local.SelectMany(k=>cells[k]).Distinct().ToArray();
                    V[] saved=active.Select(v=>p[v]).ToArray(),best=null;
                    var empty=new int[0];
                    var before=Rate(local,vertices,empty);
                    Score score=null;
                    double min=double.MaxValue;
                    foreach(double clearance in stars[i].Count==5?new[]{.35,.55,1.15,1.65,2.1}:new[]{.55,1.15,1.65,2.1})
                    {
                        if(trials>=60 || (score!=null && stars[i].Count==5 && score.support>before.support))break;
                        trials++;
                        bool gradual=clearance==.35;
                        Relax(local,active,clearance,i,gradual);
                        var after=Rate(local,vertices,empty);
                        if(after.bad>0 && after.bad<5)
                        {
                            PolishPatch(local,active,vertices);
                            after=Rate(local,vertices,empty);
                        }

                        double cost=after.bear*1000+after.support*20+after.span+after.fit;
                        if(after.bad==0 && !job.Near(p[i]) && after.wall<=before.wall && after.point<=before.point && after.bear<before.bear && after.close.IsSubsetOf(before.close) &&
                            after.counts.Zip(before.counts,(a,b)=>a<=b).All(ok=>ok) && after.support<=before.support+(gradual?5:0) &&
                            after.support+after.span<=before.support+before.span+(gradual?6:0) && cost<min)
                        {min=cost;score=after;best=active.Select(v=>p[v]).ToArray();}
                        for(int k=0;k<active.Length;k++)p[active[k]]=saved[k];
                    }
                    if(best!=null)
                    {
                        for(int k=0;k<active.Length;k++)p[active[k]]=best[k];
                        audit.Add((i+1)+","+before.bear+","+score.bear+","+before.support+","+score.support+","+before.span+","+score.span);
                        Changed.UnionWith(active);
                    }
                    if(trials>=60)break;
                }
                if(audit.Count>1)
                {
                    Changed.RemoveWhere(i=>stars[i].Count!=4);
                    job.quads=cells.ToList();job.finished=p;job.nodes=p.ToList();job.CheckEdges();
                }
                return audit;
            }
            public List<string> Run()
            {
                Trials=0;
                foreach(int i in Enumerable.Range(0,p.Length).Where(v=>!rim[v] && stars[v].Count==5 && job.Near(p[v])).ToArray())
                {
                    if(stars[i].Count!=5 || !job.Near(p[i]))continue;
                    Pick best=null;
                    foreach(Move move in Moves(i).ToArray())
                    foreach(double clearance in new[]{.52,.40,.65,.92,1.15})
                    {
                        if(Trials>=128)break;
                        Trials++;
                        var take=TryMove(move,10,clearance);
                        if(take!=null && (best==null || take.Cost<best.Cost))best=take;
                    }
                    if(best!=null)
                    {
                        var m=best.move;var a=best.before;var b=best.after;
                        Switch(m,true);
                        Changed.UnionWith(best.ids);
                        for(int k=0;k<best.ids.Length;k++)p[best.ids[k]]=best.points[k];
                        log.Add(log.Count+","+m.Row(0)+","+m.Row(m.shift)+","+a.bear+","+b.bear+","+a.support+","+b.support+","+a.span+","+b.span);
                    }
                    if(Trials>=128)break;
                }
                if(log.Count>1)
                {
                    // Preserve the measured span clearance during re-alignment.
                    Changed.RemoveWhere(i=>stars[i].Count!=4 && !job.Near(p[i]));
                    job.quads=cells.ToList();job.finished=p;job.nodes=p.ToList();job.CheckEdges();
                }
                return log;
            }
        }
    }
}
