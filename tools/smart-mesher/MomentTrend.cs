using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using ScadLira;

namespace SmartMesher
{
    // One plate section per FE. Compare principal magnitudes in the same units
    // even if the local axes change. A plate property identifies a study zone.
    internal static class MomentTrend
    {
        internal static double Principal(double x,double y,double t)
        {
            double a=.5*(x-y);
            return .5*Math.Abs(x+y)+Math.Sqrt(a*a+t*t);
        }
        sealed class Sample
        {
            public double Area,X,Y,Value;
            public int Id,Property,Type;
        }
        sealed class Group
        {
            public double Area,X,Y,Peak,Mean,P95,Step;
            public int Id,Count;
            public string Material;
            public Group(List<Sample> samples,string material,double h)
            {
                samples.Sort((u,v)=>u.Value.CompareTo(v.Value));
                Step=h;Count=samples.Count;Material=material;
                Area=samples.Sum(s=>s.Area);
                X=samples.Sum(s=>s.X*s.Area)/Area;Y=samples.Sum(s=>s.Y*s.Area)/Area;
                Mean=samples.Sum(s=>s.Value*s.Area)/Area;
                var worst=samples.Last();Peak=worst.Value;Id=worst.Id;
                double acc=0;
                foreach(var s in samples){acc+=s.Area;if(acc>=.95*Area){P95=s.Value;break;}}
            }
        }
        internal static IEnumerable<string[]> Records(string data,int section)
        {
            Match m=Regex.Match(data,@"\(\s*"+section+@"\s*/([^()]*)\)");
            Plan.Check(m.Success,"Missing solver section "+section);
            return m.Groups[1].Value.Split('/').Where(s=>s.Trim().Length>0)
                .Select(s=>s.Split((char[])null,StringSplitOptions.RemoveEmptyEntries));
        }
        static Dictionary<string,Group> Read(double step,string path,string moments)
        {
            string text=File.ReadAllText(path,Encoding.GetEncoding(1251));
            var nodes=Records(text,4).Select(row=>row.Select(Numbers.D).ToArray()).ToArray();
            var prop=Records(text,3).Where(r=>r[1]=="GEI").ToDictionary(r=>int.Parse(r[0]),r=>string.Join(" ",r.Skip(1)));
            var fe=new Dictionary<int,Sample>();int id=0;
            foreach(var r in Records(text,1))
            {
                id++;
                int type=int.Parse(r[0]);
                if(type==56)continue;
                Plan.Check((type==44 && r.Length==6)||(type==42 && r.Length==5),"Only horizontal plates and type 56 springs are supported.");
                var a=r.Skip(2).Select(v=>nodes[int.Parse(v)-1]).ToArray();
                if(type==44){var swap=a[2];a[2]=a[3];a[3]=swap;}
                Plan.Check(a.All(v=>v.Length==3 && v[2]==a[0][2]),"Horizontal plates only.");
                var cell=new Sample{Id=id,Property=int.Parse(r[1]),Type=type};
                for(int i=1;i<a.Length-1;i++)
                {
                    var b=a[i];var c=a[i+1];var o=a[0];
                    double area=((b[0]-o[0])*(c[1]-o[1])-(b[1]-o[1])*(c[0]-o[0]))*.5;
                    Plan.Check(area>0,"Invalid plate orientation.");
                    cell.X+=area*(b[0]+c[0]+o[0])/3;cell.Y+=area*(b[1]+c[1]+o[1])/3;cell.Area+=area;
                }
                cell.X/=cell.Area;cell.Y/=cell.Area;fe.Add(id,cell);
            }
            var cases=new Dictionary<int,HashSet<int>>();
            var groups=new Dictionary<string,List<Sample>>();
            Plan.Check(File.ReadLines(moments).First()=="case,element,type,section_count,Mx,My,Mxy","Unexpected plate result columns.");
            foreach(var line in File.ReadLines(moments).Skip(1))
            {
                var r=line.Split(',');
                Plan.Check(r.Length==7 && r[3]=="1","Expected one plate section.");
                int lc=int.Parse(r[0]),n=int.Parse(r[1]);
                if(!cases.ContainsKey(lc))cases.Add(lc,new HashSet<int>());
                Plan.Check(lc>0 && fe.ContainsKey(n) && fe[n].Type==int.Parse(r[2]) && cases[lc].Add(n),"Unmatched or repeated plate result.");
                Sample s=fe[n];string key=s.Property+","+lc;
                if(!groups.ContainsKey(key))groups.Add(key,new List<Sample>());
                groups[key].Add(new Sample{Property=s.Property,Area=s.Area,X=s.X,Y=s.Y,Id=n,
                    Value=Principal(Numbers.D(r[4]),Numbers.D(r[5]),Numbers.D(r[6]))});
            }
            Plan.Check(cases.Count>0 && cases.Values.All(c=>c.Count==fe.Count),"Incomplete plate result set.");
            return groups.ToDictionary(v=>v.Key,v=>new Group(v.Value,prop[v.Value[0].Property],step));
        }
        internal static double Change(double a,double b)
        {
            return a==0?(b==0?0:double.PositiveInfinity):100*Math.Abs(b-a)/a;
        }
        public static void Run(string manifest,string output,double limit,int property=0)
        {
            Plan.Check(limit>0 && limit<=100 && !File.Exists(output),"Choose a new file and a limit in (0,100].");
            string dir=Path.GetDirectoryName(Path.GetFullPath(manifest));
            var rows=new List<string>{"property,case,previous_step,step,elements,peak_fe,mean,p95,peak,mean_change_pct,p95_change_pct,peak_change_pct,last_pair,two_pairs"};
            Dictionary<string,Group> before=null;
            var prior=new Dictionary<string,bool>();int count=0;
            foreach(string line in File.ReadLines(manifest).Where(s=>s.Trim().Length>0))
            {
                string[] r=line.Split(';');
                Plan.Check(r.Length==3,"Use step;solver.txt;moments.csv per row.");
                double step=Numbers.D(r[0]);Plan.Check(step>0,"Invalid step.");
                var current=Read(step,Path.Combine(dir,r[1]),Path.Combine(dir,r[2]));
                if(property>0)
                {
                    current=current.Where(k=>k.Key.StartsWith(property+",",StringComparison.Ordinal)).ToDictionary(k=>k.Key,k=>k.Value);
                    Plan.Check(current.Count>0,"Unknown plate property.");
                }
                if(before!=null)
                {
                    Plan.Check(current.Count==before.Count && current.Keys.All(before.ContainsKey),"Inconsistent load cases or groups.");
                    foreach(var key in current.Keys.OrderBy(s=>s,StringComparer.Ordinal))
                    {
                        var a=before[key];var b=current[key];
                        Plan.Check(b.Step<a.Step && b.Count>a.Count && a.Material==b.Material && Math.Abs(a.Area-b.Area)<1e-4*a.Area
                            && Math.Abs(a.X-b.X)+Math.Abs(a.Y-b.Y)<.001,"Check mesh order, geometry and material.");
                        double[] delta={Change(a.Mean,b.Mean),Change(a.P95,b.P95),Change(a.Peak,b.Peak)};
                        bool ok=delta.Max()<=limit;
                        rows.Add(key+","+Numbers.F(a.Step)+","+Numbers.F(step)+","+b.Count+","+b.Id+","+
                            string.Join(",",new[]{b.Mean,b.P95,b.Peak}.Concat(delta).Select(v=>double.IsInfinity(v)?"undefined":Numbers.F(v)))+
                            ","+(ok?"within":"review")+","+(count<2?"pending":prior[key] && ok?"within":"review"));
                        prior[key]=ok;
                    }
                }
                before=current;count++;
            }
            Plan.Check(count>=3,"At least three decreasing steps are required.");
            using(var stream=new FileStream(output,FileMode.CreateNew,FileAccess.Write))
            using(var writer=new StreamWriter(stream,new UTF8Encoding(true)))foreach(var row in rows)writer.WriteLine(row);
        }
    }
}