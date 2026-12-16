using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        // Each split edge has exactly one endpoint of the chosen colour.
        // Every parent therefore has zero, two adjacent, or four split sides.
        // Midpoints agree across neighbouring parents without hanging nodes.
        static int[] Colours(int n,List<int[]> cells)
        {
            var graph=Enumerable.Range(0,n).Select(_=>new List<int>()).ToArray();
            foreach(var q in cells)for(int j=0;j<4;j++)
            {
                int a=q[j],b=q[(j+1)%4];graph[a].Add(b);graph[b].Add(a);
            }
            var c=new int[n];var fifo=new Queue<int>();
            for(int i=0;i<n;i++)if(c[i]==0)
            {
                c[i]=1;fifo.Enqueue(i);
                while(fifo.Count>0)
                {
                    int u=fifo.Dequeue();
                    foreach(int v in graph[u])
                    {
                        if(c[v]==0){c[v]=-c[u];fifo.Enqueue(v);}
                        Plan.Check(c[v]!=c[u],"Mesh is not bipartite.");
                    }
                }
            }
            return c;
        }
        // Project angle violations onto feasible corner positions. Keep the
        // physical perimeter and the untouched part of the source mesh fixed.
        void Settle(V[] p,bool[] locked)
        {
            var cells=quads.Where(q=>q.Any(i=>!locked[i])).ToArray();
            const double tolerance=1e-6;
            for(int pass=0;pass<360;pass++)
            {
                double worst=0;
                foreach(var q in cells)
                for(int k=0;k<4;k++)
                {
                    int i=q[k],a=q[(k+1)%4],b=q[(k+3)%4];
                    V u=p[a]-p[i],v=p[b]-p[i];
                    double angle=Math.Atan2(Cross(u,v),Dot(u,v));
                    double delta=Math.Min(2*Math.PI/3,Math.Max(Math.PI/3,angle))-angle;
                    if(Math.Abs(delta)<tolerance)continue;
                    V da=u.Normal*(-1/Dot(u,u)),db=v.Normal*(1/Dot(v,v)),di=(da+db)*(-1);
                    double sum=(locked[a]?0:Dot(da,da))+(locked[b]?0:Dot(db,db))+(locked[i]?0:Dot(di,di));
                    if(sum<1e-16)continue;
                    worst=Math.Max(worst,Math.Abs(delta));double factor=.88*delta/sum;
                    if(!locked[i])p[i]+=di*factor;
                    if(!locked[a])p[a]+=da*factor;
                    if(!locked[b])p[b]+=db*factor;
                }
                foreach(var q in cells)
                {
                    int s=0,t=0;double lo=double.MaxValue,hi=0;
                    for(int j=0;j<4;j++)
                    {
                        double len=(p[q[j]]-p[q[(j+1)%4]]).Len;
                        if(len<lo){lo=len;s=j;}if(len>hi){hi=len;t=j;}
                    }
                    if(hi<=lo*2.35)continue;
                    int a=q[s],b=q[(s+1)%4],c=q[t],d=q[(t+1)%4];
                    V u=(p[b]-p[a])*(1/lo),v=(p[d]-p[c])*(1/hi);
                    double move=(hi-2.35*lo)*.09;
                    if(!locked[a])p[a]-=u*move;
                    if(!locked[b])p[b]+=u*move;
                    if(!locked[c])p[c]+=v*move;
                    if(!locked[d])p[d]-=v*move;
                    worst=Math.Max(worst,move/lo);
                }
                if(worst<2*tolerance)break;
            }
        }
        HashSet<int> adjustable;
        List<int> parents;
        void AdaptivePatch(Paving old,bool[] active)
        {
            parents=new List<int>();adjustable=new HashSet<int>();
            for(int k=0;k<old.quads.Count;k++)
            {
                int[] q=old.quads[k];int i=Array.FindIndex(q,j=>active[j]);
                if(i<0)Quad(old.nodes[q[0]],old.nodes[q[1]],old.nodes[q[2]],old.nodes[q[3]]);
                else
                {
                    V a=old.nodes[q[i]],b=old.nodes[q[(i+1)%4]],c=old.nodes[q[(i+2)%4]],d=old.nodes[q[(i+3)%4]];
                    V u=At(a,b,.5),v=At(a,d,.5);
                    if(active[q[(i+2)%4]])
                    {
                        V m=(a+b+c+d)*.25,w=At(b,c,.5),t=At(c,d,.5);
                        Quad(a,u,m,v);Quad(u,b,w,m);Quad(m,w,c,t);Quad(v,m,t,d);
                    }
                    else
                    {
                        V m=At(At(a,b,.39),At(d,c,.39),.39);
                        Quad(a,u,m,v);Quad(u,b,c,m);Quad(v,m,c,d);
                        adjustable.UnionWith(new[]{Node(a),Node(b),Node(c),Node(d),Node(u),Node(v),Node(m)});
                    }
                }
                while(parents.Count<quads.Count)parents.Add(k);
            }
            for(int ring=0;ring<3;ring++)
            {
                var next=new HashSet<int>(adjustable);
                foreach(var q in quads)if(q.Any(adjustable.Contains))next.UnionWith(q);
                adjustable=next;
            }
        }
        internal static double[] Indicators(List<int[]> cells,double[] moment)
        {
            var jump=new double[moment.Length];
            var pairs=new Dictionary<long,int>();
            for(int k=0;k<cells.Count;k++)for(int i=0;i<4;i++)
            {
                long edge=Edge(cells[k][i],cells[k][(i+1)%4]);int j;
                if(!pairs.TryGetValue(edge,out j)){pairs.Add(edge,k);continue;}
                double diff=Math.Abs(moment[k]-moment[j]);
                jump[k]=Math.Max(jump[k],diff);jump[j]=Math.Max(jump[j],diff);
            }
            return moment.Select((v,i)=>v+.65*jump[i]).ToArray();
        }
        static Paving Previous(Plan plan,string mesh,string solver,int prop,out int[] ids)
        {
            string m=File.ReadAllText(mesh),s=File.ReadAllText(solver,Encoding.GetEncoding(1251));
            var xyz=MomentTrend.Records(m,4).Select(r=>r.Select(Numbers.D).ToArray()).ToArray();
            var pts=MomentTrend.Records(s,4).Select(r=>r.Select(Numbers.D).ToArray()).ToArray();
            var elements=MomentTrend.Records(m,1).ToArray();
            var included=MomentTrend.Records(s,1).Select((r,i)=>new{r,i}).Where(t=>int.Parse(t.r[1])==prop).ToArray();
            Plan.Check(elements.Length==included.Length && elements.Length>0 && elements.Length<=120000,"Source and solver plate counts differ.");
            var material=MomentTrend.Records(s,3).Single(r=>int.Parse(r[0])==prop);
            Plan.Check(material[1]=="GEI" && plan.Original.Properties[1].Values.Select((x,i)=>Math.Abs(Numbers.D(material[2+i])-x)<=.00001*Math.Max(1,Math.Abs(x))).All(v=>v),"Plate properties differ.");
            double angle=plan.Angle*Math.PI/180,co=Math.Cos(angle),si=Math.Sin(angle);
            Paving old=plan.Paved;
            foreach(var row in xyz)
            {
                Plan.Check(row.Length==3 && Math.Abs(row[2]-plan.Z)<1e-7,"Plan elevation mismatch.");
                double x=row[0]-plan.X,y=row[1]-plan.Y;
                old.nodes.Add(new V(x*co+y*si,y*co-x*si));
            }
            ids=included.Select(t=>t.i+1).ToArray();
            for(int k=0;k<elements.Length;k++)
            {
                string[] u=elements[k],v=included[k].r;
                Plan.Check(u.Length==6 && v.Length==6 && u[0]=="44" && v[0]=="44","Use Q4 plates only.");
                int[] q=new int[4];
                for(int i=0;i<4;i++)
                {
                    int col=i<2?i+2:7-i;
                    int a=int.Parse(u[col])-1,b=int.Parse(v[col])-1;
                    Plan.Check(Enumerable.Range(0,3).All(j=>Math.Abs(xyz[a][j]-pts[b][j])<.0000052),"Solver coordinates or numbering differ.");
                    q[i]=a;
                }
                old.quads.Add(q);
            }
            old.CheckEdges();old.Finish(new Grid(plan,1,true,new Model()));
            return old;
        }
        static double[] LoadMoments(string file,int[] ids,int lc)
        {
            var byId=new Dictionary<int,double>();
            Plan.Check(File.ReadLines(file).First()=="case,element,type,section_count,Mx,My,Mxy","Unexpected plate result columns.");
            foreach(var line in File.ReadLines(file).Skip(1))
            {
                var r=line.Split(',');Plan.Check(r.Length==7,"Incomplete plate result.");
                if(int.Parse(r[0])!=lc)continue;
                int id=int.Parse(r[1]);
                Plan.Check(!byId.ContainsKey(id) && r[2]=="44" && r[3]=="1","Repeated or unsupported plate result.");
                byId[id]=MomentTrend.Principal(Numbers.D(r[4]),Numbers.D(r[5]),Numbers.D(r[6]));
            }
            Plan.Check(ids.All(byId.ContainsKey),"Missing plate result or load case.");
            return ids.Select(id=>byId[id]).ToArray();
        }
        static long Rank(Grid grid)
        {
            long cost=0;
            foreach(var c in grid.Cells)
            {
                bool major=c.Border || c.Support;
                if(c.MinAngle<59.99 || c.MaxAngle>120.01 || c.Ratio>2.5)cost+=major?10000000000L:10000;
                if(c.Review)cost+=major?100:1;
            }
            return cost;
        }
        static List<string> RoundedAudit(Grid g)
        {
            var rows=new List<string>{"element,zone,min_angle_deg,max_angle_deg,ratio"};
            V[] xyz=g.Result.Nodes.Select(a=>new V(Math.Round(a[0],5),Math.Round(a[1],5))).ToArray();
            foreach(Cell c in g.Cells)
            {
                var idx=g.Result.Elements[c.Id-1].Nodes;
                V[] q={xyz[idx[0]-1],xyz[idx[1]-1],xyz[idx[3]-1],xyz[idx[2]-1]};
                double amin=180,amax=0,smin=double.MaxValue,smax=0;
                for(int j=0;j<4;j++)
                {
                    V u=q[(j+1)%4]-q[j],v=q[(j+3)%4]-q[j];
                    Plan.Check(Cross(u,v)>1e-12,"Cell collapses at solver precision.");
                    double a=Math.Atan2(Cross(u,v),Dot(u,v))*180/Math.PI;
                    amin=Math.Min(amin,a);amax=Math.Max(amax,a);
                    smin=Math.Min(smin,u.Len);smax=Math.Max(smax,u.Len);
                }
                if(amin<59.99 || amax>120.01 || smax/smin>2.5)
                    rows.Add(c.Id+","+c.Zone+","+Numbers.F(amin)+","+Numbers.F(amax)+","+Numbers.F(smax/smin));
            }
            return rows;
        }
        void CheckEdges()
        {
            var count=new Dictionary<long,int>();
            foreach(var q in quads)for(int j=0;j<4;j++)
            {
                long edge=Edge(q[j],q[(j+1)%4]);
                int n;count.TryGetValue(edge,out n);count[edge]=n+1;
            }
            foreach(var pair in count.Where(kv=>kv.Value==1))
            {
                V a=nodes[(int)(pair.Key>>32)],b=nodes[(int)(pair.Key&0xffffffff)];
                foreach(V p in new[]{a,b,At(a,b,.5)})
                {
                    bool found=false;
                    foreach(var ring in new[]{outer,hole})if(ring!=null)
                    for(int j=0;j<ring.Length;j++)
                    {
                        V o=ring[j],d=ring[(j+1)%ring.Length]-o;
                        double t=Math.Max(0,Math.Min(1,Dot(p-o,d)/Dot(d,d)));
                        if((p-o-d*t).Len<1e-6){found=true;break;}
                    }
                    Plan.Check(found,"Plan contour and previous mesh differ.");
                }
            }
        }
        public static int Adapt(string[] args)
        {
            Plan.Check(args.Length==9,"smart-mesher adapt SOURCE.mesh MESH.lira.txt SOLVER.txt MOMENTS.csv PROPERTY CASE RINGS NEW_FOLDER");
            var p=Plan.Load(args[1],"plan");int[] ids;
            int prop=int.Parse(args[5]),lc=int.Parse(args[6]),rings=int.Parse(args[7]);
            Plan.Check(p.Paved!=null && prop>0 && lc>0 && rings>=2 && rings<=12,"Use a contour plan, positive IDs and 2 to 12 rings.");
            Plan.Check(!Directory.Exists(args[8]) && !File.Exists(args[8]),"Choose a new output directory.");
            Paving old=Previous(p,args[2],args[3],prop,out ids);
            var moments=LoadMoments(args[4],ids,lc);
            double[] score=Indicators(old.quads,moments);
            double peak=score.Max();
            Plan.Check(peak>0 && score.Min()<peak*.90,"No distinct concentration for this case.");
            var seed=Enumerable.Range(0,ids.Length).Where(i=>score[i]>=peak*.90).ToArray();
            var colours=Colours(old.nodes.Count,old.quads);
            var patch=new HashSet<int>(seed.SelectMany(i=>old.quads[i]));
            Grid best=null;Paving choice=null;long rank=long.MaxValue;
            for(int layer=1;layer<=rings+1;layer++)
            {
                var next=new HashSet<int>(patch);
                foreach(var q in old.quads)for(int j=0;j<4;j++)if(patch.Contains(q[j]))
                {
                    next.Add(q[(j+1)%4]);next.Add(q[(j+3)%4]);
                }
                patch=next;if(layer<rings)continue;
                foreach(int side in new[]{1,-1})
                {
                    var active=colours.Select((c,i)=>c==side && patch.Contains(i)).ToArray();
                    var job=new Paving{outer=old.outer,hole=old.hole};job.strips.AddRange(old.strips);
                    double h=Math.Sqrt(seed.Average(k=>Area(old.quads[k].Select(i=>old.nodes[i]).ToArray())))/2;
                    var trial=new Grid(p,h,true,new Model());job.h=h;
                    job.AdaptivePatch(old,active);job.Finish(trial);
                    long cost=Rank(trial);
                    if(cost<rank){rank=cost;best=trial;choice=job;}
                }
            }
            Plan.Check(best.Cells.Count<4*ids.Length,"Selection covers the entire plate. Use global refinement.");
            var audit=RoundedAudit(best);
            int warnings=audit.Skip(1).Count(s=>!s.Contains(",span,"));
            best.Result.Notes.Add("Result-driven refinement. Step is a local estimate. See adaptive.csv for source IDs and rounded-review.csv for five-decimal coordinates.");
            best.Result.Notes.Add("Severe perimeter or bearing flags after rounding: "+warnings+". Check actual solver input before accepting another pass.");
            Output.Export(best,args[8],delegate(string dir){
            File.WriteAllLines(Path.Combine(dir,"rounded-review.csv"),audit);
            File.WriteAllLines(Path.Combine(dir,"adaptive.csv"),
                new[]{"child,source_fe,case,principal_abs,indicator,seed"}.Concat(choice.parents.Select((k,i)=>
                    (i+1)+","+ids[k]+","+lc+","+Numbers.F(moments[k])+","+Numbers.F(score[k])+","+(score[k]>=peak*.90?1:0))));
            File.WriteAllLines(Path.Combine(dir,"adaptive-inputs.txt"),args.Skip(1).Take(4).Select(s=>SolvedMesh.Digest(s)+"  "+Path.GetFileName(s))
                .Concat(new[]{"property="+prop+" case="+lc+" rings="+rings,"Geometry only. Reapply and check loads, supports and springs before solving."}));
            });
            Console.WriteLine("Edge or bearing flags at solver precision: "+warnings);
            Console.WriteLine("Marked "+seed.Length+" source cells. "+ids.Length+" -> "+best.Cells.Count+" quads.");
            return warnings;
        }
    }
}