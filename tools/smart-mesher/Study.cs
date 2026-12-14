using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using ScadLira;

namespace SmartMesher
{
    // One read per solution. Only two finite element models are needed in memory.
    internal static class Study
    {
        internal const int Limit=6;

        internal static string[] Trend(string[] previous,string[] current)
        {
            Plan.Check(previous.Length==current.Length && current.Length>1,"Study groups differ.");
            var rows=new string[current.Length];
            rows[0]=current[0]+",previous_max_abs_delta,trend,previous_source_id,previous_node,location_changed";
            for(int i=1;i<rows.Length;i++)
            {
                var a=previous[i].Split(',');var b=current[i].Split(',');
                Plan.Check(a.Take(5).SequenceEqual(b.Take(5)),"Study groups differ.");
                double old=Numbers.D(a[5]),now=Numbers.D(b[5]);
                string change=now<old?"smaller":now>old?"larger":"equal";
                // A zero difference has no unique maximum location.
                string moved=old==0 || now==0?"":a[8]==b[8] && a[9]==b[9]?"no":"yes";
                rows[i]=current[i]+","+a[5]+","+change+","+a[8]+","+a[9]+","+moved;
            }
            return rows;
        }

        static string Short(string value)
        {
            return value.Length==0?"":Numbers.D(value).ToString("G6",CultureInfo.InvariantCulture);
        }

        internal static void Report(string dir,List<string[]> pairs,List<string> steps)
        {
            Plan.Check(pairs.Count>=2 && pairs.Count==steps.Count-1,"Incomplete study history.");
            var report=new StringBuilder("# Mesh refinement study / LIRA-SAPR 2024\r\n\r\n");
            report.AppendLine("Target spacing (m)   "+string.Join(" → ",steps)).AppendLine();
            report.AppendLine("Each row compares consecutive maximum absolute changes within one load case, response type and component. The percent uses the latest group peak. Values at or below 1e-10 in the denominator leave the percent blank.");
            report.AppendLine("The maximum can move. A smaller change alone does not establish convergence. Check the same source ID and node in each samples.csv. Ties use the first location. No design acceptance threshold is applied.");
            report.AppendLine("Translations use global axes. Member ends use original local axes. The study excludes reactions, shell stresses and interior beam stations.").AppendLine();
            var history=new List<string>{"from_m,to_m,"+pairs[0][0]};
            for(int j=0;j<pairs.Count;j++)
            {
                string folder="pair-"+(j+1);
                string label=steps[j]+" → "+steps[j+1]+" m";
                report.AppendLine("- ["+label+"]("+folder+"/comparison.md) · [Signed samples]("+folder+"/samples.csv)");
                history.AddRange(pairs[j].Skip(1).Select(line=>steps[j]+","+steps[j+1]+","+line));
            }
            File.WriteAllLines(Path.Combine(dir,"history.csv"),history);
            for(int j=1;j<pairs.Count;j++)
            {
                var trend=Trend(pairs[j-1],pairs[j]);
                if(j==pairs.Count-1)File.WriteAllLines(Path.Combine(dir,"trend.csv"),trend);
                report.AppendLine().AppendLine("## "+steps[j-1]+" → "+steps[j]+" → "+steps[j+1]+" m").AppendLine();
                report.AppendLine("| Case | Kind | Value | Unit | Previous max | Latest max | Latest / peak (%) | Change | Previous ID / node | Latest ID / node |");
                report.AppendLine("| --- | --- | --- | --- | ---: | ---: | ---: | --- | --- | --- |");
                foreach(var line in trend.Skip(1))
                {
                    var r=line.Split(',');
                    report.AppendLine("| "+string.Join(" | ",new[]{r[0],r[1],r[2],r[3],Short(r[12]),Short(r[5]),Short(r[7]),r[13],
                        r[12]=="0"?"":r[14]+" / "+r[15],r[5]=="0"?"":r[8]+" / "+r[9]})+" |");
                }
            }
            File.WriteAllText(Path.Combine(dir,"study.md"),report.ToString());
        }

        public static string Run(string[] inputs,string dest,Choice choice=null)
        {
            if(choice==null)choice=new Choice(true);
            int n=inputs.Length/2;
            Plan.Check(n>=2 && n<=Limit && inputs.Length%2==0,"Select 2 to 6 complete runs.");
            Plan.Check(inputs.Where((v,k)=>k%2==1).Select(Path.GetFileNameWithoutExtension)
                .Distinct(StringComparer.OrdinalIgnoreCase).Count()==n,"Use separately named solutions.");
            string dir=Path.GetFullPath(dest).TrimEnd(Path.DirectorySeparatorChar);
            string parent=Path.GetDirectoryName(dir);
            Plan.Check(Directory.Exists(parent) && !File.Exists(dir) && !Directory.Exists(dir),"Choose a new comparison folder.");
            var runs=new List<SolvedMesh>();
            var pairs=new List<string[]>();
            var steps=new List<string>();
            var tmp=Path.Combine(parent,".comparison-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                List<Sample> first=null;
                for(int i=0;i<n;i++)
                {
                    var run=SolvedMesh.Open(inputs[2*i],inputs[2*i+1]);
                    steps.Add(Numbers.F(run.Grid.Step));
                    if(i>0)SolvedMesh.Pair(runs[i-1].Grid,run.Grid);
                    runs.Add(run);
                    // Validate the pair and its size before any RES queries.
                    if(i==0)continue;
                    var a=runs[i-1];
                    if(first==null)
                    {
                        first=a.Read();
                        choice.Add(new Priority(a.Grid),first);
                    }
                    var second=run.Read();
                    var folder=n==2?tmp:Path.Combine(tmp,"pair-"+i);
                    Directory.CreateDirectory(folder);
                    pairs.Add(Comparison.WritePair(folder,a,run,first,second));
                    choice.Add(new Priority(run.Grid),second);
                    first=second;
                    a.Grid=null;
                }
                if(n>2)Report(tmp,pairs,steps);
                choice.Save(tmp);
                foreach(var r in runs)r.Verify();
                Directory.Move(tmp,dir);
                return n+" meshes, "+first.Count+" values per mesh, "+(pairs[0].Length-1)+" groups."+Environment.NewLine+choice.Message(false);
            }
            finally{if(Directory.Exists(tmp))Directory.Delete(tmp,true);}
        }
    }
}
