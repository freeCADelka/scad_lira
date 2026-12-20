using System;
using System.Collections.Generic;
using System.Linq;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        // The loop starts at the first corner of the straight run. Preserve
        // every directed boundary edge, including the zigzag at the back.
        internal static int[][] StripCells(int[] v,List<int> nodes)
        {
            bool pair=v.Length==18;
            int width=pair?6:4;
            var patchList=new List<int[]>();
            int[] row=new int[width+1];
            row[0]=v[v.Length-1];row[width]=v[width+1];
            for(int j=1;j<width;j++)row[j]=nodes[j-1];
            for(int j=0;j<width;j++)patchList.Add(new[]{v[j],v[j+1],row[j+1],row[j]});
            int a=row[1],b=row[2],c=row[width-1],d=nodes[width-1],e=nodes[width],f=nodes[width+1];
            int n=v.Length;

            patchList.Add(new[]{row[0],a,d,v[n-2]});patchList.Add(new[]{v[n-2],d,v[n-4],v[n-3]});
            patchList.Add(new[]{c,row[width],v[width+2],e});patchList.Add(new[]{e,v[width+2],v[width+3],v[width+4]});

            patchList.Add(new[]{d,a,b,f});
            if(!pair)
            {
                patchList.Add(new[]{b,c,e,f});patchList.Add(new[]{d,f,e,v[8]});
            }
            else
            {
                int x=nodes[8],y=nodes[9],h=nodes[10];

                patchList.Add(new[]{b,row[3],x,f});patchList.Add(new[]{d,f,x,v[14]});
                patchList.Add(new[]{v[14],x,v[12],v[13]});patchList.Add(new[]{x,row[3],y,v[12]});
                patchList.Add(new[]{v[12],y,v[10],v[11]});patchList.Add(new[]{row[3],row[4],h,y});
                patchList.Add(new[]{row[4],c,e,h});patchList.Add(new[]{h,e,v[10],y});
            }
            return patchList.ToArray();
        }

        // Work in local coordinates. Hard checks also use the rounded global model.
        sealed class Regularizer
        {
            readonly Paving job;
            readonly Plan plan;
            readonly List<int[]> cells;
            readonly List<int>[] stars;
            readonly bool[] rim,anchor;
            readonly V[] start;
            readonly double[] bound;
            readonly int[] zone;
            readonly bool[] warn,initial;
            readonly List<V> work;
            readonly HashSet<int> rebuilt=new HashSet<int>();
            readonly HashSet<int> changed=new HashSet<int>();
            readonly List<KeyValuePair<int[],int[]>> replacements=new List<KeyValuePair<int[],int[]>>();
            readonly List<string> log=new List<string>{"operation,old_elements,new_elements"};
            readonly double cs,sn;
            public Regularizer(Paving source,Grid grid)
            {
                job=source;plan=grid.Input;
                cs=Math.Cos(plan.Angle*Math.PI/180);sn=Math.Sin(plan.Angle*Math.PI/180);
                start=job.finished;
                cells=new List<int[]>(job.quads);
                work=new List<V>(start);
                stars=start.Select(x=>new List<int>()).ToArray();
                rim=new bool[start.Length];anchor=new bool[start.Length];
                bound=Enumerable.Repeat(double.MaxValue,start.Length).ToArray();
                zone=grid.Cells.Select(c=>c.Border?0:c.Support?1:2).ToArray();
                warn=new bool[cells.Count];
                var edges=new Dictionary<long,int>();
                for(int k=0;k<cells.Count;k++)
                {
                    int[] q=cells[k];
                    for(int j=0;j<4;j++)
                    {
                        int a=q[j],b=q[(j+1)%4];
                        stars[a].Add(k);
                        long edge=Edge(a,b);int n;
                        edges.TryGetValue(edge,out n);edges[edge]=n+1;
                        double h=(start[a]-start[b]).Len;
                        bound[a]=Math.Min(bound[a],h);bound[b]=Math.Min(bound[b],h);
                    }
                    ShapeCheck r;
                    Read(q,out r);
                    warn[k]=grid.Cells[k].Review || r.Review(zone[k]!=2);
                }
                initial=(bool[])warn.Clone();
                bool clearRim=!Enumerable.Range(0,zone.Length).Any(k=>zone[k]==0 && warn[k]);
                bool clearSupport=!Enumerable.Range(0,zone.Length).Any(k=>zone[k]==1 && warn[k]);
                foreach(var e in edges)if(e.Value==1)rim[(int)(e.Key>>32)]=rim[(int)(e.Key&0xffffffff)]=true;
                for(int i=0;i<start.Length;i++)
                {
                    double h=bound[i];
                    bound[i]=.24*h;
                    foreach(var s in job.strips)
                    {
                        V a=new V(s[0],s[1]),d=new V(s[2]-s[0],s[3]-s[1]);
                        double t=d.Len<1e-10?0:Math.Min(1,Math.Max(0,Dot(start[i]-a,d)/Dot(d,d)));
                        double dist=(start[i]-a-d*t).Len;
                        // Keep membership in every individual bearing and pin the load axis.
                        bound[i]=Math.Min(bound[i],Math.Abs(dist-s[4])-.00002);
                        if(dist<=s[4])bound[i]=Math.Min(bound[i],Math.Min(.12*h,dist-.1*h));
                    }
                    anchor[i]=rim[i] || job.restrained.Contains(i) || bound[i]<=0 ||
                        (clearRim && stars[i].Any(k=>zone[k]==0)) || (clearSupport && stars[i].Any(k=>zone[k]==1));
                }
            }
            V Round(V p){return Rounded(new V(plan.X+cs*p.x-sn*p.y,plan.Y+sn*p.x+cs*p.y));}
            readonly V[] coords=new V[4];
            static readonly int[] order={0,1,2,3};
            bool Read(int[] q,out ShapeCheck s)
            {
                for(int j=0;j<4;j++)coords[j]=Round(work[q[j]]);
                return Measure(coords,order,out s);
            }
            bool Check(int[] q,bool major,bool requireClear,double ratio)
            {
                ShapeCheck f,r;
                for(int j=0;j<4;j++)coords[j]=work[q[j]];
                return Measure(coords,order,out f) && Read(q,out r) && !f.Severe && !r.Severe &&
                    Math.Max(f.Ratio,r.Ratio)<=ratio &&
                    (!requireClear || (!f.Review(major) && !r.Review(major)));
            }
            IEnumerable<int> Adjacent(int i)
            {
                foreach(int k in stars[i])
                {
                    int[] q=job.quads[k];int j=Array.IndexOf(q,i);
                    yield return q[(j+1)%4];yield return q[(j+3)%4];
                }
            }
            // Extract the single counterclockwise boundary of a disk of Q4 cells.
            int[] Loop(int[] group,int centre,int size)
            {
                var links=new Dictionary<long,int[]>();
                foreach(int k in group)for(int j=0;j<4;j++)
                {
                    int a=cells[k][j],b=cells[k][(j+1)%4];long e=Edge(a,b);
                    if(!links.Remove(e))links.Add(e,new[]{a,b});
                }
                if(links.Count!=size || links.Values.Select(e=>e[0]).Distinct().Count()!=size)return null;
                var next=links.Values.ToDictionary(e=>e[0],e=>e[1]);
                int[] v=new int[size];int n=centre;
                for(int j=0;j<size;j++){v[(j+2)%size]=n;if(!next.TryGetValue(n,out n))return null;}
                if(n!=centre || v.Distinct().Count()!=size)return null;
                return v;
            }
            int[] Fans(int centre)
            {
                var mid=Adjacent(centre).Where(i=>!rim[i]).Distinct().ToArray();
                if(mid.Length!=2)return new int[0];
                return mid.Concat(mid.SelectMany(Adjacent).Where(i=>!rim[i] && stars[i].Count==3)).Distinct().OrderBy(i=>i).ToArray();
            }

            // Rebuild one or two consecutive pairs of fans. Opposite sides
            // of adjacent strips share every edge, including the end edges.
            void Strip(int centre)
            {
                int[] inside=Fans(centre);
                if(inside.Length!=4)return;
                int[] g=inside.SelectMany(i=>stars[i]).Distinct().OrderBy(k=>k).ToArray();
                if(g.Length!=9 || g.Any(rebuilt.Contains))return;
                int[] v=Loop(g,centre,12);
                if(v==null || v.Take(5).Any(i=>!rim[i]) || v.Skip(5).Any(i=>rim[i]))return;
                bool pair=stars[v[4]].Count==3;

                if(pair)
                {
                    inside=inside.Concat(Fans(v[4])).Distinct().ToArray();
                    if(inside.Length!=7)return;
                    g=inside.SelectMany(i=>stars[i]).Distinct().OrderBy(k=>k).ToArray();

                    if(g.Length!=15 || g.Any(rebuilt.Contains))return;
                    v=Loop(g,centre,18);
                }
                int width=pair?6:4,offset=width+1;
                if(v==null || v.Take(offset).Any(i=>!rim[i]) || v.Skip(offset).Any(i=>rim[i]) ||
                    v.Any(inside.Contains) || g.Count(k=>zone[k]==0 && warn[k])<width-1 ||
                    inside.Any(i=>anchor[i] || job.Near(start[i])))return;
                V t=(start[v[width]]-start[v[0]])*(1.0/width),u=t.Normal,o=start[v[0]]+t*(width*.5);
                if(t.Len<1e-6 || Enumerable.Range(0,offset).Any(i=>(start[v[i]]-start[v[0]]-t*i).Len>.12*t.Len))return;
                if(cells.Count+(pair?4:2)>120000)return;
                var saved=inside.Select(i=>work[i]).ToArray();
                int first=work.Count;
                var nodes=new List<int>(inside);
                int extra=pair?4:2;
                for(int j=0;j<extra;j++){nodes.Add(work.Count);work.Add(o);}
                for(int j=1;j<width;j++)work[nodes[j-1]]=o+u*(pair?.71:.77)+t*(j-width*.5);
                work[nodes[width-1]]=o+u*1.62-t*(width*.5-1.18);
                work[nodes[width]]=o+u*1.62+t*(width*.5-1.18);
                work[nodes[width+1]]=o+u*1.19-t*(pair?1:0);
                if(pair)
                {
                    work[nodes[8]]=o+u*1.62-t*.64;work[nodes[9]]=o+u*1.62+t*.64;work[nodes[10]]=o+u*1.19+t;
                }
                int[][] patch=StripCells(v,nodes);
                var movable=new HashSet<int>(nodes);
                foreach(int id in v.Skip(offset))if(!anchor[id] && !job.Near(start[id]) && !stars[id].Any(changed.Contains))movable.Add(id);
                var around=v.Skip(offset).Where(movable.Contains).SelectMany(i=>stars[i]).Distinct().Except(g).OrderBy(k=>k).ToArray();
                var prev=v.Skip(offset).Select(i=>work[i]).ToArray();
                var region=patch.Concat(around.Select(k=>cells[k])).ToArray();
                bool ok=!around.Any(rebuilt.Contains);
                int size=patch.Length;
                if(ok)
                {
                    var angles=Enumerable.Range(0,region.Length).Select(i=>i<width?14.5:i<size?(region[i].Any(z=>job.Near(work[z])) && !pair?14.96:30):warn[around[i-size]]?30:14.98).ToArray();
                    var ratios=Enumerable.Range(0,region.Length).Select(i=>i<width?1.58:i<size?(region[i].Any(z=>job.Near(work[z])) && !pair?1.597:1.999):warn[around[i-size]]?2.32:zone[around[i-size]]==2?1.997:1.597).ToArray();
                    Project(region,movable,angles,ratios,700,new HashSet<int>(nodes));
                    ok=movable.All(i=>!job.Near(work[i])) && around.All(k=>Check(cells[k],zone[k]!=2,!warn[k],zone[k]==0?1.96:2.36));
                    int count=0,support=0;
                    for(int j=0;j<size && ok;j++)
                    {
                        bool major=j<width || patch[j].Any(i=>job.Near(work[i]));
                        ok=Check(patch[j],major,j<width,2.1);
                        if(!Check(patch[j],major,true,2.1)){count++;if(major)support++;}
                    }

                    ok&=count<g.Count(k=>warn[k]) && support<=g.Count(k=>zone[k]==1 && warn[k]);
                }
                if(!ok)
                {
                    work.RemoveRange(first,extra);
                    for(int j=0;j<inside.Length;j++)work[inside[j]]=saved[j];
                    for(int j=offset;j<v.Length;j++)work[v[j]]=prev[j-offset];
                    return;
                }
                int[] ids=g.Concat(Enumerable.Range(cells.Count,extra)).ToArray();
                for(int j=0;j<size;j++)
                {
                    if(j<g.Length)cells[ids[j]]=patch[j];else cells.Add(patch[j]);
                }
                rebuilt.UnionWith(g);changed.UnionWith(g);changed.UnionWith(around);
                replacements.Add(new KeyValuePair<int[],int[]>(g,ids));
                log.Add("strip,"+string.Join(" ",g.Select(k=>k+1))+","+string.Join(" ",ids.Select(k=>k+1)));
            }
            void Project(int[][] region,HashSet<int> free,double[] angles,double[] ratios,int passes,HashSet<int> reset)
            {
                var mobile=region.Select(q=>q.Select(free.Contains).ToArray()).ToArray();
                var limited=free.Where(i=>!reset.Contains(i)).ToArray();
                for(int pass=0;pass<passes;pass++)
                {
                    double worst=0;
                    for(int k=0;k<region.Length;k++)
                    {
                        int[] q=region[k];bool[] allow=mobile[k];
                        double limit=angles[k]*Math.PI/180;
                        int longest=0,shortest=0;double lo=double.MaxValue,hi=0;
                        for(int j=0;j<4;j++)
                        {
                            int l=(j+1)%4,r=(j+3)%4;
                            int i=q[j],a=q[l],b=q[r];
                            V u=work[a]-work[i],v=work[b]-work[i];
                            double len=u.Len;
                            if(len<lo){lo=len;shortest=j;}
                            if(len>hi){hi=len;longest=j;}
                            if(len<1e-10 || Dot(v,v)<1e-20)return;
                            double skew=Math.Atan2(Dot(u,v),Cross(u,v));
                            double err=skew-Math.Min(limit,Math.Max(-limit,skew));
                            if(Math.Abs(err)<1e-8)continue;
                            V da=u.Normal*(-1/Dot(u,u)),db=v.Normal*(1/Dot(v,v)),di=(da+db)*(-1);
                            double w=(allow[l]?Dot(da,da):0)+(allow[r]?Dot(db,db):0)+(allow[j]?Dot(di,di):0);
                            if(w<1e-15)continue;
                            double scale=err/w;
                            if(allow[l])work[a]+=da*scale;
                            if(allow[r])work[b]+=db*scale;
                            if(allow[j])work[i]+=di*scale;
                            worst=Math.Max(worst,Math.Abs(err));
                        }
                        double ratio=ratios[k];
                        if(hi<=lo*ratio)continue;
                        int s=q[shortest],t=q[(shortest+1)%4],x=q[longest],y=q[(longest+1)%4];
                        double step=(hi-lo*ratio)*.15;
                        V ds=(work[t]-work[s])*(step/lo),dl=(work[y]-work[x])*(step/hi);
                        if(allow[shortest])work[s]-=ds;
                        if(allow[(shortest+1)%4])work[t]+=ds;
                        if(allow[longest])work[x]+=dl;
                        if(allow[(longest+1)%4])work[y]-=dl;
                        worst=Math.Max(worst,step/lo);
                    }
                    foreach(int i in limited)
                    {
                        V d=work[i]-start[i];
                        if(d.Len>bound[i])work[i]=start[i]+d*(bound[i]/d.Len);
                    }
                    if(worst<1e-7)return;
                }
            }

            // A corner incident to only three interior cells cannot meet the
            // 75..105 degree band while all three stay below 120.01 degrees.
            // Target the remaining warnings in order of engineering priority.
            void Smooth()
            {
                var frozen=new HashSet<int>(changed.SelectMany(k=>job.quads[k]));
                var usable=new bool[stars.Length];
                for(int i=0;i<stars.Length;i++)usable[i]=!anchor[i] && !frozen.Contains(i);
                var targets=Enumerable.Range(0,zone.Length).Where(k=>warn[k] && !changed.Contains(k) &&
                    cells[k].All(i=>stars[i].Count!=3 && stars[i].Count<6)).OrderBy(k=>zone[k]).ThenBy(k=>{
                        ShapeCheck s;Read(cells[k],out s);return Math.Max(s.Max-90,90-s.Min)+20*s.Ratio;
                    }).ToArray();
                int remaining=4000000;
                foreach(int goal in targets)
                {
                    if(!warn[goal] || remaining<=0)continue;
                    var patch=new HashSet<int>(cells[goal].Where(i=>usable[i]));
                    if(patch.Count==0)continue;
                    foreach(int i in cells[goal].SelectMany(i=>stars[i]).SelectMany(k=>cells[k]))
                        if(usable[i])patch.Add(i);
                    int[] ids=patch.SelectMany(i=>stars[i]).Distinct().OrderBy(k=>k).ToArray();
                    var region=ids.Select(k=>cells[k]).ToArray();
                    var angles=ids.Select(k=>k==goal?14.7:warn[k]?30.0:14.98).ToArray();
                    var ratios=ids.Select(k=>k!=goal && warn[k]?(zone[k]==0?1.95:2.345):zone[k]==2?1.994:1.596).ToArray();
                    var backup=patch.ToDictionary(i=>i,i=>work[i]);
                    Project(region,patch,angles,ratios,160,new HashSet<int>());
                    remaining-=160*ids.Length;
                    if(!ids.All(k=>Check(cells[k],zone[k]!=2,!warn[k] || goal==k,zone[k]==0?1.961:2.351)))
                    {
                        foreach(var pair in backup)work[pair.Key]=pair.Value;
                        continue;
                    }
                    foreach(int k in ids)if(warn[k] && Check(cells[k],zone[k]!=2,true,2.351))
                    {
                        warn[k]=false;
                        log.Add("smooth,"+(k+1)+","+(k+1));
                    }
                }
                Aspect(usable);
                Balance(usable);
            }
            // Short Laplacian steps are accepted only when the local shape
            // energy decreases and both representations keep all clear cells.
            void Balance(bool[] usable)
            {
                var active=new HashSet<int>();
                for(int k=0;k<zone.Length;k++)if(!changed.Contains(k) && initial[k])
                    foreach(int i in cells[k].SelectMany(v=>stars[v]).SelectMany(id=>cells[id]))if(usable[i])active.Add(i);
                var orderIds=active.OrderBy(i=>i).Take(24000).ToArray();
                var graph=orderIds.Select(i=>Adjacent(i).Distinct().ToArray()).ToArray();
                for(int pass=0;pass<6;pass++)
                for(int j=0;j<orderIds.Length;j++)
                {
                    int i=orderIds[j];
                    if(graph[j].Length!=4)continue;
                    V original=work[i],mean=new V();
                    foreach(int a in graph[j])mean+=work[a]*.25;
                    V delta=mean-original;
                    if(delta.Len<bound[i]*.008 && pass<2)continue;
                    double baseline=Energy(stars[i]);
                    if(pass>=2)
                    {
                        double step=bound[i]*(pass<4?.09:.03);
                        V best=original;
                        for(int k=0;k<8;k++)
                        {
                            V d=original+new V(Math.Cos(k*Math.PI/4),Math.Sin(k*Math.PI/4))*step-start[i];
                            work[i]=start[i]+d*Math.Min(1,bound[i]/Math.Max(1e-14,d.Len));
                            double value=Energy(stars[i]);
                            if(value<baseline-1e-6 && !double.IsInfinity(baseline)){best=work[i];baseline=value;}
                        }
                        work[i]=best;
                    }
                    else for(double scale=.45;scale>.025;scale*=.5)
                    {
                        V d=original+delta*scale-start[i];
                        work[i]=start[i]+d*Math.Min(1,bound[i]/Math.Max(1e-14,d.Len));
                        if(!double.IsInfinity(baseline) && Energy(stars[i])<baseline-1e-6)break;
                        work[i]=original;
                    }
                    if((work[i]-original).Len==0)continue;
                    foreach(int k in stars[i])if(warn[k] && Check(cells[k],zone[k]!=2,true,2.5))
                    {
                        warn[k]=false;
                        log.Add("balance,"+(k+1)+","+(k+1));
                    }
                }
            }

            double Energy(List<int> ids)
            {
                double sum=0;
                foreach(int k in ids)
                {
                    if(!Check(cells[k],zone[k]!=2,!warn[k],zone[k]==0?1.96:2.35))return double.PositiveInfinity;
                    ShapeCheck r;Read(cells[k],out r);
                    double a=90-r.Min,b=r.Max-90,t=Math.Log(r.Ratio);
                    sum+=(zone[k]==0?5:zone[k]==1?3:1)*(a*a+b*b+1100*t*t);
                }
                return sum;
            }
            // A second pass reduces elongation even where angle flags must remain.
            // Compare individual aspect flags, not only the combined review flag.
            void Aspect(bool[] usable)
            {
                int budget=3500000;
                foreach(int goal in Enumerable.Range(0,zone.Length).Where(k=>zone[k]!=2 && warn[k] && !changed.Contains(k)).OrderBy(k=>zone[k]))
                {
                    if(budget<=0)break;
                    ShapeCheck target;Read(cells[goal],out target);
                    if(target.Ratio<=1.6)continue;
                    var patch=new HashSet<int>(cells[goal].SelectMany(i=>stars[i]).SelectMany(k=>cells[k]).Where(i=>usable[i]));
                    if(patch.Count==0)continue;
                    int[] ids=patch.SelectMany(i=>stars[i]).Distinct().OrderBy(k=>k).ToArray();
                    var region=ids.Select(k=>cells[k]).ToArray();
                    var limits=new double[ids.Length];var angles=new double[ids.Length];var ratios=new double[ids.Length];
                    for(int j=0;j<ids.Length;j++)
                    {
                        int k=ids[j];ShapeCheck shape;Read(cells[k],out shape);
                        double cap=zone[k]==2?2:1.6;
                        limits[j]=Math.Max(cap,shape.Ratio+.00001);
                        ratios[j]=k==goal?1.56:Math.Max(cap-.003,shape.Ratio-.001);
                        angles[j]=shape.Min>=75 && shape.Max<=105?14.97:Math.Min(30,Math.Max(90-shape.Min,shape.Max-90)+.1);
                    }
                    var backup=patch.ToDictionary(i=>i,i=>work[i]);
                    Project(region,patch,angles,ratios,200,new HashSet<int>());
                    budget-=200*ids.Length;
                    bool ok=true;
                    for(int j=0;j<ids.Length && ok;j++)
                    {
                        int k=ids[j];
                        ok=Check(cells[k],zone[k]!=2,!warn[k],k==goal?1.6:limits[j]);
                    }
                    if(!ok){foreach(var pair in backup)work[pair.Key]=pair.Value;continue;}
                    foreach(int k in ids)if(warn[k] && Check(cells[k],zone[k]!=2,true,2.5))warn[k]=false;
                    log.Add("aspect,"+(goal+1)+","+(goal+1));
                }
            }

            // A smaller flag count must not hide a loss of average angle
            // quality or a new worst aspect ratio in either priority zone.
            static bool ProtectedQuality(Grid before,Grid after)
            {
                foreach(bool edge in new[]{true,false})
                {
                    var a=before.Cells.Where(c=>edge?c.Border:!c.Border && c.Support).ToArray();
                    var b=after.Cells.Where(c=>edge?c.Border:!c.Border && c.Support).ToArray();
                    if(a.Length==0 && b.Length==0)continue;
                    if(a.Length==0 || b.Length==0 ||
                        b.Average(c=>Math.Max(90-c.MinAngle,c.MaxAngle-90))>
                        a.Average(c=>Math.Max(90-c.MinAngle,c.MaxAngle-90))+1e-7 ||
                        b.Max(c=>c.Ratio)>a.Max(c=>c.Ratio)+1e-8)return false;
                }
                return true;
            }

            public List<string> Run(ref Grid grid,ref Assessment winner)
            {
                for(int i=0;i<stars.Length;i++)if(rim[i] && stars[i].Count==3 && stars[i].Any(k=>warn[k]) && !stars[i].Any(rebuilt.Contains))Strip(i);
                Smooth();
                if(log.Count==1)return log;
                var trial=new Grid(plan,grid.Step,true,new Model());
                var original=job.quads;
                job.quads=cells;
                try
                {
                    job.Finish(trial,work.ToArray());
                    var candidate=job.Evaluate(trial,winner.Layer,winner.Side,winner.Extended);
                    var baseline=winner;
                    if(!ProtectedQuality(grid,trial) || !candidate.Better(winner) || candidate.Review.Sum()>=winner.Review.Sum() ||
                        Enumerable.Range(0,3).Any(z=>candidate.Severity[z]>baseline.Severity[z] || candidate.RoundedFlags[z]>baseline.RoundedFlags[z] || (z!=2 && candidate.Review[z]>baseline.Review[z])))
                        throw new System.IO.InvalidDataException("Quality guard "+candidate.Row(true));
                    foreach(var patch in replacements)
                    {
                        var group=patch.Key;
                        var parents=group.Select(k=>job.parents[k]).ToArray();
                        foreach(int k in patch.Value)
                        {
                            V p=new V();
                            foreach(int i in cells[k])p+=work[i]*.25;
                            int index=Enumerable.Range(0,group.Length).OrderBy(j=>{
                                V mid=new V();foreach(int i in original[group[j]])mid+=start[i]*.25;
                                return (mid-p).Len;
                            }).First();
                            if(k>=job.parents.Count)job.parents.Add(parents[index]);else job.parents[k]=parents[index];
                        }
                    }
                    grid=trial;winner=candidate;job.finished=work.ToArray();
                }
                catch(System.IO.InvalidDataException){job.quads=original;log.RemoveRange(1,log.Count-1);}
                return log;
            }
        }
        List<string> Regularize(ref Grid grid,ref Assessment winner)
        {
            if(winner.Review.Sum()==0 || winner.Severity.Sum()!=0)
                return new List<string>{"operation,old_elements,new_elements"};
            return new Regularizer(this,grid).Run(ref grid,ref winner);
        }
    }
}
