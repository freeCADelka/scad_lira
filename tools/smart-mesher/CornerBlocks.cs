using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        // Replace a corner of a single polygon after all strip-based passes.
        // Keep the entire interface fixed and remove one station from each
        // physical side. Three blocks then meet at a single valence-3 node.
        internal static Grid Reblock(Grid g)
        {
            var poly=g.Input.Outline as Polygon;
            if(poly==null || !poly.Steep || g.Floors.Count!=1 || g.Input.Recipe==null ||
               g.CornerBlocks || g.Result.Loads.Count!=0 || g.Input.Openings.Count!=0)return g;
            var corners=g.Cells.Where(c=>c.Border && !c.Support && c.MaxAngle>120.01).ToArray();
            if(corners.Length!=1)return g;
            var corner=corners[0];
            int x=-1,y=-1;
            for(int i=0;i<g.Nx;i++)for(int j=0;j<g.Ny;j++)if(g.Map[i,j]==corner){x=i;y=j;}
            if(x<0)return g;
            int[] dx={1,0,-1,0},dy={0,1,0,-1};
            Func<int,int,Cell> at=(i,j)=>i<0 || i>=g.Nx || j<0 || j>=g.Ny?null:g.Map[i,j];
            for(int t=0;t<4;t++)
            {
                int u=(t+1)%4;
                if(at(x-dx[t],y-dy[t])!=null || at(x-dx[u],y-dy[u])!=null)continue;
                Func<int,int,Cell> cell=(i,j)=>at(x+i*dx[t]+j*dx[u],y+i*dy[t]+j*dy[u]);
                foreach(int n in new[]{5,6,4,7,8,9,10,12,14})
                {
                    var removed=new HashSet<Cell>();
                    for(int i=0;i<n;i++)for(int j=0;j<n;j++)removed.Add(cell(i,j));
                    if(removed.Contains(null) || removed.Any(c=>c.Support))break;
                    if(Enumerable.Range(0,n).Any(i=>cell(i,-1)!=null || cell(-1,i)!=null ||
                        cell(i,n)==null || cell(n,i)==null))break;
                    Func<int,int,V> point=(i,j)=>{
                        int index=i==n?(j==n?2:1):(j==n?3:0);
                        var a=cell(Math.Min(i,n-1),Math.Min(j,n-1)).Points()[(t+index)%4];
                        return new V(a[0],a[1]);
                    };
                    try
                    {
                        var job=new Paving{edgeLimit=g.Step,cornerFan=true};
                        job.Blocks(g,point,n);
                        return job.JoinCorner(g,removed);
                    }
                    catch(InvalidDataException){ /* Try a wider interface or keep the flagged original. */ }
                }
            }
            return g;
        }
        void Blocks(Grid g,Func<int,int,V> point,int n)
        {
            V o=point(0,0),u=point(n,0),v=point(0,n),j=point(n,1),k=point(1,n),m=point(1,1);
            var fixedSet=new HashSet<int>();
            for(int i=0;i<=n;i++)
            {
                Plan.Check(Along(o,u,point(i,0),point(i,0)) && Along(o,v,point(0,i),point(0,i)),"Turn inside corner patch.");
                fixedSet.Add(Node(point(n,i)));fixedSet.Add(Node(point(i,n)));
            }
            int r=n-1;
            Patch(o,u,j,m,r,1,null);
            Patch(k,v,o,m,1,r,null);
            Func<int,int,V> middle=(a,b)=>point(a+1,b+1);
            for(int i=0;i<r;i++)for(int l=0;l<r;l++)
            {
                Func<int,int,V> pos=(a,b)=>a==0?At(m,k,(double)b/r):b==0?At(m,j,(double)a/r):middle(a,b);
                Quad(pos(i,l),pos(i+1,l),pos(i+1,l+1),pos(i,l+1));
            }
            var p=nodes.ToArray();
            var rim=new bool[p.Length];var edges=new Dictionary<long,int>();
            foreach(int[] q in quads)for(int i=0;i<4;i++)
            {
                long edge=Edge(q[i],q[(i+1)%4]);int count;edges.TryGetValue(edge,out count);edges[edge]=count+1;
            }
            foreach(var pair in edges)if(pair.Value==1)rim[(int)(pair.Key>>32)]=rim[(int)pair.Key]=true;
            var free=edges.Where(a=>a.Value==1 && !(fixedSet.Contains((int)(a.Key>>32)) && fixedSet.Contains((int)a.Key))).ToDictionary(a=>a.Key,a=>1);
            Slide(p,rim,free);
            BalanceFans(p,rim);
            Polish(g.Input,p,rim,quads.Select(q=>true).ToArray());
            var xyz=p.Select(a=>Rounded(World(g.Input,a))).ToArray();
            foreach(var q in quads)
            {
                ShapeCheck s,b;
                Plan.Check(Measure(p,q,out s) && !s.Severe,"Corner angles or ratio outside limits.");
                Plan.Check(Measure(xyz,q,out b) && !b.Severe,"Corner distortion at solver precision.");
                bool front=Enumerable.Range(0,4).Any(i=>free.ContainsKey(Edge(q[i],q[(i+1)%4])));
                Plan.Check(s.Ratio<=(front?1.8:2.5),"Corner edge ratio outside limits.");
                Plan.Check(Enumerable.Range(0,4).All(i=>(p[q[i]]-p[q[(i+1)%4]]).Len<=g.Step+.000011),"Corner spacing exceeds the requested step.");
            }
            nodes=p.ToList();
        }
        Grid JoinCorner(Grid source,HashSet<Cell> removed)
        {
            var plan=source.Input;
            var result=new Grid(plan,source.Step,source.Refine,new Model()){CornerBlocks=true,
                Us=source.Us,Vs=source.Vs,LocalMode=source.LocalMode,Applied=source.Applied};
            result.Patches.AddRange(source.Patches);
            result.Result.Title=source.Result.Title;result.Result.Scheme=5;
            result.Result.Properties.Add(1,source.Result.Properties[1]);
            var all=new Paving();
            var contacts=new HashSet<int>();
            foreach(var cell in source.Cells)if(!removed.Contains(cell))
            {
                if(cell.Support)contacts.Add(all.quads.Count);
                all.quads.Add(cell.Points().Select(a=>all.Node(new V(a[0],a[1]))).ToArray());
            }
            foreach(var q in quads)all.quads.Add(q.Select(i=>all.Node(nodes[i])).ToArray());
            var p=all.nodes.ToArray();
            var edges=new Dictionary<long,int>();
            foreach(var q in all.quads)for(int j=0;j<4;j++)
            {
                long e=Edge(q[j],q[(j+1)%4]);int count;edges.TryGetValue(e,out count);
                Plan.Check(count<2,"Overlapping corner edges.");edges[e]=count+1;
            }
            result.Result.Nodes.AddRange(p.Select(a=>plan.World(a.x,a.y)));
            foreach(var q in all.quads)
            {
                var cell=new Cell{Id=result.Cells.Count+1,Support=contacts.Contains(result.Cells.Count)};
                var xy=q.Select(i=>p[i]).ToArray();
                cell.Shape=new Box(xy.Min(a=>a.x),xy.Min(a=>a.y),xy.Max(a=>a.x),xy.Max(a=>a.y));
                Plan.Check(Local.Measure(cell,xy.Select(a=>a.Pair()).ToArray(),source.Step,120.01),"Invalid joined cell.");
                for(int j=0;j<4;j++)if(edges[Edge(q[j],q[(j+1)%4])]==1)
                {
                    cell.Border=true;result.Rim+=(xy[j]-xy[(j+1)%4]).Len;
                }
                result.Area+=cell.Area;result.Cells.Add(cell);
                result.Result.Elements.Add(new Element{Type=44,Property=1,Nodes=new[]{q[0]+1,q[1]+1,q[3]+1,q[2]+1}});
            }
            Plan.Check(p.Length-edges.Count+all.quads.Count==1 && Math.Abs(source.Area-result.Area)<1e-6 &&
                Math.Abs(source.Rim-result.Rim)<1e-6,"Invalid corner interface.");
            Plan.Check(result.Cells.Count(c=>c.Border && c.Review)<=source.Cells.Count(c=>c.Border && c.Review),
                "Additional boundary warnings.");
            result.Result.Validate();
            result.Result.Notes.Add("Rebuilt an obtuse corner with three conforming blocks. Boundary lengths and support cells preserved.");
            return result;
        }
    }
}
