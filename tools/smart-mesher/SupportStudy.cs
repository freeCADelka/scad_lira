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
        public static void StudyLevel(string[] args){StudyLevel(args,null);}
        static void StudyLevel(string[] args,int[] retry)
        {
            Plan.Check(args.Length==9 || (args.Length==12 && args[9]=="--contacts") || (args.Length==11 && (args[9]=="--original" || args[9]=="--pressure")),
                "smart-mesher study-level PLAN.mesh MESH SOLVER PROPERTY CASE BEARING_IDS LEVEL NEW_FOLDER [--original ORIGINAL.txt | --pressure EQUIVALENT.txt | --contacts EQUIVALENT.txt CONTACTS.csv]");
            var plan=Plan.Load(args[1],"plan");
            int prop=Numbers.I(args[4]),lc=Numbers.I(args[5]),level=Numbers.I(args[7]);
            Plan.Check(plan.Paved!=null && !plan.Paved.HasFaces && prop>0 && lc>0 && level>=0 && (retry==null?level<=2:level==3),
                "Use a contour with bearing guides, positive IDs and level 0, 1 or 2.");
            Plan.Check(!File.Exists(args[8]) && !Directory.Exists(args[8]),"Choose a new output directory.");
            int[] selected=Bearings(args[6],plan.Paved.strips.Count);
            int[] ids;Grid source;
            var old=Previous(plan,args[2],args[3],prop,out ids,out source);
            var transfer=new Transfer(old,prop,args[2],args[3],lc);
            bool contact=args.Length==12;
            string faceHash=contact?SolvedMesh.Digest(args[11]):null;
            if(args.Length>=11){transfer.UseOriginal(args[10],plan);transfer.Pressure=args[9]!="--original";}
            Paving job=CopyPlate(old);
            transfer.Pin(job);
            var prior=job.Inspect(plan);
            Grid grid;List<string> changes;
            PrepareBaseline(old,job,source,plan,out grid,out changes);
            var after=job.Inspect(plan);
            var initial=old.Evaluate(source,0,0,false);var score=job.Evaluate(grid,0,0,false);
            Console.WriteLine("Support transitions {0} to {1}. Review {2} to {3}.",prior.Support,after.Support,initial.Review.Sum(),score.Review.Sum());
            if(retry!=null)
            {
                // A second split on a distorted L2 row may invert the adjacent
                // cell. Start from the regular baseline and test against actual L2.
                string l2=Path.Combine(Path.GetDirectoryName(args[8]),"L2");
                Grid reference;int[] numbers;
                var prev=Previous(Plan.Load(args[1],"plan"),Path.Combine(l2,"mesh.lira.txt"),
                    Path.Combine(l2,"solver.txt"),prop,out numbers,out reference);
                job=ShearStep(job,prev,plan,selected,retry,prev.Evaluate(reference,0,0,false).Review[0],ref grid);
                grid.Result.Notes.Add("Additional refinement compared to L2 for unstable shear at bearings "+string.Join(",",retry)+".");
            }
            else if(level>0)job=LocalStep(job,plan,selected,level,ref grid);
            job.parents=Transfer.SourceCells(old,job);
            score=job.Evaluate(grid,0,0,false);
            Plan.Check(score.Severity.Sum()==0,"Severe elements in the study mesh.");
            Plan.Check(level==0 || job.quads.Count>old.quads.Count,"No local refinement was possible.");
            grid.Result.Notes.Add("Support study level "+level+". Inspect the exported mesh and solve loaded.lira.txt independently.");
            grid.Result.Notes.Add("Geometric review flags at full or solver precision (rim, bearing only, span): "+string.Join(", ",score.Review)+".");
            var grading=job.GradeReport(plan,level);
            grid.Result.Notes.Add("See grading.csv for side and adjacent size ratios in full and rounded coordinates. Diagnostic strips may continue beyond the selected bands.");
            Console.WriteLine("L{0} quads {1}, severe {2}, review {3}",level,job.quads.Count,string.Join("/",score.Severity),string.Join("/",score.Review));
            Output.Export(grid,args[8],dir=>{
                if(retry!=null)File.WriteAllText(Path.Combine(dir,"shear-targets.txt"),string.Join(",",retry));
                File.WriteAllLines(Path.Combine(dir,"grading.csv"),grading);
                File.WriteAllLines(Path.Combine(dir,"clearance.csv"),changes);
                File.WriteAllLines(Path.Combine(dir,"transitions-before.csv"),prior.Rows);
                File.WriteAllLines(Path.Combine(dir,"transitions.csv"),job.Inspect(plan).Rows);
                File.WriteAllLines(Path.Combine(dir,"rounded-review.csv"),score.Rows);
                if(contact)
                {
                    transfer.Contacts(args[11],dir,job,job.finished);
                    Plan.Check(faceHash==SolvedMesh.Digest(args[11]),"Contact table changed.");
                }
                transfer.Export(dir,job,grid);
                File.WriteAllLines(Path.Combine(dir,"study.txt"),new[]{level.ToString(),prop.ToString(),lc.ToString(),args[6],
                    SolvedMesh.Digest(args[1]),SolvedMesh.Digest(args[2]),SolvedMesh.Digest(args[3]),
                    contact?"contact:"+SolvedMesh.Digest(args[10])+":"+faceHash:args.Length==11?(transfer.Pressure?"pressure:":"")+SolvedMesh.Digest(args[10]):"-",SolvedMesh.Digest(Path.Combine(dir,"mesh.lira.txt")),
                    SolvedMesh.Digest(Path.Combine(dir,"loaded.lira.txt")),SolvedMesh.Digest(Path.Combine(dir,"source.mesh"))});
            });
        }
        static void PrepareBaseline(Paving old,Paving job,Grid source,Plan plan,out Grid grid,out List<string> changes)
        {
            var prior=job.Inspect(plan);
            double step=Math.Sqrt(source.Area/source.Cells.Count);
            grid=new Grid(plan,step,true,new Model());
            V[] bend;
            if(job.Bend(out bend))
            {
                if(job.ContinuousRows())
                {
                    job.bent=true;
                    try{job.GradeReport(plan,0,false);}
                    catch(InvalidDataException){job.BentGrade();}
                }
                else
                {
                    job.nodes.Clear();job.lookup.Clear();job.quads.Clear();
                    job.BendRows(bend,step);
                }
                changes=new List<string>{"node,local_transitions_before,local_transitions_after,bearing_checks_before,bearing_checks_after,span_checks_before,span_checks_after"};
                grid.Result.Notes.Add("Wing study baseline rebuilt with continuous rows through both bends.");
            }
            else
            {
                source.Field=new CrossField(source,job.restrained);
                changes=new Reroute(job,source).Clear();
                job.Grade(plan,null);
            }
            job.Finish(grid,job.finished);
            var after=job.Inspect(plan);
            var score=job.Evaluate(grid,0,0,false);
            var initial=old.Evaluate(source,0,0,false);
            // The stricter aspect target can trade a previously accepted
            // long cell for an angular review. Keep perimeter priority and
            // bound the trade by the measured improvement and removed fans.
            int removed=prior.Support-after.Support;
            int elongated=source.Cells.Count(c=>c.Ratio>1.6);
            Plan.Check(score.Review[0]<=initial.Review[0] && score.Review[1]<=initial.Review[1]+5*removed &&
                score.Review.Sum()<=initial.Review.Sum()+elongated && score.Severity.Sum()<=initial.Severity.Sum() &&
                after.Support<=prior.Support && after.Column<=prior.Column && after.Wall<=prior.Wall,
                "Clearance checks failed.");
        }

        static Paving ShearStep(Paving baseline,Paving previous,Plan plan,int[] selected,int[] retry,int rimLimit,ref Grid grid)
        {
            double[] target=previous.BandSizes(retry);
            string reason="No graded shear mesh.";
            foreach(int[] zones in new[]{selected.Union(retry).ToArray(),retry}.GroupBy(a=>string.Join(",",a)).Select(g=>g.First()))
            foreach(double portion in new[]{.68,.76,.84,.60,.92,1.0,.52})
            {
                Grid trial=grid;
                try
                {
                    var next=SplitRows(baseline,plan,zones,portion,ref trial);
                    next.GradeReport(plan,3,false);
                    var rating=next.Evaluate(trial,0,0,false);
                    Plan.Check(rating.Review[0]<=rimLimit,"More perimeter warnings than on L2.");
                    Plan.Check(next.quads.Count>previous.quads.Count && next.quads.Count<=120000 &&
                        rating.Severity.Sum()==0,"Invalid shear refinement size or shape.");
                    double[] sizes=next.BandSizes(retry);
                    Plan.Check(sizes.Zip(target,(s,t)=>s<=t*.95).All(ok=>ok),"Insufficient resolution at a selected bearing.");
                    trial.Result.Notes.Add("Shear refinement from baseline. Fraction "+Numbers.F(portion)+". Targets (m) "+string.Join(", ",sizes.Select(Numbers.F))+".");
                    grid=trial;return next;
                }
                catch(InvalidDataException ex){reason=ex.Message;Console.WriteLine("Skipped shear trial {0}: {1}",portion,reason);}
            }
            throw new InvalidDataException(reason);
        }

        static Paving LocalStep(Paving old,Plan plan,int[] selected,int level,ref Grid grid)
        {
            // Keep the bent-strip search. Other plans need enough paths for
            // isolated point bearings, even when longer wall bands dominate.
            double[] first=old.bent?new[]{.16,.20,.24,.28,.32}:new[]{.18,.22,.26,.30,.34,.38};
            double[] second=old.bent?new[]{.47,.54,.62,.71,.82,.92}:new[]{.52,.60,.68,.76,.84,.92,1.0};
            // Both levels start with the same baseline. Reproduce L1 when
            // building L2 in a separate process, including its local sizes.
            var baseline=grid;
            var last=old;
            var target=old.BandSizes(selected);
            for(int stage=1;stage<=level;stage++)
            {
                string reason=null;
                foreach(double portion in stage==1?first:second)
                {
                    Grid trial=baseline;
                    try
                    {
                        var next=SplitRows(old,plan,selected,portion,ref trial);
                        next.GradeReport(plan,stage,false);
                        Plan.Check(next.Evaluate(trial,0,0,false).Severity.Sum()==0,"Severe elements in the study mesh.");
                        double[] sizes=next.BandSizes(selected);
                        Plan.Check(next.quads.Count>last.quads.Count &&
                            sizes.Zip(target,(s,t)=>s<=t*.95).All(ok=>ok),"Insufficient resolution at a selected bearing.");
                        trial.Result.Notes.Add("Local refinement. Fraction of selected paths requested = "+Numbers.F(portion)+". Effective step by selected bearing (m) = "+string.Join(", ",sizes.Select(Numbers.F))+".");
                        target=sizes;last=next;grid=trial;reason=null;
                        break;
                    }
                    catch(InvalidDataException ex){reason=ex.Message;}
                }
                Plan.Check(reason==null,reason);
            }
            return last;
        }
        double[] BandSizes(int[] selected)
        {
            var bands=Regions(new int[quads.Count],new double[quads.Count]);
            Plan.Check(selected.All(i=>bands[i-1].Area>0),"Empty bearing band.");
            return selected.Select(i=>bands[i-1].Step).ToArray();
        }
        static Paving SplitRows(Paving old,Plan plan,int[] selected,double fraction,ref Grid grid)
        {
            // Opposite edges must receive the same number of subdivisions.
            // Trace candidates as complete paths, then grade a sparse subset.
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
            // Choose complete, distributed strips by the fraction of edges
            // inside the requested regions. Resolve ties in mesh order.
            var seen=new HashSet<long>();var paths=new List<List<long>>();
            foreach(long root in marks.OrderBy(x=>x))
            {
                if(!seen.Add(root))continue;
                var path=new List<long>{root};
                for(int n=0;n<path.Count;n++)
                    foreach(long e in links[path[n]])if(seen.Add(e))path.Add(e);
                paths.Add(path);
            }
            var choice=new HashSet<long>();
            var incident=old.finished.Select(x=>new List<long>()).ToArray();
            foreach(long e in links.Keys){incident[(int)(e>>32)].Add(e);incident[(int)(e&0xffffffff)].Add(e);}
            var adjacent=new Dictionary<long,List<long>>();
            foreach(long edge in marks)
            {
                int a=(int)(edge>>32),b=(int)(edge&0xffffffff);
                V d=old.finished[b]-old.finished[a];
                adjacent[edge]=incident[a].Concat(incident[b]).Where(e=>{
                    V u=old.finished[(int)(e>>32)]-old.finished[(int)(e&0xffffffff)];
                    return e!=edge && Math.Abs(Dot(d,u))>.74*d.Len*u.Len;
                }).ToList();
            }
            var order=paths.OrderByDescending(path=>path.Count(marks.Contains)/(double)path.Count).ToList();
            int required=(int)Math.Ceiling(paths.Count*fraction);
            // Only neighbours of a newly split strip change their score.
            // Avoid sorting all paths again at every step on a large plate.
            var impacted=new Dictionary<long,List<int>>();
            var penalties=new int[order.Count];
            int[] weight=order.Select(path=>path.Count(marks.Contains)).ToArray();
            var pending=new SortedSet<Tuple<double,int>>();
            for(int i=0;i<order.Count;i++)
            {
                pending.Add(Tuple.Create(0.0,i));
                foreach(long e in order[i].Where(marks.Contains))
                foreach(long other in adjacent[e])
                {
                    if(!impacted.ContainsKey(other))impacted.Add(other,new List<int>());
                    impacted[other].Add(i);
                }
            }
            for(int n=0;n<required;n++)
            {
                var pick=pending.Min;
                pending.Remove(pick);
                foreach(long e in order[pick.Item2])
                {
                    choice.Add(e);
                    if(!impacted.ContainsKey(e))continue;
                    foreach(int i in impacted[e])
                    {
                        if(!pending.Remove(Tuple.Create((double)penalties[i]/weight[i],i)))continue;
                        pending.Add(Tuple.Create((double)++penalties[i]/weight[i],i));
                    }
                }
            }
            marks=choice;
            const int divisions=2;
            var job=new Paving{outer=old.outer,hole=old.hole,structured=true};
            job.strips.AddRange(old.strips);
            var seeds=new HashSet<int>();
            foreach(var q in old.quads)
            {
                V[] r=q.Select(i=>old.finished[i]).ToArray();
                int nx=marks.Contains(Edge(q[0],q[1]))?divisions:1,ny=marks.Contains(Edge(q[1],q[2]))?divisions:1;
                Func<int,int,V> at=(i,j)=>At(At(r[0],r[1],1.0*i/nx),At(r[3],r[2],1.0*i/nx),1.0*j/ny);
                for(int i=0;i<nx;i++)for(int j=0;j<ny;j++)
                {
                    job.Quad(at(i,j),at(i+1,j),at(i+1,j+1),at(i,j+1));
                    if(nx>1 || ny>1)seeds.UnionWith(job.quads.Last());
                }
            }
            foreach(int id in old.restrained)job.restrained.Add(job.Node(old.finished[id]));
            job.CheckEdges();
            var p=job.nodes.ToArray();
            job.finished=p;
            if(old.bent)job.BentGrade();
            else job.Grade(plan,seeds);
            var before=old.Inspect(plan);var after=job.Inspect(plan);
            Plan.Check(after.Support<=before.Support && after.Column<=before.Column && after.Wall<=before.Wall &&
                after.Rows.Count==before.Rows.Count,"Clearance checks failed.");
            grid=new Grid(plan,grid.Step/divisions,true,new Model());
            job.Finish(grid,p);
            return job;
        }
    }
}
