using System;
using System.Collections.Generic;
using System.Linq;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        List<string> GradeReport(Plan plan,int level,bool verbose=true)
        {
            var report=new List<string>{"level,coordinates,quads,max_side_ratio,above_1_6,max_adjacent_size_ratio,above_1_5"};
            var rounded=finished.Select(v=>Rounded(World(plan,v))).ToArray();
            foreach(var p in new[]{finished,rounded})
            {
                double ratio=1,growth=1;
                int elongated=0,jumps=0;
                var sizes=new Dictionary<long,double>();
                foreach(int[] q in quads)
                {
                    ShapeCheck shape;
                    Plan.Check(Measure(p,q,out shape),"Inverted contour cell.");
                    ratio=Math.Max(ratio,shape.Ratio);
                    if(shape.Ratio>1.6+1e-8)elongated++;
                    double h=Math.Sqrt(Cross(p[q[2]]-p[q[0]],p[q[3]]-p[q[1]])*.5);
                    for(int i=0;i<4;i++)
                    {
                        long e=Edge(q[i],q[(i+1)%4]);double previous;
                        if(!sizes.TryGetValue(e,out previous)){sizes.Add(e,h);continue;}
                        double r=Math.Max(h/previous,previous/h);
                        growth=Math.Max(growth,r);
                        if(r>1.5+1e-8)jumps++;
                    }
                }
                if(verbose)Console.WriteLine("Grading {0}: {1} long, {2} jumps, maxima {3:F6}/{4:F6}",p==finished?"full":"rounded",elongated,jumps,ratio,growth);
                Plan.Check(elongated==0 && jumps==0,"Grading limits exceeded. Check boundary spacing and selected bearings.");
                report.Add(level+","+(p==finished?"full":"rounded")+","+quads.Count+","+Numbers.F(ratio)+","+elongated+","+Numbers.F(growth)+","+jumps);
            }
            return report;
        }

        // Project A_big <= growth^2 * A_small across a common edge.
        // Both polygon area gradients contribute at the shared vertices.
        double GradePair(V[] p,int[] a,int[] b,bool[] fixedNode,double limit,bool apply)
        {
            double x=Cross(p[a[2]]-p[a[0]],p[a[3]]-p[a[1]]);
            double y=Cross(p[b[2]]-p[b[0]],p[b[3]]-p[b[1]]);
            if(x<y){int[] t=a;a=b;b=t;double z=x;x=y;y=z;}
            double diff=x-limit*limit*y;
            if(diff<=0 || y<=0)return 0;
            if(apply)
            {
                var gradient=new Dictionary<int,V>();
                foreach(var q in new[]{a,b})for(int j=0;j<4;j++)
                {
                    int i=q[j];if(fixedNode[i])continue;
                    V d;gradient.TryGetValue(i,out d);
                    gradient[i]=d+(p[q[(j+3)%4]]-p[q[(j+1)%4]]).Normal*(q==a?1:-limit*limit);
                }
                double weight=gradient.Values.Sum(d=>Dot(d,d));
                if(weight>1e-18)foreach(var entry in gradient)p[entry.Key]-=entry.Value*(.65*diff/weight);
            }
            return diff/x;
        }
        void Grade(Plan plan,HashSet<int> seeds,int strategy=0)
        {
            bool wall=strategy!=0;
            bool split=seeds!=null;
            V[] p=finished;
            var val=new int[p.Length];
            var rim=new bool[p.Length];
            var edges=new HashSet<long>();
            var owners=new Dictionary<long,int[]>();
            var pairs=new List<Tuple<int[],int[]>>();
            var adj=p.Select(x=>new List<int>()).ToArray();
            foreach(int[] q in quads)
            for(int j=0;j<4;j++)
            {
                int i=q[j],u=q[(j+1)%4];val[i]++;
                long e=Edge(i,u);
                if(!edges.Add(e)){edges.Remove(e);pairs.Add(Tuple.Create(q,owners[e]));}
                else {owners.Add(e,q);adj[i].Add(u);adj[u].Add(i);}
            }
            foreach(long e in edges)rim[(int)(e>>32)]=rim[(int)(e&0xffffffff)]=true;
            bool[] fixedNode=Enumerable.Range(0,p.Length).Select(i=>rim[i] || restrained.Contains(i)).ToArray();
            // The baseline keeps its entire boundary. On refined levels
            // corners, restraints and the geometric contour remain fixed.
            // Tangential motion is allowed only on a straight segment.
            var sliding=new Dictionary<int,int[]>();
            if(split)for(int i=0;i<p.Length;i++)if(rim[i] && !restrained.Contains(i))
            {
                var ends=adj[i].Where(j=>edges.Contains(Edge(i,j))).ToArray();
                if(ends.Length!=2)continue;
                V a=p[ends[0]]-p[i],b=p[ends[1]]-p[i];
                if(Dot(a,b)<0 && Math.Abs(Cross(a,b))<1e-10*a.Len*b.Len)sliding.Add(i,ends);
            }
            var active=seeds??new HashSet<int>();
            var flags=new bool[quads.Count];
            for(int k=0;k<quads.Count;k++)
            {
                int[] q=quads[k]; ShapeCheck m;
                Plan.Check(Measure(p,q,out m),"Inverted contour cell.");
                flags[k]=m.Min<75-1e-7 || m.Max>105+1e-7;
                if(wall)flags[k]=false;
                if(wall && q.Any(i=>rim[i]))foreach(int i in q)fixedNode[i]=true;
                if(!split && (flags[k] || m.Ratio>1.53))active.UnionWith(q);
            }
            if(!split)foreach(var pair in pairs)if(GradePair(p,pair.Item1,pair.Item2,fixedNode,1.35,false)>0)
            {active.UnionWith(pair.Item1);active.UnionWith(pair.Item2);}
            for(int n=0;n<(wall?2:split?6:3);n++)active.UnionWith(active.SelectMany(i=>adj[i]).ToArray());
            for(int i=0;i<p.Length;i++)fixedNode[i]|=!active.Contains(i);
            // Refine from actual cuts only. A high angle on an unrelated
            // opening must not trigger redistribution around its corners.
            pairs.RemoveAll(pair=>pair.Item1.All(i=>fixedNode[i]) && pair.Item2.All(i=>fixedNode[i]));
            var cells=Enumerable.Range(0,quads.Count).Where(k=>quads[k].Any(i=>!fixedNode[i])).ToArray();
            if(split && !wall)
            {
                for(int pass=0;pass<28;pass++)
                foreach(int i in active)
                {
                    int[] ends;
                    if(sliding.TryGetValue(i,out ends))
                        p[i]=At(p[i],At(p[ends[0]],p[ends[1]],.5),.40);
                    else if(!fixedNode[i] && val[i]==4)
                    {
                        V sum=new V();foreach(int j in adj[i])sum+=p[j];
                        p[i]=At(p[i],sum*.25,.45);
                    }
                }
            }
            var fans=active.Where(i=>strategy!=1 && !fixedNode[i] && val[i]!=4).ToDictionary(i=>i,i=>strips.Where(b=>StripDistance(b,p[i])<b[4]+.6).ToArray());
            // Rebuild the list periodically as the smoothing front moves.
            // h = sqrt(area). Reserve headroom for the solver coordinate grid.
            var jumps=new List<Tuple<int[],int[]>>();
            for(int pass=0;pass<(strategy==1?850:wall?1250:1560);pass++)
            {
                double worst=0;
                if(pass%50==0)jumps=pairs.Where(pair=>GradePair(p,pair.Item1,pair.Item2,fixedNode,1.32,false)>0).ToList();
                foreach(var pair in jumps)worst=Math.Max(worst,GradePair(p,pair.Item1,pair.Item2,fixedNode,split && !wall?1.39:1.47,true));
                foreach(var pair in fans)
                {
                    int i=pair.Key;
                    foreach(var band in pair.Value)
                    {
                        V a=new V(band[0],band[1]),d=new V(band[2]-a.x,band[3]-a.y);
                        V normal=p[i]-a-d*Math.Max(0,Math.Min(1,Dot(p[i]-a,d)/Math.Max(Dot(d,d),1e-20)));
                        double gap=band[4]+(strategy>=3?.006:wall?.015:.15)*adj[i].Min(j=>(p[j]-p[i]).Len)-normal.Len;
                        if(gap>0 && normal.Len>1e-8)p[i]+=normal*((strategy==4?Math.Min(.40,.004/Math.Max(1e-10,gap)):wall?.6:1)*gap/normal.Len);
                    }
                }
                foreach(int k in cells)
                {
                    int[] q=quads[k];
                    // Keep the 75–105 degree objective where possible. Relax
                    // only persistent misses, progressively narrowing the slack.
                    if(wall ? (pass==100 || pass==180 || pass==240) : (pass>=125 && pass%100==25 && pass<1300))
                    {
                        ShapeCheck m;Plan.Check(Measure(p,q,out m),"Inverted contour cell.");
                        double gap=wall?(pass==100?1:pass==180?.2:0):(pass<1200?Math.Pow((1225-pass)/1100.0,2)*4:0);
                        if(m.Min<75-gap || m.Max>105+gap)flags[k]=true;
                    }
                    double limit=(wall && pass>=430?30:flags[k]?30:14.985)*Math.PI/180;
                    int small=0,big=0;double lo=double.MaxValue,hi=0;
                    for(int j=0;j<4;j++)
                    {
                        int i=q[j],a=q[(j+1)%4],b=q[(j+3)%4];
                        V u=p[a]-p[i],v=p[b]-p[i];
                        double len=u.Len;
                        if(len<lo){lo=len;small=j;}if(len>hi){hi=len;big=j;}
                        double skew=Math.Atan2(Dot(u,v),Cross(u,v));
                        double err=skew-Math.Min(limit,Math.Max(-limit,skew));
                        if(Math.Abs(err)<1e-8)continue;
                        V da=u.Normal*(-1/Dot(u,u)),db=v.Normal*(1/Dot(v,v)),di=(da+db)*(-1);
                        double weight=(fixedNode[a]?0:Dot(da,da))+(fixedNode[b]?0:Dot(db,db))+(fixedNode[i]?0:Dot(di,di));
                        if(weight<1e-15)continue;
                        double scale=err/weight;
                        if(!fixedNode[a])p[a]+=da*scale;
                        if(!fixedNode[b])p[b]+=db*scale;
                        if(!fixedNode[i])p[i]+=di*scale;
                        worst=Math.Max(worst,Math.Abs(err));
                    }
                    double ratio=strategy>=3?1.598:1.599;
                    if(hi<=lo*ratio)continue;
                    int s=q[small],t=q[(small+1)%4],l=q[big],r=q[(big+1)%4];
                    V ds=(p[t]-p[s])*(1/lo),dl=(p[r]-p[l])*(1/hi);
                    double move=(hi-lo*ratio)*.18;
                    if(!fixedNode[s])p[s]-=ds*move;
                    if(!fixedNode[t])p[t]+=ds*move;
                    if(!fixedNode[l])p[l]+=dl*move;
                    if(!fixedNode[r])p[r]-=dl*move;
                    worst=Math.Max(worst,move/lo);
                }
                if(worst<2e-8)break;
            }
            Polish(plan,p,fixedNode,flags.Select(v=>true).ToArray());
            nodes=p.ToList();
        }
    }
}
