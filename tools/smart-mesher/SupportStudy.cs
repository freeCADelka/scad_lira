using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        static int[] Bearings(string spec,int count)
        {
            int[] selected=spec.Split(',').Select(Numbers.I).ToArray();
            Plan.Check(selected.Length>0 && selected.All(j=>j>0 && j<=count) && selected.Distinct().Count()==selected.Length,
                "Select unique bearing IDs present in the plan.");
            return selected;
        }
        static Paving CopyPlate(Paving old)
        {
            var job=new Paving{outer=old.outer,hole=old.hole,structured=true,adjustable=new HashSet<int>()};
            job.strips.AddRange(old.strips);
            foreach(V v in old.nodes)job.Node(v);
            Plan.Check(old.nodes.Count==job.nodes.Count,"Duplicate points in the study mesh.");
            job.quads=old.quads.ToList();job.finished=job.nodes.ToArray();
            return job;
        }
        public static void StudyLevel(string[] args)
        {
            Plan.Check(args.Length==9 || (args.Length==11 && args[9]=="--original"),
                "smart-mesher study-level PLAN.mesh MESH SOLVER PROPERTY CASE BEARING_IDS LEVEL NEW_FOLDER [--original ORIGINAL.txt]");
            var plan=Plan.Load(args[1],"plan");
            int prop=Numbers.I(args[4]),lc=Numbers.I(args[5]),level=Numbers.I(args[7]);
            Plan.Check(plan.Paved!=null && !plan.Paved.HasFaces && prop>0 && lc>0 && level>=0 && level<=2,
                "Use a contour with bearing guides, positive IDs and level 0, 1 or 2.");
            Plan.Check(!File.Exists(args[8]) && !Directory.Exists(args[8]),"Choose a new output directory.");
            int[] selected=Bearings(args[6],plan.Paved.strips.Count);
            int[] ids;Grid source;
            var old=Previous(plan,args[2],args[3],prop,out ids,out source);
            var transfer=new Transfer(old,prop,args[2],args[3],lc);
            if(args.Length==11)transfer.UseOriginal(args[10],plan);
            Paving job=CopyPlate(old);
            transfer.Pin(job);
            var prior=job.Inspect(plan);
            double step=Math.Sqrt(source.Area/source.Cells.Count);
            source.Field=new CrossField(source,job.restrained);
            var shift=new Reroute(job,source);
            var changes=shift.Clear();
            Grid grid=new Grid(plan,step,true,new Model());
            job.Finish(grid,job.finished);
            if(changes.Count>1)
            {
                var frozen=new HashSet<int>(Enumerable.Range(0,job.finished.Length).Where(i=>!shift.Changed.Contains(i)));
                grid=new CrossField(grid,frozen).Run(grid,job);
            }
            var after=job.Inspect(plan);
            var score=job.Evaluate(grid,0,0,false);
            var initial=old.Evaluate(source,0,0,false);
            Plan.Check(score.Review[0]<=initial.Review[0] && score.Review[1]<=initial.Review[1] &&
                score.Review.Sum()<=initial.Review.Sum() && score.Severity.Sum()<=initial.Severity.Sum() &&
                after.Support<=prior.Support && after.Column<=prior.Column && after.Wall<=prior.Wall,
                "Clearance checks failed.");
            Console.WriteLine("Support transitions {0} to {1}. Review {2} to {3}.",prior.Support,after.Support,initial.Review.Sum(),score.Review.Sum());
            if(level>0)
                job=LocalStep(job,plan,selected,level,ref grid);
            job.parents=Transfer.SourceCells(old,job);
            score=job.Evaluate(grid,0,0,false);
            Plan.Check(score.Severity.Sum()==0,"Severe elements in the study mesh.");
            Plan.Check(level==0 || job.quads.Count>old.quads.Count,"No local refinement was possible.");
            grid.Result.Notes.Add("Support study level "+level+". Inspect the exported mesh and solve loaded.lira.txt independently.");
            grid.Result.Notes.Add("Geometric review flags at full or solver precision (rim, bearing only, span): "+string.Join(", ",score.Review)+".");
            if(level>0)grid.Result.Notes.Add("Diagnostic refinement only. Opposite-edge splits can propagate off the selected bands and create elongated cells.");
            Console.WriteLine("L{0} quads {1}, severe {2}, review {3}",level,job.quads.Count,string.Join("/",score.Severity),string.Join("/",score.Review));
            Output.Export(grid,args[8],dir=>{
                File.WriteAllLines(Path.Combine(dir,"clearance.csv"),changes);
                File.WriteAllLines(Path.Combine(dir,"transitions-before.csv"),prior.Rows);
                File.WriteAllLines(Path.Combine(dir,"transitions.csv"),job.Inspect(plan).Rows);
                File.WriteAllLines(Path.Combine(dir,"rounded-review.csv"),score.Rows);
                transfer.Export(dir,job,grid);
                File.WriteAllLines(Path.Combine(dir,"study.txt"),new[]{level.ToString(),prop.ToString(),lc.ToString(),args[6],
                    SolvedMesh.Digest(args[1]),SolvedMesh.Digest(args[2]),SolvedMesh.Digest(args[3]),
                    args.Length==11?SolvedMesh.Digest(args[10]):"-",SolvedMesh.Digest(Path.Combine(dir,"mesh.lira.txt")),
                    SolvedMesh.Digest(Path.Combine(dir,"loaded.lira.txt")),SolvedMesh.Digest(Path.Combine(dir,"source.mesh"))});
            });
        }
        static Paving LocalStep(Paving old,Plan plan,int[] selected,int level,ref Grid grid)
        {
            // Opposite edges must receive the same number of subdivisions.
            // Trace each requested strip all the way to a boundary or loop.
            var links=new Dictionary<long,List<long>>();
            var marks=new HashSet<long>();
            var targets=selected.Select(i=>Buffer(old.strips[i-1])).ToArray();
            var zones=targets.Select(a=>new[]{a.Min(pt=>pt.x),a.Max(pt=>pt.x),a.Min(pt=>pt.y),a.Max(pt=>pt.y)}).ToArray();
            var hits=new int[selected.Length];
            foreach(var q in old.quads)
            {
                V[] poly=q.Select(i=>old.finished[i]).ToArray();
                bool cut=false;
                for(int s=0;s<zones.Length;s++)
                {
                    var box=zones[s];
                    if(poly.All(v=>v.x<box[0]) || poly.All(v=>v.x>box[1]) || poly.All(v=>v.y<box[2]) || poly.All(v=>v.y>box[3]))continue;
                    if(Overlap(targets[s],poly)<=1e-12)continue;
                    cut=true;hits[s]++;
                }
                for(int j=0;j<4;j++)
                {
                    long edge=Edge(q[j],q[(j+1)%4]);
                    if(cut)marks.Add(edge);
                    if(!links.ContainsKey(edge))links.Add(edge,new List<long>());
                    links[edge].Add(Edge(q[(j+2)%4],q[(j+3)%4]));
                }
            }
            Plan.Check(hits.All(i=>i>0),"No contact area for a selected bearing.");
            var queue=new Queue<long>(marks);
            while(queue.Count>0)foreach(long next in links[queue.Dequeue()])if(marks.Add(next))queue.Enqueue(next);
            // The intermediate level selects a subset of complete strips.
            // Prefer a split across the longer side, then lock the other
            // direction when possible to spread refinement over the region.
            if(level==1)
            {
                var visited=new HashSet<long>();var half=new HashSet<long>();
                foreach(var q in old.quads)
                {
                    long a=Edge(q[0],q[1]),b=Edge(q[1],q[2]);
                    if(!marks.Contains(a)||!marks.Contains(b))continue;
                    if(visited.Contains(a)&&visited.Contains(b))continue;
                    bool first=visited.Contains(a)?half.Contains(a):visited.Contains(b)?!half.Contains(b):
                        (old.finished[q[1]]-old.finished[q[0]]).Len>=(old.finished[q[2]]-old.finished[q[1]]).Len;
                    foreach(long root in new[]{a,b})if(visited.Add(root))
                    {
                        queue.Enqueue(root);
                        while(queue.Count>0)
                        {
                            long e=queue.Dequeue();
                            if((root==a)==first)half.Add(e);
                            foreach(long v in links[e])if(visited.Add(v))queue.Enqueue(v);
                        }
                    }
                }
                marks=half;
            }
            const int divisions=2;
            var job=new Paving{outer=old.outer,hole=old.hole,structured=true};
            job.strips.AddRange(old.strips);
            foreach(var q in old.quads)
            {
                V[] r=q.Select(i=>old.finished[i]).ToArray();
                int nx=marks.Contains(Edge(q[0],q[1]))?divisions:1,ny=marks.Contains(Edge(q[1],q[2]))?divisions:1;
                Func<int,int,V> at=(i,j)=>At(At(r[0],r[1],1.0*i/nx),At(r[3],r[2],1.0*i/nx),1.0*j/ny);
                for(int i=0;i<nx;i++)for(int j=0;j<ny;j++)job.Quad(at(i,j),at(i+1,j),at(i+1,j+1),at(i,j+1));
            }
            foreach(int id in old.restrained)job.restrained.Add(job.Node(old.finished[id]));
            job.CheckEdges();
            var p=job.nodes.ToArray();
            var edges=new HashSet<long>();
            var moving=new HashSet<int>();var rounded=p.Select(v=>Rounded(World(plan,v))).ToArray();
            foreach(var q in job.quads)
            {
                for(int j=0;j<4;j++)
                {
                    long e=Edge(q[j],q[(j+1)%4]);if(!edges.Add(e))edges.Remove(e);
                }
                ShapeCheck a;
                if(!Measure(p,q,out a)||a.Severe || !Measure(rounded,q,out a) || a.Severe)moving.UnionWith(q);
            }
            Console.WriteLine("Moving {0} of {1} nodes.",moving.Count,p.Length);
            for(int j=0;j<3;j++)
            {
                var more=new HashSet<int>(moving);
                foreach(var q in job.quads)if(q.Any(moving.Contains))more.UnionWith(q);
                moving=more;
            }
            bool[] fixedNode=Enumerable.Range(0,p.Length).Select(i=>!moving.Contains(i) || job.restrained.Contains(i)).ToArray();
            foreach(long e in edges)fixedNode[(int)(e>>32)]=fixedNode[(int)(e&0xffffffff)]=true;
            job.Settle(p,fixedNode,Math.PI/6,2.42,640);
            job.Polish(plan,p,fixedNode,job.quads.Select(q=>true).ToArray());
            job.finished=p;
            var before=old.Inspect(plan);var after=job.Inspect(plan);
            Plan.Check(after.Support<=before.Support && after.Column<=before.Column && after.Wall<=before.Wall &&
                after.Rows.Count==before.Rows.Count,"Clearance checks failed.");
            grid=new Grid(plan,grid.Step/divisions,true,new Model());
            job.Finish(grid,p);
            return job;
        }
    }
}
