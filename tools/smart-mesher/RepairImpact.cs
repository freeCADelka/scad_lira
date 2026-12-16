using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Linq;
using System.Collections.Generic;
using ScadLira;

namespace SmartMesher
{
    // A matched pair isolates node placement. Unlike a refinement study,
    // the second model must have exactly the same topology as the first.
    internal static class RepairImpact
    {
        public static double[] Steps(string text)
        {
            double h=Numbers.D(text.Trim());
            Plan.Check(h>=.005 && h<=100,"Maximum step must be between 0.005 and 100 m.");
            return new[]{h,h};
        }

        static HashSet<int> Locked(Grid grid)
        {
            var fixedIds=new HashSet<int>(Enumerable.Range(1,grid.Input.Original.Nodes.Count));
            foreach(var floor in grid.Floors)
            {
                foreach(var c in floor.Cells.Where(c=>c.Support))
                    fixedIds.UnionWith(grid.Result.Elements[c.Id-1].Nodes);
                foreach(var edge in EdgeRun.Scan(floor,true))
                {
                    int[] order=edge.Face=="-U"?new[]{0,2}:edge.Face=="+U"?new[]{1,3}:edge.Face=="-V"?new[]{0,1}:new[]{2,3};
                    foreach(var c in edge.Cells)
                    {
                        var nodes=grid.Result.Elements[c.Id-1].Nodes;
                        fixedIds.Add(nodes[order[0]]);fixedIds.Add(nodes[order[1]]);
                    }
                }
            }
            foreach(var e in grid.Result.Elements.Skip(grid.AllCells.Count()))fixedIds.UnionWith(e.Nodes);
            return fixedIds;
        }

        internal static int Check(Grid a,Grid b,TextWriter changes=null)
        {
            Plan.Check(a.Repair==null && b.Repair!=null && a.Step==b.Step && a.Refine==b.Refine &&
                a.LocalRevision==b.LocalRevision && a.Split==0 && b.Split==0,"Select the original mesh first and its repaired version at the same spacing second.");
            var left=a.Result;var right=b.Result;
            Plan.Check(left.Nodes.Count==right.Nodes.Count && left.Elements.Count==right.Elements.Count &&
                left.Elements.Zip(right.Elements,(x,y)=>x.Type==y.Type && x.Property==y.Property && x.Nodes.SequenceEqual(y.Nodes)).All(ok=>ok),
                "Repair changed the mesh topology.");
            Plan.Check(left.Loads.Count==right.Loads.Count && left.Loads.Zip(right.Loads,(x,y)=>x.Key==y.Key && x.Value==y.Value).All(ok=>ok)
                && left.Supports.Count==right.Supports.Count && left.Supports.All(s=>right.Supports.ContainsKey(s.Key) &&
                s.Value.SetEquals(right.Supports[s.Key])),"Repair changed the loads or restraints.");
            var locked=Locked(a);
            int moved=0;
            if(changes!=null)changes.WriteLine("node,x_before_m,y_before_m,z_m,x_after_m,y_after_m,shift_mm");
            for(int i=0;i<left.Nodes.Count;i++)
            {
                var p=left.Nodes[i];var q=right.Nodes[i];
                if(p.SequenceEqual(q))continue;
                Plan.Check(p[2]==q[2] && !locked.Contains(i+1),"Repair moved a protected node.");
                double dx=p[0]-q[0],dy=p[1]-q[1];
                moved++;
                if(changes!=null)changes.WriteLine((i+1)+","+string.Join(",",new[]{p[0],p[1],p[2],q[0],q[1],1000*Math.Sqrt(dx*dx+dy*dy)}.Select(Numbers.F)));
            }
            Plan.Check(moved==b.Floors.Sum(f=>f.Repair.Moved),"The recorded node movement count differs from the mesh.");
            return moved;
        }

        public static int Prepare(Grid before,Grid after,string folder)
        {
            int moved;
            using(var output=new StreamWriter(Path.Combine(folder,"node-changes.csv"),false,new UTF8Encoding(true)))
                moved=Check(before,after,output);
            var report=new StringBuilder("# Perimeter repair at fixed spacing\n\n");
            report.AppendLine("Spacing in m = "+Numbers.F(before.Step)+". Moved interior nodes = "+moved+".");
            report.AppendLine("Connectivity, restraints, load records and protected coordinates matched.");
            report.AppendLine("See [node changes](node-changes.csv) and [boundary checks](after/edge-repair.csv).");
            report.AppendLine("Review [original boundary warnings](before/edge-warnings.csv) and [remaining boundary warnings](after/edge-warnings.csv) by element ID.");
            if(moved==0)report.AppendLine(after.Repair.RolledBack?"Final verification restored the original mesh.":"No nodes moved. A second analysis is unnecessary.");
            report.AppendLine().AppendLine("| Mesh | Slab quads | Boundary flags | Worst boundary ratio | Worst contact ratio |");
            report.AppendLine("| --- | ---: | ---: | ---: | ---: |");
            foreach(var g in new[]{before,after})
            {
                string key=g==before?"before":"after";
                var cells=g.AllCells.Where(c=>c.Border).ToList();
                var contact=g.AllCells.Where(c=>c.Support).ToList();
                report.AppendLine("| ["+key+"]("+key+"/report.md) | "+g.AllCells.Count()+" | "+cells.Count(c=>c.Review)+" | "+
                    Numbers.F(cells.Max(c=>c.Ratio))+" | "+(contact.Count==0?"—":Numbers.F(contact.Max(c=>c.Ratio)))+" |");
            }
            report.AppendLine().AppendLine("This comparison isolates perimeter repair. It cannot establish convergence. Check the solver model and remaining geometry warnings.");
            File.WriteAllText(Path.Combine(folder,"repair.md"),report.ToString());
            return moved;
        }

        public static void Validate(Grid a,Grid b)
        {
            SolvedMesh.Match(a.Input.Original,b.Input.Original,"Original models");
            Plan.Check(Check(a,b)>0,"No nodes moved. A second analysis is unnecessary.");
            SolvedMesh.CheckSize(a);
        }

        // The text reader intentionally omits display and solver options
        // during conversion. Compare the solver-generated fields directly.
        internal static string Settings(string text,string protocol)
        {
            var build=Regex.Match(protocol,@"FESolver\.exe\s+(2024\.[\d.]+)");
            Plan.Check(build.Success,"The two solver runs use different settings or builds.");
            var fields=Regex.Matches(text,@"\(\s*0\s*/([^()]*)\)").Cast<Match>()
                .SelectMany(m=>m.Groups[1].Value.Split('/'))
                .Where(r=>Regex.IsMatch(r,@"^\s*(28|5[0-5])\s*;"))
                .Select(r=>Regex.Replace(r.Trim(),@"\s+"," ")).OrderBy(r=>r,StringComparer.Ordinal);
            return build.Groups[1].Value+"|"+string.Join("|",fields);
        }
        static string Settings(SolvedMesh mesh)
        {
            return Settings(File.ReadAllText(mesh.PathName,Reader.Ansi),File.ReadAllText(mesh.Protocol,Reader.Ansi));
        }
        public static string[] Read(string[] paths,string dest)
        {
            Plan.Check(paths.Length==4 && !string.Equals(Path.GetFileNameWithoutExtension(paths[1]),Path.GetFileNameWithoutExtension(paths[3]),
                StringComparison.OrdinalIgnoreCase),"Use separately named solutions.");
            string dir=Path.GetFullPath(dest).TrimEnd(Path.DirectorySeparatorChar);
            string parent=Path.GetDirectoryName(dir);
            Plan.Check(Directory.Exists(parent) && !Directory.Exists(dir) && !File.Exists(dir),"Choose a new comparison folder.");
            var a=SolvedMesh.Open(paths[0],paths[1]);var b=SolvedMesh.Open(paths[2],paths[3]);
            Plan.Check(SolvedMesh.Digest(Path.Combine(paths[0],"original.lira.txt"))==
                SolvedMesh.Digest(Path.Combine(paths[2],"original.lira.txt")),"Choose the same source model for both runs.");
            Validate(a.Grid,b.Grid);
            Plan.Check(Settings(a)==Settings(b),"The two solver runs use different settings or builds.");
            Plan.Check(a.InputHash!=b.InputHash,"The solver inputs are identical.");
            var first=a.Read();var second=b.Read();
            var tmp=Path.Combine(parent,".impact-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                var result=Comparison.WritePair(tmp,a,b,first,second,true);
                a.Verify();b.Verify();
                Directory.Move(tmp,dir);
                return result;
            }
            finally{if(Directory.Exists(tmp))Directory.Delete(tmp,true);}
        }
    }
}
