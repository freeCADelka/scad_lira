using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ScadLira;

namespace SmartMesher
{
    // One static result set. Regenerate the mesh before asking RES for any IDs.
    internal sealed class SolvedMesh
    {
        internal const string Success="\u0420\u0430\u0441\u0447\u0435\u0442 \u0443\u0441\u043f\u0435\u0448\u043d\u043e \u0437\u0430\u0432\u0435\u0440\u0448\u0435\u043d";
        public Grid Grid;
        public string Name,PathName,Protocol,InputHash;
        public string[] Warnings;
        string[] files;
        string stamp;

        public static string Digest(string path)
        {
            using(var sha=SHA256.Create())
            using(var stream=File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
        }
        public static void Record(Grid g,string dir)
        {
            if(g.Input.Recipe!=null)return;
            string source=Path.Combine(dir,"original.lira.txt");
            Writer.Save(g.Input.Original,Dialect.Lira,source);
            File.WriteAllLines(Path.Combine(dir,"refinement.txt"),new[]{
                g.Repair!=null?"Smart Mesher 0.9":g.LocalRevision==1?"Smart Mesher 0.7":g.LocalRevision==2?"Smart Mesher 0.7.1":"Smart Mesher 0.8",Numbers.F(g.Step),g.LocalMode?"local":g.Refine?"refine":"standard",
                Digest(source),Digest(Path.Combine(dir,"mesh.lira.txt"))});
        }
        internal static Grid Rebuild(string dir)
        {
            var settings=Path.Combine(dir,"refinement.txt");
            Plan.Check(File.Exists(settings) && new FileInfo(settings).Length<500,"Select a 0.4 to 0.9 TXT export folder containing refinement.txt.");
            var lines=File.ReadAllLines(settings);
            bool repair=lines.Length==5 && lines[0]=="Smart Mesher 0.9";
            Plan.Check(lines.Length==5 && (repair || lines[0]=="Smart Mesher 0.4" || lines[0]=="Smart Mesher 0.5" || lines[0]=="Smart Mesher 0.6" || lines[0]=="Smart Mesher 0.7" || lines[0]=="Smart Mesher 0.7.1" || lines[0]=="Smart Mesher 0.8") && new[]{"local","refine","standard"}.Contains(lines[2]),"Invalid refinement settings.");
            var initial=Path.Combine(dir,"original.lira.txt");var mesh=Path.Combine(dir,"mesh.lira.txt");
            Plan.Check(lines[3]==Digest(initial) && lines[4]==Digest(mesh),"Export file hash changed. Re-export from the original.");
            var input=Plan.Import(Reader.Read(initial,Dialect.Lira));
            Plan.Check(input.Original.Loads.Count!=0,"Comparison requires applied loads.");
            var g=Grid.Build(input,Numbers.D(lines[1]),lines[2]!="standard",lines[2]=="local",
                repair || lines[0]=="Smart Mesher 0.7.1" || lines[0]=="Smart Mesher 0.8",repair || lines[0]=="Smart Mesher 0.8",repair);
            Match(g.Result,Reader.Read(mesh,Dialect.Lira),"Rebuilt mesh");
            return g;
        }
        internal static void Match(Model a,Model b,string label)
        {
            var audit=Audit.Compare(a,b);
            Plan.Check(audit.State=="MATCH",label+" differs. "+string.Join(" ",audit.Issues.Take(2)));
        }
        string Fingerprint()
        {
            return string.Join("|",files.Select(f=>{
                var info=new FileInfo(f);
                Plan.Check(info.Exists && info.Length>0,"Missing result file "+info.Name+".");
                return info.Length+"@"+info.LastWriteTimeUtc.Ticks;
            }));
        }
        public void Verify()
        {
            Plan.Check(stamp==Fingerprint() && InputHash==Digest(PathName),"Solver data changed while reading. Finish the solve and retry.");
        }
        public static SolvedMesh Open(string dir,string data)
        {
            var run=new SolvedMesh{Grid=Rebuild(dir),PathName=Path.GetFullPath(data),Name=Path.GetFileNameWithoutExtension(data)};
            string root=LiraSession.Root;
            string expected=Path.Combine(root,"Data",run.Name+".txt");
            Plan.Check(string.Equals(expected,run.PathName,StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(run.Name,@"^[\p{L}\d_ -]{1,100}$"),
                "Select the original solver TXT from the default LIRA-SAPR 2024 Data folder. Use a simple unique model name.");
            string stem=Path.Combine(root,"Work",run.Name);
            run.Protocol=stem+"_01."+run.Name;
            run.files=new[]{run.PathName,run.Protocol,stem+"#00."+run.Name,stem+"#07."+run.Name,stem+"#08."+run.Name};
            run.stamp=run.Fingerprint();
            run.InputHash=Digest(data);
            string log=File.ReadAllText(run.Protocol,Reader.Ansi);
            // Russian success line and input path in the tested 2024 calculation protocol.
            Plan.Check(log.IndexOf(expected,StringComparison.OrdinalIgnoreCase)>=0 &&
                log.Contains(Success) &&
                log.Contains("FESolver.exe 2024.") &&
                run.files.Skip(1).All(f=>File.GetLastWriteTimeUtc(f)>=File.GetLastWriteTimeUtc(data)),
                "Missing, unsuccessful or stale LIRA-SAPR 2024 calculation protocol.");
            var check=Audit.Compare(run.Grid.Result,Reader.Read(data,Dialect.Lira));
            Plan.Check(check.State=="MATCH","Solver TXT mismatch for "+run.Name+". "+string.Join(" ",check.Issues.Take(3)));
            run.Warnings=check.Warnings.ToArray();
            return run;
        }
        public static void Pair(Grid a,Grid b)
        {
            Match(a.Input.Original,b.Input.Original,"Original models");
            Plan.Check(a.Refine==b.Refine && a.LocalRevision==b.LocalRevision && (a.Repair==null)==(b.Repair==null),"Use the same refinement mode for both runs.");
            Plan.Check(a.Step>b.Step && a.AllCells.Count()<b.AllCells.Count(),"Choose the coarse result first and a genuinely finer slab mesh second.");
            CheckSize(a);
        }
        internal static void CheckSize(Grid a)
        {
            var source=a.Input.Original;
            Plan.Check((long)(source.Nodes.Count*3+a.Members.Contacts.Count(c=>!c.IsWall)*6)*source.Cases.Count<=300000,
                "This preview compares up to 300,000 scalar values per run.");
        }

        // LIRA-SAPR 2024 x64 LiraResultsAccess, registered by the installed solver.
        static object OpenResults()
        {
            string library=Microsoft.Win32.Registry.GetValue(
                @"HKEY_CLASSES_ROOT\CLSID\{4f4546ae-ac54-48a2-9414-1b9ef6519a37}\InprocServer32","",null) as string;
            Plan.Check(!string.IsNullOrEmpty(library) && File.Exists(library) &&
                System.Diagnostics.FileVersionInfo.GetVersionInfo(library).FileMajorPart==2024,
                "The registered x64 LiraResAPI must be from the 2024 installation.");
            var type=Type.GetTypeFromCLSID(new Guid("4f4546ae-ac54-48a2-9414-1b9ef6519a37"));
            return Activator.CreateInstance(type);
        }
        static void ValidateSet(dynamic numbers,IEnumerable<int> expected,string label)
        {
            var set=new HashSet<int>(expected);
            int count=numbers.Count;
            Plan.Check(count==set.Count,"Incomplete RES selection for "+label+".");
            for(int i=0;i<count;i++)
            {
                int id=numbers.Item[i];
                Plan.Check(set.Remove(id),"Unexpected or duplicate RES "+label+" ID.");
            }
        }
        static void ValidateCases(dynamic cases,Model model)
        {
            int n=cases.Count;
            Plan.Check(n==model.Cases.Count,"Unexpected RES case count.");
            for(int i=0;i<n;i++)
            {
                int id=cases.Item[i].Number;
                Plan.Check(id==i+1,"Unexpected RES case ID.");
            }
        }
        public List<Sample> Read()
        {
            Verify();
            var m=Grid.Input.Original;
            var bars=Grid.Members.Contacts.Where(c=>!c.IsWall).OrderBy(c=>c.Parent).ToArray();
            var samples=new List<Sample>();
            // Request all cases together, using separate RES objects for each
            // response type. Verify the returned IDs before reading any value.
            dynamic nodeApi=OpenResults(),forceApi=OpenResults();
            dynamic request=nodeApi.CreateNewRequest(1);
            request.DocumentName=Name;
            var nodes=Enumerable.Range(1,m.Nodes.Count).ToArray();
            request.Nodes.AddFromString(string.Join(" ",nodes));
            request.LoadCases.AddFromString(string.Join(" ",m.Cases.Keys));
            dynamic displacements=nodeApi.LoadCaseDisplacements(request);
            ValidateCases(displacements.LoadCases,m);
            ValidateSet(displacements.NodeNumbers,nodes,"nodes");
            dynamic forces=null;
            if(bars.Length!=0)
            {
                var ids=bars.SelectMany(c=>new[]{c.First,c.Last}).Distinct().OrderBy(id=>id).ToArray();
                dynamic q=forceApi.CreateNewRequest(2);
                q.DocumentName=Name;
                q.Elements.AddFromString(string.Join(" ",ids));
                q.LoadCases.AddFromString(string.Join(" ",m.Cases.Keys));
                forces=forceApi.LoadCaseForces(q);
                ValidateCases(forces.LoadCases,m);
                ValidateSet(forces.ElementNumbers,ids,"members");
            }
            foreach(int lc in m.Cases.Keys)
            {
                for(int id=1;id<=m.Nodes.Count;id++)
                {
                    double[] values={displacements.GetNodeX(id,lc),displacements.GetNodeY(id,lc),displacements.GetNodeZ(id,lc)};
                    for(int i=0;i<3;i++)
                        samples.Add(new Sample(lc,"node",id,id,id,0,"D"+"XYZ"[i],"mm",values[i]*1000));
                }
                if(bars.Length==0)continue;
                foreach(var c in bars)
                    for(int end=0;end<2;end++)
                    {
                        int id=end==0?c.First:c.Last;
                        int node=m.Elements[c.Parent-1].Nodes[end];
                        int n=forces.GetSectionCount(id);
                        Plan.Check(n>=2 && Grid.Result.Elements[id-1].Nodes[end]==node,"Cannot locate a matching bar end.");
                        int section=end==0?1:n;
                        double normal=forces.GetBarN(id,section,lc),moment=forces.GetBarMy(id,section,lc),shear=forces.GetBarQz(id,section,lc);
                        samples.Add(new Sample(lc,c.Kind,c.Parent,node,id,section,"N","tf",normal));
                        samples.Add(new Sample(lc,c.Kind,c.Parent,node,id,section,"My","tf_m",moment));
                        samples.Add(new Sample(lc,c.Kind,c.Parent,node,id,section,"Qz","tf",shear));
                    }
            }
            Verify();
            return samples;
        }
    }

    internal sealed class Sample
    {
        public readonly int Case,Source,Node,Id,Section;
        public readonly string Kind,Component,Unit;
        public readonly double Value;
        public Sample(int lc,string kind,int source,int node,int id,int section,string component,string unit,double value)
        {
            Plan.Check(!double.IsNaN(value) && !double.IsInfinity(value) && (value==0 || Math.Abs(value)>=1e-35),
                "Missing, non-finite or subnormal RES value. Check the selection in LIRA.");
            Case=lc;Source=source;Node=node;Id=id;Section=section;Kind=kind;Component=component;Unit=unit;Value=value;
        }
        public string Key {get{return Case+","+Kind+","+Source+","+Node+","+Component+","+Unit;}}
    }

    internal static class Comparison
    {
        internal static string[] Compare(IList<Sample> a,IList<Sample> b,Model source,TextWriter output,bool impact=false)
        {
            Plan.Check(a.Count>0 && a.Count==b.Count,"Different result selection sizes.");
            output.WriteLine(impact?
                "case,kind,source_id,source_node,component,unit,x_m,y_m,z_m,before_id,before_section,after_id,after_section,before,after,after_minus_before,absolute_delta":
                "case,kind,source_id,source_node,component,unit,x_m,y_m,z_m,coarse_id,coarse_section,fine_id,fine_section,coarse,fine,fine_minus_coarse,absolute_delta");
            var keys=new HashSet<string>();
            for(int i=0;i<a.Count;i++)
            {
                var left=a[i];var right=b[i];
                Plan.Check(left.Key==right.Key && keys.Add(left.Key),"Missing, repeated or mismatched result location.");
                double delta=right.Value-left.Value;
                output.WriteLine(left.Key+","+string.Join(",",source.Nodes[left.Node-1].Select(Numbers.F))+","+
                    left.Id+","+left.Section+","+right.Id+","+right.Section+","+
                    string.Join(",",new[]{left.Value,right.Value,delta,Math.Abs(delta)}.Select(Numbers.F)));
            }
            var rows=new List<string>{impact?
                "case,kind,component,unit,count,max_abs_delta,before_peak_abs,delta_percent_of_before_peak,source_id,source_node,before_at_max_delta,after_at_max_delta":
                "case,kind,component,unit,count,max_abs_delta,fine_peak_abs,delta_percent_of_fine_peak,source_id,source_node,coarse_at_max_delta,fine_at_max_delta"};
            foreach(var group in Enumerable.Range(0,a.Count).GroupBy(i=>new{a[i].Case,a[i].Kind,a[i].Component,a[i].Unit}))
            {
                int k=group.OrderByDescending(i=>Math.Abs(a[i].Value-b[i].Value)).First();
                double peak=group.Max(i=>Math.Abs((impact?a:b)[i].Value)),delta=Math.Abs(a[k].Value-b[k].Value);
                var s=a[k];
                rows.Add(s.Case+","+s.Kind+","+s.Component+","+s.Unit+","+group.Count()+","+Numbers.F(delta)+","+Numbers.F(peak)+","+
                    (peak>1e-10?Numbers.F(100*delta/peak):"")+","+s.Source+","+s.Node+","+Numbers.F(s.Value)+","+Numbers.F(b[k].Value));
            }
            return rows.ToArray();
        }
        internal static string[] WritePair(string tmp,SolvedMesh a,SolvedMesh b,IList<Sample> first,IList<Sample> second,bool impact=false)
        {
            string[] summary;
            using(var w=new StreamWriter(Path.Combine(tmp,"samples.csv"),false,new UTF8Encoding(true)))
                summary=Compare(first,second,a.Grid.Input.Original,w,impact);
            File.WriteAllLines(Path.Combine(tmp,"summary.csv"),summary);
            var report=new StringBuilder(impact?"# Perimeter repair impact / LIRA-SAPR 2024\r\n\r\n":"# Mesh comparison / LIRA-SAPR 2024\r\n\r\n");
            foreach(var run in new[]{a,b})
            {
                report.AppendLine("## "+(impact?(run==a?"Before / ":"After / "):"")+run.Name).AppendLine(run.Grid.Summary()).AppendLine();
                report.AppendLine("Target spacing in m = "+Numbers.F(run.Grid.Step));
                report.AppendLine("Solver input SHA-256 = "+run.InputHash);
                report.AppendLine("Protocol SHA-256 = "+SolvedMesh.Digest(run.Protocol));
                foreach(string warning in run.Warnings)report.AppendLine("- "+warning);
                report.AppendLine();
            }
            string result=first.Count+" paired values in "+(summary.Length-1)+" groups.";
            report.AppendLine(result).AppendLine();
            report.AppendLine("Translations in mm use global axes. Member N and Qz are in tf and My is in tf m, in the original local axes. Match points by original member and end node.");
            report.AppendLine("The summary divides the largest absolute difference by the largest "+(impact?"pre-repair":"fine")+" magnitude within each case, member kind and component. Percentages are blank for peaks at or below 1e-10 in the reported unit.");
            if(impact)report.AppendLine("Both runs have the same topology and spacing. Only interior node coordinates changed. The solver build and exported header options matched. The signed difference is after minus before. This test does not measure convergence.");
            report.AppendLine().AppendLine("| Case | Kind | Component | Unit | Max absolute change | "+(impact?"Before peak":"Fine peak")+" | Change / peak (%) | Source ID | Node |");
            report.AppendLine("| --- | --- | --- | --- | ---: | ---: | ---: | ---: | ---: |");
            foreach(var line in summary.Skip(1))
            {
                var fields=line.Split(',');
                foreach(int k in new[]{5,6,7})
                    if(fields[k]!="")fields[k]=Numbers.D(fields[k]).ToString("G5",CultureInfo.InvariantCulture);
                report.AppendLine("| "+string.Join(" | ",new[]{0,1,2,3,5,6,7,8,9}.Select(k=>fields[k]))+" |");
            }
            report.AppendLine();
            report.AppendLine("Review the full samples.csv. "+(impact?"":"Two resolutions cannot prove convergence. ")+"Shell stresses, reactions and interior beam extrema are outside this comparison.");
            File.WriteAllText(Path.Combine(tmp,"comparison.md"),report.ToString());
            return summary;
        }
    }
}
