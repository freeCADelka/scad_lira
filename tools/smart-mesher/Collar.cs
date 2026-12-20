using System;
using System.Collections.Generic;
using System.Linq;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        // Work in a local right-handed frame with the opening extending to +X.
        // Cut the inherited transition fans out as a disk with an open notch.
        bool structured;
        sealed class Transitions
        {
            public readonly List<string> Rows=new List<string>{"node,incident_quads,zone,bearings,local_u_m,local_v_m,x_m,y_m"};
            public int Wall,Column,Support;
        }
        Transitions Inspect(Plan plan)
        {
            var degree=new int[finished.Length];
            var boundary=new HashSet<long>();
            foreach(var q in quads)for(int j=0;j<4;j++)
            {
                degree[q[j]]++;
                long e=Edge(q[j],q[(j+1)%4]);
                if(!boundary.Add(e))boundary.Remove(e);
            }
            foreach(long e in boundary)degree[(int)(e>>32)]=degree[(int)(e&0xffffffff)]=4;
            var audit=new Transitions();
            for(int i=0;i<degree.Length;i++)if(degree[i]!=4)
            {
                V p=finished[i],w=World(plan,p);
                bool wall=false,column=false;
                var ids=new List<int>();
                for(int j=0;j<strips.Count;j++)
                {
                    var s=strips[j];
                    if(StripDistance(s,p)>s[4])continue;
                    ids.Add(j+1);
                    if(s[0]==s[2] && s[1]==s[3])column=true;else wall=true;
                }
                if(wall)audit.Wall++;
                if(column)audit.Column++;
                if(wall || column)audit.Support++;
                string zone=wall?(column?"wall+column":"wall"):(column?"column":"span");
                audit.Rows.Add((i+1)+","+degree[i]+","+zone+","+string.Join(" ",ids)+","+
                    Numbers.F(p.x)+","+Numbers.F(p.y)+","+Numbers.F(w.x)+","+Numbers.F(w.y));
            }
            return audit;
        }
        // The conventional run is retained for comparison. Reject a replacement
        // before any export if the seam, supports or shape guards fail.
        static Paving Structured(Paving prior,Paving source,Plan plan,int peak,bool fine,
            ref Grid grid,ref Assessment winner)
        {
            Plan.Check(prior.hole!=null,"Structured mode needs a four-corner opening.");
            V centre=new V();
            foreach(int i in source.quads[peak])centre+=source.nodes[i]*.25;
            var collar=new Collar(prior,centre);
            var core=collar.Find();
            Plan.Check(core!=null,"No matching rectangular seam around the opening. Use standard refinement.");
            var probe=new Grid(plan,grid.Step,true,new Model());
            core.Finish(probe);
            var result=collar.Ribbons(core,fine);
            foreach(int i in prior.restrained)
            {
                V v=prior.finished[i];
                int n=result.nodes.FindIndex(node=>(node-v).Len<1e-10);
                Plan.Check(n>=0,"Structured replacement would remove a restraint.");
                result.restrained.Add(n);
            }
            result.structured=true;
            collar.Grade(result,plan);
            var trial=new Grid(plan,grid.Step,true,new Model());
            result.Finish(trial,result.finished);
            var score=result.Evaluate(trial,winner.Layer,winner.Side,winner.Extended);
            var before=prior.Inspect(plan);
            var after=result.Inspect(plan);
            Plan.Check(after.Wall<=before.Wall && after.Column<=before.Column && after.Support<=before.Support &&
                score.Severity.Sum()==0 && score.Review[0]<=winner.Review[0] &&
                score.Review[1]<=winner.Review[1] && score.Review.Sum()<winner.Review.Sum(),
                "Structured replacement failed the quality checks. Use standard refinement.");
            result.parents=Transfer.SourceCells(source,result);
            grid=trial;winner=score;
            return result;
        }
        sealed class Collar
        {
            readonly Paving mesh;
            readonly V[] xy;
            readonly V x,y,a,b,c,d;
            readonly double step,width,height;
            readonly HashSet<int> fixedIds;
            public Collar(Paving mesh,V peak)
            {
                this.mesh=mesh;fixedIds=mesh.restrained;
                V[] corners=mesh.hole;
                int j=Enumerable.Range(0,4).OrderBy(i=>(peak-corners[i]).Len).First();
                int l=(j+1)%4,r=(j+3)%4;
                V along=corners[(corners[l]-corners[j]).Len>(corners[r]-corners[j]).Len?l:r]-corners[j];
                x=Math.Abs(along.x)>Math.Abs(along.y)?new V(Math.Sign(along.x),0):new V(0,Math.Sign(along.y));
                y=x.Normal;
                V[] ring=corners.Select(Local).OrderBy(v=>v.x).ToArray();
                a=ring[0].y<ring[1].y?ring[0]:ring[1];b=ring[0].y<ring[1].y?ring[1]:ring[0];
                c=ring[2].y<ring[3].y?ring[2]:ring[3];d=ring[2].y<ring[3].y?ring[3]:ring[2];
                width=c.x-a.x;height=b.y-a.y;
                xy=mesh.finished.Select(Local).ToArray();
                var sizes=mesh.quads.Select(q=>Math.Sqrt(Area(q.Select(i=>xy[i]).ToArray()))).OrderBy(v=>v).ToArray();
                step=sizes[sizes.Length/2];
            }
            V Local(V p){return new V(Dot(p,x),Dot(p,y));}
            V Back(V p){return x*p.x+y*p.y;}
            static bool Same(V p,V q){return (p-q).Len<1e-7;}
            static bool On(V p,V u,V v)
            {
                V s=v-u;
                double t=Dot(p-u,s)/Dot(s,s);
                return t>=-1e-8 && t<=1.00000001 && (p-u-s*t).Len<1e-7;
            }
            // Trace the retained seam from the lower lip to the upper lip.
            // No tolerance-based welding. Unmatched edges reject this layout.
            public Paving Cut(double length,double down,double up)
            {
                double left=a.x-length*step,right=a.x+Math.Min(width*.68,length*step);
                double low=a.y-down*step,high=b.y+up*step;
                var side=new Dictionary<long,int[]>();
                var group=new HashSet<int>();
                var interior=new HashSet<int>();
                for(int k=0;k<mesh.quads.Count;k++)
                {
                    var q=mesh.quads[k];V mid=new V();
                    foreach(int i in q)mid+=xy[i]*.25;
                    if(mid.x<left || mid.x>right || mid.y<low || mid.y>high)continue;
                    group.Add(k);interior.UnionWith(q);
                    for(int i=0;i<4;i++)
                    {
                        int u=q[i],v=q[(i+1)%4];long e=Edge(u,v);
                        if(!side.Remove(e))side.Add(e,new[]{u,v});
                    }
                }
                var path=new Dictionary<int,int>();
                foreach(var e in side.Values)
                {
                    V u=xy[e[0]],v=xy[e[1]];
                    if((On(u,a,c)&&On(v,a,c)) || (On(u,b,d)&&On(v,b,d)) || (On(u,a,b)&&On(v,a,b)))continue;
                    if(path.ContainsKey(e[0]))return null;
                    path.Add(e[0],e[1]);
                    interior.Remove(e[0]);interior.Remove(e[1]);
                }
                if(path.Count<12 || interior.Overlaps(fixedIds))return null;
                var ends=path.Keys.Except(path.Values).ToArray();
                if(ends.Length!=1)return null;
                int cur=ends[0];var line=new List<V>{xy[cur]};
                while(path.ContainsKey(cur))
                {
                    int next=path[cur];path.Remove(cur);cur=next;line.Add(xy[cur]);
                }
                if(path.Count!=0 || !On(line[0],b,d) || !On(line.Last(),a,c))return null;
                line.Reverse();
                int[] cuts=new int[4];int k0=0;
                V[] axes={new V(0,-1),new V(-1,0),new V(0,1),new V(1,0),new V(0,-1)};
                for(int i=1;i<line.Count;i++)
                {
                    V t=line[i]-line[i-1];
                    if(Dot(t,axes[k0])<.94*t.Len)
                    {
                        if(k0>=4 || Dot(t,axes[k0+1])<.94*t.Len)return null;
                        cuts[k0++]=i-1;
                    }
                }
                if(k0!=4)return null;
                int nx=cuts[1]-cuts[0],ny=cuts[2]-cuts[1],j0=cuts[0],j1=ny-(line.Count-1-cuts[3]);
                if(nx!=cuts[3]-cuts[2] || nx<6 || ny<6 || j0<3 || j1<=j0 || j1>ny-3)return null;
                V[] bottom=line.Skip(cuts[0]).Take(nx+1).Reverse().ToArray();
                V[] top=line.Skip(cuts[2]).Take(nx+1).ToArray();
                V[] west=line.Skip(cuts[1]).Take(ny+1).ToArray();
                int notch=Enumerable.Range(1,nx-1).OrderBy(i=>Math.Abs(bottom[i].x-a.x)).First();
                if(notch<3 || nx-notch<3 || Math.Abs(bottom[notch].x-a.x)>.35*step || Math.Abs(west[j0].y-a.y)>.35*step ||
                    Math.Abs(top[notch].x-b.x)>.35*step || Math.Abs(west[j1].y-b.y)>.35*step)return null;
                if((long)(nx+1)*(ny+1)>240000)return null;
                var pt=new V[nx+1,ny+1];
                for(int i=0;i<=nx;i++)for(int j=0;j<=ny;j++)
                {
                    if(i>notch && j>j0 && j<j1)continue;
                    double v=(double)j/ny;
                    V node=new V(At(bottom[i],top[i],v).x,west[j].y);
                    if(i==notch && j>=j0 && j<=j1)node=At(a,b,(west[j].y-west[j0].y)/(west[j1].y-west[j0].y));
                    if(i>=notch && j==j0)node=At(a,line[0],(bottom[i].x-bottom[notch].x)/(bottom[nx].x-bottom[notch].x));
                    if(i>=notch && j==j1)node=At(b,line.Last(),(top[i].x-top[notch].x)/(top[nx].x-top[notch].x));
                    if(i==0)node=west[j];
                    if(i==nx)node=j<=j0?line[j0-j]:line[cuts[3]+ny-j];
                    if(j==0)node=bottom[i];
                    if(j==ny)node=top[i];
                    if(double.IsNaN(node.Len) || double.IsInfinity(node.Len))return null;
                    pt[i,j]=Back(node);
                }
                var result=new Paving{outer=mesh.outer,hole=mesh.hole,h=step};
                result.strips.AddRange(mesh.strips);
                for(int i=0;i<mesh.quads.Count;i++)if(!group.Contains(i))
                {
                    var q=mesh.quads[i];
                    result.Quad(mesh.finished[q[0]],mesh.finished[q[1]],mesh.finished[q[2]],mesh.finished[q[3]]);
                }
                for(int i=0;i<nx;i++)for(int j=0;j<ny;j++)if(i<notch || j<j0 || j>=j1)
                    result.Quad(pt[i,j],pt[i+1,j],pt[i+1,j+1],pt[i,j+1]);
                result.CheckEdges();
                return result;
            }
            public Paving Ribbons(Paving core,bool fine)
            {
                Plan.Check(core.quads.Count<=120000/(fine?9:4),"Contour cell budget exceeded.");
                var links=new Dictionary<long,List<long>>();
                var p=core.nodes.Select(Local).ToArray();
                var seeds=new HashSet<long>();
                foreach(var q in core.quads)for(int j=0;j<4;j++)
                {
                    int i=q[j],l=q[(j+1)%4];long e=Edge(i,l);
                    if(!links.ContainsKey(e))links.Add(e,new List<long>());
                    links[e].Add(Edge(q[(j+2)%4],q[(j+3)%4]));
                    V m=At(p[i],p[l],.5);
                    if(Math.Min((m-a).Len,(m-b).Len)<step*.8)seeds.Add(e);
                }
                var queued=new Queue<long>(seeds);
                while(queued.Count>0)foreach(long next in links[queued.Dequeue()])if(seeds.Add(next))queued.Enqueue(next);
                var result=new Paving{outer=mesh.outer,hole=mesh.hole,h=step};
                result.strips.AddRange(mesh.strips);
                foreach(var q in core.quads)
                {
                    var r=q.Select(i=>core.nodes[i]).ToArray();
                    int nx=fine || seeds.Contains(Edge(q[0],q[1]))?3:2,ny=fine || seeds.Contains(Edge(q[1],q[2]))?3:2;
                    Func<int,int,V> at=(i,j)=>At(At(r[0],r[1],1.0*i/nx),At(r[3],r[2],1.0*i/nx),1.0*j/ny);
                    for(int i=0;i<nx;i++)for(int j=0;j<ny;j++)result.Quad(at(i,j),at(i+1,j),at(i+1,j+1),at(i,j+1));
                }
                return result;
            }
            // Compact the first rows towards the two re-entrant corners.
            // Tangential sliding on a straight opening edge is allowed.
            public void Grade(Paving job,Plan plan)
            {
                const int passes=180;
                const double exponent=.55;
                V[] p=job.nodes.Select(Local).ToArray();
                var origin=(V[])p.Clone();
                double radius=Math.Min(.5*height,9*step);
                var fixedNode=new bool[p.Length];var tangent=new V[p.Length];
                var edgeCount=new Dictionary<long,int>();
                foreach(int[] q in job.quads)for(int j=0;j<4;j++)
                {
                    long edge=Edge(q[j],q[(j+1)%4]);int n;
                    edgeCount.TryGetValue(edge,out n);edgeCount[edge]=n+1;
                }
                var border=new HashSet<int>();
                foreach(var e in edgeCount)if(e.Value==1){border.Add((int)(e.Key>>32));border.Add((int)(e.Key&0xffffffff));}
                for(int i=0;i<p.Length;i++)
                {
                    V v=p[i];V corner=(v-a).Len<(v-b).Len?a:b;
                    double dist=(v-corner).Len;
                    if(Same(v,c)||Same(v,d)||dist<1e-7 || job.restrained.Contains(i)){fixedNode[i]=true;continue;}
                    bool lip=On(v,a,b);
                    if(border.Contains(i))
                    {
                        V dir=lip?b-a:On(v,a,c)?c-a:On(v,b,d)?d-b:new V();
                        if(dir.Len<1e-8)
                        {
                            foreach(var s in mesh.outer)if(Same(v,Local(s)))fixedNode[i]=true;
                            for(int j=0;j<mesh.outer.Length;j++)
                            {
                                V u=Local(mesh.outer[j]),w=Local(mesh.outer[(j+1)%mesh.outer.Length]);
                                if(On(v,u,w)){dir=w-u;break;}
                            }
                            if(dir.Len<1e-8){fixedNode[i]=true;continue;}
                        }
                        tangent[i]=dir*(1/dir.Len);
                    }
                    if(dist>=radius || fixedNode[i])continue;
                    double scale=Math.Pow(Math.Min(1,dist/radius),exponent);
                    p[i]=corner+(v-corner)*scale;
                }
                var local=job.quads.Where(q=>q.Any(i=>!fixedNode[i])).ToArray();
                var active=Enumerable.Range(0,p.Length).Where(i=>!fixedNode[i]).ToArray();
                int[] degree=new int[p.Length];
                foreach(var q in job.quads)foreach(int i in q)degree[i]++;
                var limits=new double[local.Length];var ratios=new double[local.Length];
                for(int k=0;k<local.Length;k++)
                {
                    ShapeCheck sh;Measure(origin,local[k],out sh);
                    bool need=local[k].Any(i=>border.Contains(i)||job.Near(Back(origin[i])));
                    limits[k]=(local[k].Any(i=>degree[i]==3||degree[i]>=5) && Math.Max(sh.Max-90,90-sh.Min)>15?30:14.94)*Math.PI/180;
                    ratios[k]=need?1.575:1.89;
                }
                for(int pass=0;pass<passes;pass++)
                {
                    if(pass==passes/2)
                    {
                        for(int k=0;k<local.Length;k++)
                        {
                            ShapeCheck sh;
                            if(!Measure(p,local[k],out sh) || sh.Review(false))limits[k]=30*Math.PI/180;
                            if(sh.Ratio>ratios[k]+.02)ratios[k]=2.34;
                        }
                    }
                    for(int id=0;id<local.Length;id++)
                    {
                        int[] q=local[id];
                        for(int j=0;j<4;j++)
                        {
                            int i=q[j],l=q[(j+1)%4],r=q[(j+3)%4];
                            V u=p[l]-p[i],v=p[r]-p[i];
                            double skew=Math.Atan2(Dot(u,v),Cross(u,v)),limit=limits[id];
                            double err=skew-Math.Min(limit,Math.Max(-limit,skew));
                            if(Math.Abs(err)<1e-8)continue;
                            V dl=u.Normal*(-1/Dot(u,u)),dr=v.Normal*(1/Dot(v,v)),di=(dl+dr)*(-1);
                            double w=(fixedNode[l]?0:Dot(dl,dl))+(fixedNode[r]?0:Dot(dr,dr))+(fixedNode[i]?0:Dot(di,di));
                            if(w<1e-15)continue;
                            if(!fixedNode[l])p[l]+=dl*(err/w);
                            if(!fixedNode[r])p[r]+=dr*(err/w);
                            if(!fixedNode[i])p[i]+=di*(err/w);
                        }
                        double lo=double.MaxValue,hi=0;int m=0,n=0;
                        for(int j=0;j<4;j++)
                        {
                            double len=(p[q[j]]-p[q[(j+1)%4]]).Len;
                            if(len<lo){lo=len;m=j;}if(len>hi){hi=len;n=j;}
                        }
                        double move=(hi-ratios[id]*lo)*.23;
                        if(move<=0)continue;
                        int k=q[m],h=q[(m+1)%4],s=q[n],t=q[(n+1)%4];
                        V ls=(p[h]-p[k])*(move/lo),lg=(p[t]-p[s])*(move/hi);
                        if(!fixedNode[k])p[k]-=ls;if(!fixedNode[h])p[h]+=ls;
                        if(!fixedNode[s])p[s]+=lg;if(!fixedNode[t])p[t]-=lg;
                    }
                    foreach(int i in active)
                    {
                        V v=origin[i];
                        if(tangent[i].Len>0)p[i]=v+tangent[i]*Dot(p[i]-v,tangent[i]);
                    }
                }
                job.finished=p.Select(Back).ToArray();
                foreach(int i in border)fixedNode[i]=true;
                job.Polish(plan,job.finished,fixedNode,job.quads.Select(q=>true).ToArray());
                job.nodes=job.finished.ToList();
                job.CheckEdges();
            }
            public Paving Find()
            {
                foreach(double length in new[]{10.5,11.5,9.5,12.5,8.5,13.5})
                foreach(double down in new[]{11.5,10.5,12.5,9.5})
                foreach(double up in new[]{10.0,10.5,11.0,9.0,8.5,11.5})
                {
                    var result=Cut(length,down,up);
                    if(result!=null)return result;
                }
                return null;
            }
        }
    }
}
