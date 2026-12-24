using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        // Use the same geometry path as study-level. No fake solver results,
        // spring fields or loads are needed to measure local resolution.
        internal static void ExerciseStudy(Grid input,Action<int,Grid,double[]> receive)
        {
            Plan plan=input.Input;
            var old=CopyPlate(plan.Paved);
            foreach(var v in input.Result.Nodes)
            {
                double a=plan.Angle*Math.PI/180,x=v[0]-plan.X,y=v[1]-plan.Y;
                old.Node(new V(x*Math.Cos(a)+y*Math.Sin(a),y*Math.Cos(a)-x*Math.Sin(a)));
            }
            Plan.Check(old.nodes.Count==input.Result.Nodes.Count,"Duplicate points in benchmark.");
            old.finished=old.nodes.ToArray();
            foreach(var e in input.Result.Elements)
            {
                var t=e.Nodes;
                old.quads.Add(new[]{t[0]-1,t[1]-1,t[3]-1,t[2]-1});
            }
            var basis=CopyPlate(old);
            Grid start;List<string> changes;
            PrepareBaseline(old,basis,input,plan,out start,out changes);
            var selected=Enumerable.Range(1,basis.strips.Count).ToArray();
            for(int level=0;level<3;level++)
            {
                Grid grid=start;
                var mesh=level==0?basis:LocalStep(basis,plan,selected,level,ref grid);
                Plan.Check(mesh.Evaluate(grid,0,0,false).Severity.Sum()==0,"Severe elements in the study mesh.");
                mesh.GradeReport(plan,level,false);
                var bands=mesh.Regions(new int[mesh.quads.Count],new double[mesh.quads.Count]);
                Plan.Check(bands.All(r=>r.Area>0),"Empty bearing band.");
                receive(level,grid,bands.Select(r=>r.Step).ToArray());
            }
        }
    }

    internal static class Benchmark
    {
        internal sealed class Result
        {
            public PlanCase Case;
            public string Strategy="";
            public int Attempts;
            public string Status="REJECTED",Reason="",Stage="input",Study="NA",Mode="";
            public int Count,Review,Rim,Support,Severe;
            public double Area,Length,Ratio,Low,High;
            public readonly int[] Levels=new int[3];
            public readonly double[][] Steps=new double[3][];
            static string Record(string s){return "\""+s.Replace("\"","\"\"").Replace("\r"," ").Replace("\n"," ")+"\"";}
            public string Csv()
            {
                return string.Join(",",new[]{Case.Key,Case.Holdout?"holdout":"development",Case.Family,Case.Shape,Mode,Numbers.F(Case.Step),
                    Case.Holes.ToString(),Status,Count.ToString(),Review.ToString(),Rim.ToString(),Support.ToString(),Severe.ToString(),
                    Numbers.F(Area),Numbers.F(Length),Numbers.F(Ratio),Numbers.F(Low),Numbers.F(High),Study,
                    string.Join(",",Levels),string.Join(",",Steps.Select(a=>a==null?"":string.Join(" ",a.Select(Numbers.F)))),Stage,Record(Reason),Strategy,Attempts.ToString()});
            }
        }
        static Result RunOne(PlanCase c,string folder)
        {
            var r=new Result{Case=c};
            try
            {
                r.Mode=c.Shape=="footprints"?"faces":c.Text.Contains("cross-field")?"bands":"local";
                Plan plan=Plan.Parse(c.Text,true);
                r.Stage="build";
                var g=Grid.Build(plan,c.Step,false,true,repair:true);
                if(g.WingTrials!=null)
                {
                    r.Strategy=g.WingStrategy;r.Attempts=g.WingTrials.Count-1;
                    File.WriteAllLines(Path.Combine(folder,"meshes",c.Key+"-options.csv"),g.WingTrials);
                }
                r.Stage="geometry";
                r.Count=g.Cells.Count;
                r.Area=g.Area;r.Length=g.Rim;
                r.Ratio=g.Cells.Max(x=>x.Ratio);r.Low=g.Cells.Min(x=>x.MinAngle);r.High=g.Cells.Max(x=>x.MaxAngle);
                r.Review=g.Cells.Count(x=>x.Review);
                r.Rim=g.Cells.Count(x=>x.Review && x.Border);
                r.Support=g.Cells.Count(x=>x.Review && x.Support);
                r.Severe=g.Cells.Count(x=>x.Ratio>2.5 || x.MinAngle<59.99 || x.MaxAngle>120.01);
                Plan.Check(r.Count==g.Result.Elements.Count && g.Result.Elements.All(x=>x.Type==44 && x.Nodes.Distinct().Count()==4)
                    && r.Low>0 && r.High<180 && Math.Abs(g.Area-c.Area)<1e-6*Math.Max(1,c.Area)
                    && Math.Abs(g.Rim-c.Length)<1e-6*Math.Max(1,c.Length),"Area, perimeter or quadrilateral check failed.");
                r.Stage="export";
                Writer.Save(g.Result,Dialect.Lira,Path.Combine(folder,"meshes",c.Key+".txt"));
                r.Status=r.Severe>0?"SEVERE":r.Review>0?"REVIEW":"CLEAN";
                if(r.Mode=="bands")
                {
                    r.Stage="grading";r.Study="STOPPED";
                    Paving.ExerciseStudy(g,(level,grid,h)=>{
                        r.Levels[level]=grid.Cells.Count;
                        r.Steps[level]=h;
                        Writer.Save(grid.Result,Dialect.Lira,Path.Combine(folder,"levels",c.Key+"-L"+level+".txt"));
                    });
                    r.Study=r.Levels[0]<r.Levels[1] && r.Levels[1]<r.Levels[2] &&
                        Enumerable.Range(0,r.Steps[0].Length).All(j=>r.Steps[1][j]<=.95*r.Steps[0][j] &&
                        r.Steps[2][j]<=.95*r.Steps[1][j])?"REFINED":"INSUFFICIENT";
                }
                r.Stage="done";
            }
            catch(InvalidDataException ex){r.Reason=ex.Message;}
            catch(Exception ex)
            {if(ex is IOException || ex is UnauthorizedAccessException || ex is OutOfMemoryException)throw;r.Status="ERROR";r.Reason=ex.GetType().Name+" "+ex.Message;}
            return r;
        }

        internal static int Run(string directory,int seed,string split,Action<int,int> progress,CancellationToken cancel)
        {
            Plan.Check(split=="development" || split=="holdout" || split=="all","Unknown benchmark split.");
            Plan.Check(!File.Exists(directory) && !Directory.Exists(directory),"Choose a new output directory.");
            var cases=Enumerable.Range(1,1000).Where(i=>split=="all" || (i>800)==(split=="holdout")).Select(i=>new PlanCase(seed,i)).ToArray();
            foreach(string name in new[]{"plans","meshes","levels"})Directory.CreateDirectory(Path.Combine(directory,name));
            File.WriteAllText(Path.Combine(directory,"run.txt"),"Smart Mesher "+typeof(Benchmark).Assembly.GetName().Version+
                " / suite v1 / seed "+seed+" / "+split+" / "+cases.Length+" plans. Geometry only. A complete run has summary.md.");
            foreach(var c in cases)File.WriteAllText(Path.Combine(directory,"plans",c.Key+".mesh"),c.Text);
            var results=new Result[cases.Length];
            int done=0;
            using(var log=new StreamWriter(Path.Combine(directory,"results.csv")))
            {
                log.WriteLine("id,split,family,shape,mode,step_m,holes,status,quads,review,rim_review,support_review,severe,area_m2,boundary_m,max_ratio,min_angle,max_angle,study,L0,L1,L2,h0_m,h1_m,h2_m,stage,reason,strategy,attempts");
                Parallel.For(0,cases.Length,new ParallelOptions{MaxDegreeOfParallelism=Math.Min(6,Environment.ProcessorCount),CancellationToken=cancel},i=>{
                    var row=RunOne(cases[i],directory);
                    lock(log)
                    {
                        results[i]=row;
                        log.WriteLine(row.Csv());log.Flush();progress(++done,cases.Length);
                    }
                });
            }
            var summary=new List<string>{"# Geometry benchmark","",File.ReadAllText(Path.Combine(directory,"run.txt")),"",
                "Clean means no primary cell flags. Severe is a subset of built. Review excludes severe. A stopped study does not invalidate a primary export.","",
                "| Split / family | Plans | Built | Clean | Review | Severe | Rejected | Errors |","|---|---:|---:|---:|---:|---:|---:|---:|"};
            foreach(var group in results.GroupBy(r=>(r.Case.Holdout?"Holdout":"Development")+" / "+r.Case.Family))
            {
                int[] totals=new[]{"CLEAN","REVIEW","SEVERE","REJECTED","ERROR"}.Select(s=>group.Count(r=>r.Status==s)).ToArray();
                summary.Add("| "+group.Key+" | "+group.Count()+" | "+totals.Take(3).Sum()+" | "+string.Join(" | ",totals)+" |");
            }
            summary.Add("");
            foreach(var group in results.GroupBy(r=>r.Study))summary.Add("- "+group.Key+" = "+group.Count());
            summary.Add("\nSee results.csv for per-case flags and failure messages. Review geometry before use. No loads, solver or convergence evidence.");
            File.WriteAllLines(Path.Combine(directory,"summary.md"),summary);
            return results.Count(r=>r.Status=="ERROR");
        }
        internal static int CommandLine(string[] args)
        {
            Plan.Check(args.Length>=2 && args.Length<=4,"smart-mesher benchmark NEW_FOLDER [SEED [development|holdout|all]]");
            return Run(args[1],args.Length>=3?Numbers.I(args[2]):26026,args.Length>=4?args[3]:"all",
                (n,m)=>{if(n%25==0)Console.WriteLine("{0}/{1}",n,m);},CancellationToken.None)==0?0:3;
        }
    }
}
