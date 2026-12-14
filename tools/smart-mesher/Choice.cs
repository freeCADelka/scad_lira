using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Globalization;
using ScadLira;

namespace SmartMesher
{
    // Choice is limited to the meshes actually built, in coarse-to-fine order.
    internal sealed class Choice
    {
        public const double DefaultLimit=5;
        public double Limit {get;private set;}
        public readonly List<Priority> Meshes=new List<Priority>();
        public readonly List<string> Reasons=new List<string>();
        public int Pick=-1;
        public readonly bool Solved;
        public Difference Worst;
        public sealed class Difference
        {
            public int A,B;
            public Sample Point;
            public double Delta,Peak,Percent;
            public string Ratio {get{return Peak<=1e-10?"":Numbers.F(Percent);}}
        }
        readonly List<double[]> values=new List<double[]>();
        readonly List<Difference> changes=new List<Difference>();
        IList<Sample> keys;
        int[][] groups;
        public Choice(bool solved,double limit=DefaultLimit)
        {
            Solved=solved;SetLimit(limit);
        }
        internal void SetLimit(double limit)
        {
            Plan.Check(limit>=.01 && limit<=100,"The change limit must be between 0.01 and 100 percent.");
            Limit=limit;
        }
        public void Add(Priority mesh,IList<Sample> samples=null)
        {
            Plan.Check((Meshes.Count==0 || Meshes.Last().Step>mesh.Step) && Solved==(samples!=null),"Inconsistent selection inputs.");
            if(Solved)
            {
                Plan.Check(samples.Count>0,"No result locations.");
                if(keys==null)
                {
                    keys=samples;
                    groups=Enumerable.Range(0,keys.Count)
                        .GroupBy(i=>new{keys[i].Case,keys[i].Kind,keys[i].Component,keys[i].Unit})
                        .Select(g=>g.ToArray()).ToArray();
                }
                else
                {
                    Plan.Check(samples.Count==keys.Count,"Different result selection sizes.");
                    for(int i=0;i<keys.Count;i++)
                    {
                        var a=keys[i];var b=samples[i];
                        Plan.Check(a.Case==b.Case && a.Kind==b.Kind && a.Component==b.Component &&
                            a.Source==b.Source && a.Node==b.Node && a.Unit==b.Unit,"Different result locations.");
                    }
                }
                var next=samples.Select(s=>s.Value).ToArray();
                for(int i=0;i<values.Count;i++)
                    foreach(var group in groups)Measure(i,group,next);
                values.Add(next);
            }
            Meshes.Add(mesh);
        }
        void Measure(int i,int[] group,double[] next)
        {
            double peak=0,delta=0;
            int k=group[0];
            var prior=values[i];
            foreach(int j in group)
            {
                peak=Math.Max(peak,Math.Abs(next[j]));
                double d=Math.Abs(prior[j]-next[j]);
                if(d>delta){delta=d;k=j;}
            }
            double pct=peak>1e-10?100*delta/peak:delta==0?0:double.PositiveInfinity;
            changes.Add(new Difference{A=i,B=values.Count,Point=keys[k],Delta=delta,Peak=peak,Percent=pct});
        }
        public void Evaluate()
        {
            Plan.Check(Meshes.Count>=2 && Meshes.Count<=Study.Limit,"Select 2 to 6 complete runs.");
            Pick=-1;Reasons.Clear();var pool=new List<int>();
            for(int i=0;i<Meshes.Count;i++)
            {
                // A candidate and every finer reference must pass, including nonadjacent pairs.
                string reason=null;
                if(!Meshes[i].Clear)reason="critical_geometry";
                else if(Solved)
                {
                    if(i+2>=Meshes.Count)reason="need_two_finer";
                    else if(Meshes.Skip(i+1).Any(m=>!m.Clear))reason="reference_geometry";
                    else if(changes.Any(c=>c.A>=i && double.IsInfinity(c.Percent)))reason="unresolved_peak";
                    else if(!changes.Any(c=>c.A>=i && c.Peak>1e-10))reason="no_signal";
                    else if(changes.Any(c=>c.A>=i && c.Percent>Limit))reason="above_limit";
                }
                if(reason==null)pool.Add(i);
                Reasons.Add(reason??"eligible");
            }
            Pick=Priority.Best(Meshes,pool,Reasons);
            if(Pick>=0)Reasons[Pick]=Solved?"candidate":"geometry_only";
            Worst=changes.Where(c=>c.A>=Math.Max(0,Pick)).OrderByDescending(c=>c.Percent).FirstOrDefault();
        }
        public string Message(bool gui)
        {
            Func<string,string> tr=key=>gui?Ui.T(key):key;
            string result;
            if(Pick<0)
            {
                string key=Reasons.FirstOrDefault(r=>r=="above_limit" || r=="unresolved_peak" || r=="no_signal")
                    ??(Reasons.Contains("reference_geometry")?"reference_geometry":Solved && Meshes.Count<3?"need_two_finer":"critical_geometry");
                result=tr("No candidate")+"   /   "+tr(Explain(key));
            }
            else
            {
                result=tr(Solved?"Candidate for review":"Geometry only")+"   /   #"+(Pick+1)+"   /   "+
                    (gui?Ui.F("{0} m",Meshes[Pick].Step):Numbers.F(Meshes[Pick].Step)+" m");
            }
            if(Worst!=null && Worst.Peak>1e-10)
            {
                var s=Worst.Point;
                string msg="Max {0:0.##}%   /   #{1} → #{2}   /   case {3}, {4} {5}, ID {6}, node {7}";
                var args=new object[]{Worst.Percent,Worst.A+1,Worst.B+1,s.Case,tr(s.Kind),s.Component,s.Source,s.Node};
                result+="   ·   "+(gui?Ui.F(msg,args):string.Format(CultureInfo.InvariantCulture,msg,args));
            }
            return result;
        }
        static string Explain(string code)
        {
            if(code.StartsWith("higher_"))return "Higher "+code.Substring(7).Replace('_',' ');
            switch(code)
            {
                case "critical_geometry":return "Review critical cells";
                case "reference_geometry":return "Review finer reference cells";
                case "need_two_finer":return "Two finer meshes required";
                case "above_limit":return "Change exceeds limit";
                case "no_signal":return "No measurable response";
                case "unresolved_peak":return "Near-zero peak with nonzero change";
                case "eligible":return "Lower priority";
                case "geometry_only":return "Geometry only";
                default:return "Candidate for review";
            }
        }
        public void Save(string dir)
        {
            Evaluate();
            var md=new StringBuilder("# Mesh selection\r\n\r\n");
            md.AppendLine("**"+Message(false)+"**").AppendLine();
            md.AppendLine(Solved?"Change limit (%) = "+Numbers.F(Limit)+". Every pair from the candidate through the finest run must meet the limit, including pairs that skip intermediate meshes. At least two finer references are required.":
                "Geometry ranking only. This report does not include solved results. For an automated series, see comparison/selection.md after the analyses.");
            md.AppendLine().AppendLine("| Run | Step (m) | Elements | Rim | Wall ends | Columns | Contacts | Wall rows | Ring | Decision |");
            md.AppendLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |");
            var zones=new List<string>{"run,step_m,zone,count,flags,max_ratio,ratio_fe,ratio_level_m,max_angle_error_deg,angle_fe,angle_level_m"};
            var rows=new List<string>{"run,step_m,total_elements,critical_clear,decision,limit_percent"};
            for(int i=0;i<Meshes.Count;i++)
            {
                var m=Meshes[i];
                string id=(i+1)+","+Numbers.F(m.Step);
                zones.AddRange(m.Zones.Select(z=>id+","+z.Csv()));
                rows.Add(id+","+m.Elements+","+(m.Clear?"yes":"no")+","+Reasons[i]+","+(Solved?Numbers.F(Limit):""));
                md.AppendLine("| "+(i+1)+" | "+Numbers.F(m.Step)+" | "+m.Elements+" | "+
                    string.Join(" | ",m.Zones.Take(6).Select(z=>z.Count==0?"—":z.Ratio.ToString("0.000",CultureInfo.InvariantCulture)+(z.Flags>0?" !":"")))+
                    " | "+Explain(Reasons[i])+" |");
            }
            md.AppendLine().AppendLine("Columns show the worst edge ratio. An exclamation mark indicates a zone flag. See [zones.csv](zones.csv) for the element IDs and elevations. Zones can overlap.");
            md.AppendLine("Perimeter includes openings and corner contacts. The critical ratio limit is 1.6. Maximum angle error is 15 degrees at the rim and 0.00001 degrees at direct supports. The next ring is a tie-breaker.");
            md.AppendLine("Ranking starts with perimeter angle and ratio, followed by worst wall end or column ratio, all contacts, wall rows, ring angle and ratio, fraction of flagged span cells and total elements. Keep runs within 0.1 degrees or 0.01 in edge ratio of the best remaining value at each stage. The last two criteria use exact comparisons. Ties use the first run. These heuristics are screening settings.");
            if(Solved)
            {
                md.AppendLine().AppendLine("See [response-screen.csv](response-screen.csv) for all sample groups. Each maximum absolute change is divided by the finer run peak for the same case, kind and component. Peaks at or below 1e-10 leave the percentage blank. Any nonzero change against such a peak blocks the candidate.");
                using(var w=new StreamWriter(Path.Combine(dir,"response-screen.csv")))
                {
                    w.WriteLine("from_run,to_run,case,kind,component,unit,source_id,source_node,max_abs_delta,fine_peak_abs,percent,within_limit");
                    foreach(var c in changes)
                    {
                        var s=c.Point;
                        w.WriteLine((c.A+1)+","+(c.B+1)+","+s.Case+","+s.Kind+","+s.Component+","+s.Unit+","+
                            s.Source+","+s.Node+","+Numbers.F(c.Delta)+","+Numbers.F(c.Peak)+","+c.Ratio+","+(c.Percent<=Limit?"yes":"no"));
                    }
                }
            }
            md.AppendLine().AppendLine("This screen does not certify convergence or design safety. It covers the generated geometry and, where solved, only sampled displacements and member ends. Check slab stresses, reactions and local behavior separately.");
            File.WriteAllLines(Path.Combine(dir,"selection.csv"),rows);
            File.WriteAllLines(Path.Combine(dir,"zones.csv"),zones);
            File.WriteAllText(Path.Combine(dir,"selection.md"),md.ToString());
        }
    }
}
