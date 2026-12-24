using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        sealed class WallRun
        {
            public V A,B;
            public double W;
            public int Zone;
            public List<double> Cuts=new List<double>();
        }

        List<WallRun> ReadRuns(string path,int[] zones)
        {
            var faces=File.ReadLines(path).Skip(1).Select(l=>l.Split(',')).Where(r=>r.Length==11 && r[1]=="W")
                .GroupBy(r=>Numbers.I(r[0])).Select(g=>g.First().Skip(3).Take(5).Select(Numbers.D).ToArray()).ToArray();
            var runs=new List<WallRun>();
            foreach(int z in zones)
            {
                var s=strips[z-1];V a=new V(s[0],s[1]),b=new V(s[2],s[3]);
                double len=(b-a).Len;
                Plan.Check(len>1e-5,"Wall study needs a nonzero bearing axis.");
                V u=(b-a)*(1/len);
                var run=new WallRun{A=a,B=b,Zone=z};run.Cuts.Add(0);
                var spans=new List<double[]>();
                foreach(var f in faces)
                {
                    V p=new V(f[0],f[1])-a,q=new V(f[2],f[3])-a;
                    if(Math.Abs(Cross(p,u))>1e-5 || Math.Abs(Cross(q,u))>1e-5)continue;
                    double x=Dot(p,u),y=Dot(q,u);
                    if(Math.Min(x,y)<-1e-5 || Math.Max(x,y)>len+1e-5)continue;
                    spans.Add(new[]{Math.Min(x,y),Math.Max(x,y),f[4]});
                }
                foreach(var t in spans.OrderBy(t=>t[0]))
                {
                    if(run.W==0)run.W=t[2];
                    Plan.Check(Math.Abs(t[0]-run.Cuts.Last())<1e-5 && Math.Abs(t[2]-run.W)<1e-6 && t[1]>t[0],"Gaps, overlap or variable wall width.");
                    run.Cuts.Add(t[1]);
                }
                Plan.Check(run.W>0 && Math.Abs(run.Cuts.Last()-len)<1e-5,"Missing full wall contacts for bearing "+z);
                runs.Add(run);
            }
            return runs;
        }

        // Walk actual adjacent Q4s. The next transverse row must share every
        // vertex with its neighbour. Never snap two independent nearest nodes.
        static long Directed(int a,int b){return ((long)a<<32)+(uint)b;}
        static int[] Advance(int[] row,Dictionary<long,int[]> sides)
        {
            var next=new int[row.Length];
            for(int j=1;j<row.Length;j++)
            {
                int[] e;
                if(!sides.TryGetValue(Directed(row[j],row[j-1]),out e) || (j>1 && next[j-1]!=e[0]))return null;
                next[j-1]=e[0];next[j]=e[1];
            }
            return next;
        }
        internal static double TipStation(int j,int n)
        {
            double t=(double)j/n;
            return t-.16*Math.Sin(2*Math.PI*t)/(2*Math.PI);
        }
        sealed class GridFit
        {
            public double Cost;
            public List<int[]> Rows=new List<int[]>();
            public List<double> Stations=new List<double>();
        }
        GridFit FitWall(WallRun w,Dictionary<long,int[]> sides,List<int>[] adj,int minWidth)
        {
            double len=(w.B-w.A).Len;
            V u=(w.B-w.A)*(1/len),v=u.Normal,start=w.A-v*(w.W*.5);
            GridFit best=null;
            foreach(int id in Enumerable.Range(0,nodes.Count).OrderBy(i=>(nodes[i]-start).Len).Take(24))
            foreach(int neighbor in adj[id])
            {
                V edge=nodes[neighbor]-nodes[id];
                if(Dot(edge,v)<.6*edge.Len)continue;
                var baseRow=new List<int>{id,neighbor};
                for(int width=1;width<=Math.Max(minWidth+3,Math.Min(40,(int)(w.W/edge.Len*1.9)));width++)
                {
                    if(width>1)
                    {
                        int a=baseRow[width-2],b=baseRow.Last();
                        int[] prior,side;
                        if(!sides.TryGetValue(Directed(b,a),out prior) ||
                            !sides.TryGetValue(Directed(b,prior[1]),out side))break;
                        baseRow.Add(side[1]);
                    }
                    if(width<minWidth)continue;
                    double step=w.W/width;
                    if((nodes[baseRow.Last()]-(start+v*w.W)).Len>step*3.5)continue;
                    var rows=new List<int[]>{baseRow.ToArray()};
                    var used=new HashSet<int>(baseRow);
                    while(rows.Count<=Math.Min(nodes.Count,2+1.6*len/step))
                    {
                        var next=Advance(rows.Last(),sides);
                        if(next==null || next.Any(i=>!used.Add(i)))break;
                        rows.Add(next);
                    }
                    Func<int,double,double> cost=(r,t)=>{
                        double sum=0;
                        for(int i=0;i<=width;i++)
                        {
                            V d=nodes[rows[r][i]]-(start+v*(step*i)+u*t);
                            sum+=Dot(d,d);
                        }
                        return sum/((width+1)*step*step);
                    };
                    var choices=new Dictionary<int,GridFit>{{0,new GridFit{Cost=cost(0,0),Stations={0}}}};
                    for(int j=1;j<w.Cuts.Count;j++)
                    {
                        double a=w.Cuts[j-1],d=w.Cuts[j]-a;
                        var next=new Dictionary<int,GridFit>();
                        foreach(var entry in choices)
                        for(int count=Math.Max(1,(int)(d/step/1.53));count<=d/step*1.56 && count+entry.Key<rows.Count;count++)
                        {
                            double value=entry.Value.Cost,last=a;
                            var ts=new List<double>();
                            for(int i=1;i<=count;i++)
                            {
                                double t=a+d*TipStation(i,count),ratio=(t-last)/step;
                                if(ratio>1.55 || ratio<1/1.55){value=double.PositiveInfinity;break;}
                                value+=cost(entry.Key+i,t)+.3*(ratio-1)*(ratio-1);
                                ts.Add(t);last=t;
                            }
                            int end=entry.Key+count;
                            if(double.IsInfinity(value) || (next.ContainsKey(end) && next[end].Cost<=value))continue;
                            next[end]=new GridFit{Cost=value,Stations=entry.Value.Stations.Concat(ts).ToList()};
                        }
                        choices=next;
                    }
                    foreach(var option in choices)
                    {
                        var f=option.Value;f.Cost/=f.Stations.Count;
                        if(best==null || f.Cost<best.Cost){best=f;best.Rows=rows.Take(option.Key+1).ToList();}
                    }
                }
            }
            Plan.Check(best!=null && best.Cost<6,"Cannot fit a regular wall block. Refine the wall neighbourhood first.");
            return best;
        }

        List<string> AlignWalls(Plan plan,List<WallRun> runs,int level,int strategy)
        {
            var sides=new Dictionary<long,int[]>();
            var adj=nodes.Select(x=>new List<int>()).ToArray();
            foreach(var q in quads)for(int j=0;j<4;j++)
            {
                int a=q[j],b=q[(j+1)%4];
                sides.Add(Directed(a,b),new[]{q[(j+2)%4],q[(j+3)%4]});
                adj[a].Add(b);
            }
            var rim=new HashSet<int>();
            foreach(var q in quads)for(int j=0;j<4;j++)
            {
                int a=q[j],b=q[(j+1)%4];
                if(!sides.ContainsKey(Directed(b,a))){rim.Add(a);rim.Add(b);adj[b].Add(a);}
            }
            var log=new List<string>{"bearing,row,column,slab_node,u_m,v_m"};
            var pins=new Dictionary<int,V>();
            foreach(var first in runs.Where(w=>!runs.Any(t=>Continues(t,w))))
            {
                var chain=new List<WallRun>{first};
                while(true)
                {
                    var more=runs.Where(t=>Continues(chain.Last(),t)).ToArray();
                    if(more.Length==0)break;
                    Plan.Check(more.Length==1 && !chain.Contains(more[0]),"Ambiguous wall chain.");
                    chain.Add(more[0]);
                }
                var run=new WallRun{A=first.A,B=chain.Last().B,W=first.W};
                run.Cuts.Add(0);
                foreach(var piece in chain)
                {
                    double before=run.Cuts.Last();
                    run.Cuts.AddRange(piece.Cuts.Skip(1).Select(a=>a+before));
                }
                var fit=FitWall(run,sides,adj,2+level/2);
                int width=fit.Rows[0].Length-1;
                V u=(run.B-run.A)*(1/(run.B-run.A).Len);
                Console.WriteLine("Wall {0}: {1} x {2}, fit {3:F3}",first.Zone,width,fit.Rows.Count-1,fit.Cost);
                int row=0;
                foreach(var w in chain)
                {
                    int last=fit.Stations.FindIndex(t=>Math.Abs(t-(w.B-run.A).Len)<1e-5);
                    Plan.Check(last>row,"Missing wall end row.");
                    for(int i=row;i<=last;i++)for(int j=0;j<=width;j++)
                    {
                        int id=fit.Rows[i][j];
                        V target=run.A+u*fit.Stations[i]+u.Normal*(run.W*((double)j/width-.5));
                        Plan.Check(!rim.Contains(id) && !restrained.Contains(id) &&
                            (!pins.ContainsKey(id) || (pins[id]-target).Len<1e-8),"Wall hits a restraint, boundary or incompatible wall.");
                        pins[id]=target;
                        log.Add(w.Zone+","+(i-row)+","+j+","+(id+1)+","+Numbers.F(target.x)+","+Numbers.F(target.y));
                    }
                    row=last;
                }
            }
            Plan.Check(pins.Count>0 && log.Skip(1).Select(r=>r.Split(',')[0]).Distinct().Count()==runs.Count,"Unresolved contact chain.");
            var guard=new HashSet<int>(quads.Where(q=>q.Any(rim.Contains)).SelectMany(q=>q));

            Plan.Check(!pins.Keys.Any(guard.Contains),"Contact too close to perimeter.");
            var original=nodes.ToArray();
            var delta=new V[nodes.Count];
            foreach(var e in pins)delta[e.Key]=e.Value-nodes[e.Key];
            var active=new HashSet<int>(pins.Keys);
            for(int j=0;j<10;j++)active.UnionWith(active.SelectMany(i=>adj[i]).ToArray());
            int[] free=active.Where(i=>!pins.ContainsKey(i) && !guard.Contains(i) && !restrained.Contains(i)).ToArray();
            for(int pass=0;pass<110;pass++)foreach(int i in free)
            {
                V s=new V();foreach(int a in adj[i])s+=delta[a];
                delta[i]=s*(1.0/adj[i].Count);
            }
            for(int i=0;i<nodes.Count;i++)finished[i]=nodes[i]+delta[i];
            var locked=restrained.ToArray();
            restrained.UnionWith(pins.Keys);restrained.UnionWith(guard);
            Grade(plan,active,strategy);
            restrained.Clear();restrained.UnionWith(locked);
            Plan.Check(pins.All(e=>(finished[e.Key]-e.Value).Len<1e-8) && guard.All(i=>(finished[i]-original[i]).Len<1e-10),"Moved a protected wall or perimeter node.");
            return log;
        }
        static bool Continues(WallRun a,WallRun b)
        {
            V u=a.B-a.A,v=b.B-b.A;
            return (a.B-b.A).Len<1e-5 && Math.Abs(a.W-b.W)<1e-6 && Dot(u,v)>0 && Math.Abs(Cross(u,v))<1e-5*u.Len*v.Len;
        }

        public static void WallLevel(string[] args)
        {
            bool diagnostic=args.Length==7 && args[6]=="--diagnostic";
            Plan.Check(args.Length==6 || diagnostic,"wall-level CONTACT_LEVEL ORIGINAL.txt CONTACTS.csv WALL_IDS NEW_FOLDER [--diagnostic]");
            string folder=args[1],output=args[5];
            Func<string,string> path=f=>Path.Combine(folder,f);
            string[] info=File.ReadAllLines(path("study.txt"));
            string loads=path("loaded.lira.txt"),geometry=path("mesh.lira.txt"),planFile=path("source.mesh");
            string sources="contact:"+SolvedMesh.Digest(args[2])+":"+SolvedMesh.Digest(args[3]);
            Plan.Check(info.Length==11 && info[7]==sources && info[8]==SolvedMesh.Digest(geometry) &&
                info[9]==SolvedMesh.Digest(loads) && info[10]==SolvedMesh.Digest(planFile),"Study source or export changed.");
            var plan=Plan.Load(planFile,"plan");
            int prop=Numbers.I(info[1]),level=Numbers.I(info[0]);int[] ids;Grid g;
            Plan.Check(level>=0 && level<=3,"Invalid level.");
            var old=Previous(plan,geometry,loads,prop,out ids,out g);
            var zones=Bearings(args[4],old.strips.Count);
            var transfer=new Transfer(old,prop,geometry,loads,Numbers.I(info[2]));
            transfer.UseOriginal(args[2],plan);transfer.Pressure=true;
            var runs=old.ReadRuns(args[3],zones);
            Paving job=null;Grid grid=null;List<string> log=null,grading=null;
            foreach(int strategy in diagnostic?new[]{1}:new[]{2,3,4})
            {
                job=CopyPlate(old);transfer.Pin(job);
                try
                {
                    log=job.AlignWalls(plan,runs,level,strategy);
                    grid=new Grid(plan,g.Step,true,new Model());
                    job.Finish(grid,job.finished);
                    var score=job.Evaluate(grid,0,0,false);
                    grading=job.GradeReport(plan,level);
                    Plan.Check(score.Review[0]<=old.Evaluate(g,0,0,false).Review[0] && score.Severity.Sum()==0,"Perimeter or severity guard failed.");
                    var check=job.Inspect(plan);
                    Plan.Check(diagnostic || check.Support==0,"Transitions remain at bearings.");
                    grid.Result.Notes.Add("Wall strategy "+strategy+". Bearing transitions: "+check.Support+(diagnostic?". Diagnostic level only.":"."));
                    break;
                }
                catch(InvalidDataException ex)
                {
                    if(diagnostic || strategy==4)throw;
                    Console.WriteLine("Skipped wall strategy {0}: {1}",strategy,ex.Message);
                }
            }
            var quality=job.Evaluate(grid,0,0,false);
            job.parents=Transfer.SourceCells(old,job);
            grid.Result.Notes.Add("Shared contact surface nodes in interface.csv. No additional wall stiffness or duplicate loading.");
            grid.Result.Notes.Add("Geometric review flags at full or solver precision (rim, bearing only, span): "+string.Join(", ",quality.Review)+".");
            Output.Export(grid,output,dir=>{
                File.WriteAllLines(Path.Combine(dir,"interface.csv"),log);
                File.WriteAllLines(Path.Combine(dir,"grading.csv"),grading);
                File.WriteAllLines(Path.Combine(dir,"rounded-review.csv"),quality.Rows);
                File.WriteAllLines(Path.Combine(dir,"transitions.csv"),job.Inspect(plan).Rows);
                transfer.Contacts(args[3],dir,job,job.finished);
                transfer.Export(dir,job,grid);
                Plan.Check(sources=="contact:"+SolvedMesh.Digest(args[2])+":"+SolvedMesh.Digest(args[3]) &&
                    info[8]==SolvedMesh.Digest(geometry) && info[9]==SolvedMesh.Digest(loads) && info[10]==SolvedMesh.Digest(planFile),"Changed input.");
                info[3]=args[4];info[7]="wall:"+(diagnostic?"diagnostic:":"")+sources;
                info[8]=SolvedMesh.Digest(Path.Combine(dir,"mesh.lira.txt"));
                info[9]=SolvedMesh.Digest(Path.Combine(dir,"loaded.lira.txt"));
                info[10]=SolvedMesh.Digest(Path.Combine(dir,"source.mesh"));
                File.WriteAllLines(Path.Combine(dir,"study.txt"),info);
            });
        }
    }
}
