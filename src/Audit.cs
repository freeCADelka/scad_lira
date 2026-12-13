using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;

namespace ScadLira
{
    internal sealed class CaseResult
    {
        public int Id, Before, After, Local, LocalAfter;
        public string Name;
        public double[] Source = new double[6], Target = new double[6];
        public bool Match=true;
    }

    internal sealed class Audit
    {
        public readonly List<CaseResult> Cases=new List<CaseResult>();
        public readonly List<string> Issues=new List<string>();
        public readonly List<string> Warnings=new List<string>();
        public int IssueCount;
        public string ReportPath;
        public int Nodes,Elements,Count;
        public bool Passed { get {return IssueCount==0;} }
        public string State { get {return !Passed?"MISMATCH":Count==0?"NO LOADS":"MATCH";} }

        void Check(bool ok,string detail)
        {
            if (ok) return;
            IssueCount++;
            if (Issues.Count<200) Issues.Add(detail);
        }

        static bool Equal(double[] a,double[] b)
        {
            return a.Length==b.Length && a.Zip(b,Numbers.Near).All(x=>x);
        }
        static bool Optional(double? a,double? b)
        {
            return a.HasValue==b.HasValue && (!a.HasValue || Numbers.Near(a.Value,b.Value));
        }
        static bool Equal(PropertySet a,PropertySet b)
        {
            return a.Type==b.Type && Equal(a.Values,b.Values) && Optional(a.Nu,b.Nu) && Optional(a.Density,b.Density);
        }

        // Signs in the report follow the solver input fields. Include moment arms about (0,0,0).
        static void Integrate(Model m,IEnumerable<Load> loads,double[] totals)
        {
            foreach (var f in loads)
            {
                if (f.Kind==6) continue;
                if (f.Dir>3) {totals[f.Dir-1]+=f.Value;continue;}
                double[] p;
                double amount=f.Value;
                if (f.Kind==0) p=m.Nodes[f.Target-1];
                else
                {
                    var q=Geometry.Measure(m,m.Elements[f.Target-1]);
                    amount*=q[0]; p=new[] {q[1],q[2],q[3]};
                }
                totals[f.Dir-1]+=amount;
                var force=new double[3]; force[f.Dir-1]=amount;
                var moment=Geometry.Cross(p,force);
                for (int j=0;j<3;j++) totals[j+3]+=moment[j];
            }
        }

        static Dictionary<string,double[]> Group(IEnumerable<Load> loads)
        {
            return loads.GroupBy(l=>l.Key).ToDictionary(g=>g.Key,g=>g.Select(f=>f.Value).OrderBy(n=>n).ToArray());
        }
        public static Audit Compare(Model a,Model b)
        {
            var result=new Audit {Nodes=a.Nodes.Count,Elements=a.Elements.Count,Count=a.Loads.Count};
            result.Warnings.AddRange(a.Notes.Concat(b.Notes).Distinct());
            if (a.Title!=b.Title) result.Warnings.Add("The target application changed the project title.");
            result.Check(a.Scheme==b.Scheme,"Different analysis scheme.");
            result.Check(a.Nodes.Count==b.Nodes.Count,"Node counts differ.");
            result.Check(a.Elements.Count==b.Elements.Count,"Element counts differ.");
            for (int i=0;i<Math.Min(a.Nodes.Count,b.Nodes.Count);i++)
                result.Check(Equal(a.Nodes[i],b.Nodes[i]),"Coordinates differ at node "+(i+1));
            for (int i=0;i<Math.Min(a.Elements.Count,b.Elements.Count);i++)
                result.Check(a.Elements[i].Key==b.Elements[i].Key,"Connectivity, type or stiffness reference differs at element "+(i+1));
            foreach (int i in a.Properties.Keys.Union(b.Properties.Keys))
                result.Check(a.Properties.ContainsKey(i) && b.Properties.ContainsKey(i) && Equal(a.Properties[i],b.Properties[i]),
                    "Stiffness differs at property "+i);
            foreach (int i in a.Supports.Keys.Union(b.Supports.Keys))
                result.Check(a.Supports.ContainsKey(i) && b.Supports.ContainsKey(i) && a.Supports[i].SetEquals(b.Supports[i]),
                    "Restraints differ at node "+i);
            var left=a.Loads.ToLookup(x=>x.Case);var right=b.Loads.ToLookup(x=>x.Case);
            foreach (int i in a.Cases.Keys.Union(b.Cases.Keys).OrderBy(v=>v))
            {
                int before=result.IssueCount;
                string an,bn;
                a.Cases.TryGetValue(i,out an); b.Cases.TryGetValue(i,out bn);
                var r=new CaseResult { Id=i,Name=an??bn,Before=left[i].Count(),After=right[i].Count(),
                    Local=left[i].Count(x=>x.Kind==6),LocalAfter=right[i].Count(x=>x.Kind==6) };
                result.Check(an==bn,"Missing or renamed case "+i+" ["+(an??"missing")+" / "+(bn??"missing")+"]");
                var la=Group(left[i]);var lb=Group(right[i]);
                foreach (string key in la.Keys.Union(lb.Keys))
                {
                    double[] x,y;la.TryGetValue(key,out x);lb.TryGetValue(key,out y);
                    if (x==null || y==null || !Equal(x,y))
                        result.Check(false,"Load case/type/axis/target "+key+" ["+Describe(x)+" -> "+Describe(y)+"]");
                }
                Integrate(a,left[i],r.Source);Integrate(b,right[i],r.Target);
                result.Check(Equal(r.Source,r.Target),"Global force or moment imbalance in case "+i);
                r.Match=before==result.IssueCount;result.Cases.Add(r);
            }
            return result;
        }

        static string Describe(double[] values)
        {
            return values==null ? "missing" : Numbers.Words(values.Take(5))+(values.Length>5 ? " ...":"");
        }

        static string Csv(string s)
        {
            // Keep untrusted case labels inert when opened in spreadsheet software.
            if (s.Length>0 && "=+-@\t\r\n".IndexOf(s[0])>=0) s="'"+s;
            return "\""+s.Replace("\"","\"\"")+"\"";
        }
        public void Write(string path)
        {
            using (var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using (var w=new StreamWriter(stream,new UTF8Encoding(true)))
            {
                w.WriteLine("section,status,case_id,name,side,applications,local_excluded,Fx_tf,Fy_tf,Fz_tf,Mx_tf_m,My_tf_m,Mz_tf_m,details");
                w.WriteLine("overall,"+State+",,,,,,,,,,,,"+Csv(Nodes+" nodes, "+Elements+" elements, "+IssueCount+" mismatches"));
                foreach (var r in Cases)
                {
                    string prefix="case,"+(!r.Match?"MISMATCH":r.Before==0?"EMPTY":"MATCH")+","+r.Id+","+Csv(r.Name)+",";
                    w.WriteLine(prefix+"source,"+r.Before+","+r.Local+","+string.Join(",",r.Source.Select(Numbers.F))+",");
                    w.WriteLine(prefix+"target,"+r.After+","+r.LocalAfter+","+string.Join(",",r.Target.Select(Numbers.F))+",");
                    w.WriteLine(prefix+"delta,,,"+string.Join(",",r.Target.Zip(r.Source,(t,s)=>Numbers.F(t-s)))+",");
                }
                foreach (var s in Issues) w.WriteLine("issue,MISMATCH,,,,,,,,,,,,"+Csv(s));
                foreach (var s in Warnings) w.WriteLine("note,REVIEW,,,,,,,,,,,,"+Csv(s));
            }
            ReportPath=path;
        }
    }

    internal static class Exchange
    {
        public static Dialect Opposite(Dialect from) { return from==Dialect.Scad ? Dialect.Lira : Dialect.Scad; }
        static void NewPath(string path)
        {
            Numbers.Require(!File.Exists(path) && !Directory.Exists(path),"Choose a new file. Already exists: "+path);
        }
        public static Audit Run(bool compare, Dialect source, string input, string other, string report)
        {
            input=Path.GetFullPath(input);other=Path.GetFullPath(other);report=Path.GetFullPath(report);
            Numbers.Require(Path.GetExtension(other).Equals(".txt",StringComparison.OrdinalIgnoreCase),"The target must be a TXT archive.");
            Numbers.Require(Path.GetExtension(report).Equals(".csv",StringComparison.OrdinalIgnoreCase),"The report must be a CSV file.");
            Numbers.Require(!string.Equals(input,other,StringComparison.OrdinalIgnoreCase),"Choose two distinct model files.");
            NewPath(report);
            if (!compare) NewPath(other);
            var m=Reader.Read(input,source);
            var target=Opposite(source);
            var temp=Path.Combine(Path.GetDirectoryName(other),Guid.NewGuid().ToString("N")+".txt");
            var log=Path.Combine(Path.GetDirectoryName(report),Guid.NewGuid().ToString("N")+".csv");
            try
            {
                if (!compare) Writer.Save(m,target,temp);
                var audit=Audit.Compare(m,Reader.Read(compare?other:temp,target));
                audit.Write(log);
                File.Move(log,report);audit.ReportPath=report;
                if (!compare && audit.Passed) File.Move(temp,other);
                return audit;
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
                if (File.Exists(log)) File.Delete(log);
            }
        }
    }
}
