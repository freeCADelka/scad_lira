using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        static void SameDeck(Deck a,Deck b)
        {
            Plan.Check(a.Materials.SequenceEqual(b.Materials) && a.Fixed.SequenceEqual(b.Fixed) &&
                a.Points.Count==b.Points.Count && a.Plates.Count==b.Plates.Count &&
                a.Plates.Zip(b.Plates,(x,y)=>x.SequenceEqual(y)).All(x=>x) &&
                a.Springs.Keys.SequenceEqual(b.Springs.Keys) && a.Cases.Keys.SequenceEqual(b.Cases.Keys),
                "Solver deck differs from the exported model.");
            for(int i=0;i<a.Points.Count;i++)
            for(int j=0;j<3;j++)
                Plan.Check(Math.Abs(a.Points[i][j]-b.Points[i][j])<.0000052,"Solver point changed.");
            foreach(var pair in a.Springs)
                Plan.Check(Math.Abs(pair.Value-b.Springs[pair.Key])<=.00001*pair.Value,"Solver spring changed.");
            foreach(int lc in a.Cases.Keys)
            {
                double total=0,error=0;
                foreach(int i in a.Cases[lc].Keys.Union(b.Cases[lc].Keys))
                {
                    double x,y;
                    a.Cases[lc].TryGetValue(i,out x);b.Cases[lc].TryGetValue(i,out y);
                    double diff=Math.Abs(x-y);total+=Math.Abs(x);error+=diff;
                    Plan.Check(diff<=.0001+.00001*Math.Abs(x),"Solver nodal load changed.");
                }
                Plan.Check(error<=.0001+.0001*total,"Solver load case changed.");
            }
        }
        internal static double DeltaPct(double a,double b)
        {
            return a==b?0:100*(Math.Abs(a-b)/Math.Max(Math.Abs(a),Math.Abs(b)));
        }
        internal static string Stability(double[] h,double[] m,double tolerance)
        {
            if(h[1]>.95*h[0] || h[2]>.95*h[1])return "INSUFFICIENT_REFINEMENT";
            if(m.All(x=>x==0))return "NO_SIGNAL";
            if(DeltaPct(m[1],m[2])>tolerance)return "REVIEW";
            return DeltaPct(m[0],m[1])>tolerance?"LAST_STEP_ONLY":"STABLE";
        }
        public static string StudyCheck(string[] args){return CompareLevels(args,null);}
        static string CompareLevels(string[] args,SectionStudy sections)
        {
            Plan.Check(args.Length==4,"smart-mesher study-check ROOT TOLERANCE_PERCENT NEW.csv");
            double tol=Numbers.D(args[2]);
            Plan.Check(tol>0 && tol<100,"Use a percentage between 0 and 100.");
            Plan.Check(!File.Exists(args[3]) && !Directory.Exists(args[3]),"Choose a new comparison file.");
            string[] common=null;int[] selected=null,cases=null;
            var results=new Dictionary<int,RegionMoment[]>[3];
            var digest=new HashSet<string>();
            int previous=0;
            for(int slot=0;slot<3;slot++)
            {
                int level=slot+(sections==null?0:sections.First);
                string dir=Path.Combine(args[1],"L"+level);
                Func<string,string> path=name=>Path.Combine(dir,name);
                string[] info=File.ReadAllLines(path("study.txt"));
                Plan.Check(info.Length==11 && info[0]==level.ToString(),"Wrong study level.");
                if(slot==0)common=info.Skip(1).Take(7).ToArray();
                Plan.Check(common.SequenceEqual(info.Skip(1).Take(7)) &&
                    info[8]==SolvedMesh.Digest(path("mesh.lira.txt")) && info[9]==SolvedMesh.Digest(path("loaded.lira.txt")) &&
                    info[10]==SolvedMesh.Digest(path("source.mesh")),"Study source or export changed.");
                string solver=path("solver.txt"),moments=path("moments.csv");
                string hash=SolvedMesh.Digest(moments);
                Plan.Check(digest.Add(hash),"Repeated result table.");
                var plan=Plan.Load(path("source.mesh"),"plan");
                int prop=Numbers.I(info[1]);int[] ids;Grid g;
                Paving mesh=Previous(plan,path("mesh.lira.txt"),solver,prop,out ids,out g);
                Plan.Check(ids.Length>previous,"Expected more plate elements at each level.");
                previous=ids.Length;
                Plan.Check(mesh.Evaluate(g,0,0,false).Severity.Sum()==0,"Severe elements in the study mesh.");
                var deck=Deck.Read(solver);
                SameDeck(Deck.Read(path("loaded.lira.txt")),deck);
                // Require a complete plate export so that a larger level's
                // results cannot silently be truncated to the smaller mesh.
                var seen=new HashSet<long>();
                foreach(string line in File.ReadLines(moments).Skip(1))
                {
                    var fields=line.Split(',');
                    Plan.Check(fields.Length==7 && fields[2]=="44" && fields[3]=="1","Incomplete plate result.");
                    int load=Numbers.I(fields[0]),id=Numbers.I(fields[1]);
                    Plan.Check(deck.Cases.ContainsKey(load) && id>=1 && id<=deck.Plates.Count &&
                        seen.Add(((long)load<<32)+(uint)id),"Unexpected or repeated result ID.");
                }
                Plan.Check(seen.Count==(long)deck.Plates.Count*deck.Cases.Count,"Incomplete plate result.");
                if(slot==0){cases=deck.Cases.Keys.ToArray();selected=Bearings(info[3],mesh.strips.Count);}
                Plan.Check(deck.Cases.Keys.SequenceEqual(cases),"Different load cases across study levels.");
                if(sections!=null)
                {
                    sections.Collect(mesh,deck,ids,path("shears.csv"),level,digest);
                    Plan.Check(hash==SolvedMesh.Digest(moments),"Moment table changed during comparison.");
                    continue;
                }
                results[level]=new Dictionary<int,RegionMoment[]>();
                foreach(int lc in cases)
                {
                    var values=LoadMoments(moments,ids,lc);
                    Plan.Check(values.All(v=>!double.IsNaN(v) && !double.IsInfinity(v)),"Non-finite moment.");
                    results[level].Add(lc,mesh.Regions(ids,values));
                }
                Plan.Check(hash==SolvedMesh.Digest(moments),"Result table changed during comparison.");
            }
            if(sections!=null)return sections.Write(args[3],tol);
            var output=new List<string>{"bearing,case,quantity,area_m2,h0_m,h1_m,h2_m,L0,L1,L2,change01_pct,change12_pct,limit_pct,status"};
            int ok=0;
            foreach(int id in selected)
            foreach(int lc in cases)
            {
                var a=results.Select(r=>r[lc][id-1]).ToArray();
                Plan.Check(a.All(x=>x.Count>0 && Math.Abs(x.Area-a[0].Area)<=1e-8*Math.Max(a[0].Area,.0001)),
                    "Missing or inconsistent physical coverage.");
                double[] h=a.Select(x=>x.Step).ToArray();
                foreach(bool peak in new[]{false,true})
                {
                    var v=a.Select(x=>peak?x.Peak:x.Mean).ToArray();
                    string status=Stability(h,v,tol);
                    if(status=="STABLE")ok++;
                    output.Add(id+","+lc+","+(peak?"peak":"mean")+","+Numbers.F(a[0].Area)+","+
                        string.Join(",",h.Concat(v).Concat(new[]{DeltaPct(v[0],v[1]),DeltaPct(v[1],v[2]),tol}).Select(Numbers.F))+","+status);
                }
            }
            using(var file=new StreamWriter(new FileStream(args[3],FileMode.CreateNew,FileAccess.Write)))
                foreach(string row in output)file.WriteLine(row);
            return Ui.F("Stable on both steps: {0} of {1}. Review the remaining rows in the CSV.",ok,output.Count-1);
        }
    }
}
