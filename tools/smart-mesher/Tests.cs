using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using ScadLira;

namespace SmartMesher
{
    internal static class Tests
    {
        const string Base="plate 3000000 0.2 0.3\nslab 0 0 4 3\n";
        static int count;
        static void Test(bool ok,string name)
        {
            if(!ok)throw new Exception("Failed: "+name);
            Console.WriteLine("OK  "+name);count++;
        }
        static void Reject(Action action,string expected)
        {
            try{action();}
            catch(InvalidDataException ex){Test(ex.Message.Contains(expected),"Refuse "+expected);return;}
            throw new Exception("Expected rejection: "+expected);
        }
        static void Bad(string extra,string reason)
        {
            Reject(()=>Grid.Build(Plan.Parse(Base+extra),.6),reason);
        }
        static bool Near(double a,double b){return Math.Abs(a-b)<1e-8;}
        static Model Plate()
        {
            return Reader.Read(@"..\..\examples\plate.scad.txt",Dialect.Scad);
        }
        static bool Incidence(Grid g,int holes=1)
        {
            var edges=new Dictionary<long,int>();
            foreach(var e in g.Result.Elements.Where(el=>el.Type==44))
            {
                var idx=new[]{0,1,3,2,0};
                for(int k=0;k<4;k++)
                {
                    int a=e.Nodes[idx[k]],b=e.Nodes[idx[k+1]];
                    long key=((long)Math.Min(a,b)<<32)+Math.Max(a,b);
                    int n;edges.TryGetValue(key,out n);edges[key]=n+1;
                }
            }
            return edges.Values.All(v=>v==1 || v==2) && g.Result.Nodes.Count-edges.Count+g.Cells.Count==1-holes;
        }
        static Model Junction() {return Reader.Read("junction.lira.txt",Dialect.Lira);}
        static bool Touches(Model model,Element e,int n)
        {
            return e.Nodes.Count(id=>model.Nodes[id-1][2]==0)==n;
        }
        static Grid PreviewChecks(string root)
        {
            var g=Grid.Build(Plan.Load("faceted.mesh","plan"),.6);
            Test(Near(g.Area,210.6) && Near(g.Rim,72.29749758),"Faceted polygon area and boundary including cutout");
            Test(g.Cells.Count==1416 && Incidence(g),"Conforming non-rectangular grid");
            Test(g.Cells.Where(c=>c.Support).All(c=>Near(c.MinAngle,90)),"Straight rows on support guides");
            Test(g.Cells.Any(c=>c.MinAngle<80) && g.Cells.All(c=>c.Scaled>.98),"Oblique lip and positive normalized corner determinants");
            Test(g.Cells.All(c=>c.Contains((c.Shape.L+c.Shape.R)/2,(c.BL+c.BR+c.TR+c.TL)/4)),"Mapped cell hit test");
            Test(g.Result.Nodes.Any(n=>Near(n[0],12)&&Near(n[1],13.2)),"Locked boundary vertex");
            Test(g.Cells.All(c=>Near(c.Area,Geometry.Measure(g.Result,g.Result.Elements[c.Id-1])[0])),"Per-cell area from exported corners");
            var fine=Grid.Build(g.Input,.35);
            Test(fine.Cells.Count>g.Cells.Count && Near(fine.Area,g.Area) && Near(fine.Rim,g.Rim),"Boundary preserved across refinement");
            var asymmetric=Grid.Build(Plan.Parse("plate 3000000 .2 .3\nframe 0 0 2 17\noutline 0 0 8 0 8 5 5 5.4 0 5"),.5);
            Test(Near(asymmetric.Area,41.6),"Different upper and lower chain lengths");
            const string prop="plate 3000000 .2 .3\n";
            Reject(()=>Plan.Parse(prop+"outline 0 0 4 0 5 3 0 3"),"vertical end");
            Reject(()=>Plan.Parse(prop+"outline 0 0 4 0 4 2 0 6"),"slope exceeds");
            Reject(()=>Plan.Parse(prop+"outline 0 0 4 0 4 4 0 3\ncolumn 2 3 .6 .6"),"interior band");
            Reject(()=>Plan.Parse(Base+"outline 0 0 4 0 4 3 0 3"),"either outline");
            var s=Grid.Build(Plan.Import(Junction()),.5);
            var structure=s.Input.Members;
            Test(structure.Columns==3 && structure.Walls==2,"Automatic column and wall contacts");
            Test(s.Cells.Count==216 && s.Result.Elements.Count==303 && s.Result.Nodes.Count==341,"Junction mesh dimensions");
            var walls=s.Result.Elements.Where(e=>e.Property==2).ToArray();
            Test(walls.Length==84 && Near(walls.Sum(e=>Geometry.Measure(s.Result,e)[0]),12),"Wall panel area");
            var interfacePanels=walls.Where(e=>Touches(s.Result,e,2)).ToArray();
            Test(interfacePanels.Length==12 && interfacePanels.All(e=>s.Result.Elements.Any(q=>q.Property==1 && q.Nodes.Intersect(e.Nodes).Count()==2)),"Wall and slab share edge IDs");
            Test(s.Result.Elements.Where(e=>e.Type==10).All(e=>s.Cells.Any(c=>s.Result.Elements[c.Id-1].Nodes.Intersect(e.Nodes).Any())),"Bar to slab shared IDs");
            Test(s.Result.Supports.Count==6 && s.Result.Loads.Count==303 && s.Balance.Count==6,"Original restraints and balanced case totals");
            Test(s.Result.Loads.Count(l=>l.Case==2 && s.Result.Elements[l.Target-1].Type==10)==1,"Column load applied once");
            var folder=Path.Combine(root,"junction");
            var other=Grid.Build(s.Input,.6);
            Test(other.Members.Contacts[0].First!=s.Members.Contacts[0].First && s.Members.Contacts[0].First==220,"Refinements retain independent contact numbering");
            Output.Export(s,folder);
            Test(new FileInfo(Path.Combine(folder,"assembly.png")).Length>5000,"Projected view of real members");
            Test(File.ReadAllLines(Path.Combine(folder,"contacts.csv")).Length==6,"One audit row per real contact");
            Test(Audit.Compare(Reader.Read(Path.Combine(folder,"mesh.scad.txt"),Dialect.Scad),Reader.Read(Path.Combine(folder,"mesh.lira.txt"),Dialect.Lira)).State=="MATCH","Mixed scheme readback");
            var upper=Junction();
            foreach(var n in upper.Nodes)n[2]=-n[2];
            upper.Elements[4].Nodes=new[]{4,11,1,10};
            Test(Grid.Build(Plan.Import(upper),.5).Result.Elements.Count==303,"Walls above slab with reversed local axes");
            var broken=Junction();broken.Nodes[12][0]+=.01;
            Reject(()=>Plan.Import(broken),"inclined");
            broken=Junction();broken.Elements.Add(broken.Elements[4]);
            Reject(()=>Plan.Import(broken),"Duplicate wall");
            broken=Junction();broken.Elements.Add(broken.Elements[6]);
            Reject(()=>Plan.Import(broken),"Duplicate vertical bar");
            broken=Junction();broken.Elements.Add(new Element{Type=10,Property=3,Nodes=new[]{10,1}});
            Reject(()=>Plan.Import(broken),"coincides with a wall");
            broken=Junction();broken.Nodes.Add(new[]{0.0,0.0,0.0});
            Reject(()=>Plan.Import(broken),"Coincident source");
            return g;
        }
        static Model Levels(){return Reader.Read("levels.lira.txt",Dialect.Lira);}
        static void MultiLevelChecks(string root)
        {
            var m=Levels();
            var p=Plan.Import(m);
            var g=Grid.Build(p,.6);
            var result=g.Result;
            var cells=g.AllCells.ToArray();
            Test(g.Floors.Select(f=>f.Input.Z).SequenceEqual(new[]{0,3.2,6.4}),"Ordered floor elevations");
            Test(g.Refine && g.Floors.All(f=>f.Refine && f.Us.SequenceEqual(g.Us) && f.Vs.SequenceEqual(g.Vs)),"One enhanced grid shared across levels");
            Test(cells.Length==891 && result.Nodes.Count==1803 && result.Elements.Count==1692,"Three-level benchmark dimensions");
            Test(g.Floors.Select(f=>Math.Round(f.Area,5)).SequenceEqual(new[]{24.0,24,18}) && g.Floors.All(f=>Near(f.Rim,20)),"Setback and floor-by-floor geometry");
            Test(g.Floors.All(f=>f.Cells.All(c=>result.Elements[c.Id-1].Nodes.All(n=>result.Nodes[n-1][2]==f.Input.Z))),"Unique floor element IDs and correct Z");
            Test(result.Nodes.Take(m.Nodes.Count).Zip(m.Nodes,(n,k)=>n.SequenceEqual(k)).All(v=>v),"Keep every source ID and coordinate");
            Test(result.Nodes.Select(n=>Tuple.Create(n[0],n[1],n[2])).Distinct().Count()==result.Nodes.Count,"No coincident XYZ joints");
            Test(result.Elements.SelectMany(e=>e.Nodes).Distinct().Count()==result.Nodes.Count,"Every refined node is used");
            Test(g.Members.Columns==9 && g.Members.Walls==6 && g.Members.Contacts.Count(c=>c.Both)==10,"Members counted once between floors");
            Test(cells.Where(c=>c.Support || c.Border).All(c=>Near(c.MinAngle,90) && c.Ratio<=1.50001),"Right angles and limited side ratios at contacts and edges");
            Test(result.Elements.Count(e=>e.Property==2)==792 && Near(result.Elements.Where(e=>e.Property==2).Sum(e=>Geometry.Measure(result,e)[0]),37.6),"Wall area over three tiers");
            var edges=new HashSet<Tuple<int,int>>();
            foreach(var cell in cells)
            {
                var ids=result.Elements[cell.Id-1].Nodes;
                var order=new[]{0,1,3,2,0};
                for(int k=0;k<4;k++)
                {
                    int i=ids[order[k]],j=ids[order[k+1]];
                    edges.Add(Tuple.Create(Math.Min(i,j),Math.Max(i,j)));
                }
            }
            int shared=0;
            foreach(var wall in result.Elements.Where(e=>e.Property==2))
                foreach(var side in wall.Nodes.GroupBy(id=>result.Nodes[id-1][2]))
                    if(p.Floors.Any(f=>f.Z==side.Key))
                    {
                        if(!edges.Contains(Tuple.Create(side.Min(),side.Max())))throw new Exception("Unmatched slab and wall edge.");
                        shared++;
                    }
            Test(shared==90,"All 90 lower and upper wall edges conform to slabs");
            Test(g.LevelBalance.Count==16 && g.Balance.Count==8 && result.Loads.Count==1690,"Four load cases in eight elevation bands");
            Test(result.Loads.Count(l=>l.Case==4)==243 && result.Loads.Where(l=>l.Case==4).All(l=>result.Elements[l.Target-1].Nodes.All(k=>result.Nodes[k-1][2]==6.4)),"Roof pressure stays on roof children");
            Test(result.Loads.Where(l=>l.Kind==0).Select(l=>l.Key).SequenceEqual(m.Loads.Where(l=>l.Kind==0).Select(l=>l.Key)),"Point actions on original node IDs");
            var fine=Grid.Build(p,.4);
            Test(fine.AllCells.Count()>cells.Length && g.Members.Contacts[0].First==901,"Independent numbering after a second run");
            Test(fine.Floors.Zip(g.Floors,(a,b)=>Near(a.Area,b.Area)&&Near(a.Rim,b.Rim)).All(t=>t),"Area and boundary under a finer resolution");
            Test(fine.LevelBalance.Where((l,k)=>k%2==0).SequenceEqual(g.LevelBalance.Where((l,k)=>k%2==0)),"Same source load totals for both resolutions");
            var path=Path.Combine(root,"tower");
            Output.Export(g,path);
            Test(File.ReadAllLines(Path.Combine(path,"levels.csv")).Length==4 && File.ReadAllLines(Path.Combine(path,"level-balance.csv")).Length==17,"Per-floor reports");
            Test(Directory.GetFiles(path,"level-*.png").Length==3 && File.ReadAllLines(Path.Combine(path,"quality.csv")).Length==892,"One PNG per floor and one row per slab cell");
            Test(Audit.Compare(Reader.Read(Path.Combine(path,"mesh.scad.txt"),Dialect.Scad),Reader.Read(Path.Combine(path,"mesh.lira.txt"),Dialect.Lira)).State=="MATCH","Three-level text archive round trip");
            var broken=Levels();
            broken.Elements[15].Nodes=new[]{5,29};
            Reject(()=>Plan.Import(broken),"skips a slab level");
            broken=Levels();broken.Elements[23].Nodes=new[]{20,30};
            Reject(()=>Plan.Import(broken),"inclined");
            broken=Levels();broken.Elements.Add(broken.Elements[13]);
            Reject(()=>Plan.Import(broken),"Duplicate wall");
            broken=Levels();broken.Elements.Add(broken.Elements[15]);
            Reject(()=>Plan.Import(broken),"Duplicate vertical bar");
            broken=Levels();broken.Elements[21].Nodes=new[]{16,22,25,31};
            Reject(()=>Plan.Import(broken),"entire source edge");
            broken=Levels();broken.Elements.RemoveRange(21,5);
            Reject(()=>Plan.Import(broken),"Disconnected levels");
            var reversed=Levels();reversed.Elements[13].Nodes=new[]{19,4,16,1};
            var flip=Grid.Build(Plan.Import(reversed),.6);
            var wall0=flip.Result.Elements[flip.Members.Children[14][0]-1];
            var xyz=wall0.Nodes.Select(id=>flip.Result.Nodes[id-1]).ToArray();
            Test(xyz[0][2]>xyz[1][2] && xyz[0][1]>xyz[2][1],"Swapped and reversed local axes between two slabs");
            Reject(()=>Grid.Build(p,.005),"120,000");
        }

        static void PolygonChecks()
        {
            var p=Plan.Load("setback.mesh","plan");
            var g=Grid.Build(p,.6,true);
            Test(Near(g.Area,192.6) && Near(g.Rim,78.059850745345) && Incidence(g),"Recessed polygon with opening and inclined run");
            Test(g.Cells.Where(c=>c.Support).All(c=>Near(c.MinAngle,90)) && g.Cells.All(c=>!c.Review),"Protected straight rows with a sloping boundary");
            Test(g.Cells.All(c=>Near(c.Area,Geometry.Measure(g.Result,g.Result.Elements[c.Id-1])[0])),"Area of every rotated mapped quad");
            Test(g.Cells.All(c=>c.Shape.L>=12 || c.Shape.R<=6 || c.Shape.B>=3),"Entrance remains clear");
            Test(g.Cells.Where(c=>c.Support).All(c=>c.Right<=.30000001 && c.Bottom<=.30000001),"Extra support spacing is at most half the target");
            Test(g.Cells.Count>Grid.Build(p,.6).Cells.Count,"Optional refinement changes resolution");
            const string prop="plate 3000000 .2 .3\npolygon ";
            var wing=Grid.Build(Plan.Parse(prop+"0 0 0 8 8 8 8 6 3 6 3 2 8 2 8 0"),.5);
            Test(Near(wing.Area,44) && Near(wing.Rim,42),"Clockwise C plan with two spans at the same U");
            var flip=Grid.Build(Plan.Parse(prop+"8 2 8 0 0 0 0 8 8 8 8 6 3 6 3 2"),.5);
            Test(flip.Cells.Count==wing.Cells.Count && Near(flip.Area,wing.Area),"Starting vertex invariance");
            Reject(()=>Plan.Parse(prop+"0 0 5 0 5 5 0 5 0 0"),"Duplicate polygon");
            Reject(()=>Plan.Parse(prop+"0 0 6 0 6 4 2 4 2 -1 4 -1 4 5 0 5"),"self-intersection");
            Reject(()=>Plan.Parse(prop+"0 0 5 0 5 4 0 5\nwall 1 4.2 2 4.2"),"inclined polygon band");
            Reject(()=>Plan.Parse(prop+"0 0 5 0 5 6 0 1"),"30 degrees");
            Reject(()=>Plan.Parse(prop+"0 0 5 0 5 4 0 4\nopening 0 2 1 3"),"internal");
            Reject(()=>Plan.Parse(Base+"polygon 0 0 5 0 5 5 0 5"),"polygon alone");
        }

        static Model Beams(){return Reader.Read("beams.lira.txt",Dialect.Lira);}
        static void BeamChecks(string root)
        {
            var m=Beams();
            var g=Grid.Build(Plan.Import(m),.6);
            var fine=Grid.Build(g.Input,.4);
            var result=g.Result;
            var bars=g.Members.Contacts.Where(c=>c.Beam).ToArray();
            Test(g.Members.Beams==6 && g.Members.Columns==9 && g.Members.Walls==6,"Separate beams, vertical members and walls");
            Test(g.AllCells.Count()==1287 && result.Nodes.Count==2223 && result.Elements.Count==2166,"Three levels and six beams at 0.60 m");
            Test(fine.AllCells.Count()==2574 && fine.Result.Nodes.Count==4440 && fine.Result.Elements.Count==4355,"Finer mesh at 0.40 m");
            Test(result.Loads.Count==2164 && fine.Result.Loads.Count==4353,"All four refined load cases");
            var segments=result.Elements.Where(e=>e.Property==4).ToArray();
            Test(segments.Length==78 && Near(segments.Sum(e=>Geometry.Measure(result,e)[0]),18),"Preserved beam lengths");
            Test(segments.All(e=>g.AllCells.Any(c=>result.Elements[c.Id-1].Nodes.Intersect(e.Nodes).Count()==2)),"Beam segments share slab node IDs");
            Test(bars.All(c=>result.Elements[c.First-1].Nodes[0]==c.Start && result.Elements[c.Last-1].Nodes[1]==c.End),"Retain original beam directions");
            Test(bars.All(c=>g.Members.Children[c.Parent].All(id=>result.Loads.Count(l=>l.Kind==16 && l.Target==id && Near(l.Value,.12))==1)),"Uniform beam actions applied once");
            Test(g.AllCells.All(c=>!c.Review && Near(c.MinAngle,90)),"Beam model support and perimeter angles");
            var coarseDir=Path.Combine(root,"beam-source");
            Output.Export(g,coarseDir);
            Test(File.Exists(Path.Combine(coarseDir,"refinement.txt")) && SolvedMesh.Rebuild(coarseDir).Result.Nodes.Count==2223,"Validate comparison input and regenerate mesh");
            SolvedMesh.Pair(g,fine);
            Reject(()=>SolvedMesh.Pair(fine,g),"coarse result first");
            Reject(()=>SolvedMesh.Pair(g,Grid.Build(Plan.Import(Levels()),.4)),"Original models");
            File.AppendAllText(Path.Combine(coarseDir,"mesh.lira.txt")," ");
            Reject(()=>SolvedMesh.Rebuild(coarseDir),"hash changed");
            var stack=Plan.Import(result);
            Test(stack.Members.Stacked,"Detect multiple wall rows");
            var same=Grid.Build(stack,.6);
            Test(same.Split==1 && same.Result.Nodes.Count==result.Nodes.Count && same.Result.Elements.Count==result.Elements.Count,"Identity subdivision of a refined stack");
            var nested=Grid.Build(Plan.Load(Path.Combine(coarseDir,"mesh.scad.txt"),"scad"),.20);
            Test(nested.Split==2 && nested.AllCells.Count()==5148 && nested.Result.Nodes.Count==8600,"Nested re-refinement from SCAD");
            Test(nested.Result.Nodes.Take(result.Nodes.Count).Zip(result.Nodes,(a,b)=>a.SequenceEqual(b)).All(t=>t),"Nested refinement retains all source nodes");
            Test(nested.Result.Nodes.Select(n=>Tuple.Create(n[0],n[1],n[2])).Distinct().Count()==nested.Result.Nodes.Count,"No duplicate joints after nested refinement");
            Test(nested.Result.Elements.Count(e=>e.Property==2)==3168 && nested.Result.Elements.Count(e=>e.Property==4)==156,"Each prior wall quad becomes four, each beam two");
            Test(nested.Floors.All(f=>Near(f.Rim,20)) && Near(nested.Floors.Sum(f=>f.Area),66),"Nested area and perimeter");
            Test(nested.Result.Elements.SelectMany(e=>e.Nodes).Distinct().Count()==nested.Result.Nodes.Count,"All wall nodes connected");
            Reject(()=>Grid.Build(stack,.4,true,true),"uniform nested");
            var broken=Beams();
            broken.Elements[26].Nodes=new[]{4,6};
            Reject(()=>Plan.Import(broken),"single shared");
            broken=Beams();broken.Elements.Add(new Element{Type=10,Property=4,Nodes=new[]{5,4}});
            Reject(()=>Plan.Import(broken),"Duplicate beam");
            var gap=Reader.Read(Path.Combine(coarseDir,"mesh.scad.txt"),Dialect.Scad);
            gap.Elements.RemoveAt(g.Members.Contacts.First(c=>c.IsWall).First+2);
            Reject(()=>Plan.Import(gap),"Gap or overlap");
        }
        static void JunctionChecks(string root)
        {
            string plan=File.ReadAllText("junctions.mesh");
            var input=Plan.Parse(plan);
            var prior=Grid.Build(input,.60,true,true,true,false);
            var grid=Grid.Build(input,.60,true,true);
            var study=grid.JunctionStudy;
            Test(study.Gains==2 && study.ElementDelta==-798 && prior.Cells.Count==9429 && grid.Cells.Count==8631,
                "Regrade two wall intersections with fewer elements");
            Test(Near(grid.Area,281.7) && Near(grid.Rim,86.2) && Incidence(grid,2) && grid.Cells.All(c=>!c.Review) &&
                grid.Cells.Where(c=>c.Support).All(c=>Near(c.MinAngle,90) && Near(c.MaxAngle,90)),
                "Two holes, rectangular contacts and connected quads on a rotated plan");
            string folder=Path.Combine(root,"joints");
            Output.Export(grid,folder);
            var sites=File.ReadLines(Path.Combine(folder,"junctions.csv")).Skip(1).Select(a=>a.Split(',')).ToArray();
            Test(sites.All(r=>r.Length==11 && Numbers.D(r[7])<=Numbers.D(r[6])+1e-7 &&
                Near(Numbers.D(r[7]),grid.Cells[int.Parse(r[8])-1].Ratio)) &&
                new[]{"tee","cross"}.All(k=>sites.Count(r=>r[3]==k && r[9]=="improved" && Numbers.D(r[7])<1.34)==1) &&
                sites.Single(r=>r[3]=="corner")[9]=="retained" && sites.Single(r=>r[3]=="footprint")[9]=="retained",
                "Classify T, cross, corner and pier and locate their worst cells");
            var edges=File.ReadLines(Path.Combine(folder,"edge-checks.csv")).Skip(1).Select(a=>a.Split(',')).ToArray();
            Test(edges.Length==12 && edges.All(r=>r.Length==14 && Numbers.D(r[8])<=Numbers.D(r[7])+1e-7 &&
                Near(Numbers.D(r[8]),grid.Cells[int.Parse(r[13])-1].Ratio) && Near(Numbers.D(r[10]),0) && r[12]=="0") &&
                edges.Count(r=>Numbers.D(r[7])-Numbers.D(r[8])>1e-7)==11,"Protect every separate edge including openings");
            var split=Grid.Build(input,.7,true,true);
            split.JunctionStudy.Save(folder);
            Test(split.JunctionStudy.Gains==1 && split.JunctionStudy.ElementDelta==124 &&
                File.ReadLines(Path.Combine(folder,"junctions.csv")).Any(a=>a.Contains(",footprint,") && a.Contains(",improved,")) &&
                File.ReadLines(Path.Combine(folder,"strip-trials.csv")).Any(a=>a.EndsWith(",element_budget")),
                "Reject excess subdivision and improve the pier with a smaller trial");
            var blocked=Plan.Parse(plan.Replace("6.2 ","6 ").Replace("14.2 ","14 "));
            var keep=Grid.Build(blocked,.6,true,true);
            var old=Grid.Build(blocked,.6,true,true,true,false);
            keep.JunctionStudy.Save(folder);
            Test(keep.JunctionStudy.Gains==0 && keep.JunctionStudy.Attempts<=6 &&
                File.ReadLines(Path.Combine(folder,"strip-trials.csv")).Any(a=>a.EndsWith(",edge")) &&
                old.Cells.Count==keep.Cells.Count && old.Result.Nodes.Count==keep.Result.Nodes.Count &&
                keep.Result.Nodes.Zip(old.Result.Nodes,(a,b)=>a.SequenceEqual(b)).All(match=>match),
                "Refuse a worse opening edge and restore the original mesh");
            var seam=Grid.Build(Plan.Parse(Base+"wall 1 1 2 1\nwall 2 1 3 1"),.4,true,true);
            seam.JunctionStudy.Save(folder);
            Test(seam.JunctionStudy.Attempts==0 && File.ReadLines(Path.Combine(folder,"junctions.csv")).Count()==3,
                "A straight seam does not create a junction");
        }

        static void TipChecks(string root)
        {
            var p=Plan.Load("wall-tips.mesh","plan");
            var prior=Grid.Build(p,.6,true,true,false);
            var revised=Grid.Build(p,.6,true,true);
            var before=new Priority(prior);var after=new Priority(revised);
            Test(revised.Cells.Count==prior.Cells.Count && revised.Result.Nodes.Count==prior.Result.Nodes.Count &&
                Near(revised.Area,188.64) && Near(prior.Rim,revised.Rim),"Fixed topology and two openings on the rotated floor");
            Test(before.Ends.Ratio>1.48 && after.Ends.Ratio<1.30 && after.Clear &&
                revised.Cells.Where(c=>c.Support).All(c=>Near(c.MinAngle,90) && Near(c.MaxAngle,90)),
                "Wall tips closer to square with all contacts rectangular");
            Test(revised.Cells.Where(c=>c.Support).All(c=>c.Ratio<=prior.Cells[c.Id-1].Ratio+1e-8) &&
                revised.Cells.All(c=>!c.Review && Near(c.Area,Geometry.Measure(revised.Result,revised.Result.Elements[c.Id-1])[0])),
                "No support ratio regresses and rotated areas match");
            Test(revised.Cells.Where(c=>c.Border).All(c=>revised.Result.Elements[c.Id-1].Nodes.All(n=>
                revised.Result.Nodes[n-1].SequenceEqual(prior.Result.Nodes[n-1]))),"No movement at outer or opening edges");
            Test(revised.Patches.Count(line=>line.Contains(",applied,") && line.Contains(",wall_tip,"))==2 &&
                revised.Patches.All(line=>line.Split(',').Length==9),"Both tip orientations and consistent patch audit");
            var junction=Grid.Build(Plan.Parse(Base+"wall 1 1 2 1\nwall 2 1 3 1\nwall 2 1 2 2"),.25,true,true);
            Test(junction.Patches.Count==3,"Only free ends are considered at a T junction");
            var hole=Grid.Build(Plan.Parse(Base+"wall 1 1.5 2 1.5\nopening 2.2 1 3 2"),.4,true,true);
            Test(hole.Patches.Any(l=>l.StartsWith("0,2,1.5,boundary,")),"Skip a tip with no transition strip before a cutout");

            // A loaded wall with an interior slab joint and a narrow bay beyond it.
            var model=new Model{Scheme=5};
            var sample=Junction();
            foreach(int k in new[]{1,2})model.Properties.Add(k,sample.Properties[k]);
            model.Cases.Add(1,"Slab");
            foreach(double y in new[]{0.0,3,6})foreach(double x in new[]{0.0,2,6,6.4,9})
                model.Nodes.Add(new[]{x,y,0.0});
            for(int j=0;j<2;j++)for(int i=1;i<=4;i++)
            {
                int n=5*j+i;
                model.Elements.Add(new Element{Type=44,Property=1,Nodes=new[]{n,n+1,n+5,n+6}});
                model.Loads.Add(new Load{Kind=16,Target=model.Elements.Count,Dir=3,Case=1,Value=.12*i});
            }
            model.Nodes.Add(new[]{2.0,3,-3});model.Nodes.Add(new[]{6.0,3,-3});
            model.Elements.Add(new Element{Type=44,Property=2,Nodes=new[]{16,17,7,8}});
            var input=Plan.Import(model);
            var g=Grid.Build(input,.6,true,true);
            Test(g.Applied==1 && g.Balance.Count==2 && g.Result.Nodes.Take(17).Zip(model.Nodes,(a,b)=>a.SequenceEqual(b)).All(t=>t),
                "Loaded wall tip preserves source IDs and balances distributed loads");
            var folder=Path.Combine(root,"tip");
            Output.Export(g,folder);
            Test(SolvedMesh.Rebuild(folder).Applied==1 &&
                Audit.Compare(Reader.Read(Path.Combine(folder,"mesh.scad.txt"),Dialect.Scad),
                    Reader.Read(Path.Combine(folder,"mesh.lira.txt"),Dialect.Lira)).State=="MATCH",
                "Rebuild and compare both archives after a local wall adjustment");
            var legacy=Grid.Build(input,.6,true,true,false);
            folder=Path.Combine(root,"legacy-tip");
            Output.Export(legacy,folder);
            string settings=Path.Combine(folder,"refinement.txt");
            var lines=File.ReadAllLines(settings);lines[0]="Smart Mesher 0.7";File.WriteAllLines(settings,lines);
            Test(SolvedMesh.Rebuild(folder).Applied==0,"Preserve the previous geometry when reading older solved runs");

            model.Nodes.Add(new[]{6.0,0,-3});model.Nodes.Add(new[]{6.0,6,-3});
            model.Elements.Add(new Element{Type=44,Property=2,Nodes=new[]{18,17,3,8}});
            model.Elements.Add(new Element{Type=44,Property=2,Nodes=new[]{17,19,8,13}});
            var walls=Plan.Import(model);
            var joined=Grid.Build(walls,.6,true,true);
            folder=Path.Combine(root,"loaded-tee");
            Output.Export(joined,folder);
            var rebuilt=SolvedMesh.Rebuild(folder);
            Test(rebuilt.JunctionStudy!=null && rebuilt.Balance.Count==2 &&
                File.ReadLines(Path.Combine(folder,"junctions.csv")).Single(a=>a.Contains(",tee,")).EndsWith(",below") &&
                Audit.Compare(Reader.Read(Path.Combine(folder,"mesh.scad.txt"),Dialect.Scad),
                    Reader.Read(Path.Combine(folder,"mesh.lira.txt"),Dialect.Lira)).State=="MATCH",
                "Reconstruct a loaded T below the slab and balance the solver archives");
            var older=Grid.Build(walls,.7,true,true,true,false);
            folder=Path.Combine(root,"old-tee");
            Output.Export(older,folder);
            var historical=SolvedMesh.Rebuild(folder);
            Test(historical.LocalRevision==2 && historical.JunctionStudy==null,"Rebuild 0.7.1 without regrading junctions");
            Reject(()=>SolvedMesh.Pair(historical,rebuilt),"same refinement mode");
        }

        static void LocalChecks(string root)
        {
            var p=Plan.Load("local.mesh","plan");
            var g=Grid.Build(p,.6,true,true);
            var bands=Grid.Build(p,.6,true);
            Test(g.Cells.Count==1200 && bands.Cells.Count==1496 && g.Applied==2,"Fewer quads with two compact patches");
            Test(Near(g.Area,210.6) && Near(g.Rim,69.6) && Incidence(g),"Compact patch area, openings and topology");
            Test(g.Cells.Where(c=>c.Support).All(c=>Near(c.MinAngle,90) && c.Ratio<=1.05001),"Straight, nearly square contact cells");
            Test(g.Cells.Where(c=>c.Border).All(c=>c.Corners==null),"Local grading never moves the perimeter");
            Test(g.Cells.Any(c=>c.MinAngle<89.99) && g.Cells.All(c=>!c.Review && c.MaxAngle<=105),"All transitions remain inside the span");
            Test(g.Cells.All(c=>Near(c.Area,Geometry.Measure(g.Result,g.Result.Elements[c.Id-1])[0])),"Independent general quad areas");
            Test(g.Cells.All(c=>c.Contains(c.Points().Average(a=>a[0]),c.Points().Average(a=>a[1]))),"Hover test uses final corners");
            Output.Export(g,Path.Combine(root,"local"));
            Test(File.ReadAllLines(Path.Combine(root,"local","patches.csv")).Length==3,"Local patch log");
            var close=Grid.Build(Plan.Parse(Base+"column .2 1 .4 .4"),.5,true,true);
            Test(close.Applied==0 && close.Patches.Single().Contains("boundary"),"Explain skipped boundary patch");
            var loaded=Junction();
            foreach(var n in loaded.Nodes){n[0]*=3;n[1]*=3;}
            var mixed=Grid.Build(Plan.Import(loaded),.6,true,true);
            Test(mixed.Applied>=1 && mixed.Balance.Count==6,"Loaded column patch with preserved forces and moments "+string.Join(" | ",mixed.Patches));
            Test(mixed.Result.Nodes.Take(loaded.Nodes.Count).Zip(loaded.Nodes,(a,b)=>a.SequenceEqual(b)).All(t=>t),"Keep loaded joint IDs and points");
        }
        static void SampleChecks(string root)
        {
            var m=Beams();
            var left=new[]{new Sample(1,"beam",27,4,50,1,"N","tf",2),new Sample(1,"beam",27,5,52,2,"N","tf",9)};
            var right=new[]{new Sample(1,"beam",27,4,95,1,"N","tf",-1),new Sample(1,"beam",27,5,99,2,"N","tf",10)};
            var output=new StringWriter();
            var rows=Comparison.Compare(left,right,m,output);
            Test(rows[1]=="1,beam,N,tf,2,3,10,30,27,4,2,-1","Pair original bar ends and normalize by fine-group peak");
            Test(output.ToString().Contains("50,1,95,1,2,-1,-3,3"),"Signed changes and both solver IDs");
            var zero=new[]{new Sample(1,"beam",27,4,1,1,"N","tf",0)};
            Test(Comparison.Compare(zero,zero,m,new StringWriter())[1].Contains(",0,0,,27"),"No percent at zero denominator");
            Reject(()=>Comparison.Compare(left,right.Reverse().ToArray(),m,new StringWriter()),"mismatched result");
            Reject(()=>Comparison.Compare(left,zero,m,new StringWriter()),"selection sizes");
            Reject(()=>new Sample(1,"beam",27,4,2,1,"N","tf",double.NaN),"non-finite");
            Reject(()=>new Sample(1,"beam",27,4,2,1,"N","tf",1.3e-41),"subnormal");
            File.WriteAllLines(Path.Combine(root,"summary.csv"),rows);
            var fine=new[]{new Sample(1,"beam",27,4,110,1,"N","tf",0),new Sample(1,"beam",27,5,120,2,"N","tf",15)};
            var next=Comparison.Compare(right,fine,m,TextWriter.Null);
            var trend=Study.Trend(rows,next);
            Test(trend[1].EndsWith(",3,larger,27,4,yes") && trend[1].Contains(",27,5,10,15,"),"Increasing change with moving maximum");
            Test(Study.Trend(next,rows)[1].EndsWith(",5,smaller,27,5,yes"),"Decreasing change uses absolute units");
            Test(Study.Trend(rows,rows)[1].EndsWith(",3,equal,27,4,no"),"Equal change and same location");
            var flat=Comparison.Compare(right,right,m,TextWriter.Null);
            Test(Study.Trend(rows,flat)[1].EndsWith(",3,smaller,27,4,"),"Zero change cannot define movement");
            Reject(()=>Study.Trend(rows,Comparison.Compare(zero,zero,m,TextWriter.Null)),"groups differ");
            Reject(()=>Study.Run(new[]{"a","Run.txt","b","RUN.txt"},root),"separately named");
            Reject(()=>Study.Run(new[]{"a","one","b","two","c"},root),"complete runs");
            Reject(()=>Study.Run(new string[14],root),"complete runs");
            Reject(()=>Study.Run(new[]{"a","one","b","two"},root),"new comparison folder");
            var outputDir=Path.Combine(root,"long-study");
            Directory.CreateDirectory(outputDir);
            var sets=new System.Collections.Generic.List<string[]>{rows,next,rows,next,rows};
            var steps=new System.Collections.Generic.List<string>{"1","0.9","0.7","0.45","0.3","0.2"};
            Study.Report(outputDir,sets,steps);
            Test(File.ReadAllLines(Path.Combine(outputDir,"history.csv")).Length==6,"All five intervals retained for six meshes");
            Test(File.ReadAllLines(Path.Combine(outputDir,"trend.csv"))[1]==Study.Trend(next,rows)[1],"Last two intervals in grid");
            Test(File.ReadLines(Path.Combine(outputDir,"study.md")).Count(l=>l.StartsWith("## "))==4,"Report all four three-mesh windows");
        }

        static Priority Plain(double step,string extra="")
        {
            return new Priority(Grid.Build(Plan.Parse(Base+extra),step));
        }
        static Choice Screen(params double[] values)
        {
            var c=new Choice(true);
            for(int i=0;i<values.Length;i++)
                c.Add(Plain(1.25/(i+2)),new[]{new Sample(1,"beam",27,5,100+i,1,"Qz","tf",values[i])});
            c.Evaluate();
            return c;
        }
        static void ChoiceChecks(string root)
        {
            var cut=Grid.Build(Plan.Parse(Base+"opening 1 1 3 2"),.25);
            Test(new Priority(cut).Rim.Count==cut.Cells.Count(x=>x.Border)+4,"Corner-only contacts at four opening corners");
            var straight=Plain(.25,"wall 1 1 3 1");
            var split=Plain(.25,"wall 1 1 2 1\nwall 2 1 3 1");
            Test(straight.Ends.Count==8 && split.Ends.Count==8,"Straight wall seams do not add ends");
            var joint=Plain(.25,"wall 1 1 3 1\nwall 2 1 2 2");
            Test(joint.Ends.Count==16 && joint.Ring.Count>0,"T intersection and three wall tips");
            var col=Grid.Build(Plan.Parse(Base+"column 2 1.5 .5 .5"),.25);
            Test(new Priority(col).Columns.Count==col.Cells.Count(x=>x.Shape.Intersects(col.Input.Guides.Single())),"Column footprint includes corner-touching cells");
            var pair=new Choice(false);
            pair.Add(Plain(.25));pair.Add(Plain(.125));pair.Evaluate();
            Test(pair.Pick==0 && pair.Reasons[1]=="higher_element_count","Tie favors fewer elements");
            pair.Meshes[0].Rim.Ratio+=.009;pair.Evaluate();
            Test(pair.Pick==0,"Tiny ratio changes stay in the same band");
            pair.Meshes[0].Rim.Ratio+=.002;pair.Evaluate();
            Test(pair.Pick==1 && pair.Reasons[0]=="higher_rim_ratio","Perimeter outweighs cost");
            pair.Meshes[0].Rim.Add(1,0,1.61,0,15,1.6);
            pair.Meshes[1].Rim.Add(1,0,1,15.01,15,1.6);pair.Evaluate();
            Test(pair.Pick==-1 && pair.Reasons.All(x=>x=="critical_geometry"),"Reject poor perimeter ratio or angle");
            var c=Screen(92,96,100);
            Test(c.Pick==-1 && c.Reasons[0]=="above_limit" && c.Worst.A==0 && c.Worst.B==2 && Near(c.Worst.Percent,8),
                "Cumulative drift blocks two individually small changes");
            c.SetLimit(8);c.Evaluate();
            Test(c.Pick==0 && c.Reasons[0]=="candidate","Inclusive user limit and matching source with different child IDs");
            c.Meshes[2].Ends.Add(1,0,1,.1,.00001,1.6);c.Evaluate();
            Test(c.Pick==-1 && c.Reasons[0]=="reference_geometry","Flagged finer wall end disqualifies reference");
            Test(Screen(98,100).Pick==-1,"One finer run is insufficient");
            Test(Screen(0,0,0).Reasons[0]=="no_signal","No evidence in all-zero samples");
            Test(Screen(1,0,0).Reasons[0]=="unresolved_peak","Nonzero change at zero peak");
            Test(Screen(100,96,104).Pick==-1,"Unstable finer references block an apparently stable candidate");
            Reject(()=>new Choice(true,0),"change limit");
            Reject(()=>new Choice(true,101),"change limit");
            var later=Screen(70,98,99,100);
            Test(later.Pick==1 && later.Worst.A==1 && later.Worst.B==3,"Later stable suffix excludes coarse outlier");
            var dest=Path.Combine(root,"choice");
            Directory.CreateDirectory(dest);later.Save(dest);
            Test(File.ReadAllLines(Path.Combine(dest,"response-screen.csv")).Length==7 &&
                File.ReadAllLines(Path.Combine(dest,"zones.csv")).All(l=>l.Split(',').Length==11) &&
                File.ReadAllText(Path.Combine(dest,"selection.md")).Contains("Candidate for review"),"All pairs and empty zones exported");
        }

        static Series CheckSeries(string root)
        {
            var token=System.Threading.CancellationToken.None;
            Test(Series.Parse("0,6  0.4  0,25").SequenceEqual(new[]{.6,.4,.25}),"Mixed decimal notation in a series");
            Reject(()=>Series.Parse("0.4"),"2 to 6");
            Reject(()=>Series.Parse("1 .9 .8 .7 .6 .5 .4"),"2 to 6");
            Reject(()=>Series.Parse(".6 .60"),"strictly decrease");
            Reject(()=>Series.Parse(".5 .6"),"strictly decrease");
            Reject(()=>Series.Parse(".6 0"),"Maximum step");
            string bad=Path.Combine(root,"aborted");
            var simple=Plan.Parse(Base);
            Reject(()=>Series.Prepare(simple,".6 .4",false,false,root,i=>{},token),"new folder");
            Reject(()=>Series.Prepare(simple,".6 .59999",false,false,bad,i=>{},token),"did not increase");
            Test(!Directory.Exists(bad),"Invalid series has no partial output");
            using(var cancel=new System.Threading.CancellationTokenSource())
            {
                bool stopped=false;
                try{Series.Prepare(simple,".6 .4",false,false,bad,i=>cancel.Cancel(),cancel.Token);}
                catch(OperationCanceledException){stopped=true;}
                Test(stopped && !Directory.Exists(bad) && !Directory.GetDirectories(root,".series-*").Any(),"Cancel removes temporary meshes");
            }
            var plan=Series.Prepare(simple,".6 .4",false,false,Path.Combine(root,"plan-series"),i=>{},token);
            Reject(()=>plan.Validate(token),"loaded TXT");
            var g=Grid.Build(Plan.Import(Beams()),.6);
            int first=g.Members.Contacts.Last().First;
            var runs=new List<int>();
            var result=Series.Prepare(g.Input,".6 .4 .25",true,false,Path.Combine(root,"series"),runs.Add,token);
            Test(runs.SequenceEqual(new[]{0,1,2}) && result.Items.Select(x=>x.Cells).SequenceEqual(new[]{1287,2574,5852}),"Three independent refinements from one source");
            Test(first==g.Members.Contacts.Last().First && g.AllCells.Count()==1287,"Series preserves preview contacts");
            Test(File.ReadAllLines(Path.Combine(result.Folder,"series.csv")).Length==4 && result.Items.All(x=>x.Review==0),"Manifest and review counts");
            var zones=result.Geometry.Meshes[0];
            Test(zones.Rim.Count==252 && zones.Ends.Count==6 && zones.Columns.Count==19 &&
                zones.Faces.Count==90 && zones.Contact.Count==196,"Stacked wall rows, footprint and perimeter");
            Test(result.Geometry.Pick==1 && result.Geometry.Reasons[0]=="higher_wall_row_ratio" &&
                result.Geometry.Reasons[2]=="higher_element_count","Balanced geometry ranking on the three-level model");
            result.Validate(token);
            string mesh=Path.Combine(result.Items[1].Folder,"mesh.lira.txt");
            var saved=File.ReadAllBytes(mesh);
            File.AppendAllText(mesh,"changed");
            Reject(()=>result.Validate(token),"prepared series has changed");
            File.WriteAllBytes(mesh,saved);
            return result;
        }
        static void Capture(Form window,string name)
        {
            string dest=Environment.GetEnvironmentVariable("MESHER_COMPARISON");
            if(string.IsNullOrEmpty(dest))return;
            // Keep the machine-specific export directory out of documentation images.
            if(window is SeriesForm)
            {
                window.Controls.OfType<TextBox>().Single(t=>t.ReadOnly).Text="Mesh-series";
                window.ActiveControl=window.Controls.OfType<DataGridView>().Single();
            }
            window.ShowInTaskbar=false;window.StartPosition=FormStartPosition.Manual;
            window.Location=new Point(-16000,-16000);window.Show();window.PerformLayout();
            using(var image=new Bitmap(window.Width,window.Height))
            {
                window.DrawToBitmap(image,new Rectangle(0,0,image.Width,image.Height));
                string target=Path.Combine(dest,name+".png");
                if(!File.Exists(target))image.Save(target,System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        static void Languages(string root,Series set)
        {
            string old=Ui.Settings;
            Ui.Settings=Path.Combine(root,"preferences","language.txt");
            try
            {
                using(var form=new Desk())
                {
                    form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;
                    form.Location=new Point(-16000,-16000);form.Show();
                    var controls=form.Controls.OfType<Panel>().SelectMany(p=>p.Controls.Cast<Control>()).ToArray();
                    var button=controls.OfType<Button>().Single(b=>b.Name=="Language");
                    var levels=controls.OfType<ComboBox>().Single();
                    var view=controls.OfType<Viewport>().Single();
                    var grid=form.Current;
                    levels.SelectedIndex=3;
                    button.PerformClick();
                    Test(Ui.Russian && button.Text=="RU → EN" && controls.Any(c=>c.Text=="Построить сетку"),"Russian UI switch");
                    Test(grid==form.Current && levels.SelectedIndex==3 && !view.AssemblyMode && view.Level==2,"Language preserves model and floor");
                    Ui.Russian=false;Ui.Load();
                    Test(Ui.Russian && Ui.F("Z = {0} m",3.2)=="Z = 3,2 м","Preference reload and Russian decimal display");
                    Test(Ui.Diagnostic("Line 4 | Unknown keyword test").Contains("Неизвестная команда test"),"Localize diagnostics with line number");
                    Test(Ui.Diagnostic("Wall 27 must share an entire source edge with the slab.").StartsWith("Стена 27"),"Russian diagnostics keep member IDs");
                    levels.SelectedIndex=0;
                    Capture(form,"desktop-ru");
                    using(var dialog=new CompareForm())
                    {
                        dialog.ShowExample();
                        var table=dialog.Controls.OfType<DataGridView>().Single();
                        Test(table.Columns[8].HeaderText=="Узел" && table.Rows[0].Cells[1].Value.ToString()=="узел" &&
                            table.Rows[0].Cells[10].Value.ToString()=="снизилась","Russian results and trends");
                        Test(dialog.Controls["Decision"].Text.Contains("40,96%") &&
                            dialog.Controls["Decision"].Text.Contains("узел 5"),"Russian decision uses source node and decimal comma");
                        Capture(dialog,"comparison-ru");
                    }
                    using(var series=new SeriesForm(grid))
                    {
                        series.Display(set);
                        Test(series.Controls.OfType<DataGridView>().Single().Rows.Count==3,"Series table render");
                        var row=series.Controls.OfType<DataGridView>().Single().Rows[0];
                        Test(row.Cells[7].ToolTipText.Contains("КЭ 1627") && row.Cells[4].Value.ToString()=="1,000","Localized zone statistics");
                        Capture(series,"series-ru");
                        series.Controls.OfType<TextBox>().Single(t=>!t.ReadOnly).Text="0.5 0.4";
                        Test(!series.Controls.OfType<Button>().Single(b=>b.Text.Contains("ЛИРА")).Enabled,"Step edits invalidate prepared solver job");
                    }
                    controls.OfType<Button>().Single(b=>b.Text=="План").PerformClick();
                    var editor=controls.OfType<TextBox>().Single(t=>t.Multiline);
                    editor.AppendText("\r\n# 3,5 м");
                    string text=editor.Text;
                    button.PerformClick();
                    Test(!Ui.Russian && editor.Text==text && form.Current==null,"English switch preserves pending plan edits");
                    Ui.Russian=true;Ui.Load();
                    Test(!Ui.Russian && button.Text=="EN → RU","English preference survives restart");
                    using(var series=new SeriesForm(grid))
                    {
                        series.Display(set);Capture(series,"series");
                    }
                }
            }
            finally{Ui.Settings=old;Ui.Russian=false;}
        }

        [STAThread]
        public static int Main()
        {
            string root=Path.Combine(Path.GetTempPath(),"scad-lira-test-"+Path.GetRandomFileName());
            Directory.CreateDirectory(root);
            try
            {
                var g=Grid.Build(Plan.Load("courtyard.mesh","plan"),.6);
                Test(Near(g.Area,189) && Near(g.Rim,72),"Net area and total boundary length");
                Test(Incidence(g),"Annulus topology and edge incidence");
                Test(g.Cells.All(c=>c.Shape.Area>0 && c.Ratio<=2.300001),"Positive areas and side ratios");
                Test(g.Cells.Any(c=>c.Support) && g.Cells.Where(c=>c.Support||c.Border).All(c=>c.Ratio<=1.700001),"Tighter perimeter and support ratio");
                Test(g.Cells.All(c=>c.Shape.R-c.Shape.L<=.600001 && c.Shape.T-c.Shape.B<=.600001),"Maximum spacing");
                Test(g.Cells.All(c=>!(c.Shape.R>7.5 && c.Shape.L<10.5 && c.Shape.T>3 && c.Shape.B<6)),"Opening stays empty");
                Test(g.Result.Elements.All(e=>e.Type==44 && e.Nodes.Distinct().Count()==4),"All four-node shells");
                Test(g.Result.Nodes.Any(n=>Near(n[0],4.5)&&Near(n[1],1.5)) && g.Us.Contains(4.2) && g.Us.Contains(4.8),"Column axes and faces");
                Test(g.Result.Supports.Count==0 && g.Result.Loads.Count==0,"Guides add no restraints or loads");
                Test(g.Cells.All(c=>c.Shape.L>=1.5 || c.Shape.R<=1.5),"Wall runs on element edges");
                var f=Grid.Build(Plan.Load("rotated.mesh","plan"),.6);
                Test(Near(f.Result.Elements.Sum(e=>Geometry.Measure(f.Result,e)[0]),58),"Rotated global area");
                var n1=f.Result.Nodes[0];var n2=f.Result.Nodes[1];
                Test(Near(Math.Atan2(n2[1]-n1[1],n2[0]-n1[0])*180/Math.PI,23),"UV orientation in global coordinates");
                Test(Grid.Build(Plan.Parse(Base),.2).Cells.Count>Grid.Build(Plan.Parse(Base),.6).Cells.Count,"Smaller spacing adds cells");
                var a=Plate();var b=Grid.Build(Plan.Import(a),.5);
                Test(b.Result.Loads.Count==b.Cells.Count+6 && b.Result.Loads.Count==105,"Distributed load follows all children");
                Test(b.Result.Nodes.Take(4).Zip(a.Nodes,(u,v)=>u.SequenceEqual(v)).All(ok=>ok),"Original node IDs and coordinates");
                Test(b.Result.Elements.Count(e=>e.Type==51)==4 && b.Result.Supports.Count==2,"Nodal springs and restraints");
                Test(b.Balance.Count==6 && b.Result.Cases.Count==3,"Force and moment balance for three cases");
                Test(b.Result.Nodes.SelectMany(u=>u).All(v=>Near(Math.Round(v,5),v)),"LIRA precision of generated stations");
                string output=Path.Combine(root,"refined");
                Output.Export(b,output);
                Test(new FileInfo(Path.Combine(output,"preview.png")).Length>5000 && File.ReadAllLines(Path.Combine(output,"quality.csv")).Length==100,"Image and quality records");
                var l=Reader.Read(Path.Combine(output,"mesh.lira.txt"),Dialect.Lira);
                var s=Reader.Read(Path.Combine(output,"mesh.scad.txt"),Dialect.Scad);
                Test(Audit.Compare(l,s).State=="MATCH","Independent export readers");
                Test(Grid.Build(Plan.Import(l),.3).Balance.Count==6,"Refine a LIRA export again");
                Reject(()=>Output.Export(b,output),"Existing exports");
                Bad("slab 1 1 4 4","Overlapping");
                Bad("slab 4 3 6 5","Point-only");
                Bad("slab 6 3 8 5","Disconnected");
                Bad("wall 0 0 2 2","must follow");
                Bad("opening 1 1 3 2\nwall 2 0 2 3","crosses a cutout");
                Bad("opening 1 1 3 2\ncolumn 2 1.5 .4 .4","crosses a cutout");
                Bad("opening 1 1 5 2","Openings must");
                Bad("opening 0 0 4 3","No slab");
                Bad("wall 0.001 0 0.001 3","Stations only");
                Bad("column 2 2 -1 1","width depth");
                Bad("pressure 1 2 3 4","Unknown keyword");
                Reject(()=>Grid.Build(Plan.Parse(Base),0),"Maximum step");
                Reject(()=>Grid.Build(Plan.Parse(Base),.005),"120,000");
                var malformed=Plate();malformed.Nodes[1][2]=.1;
                Reject(()=>Plan.Import(malformed),"one XY plane");
                malformed=Plate();malformed.Loads[0].Kind=6;
                Reject(()=>Plan.Import(malformed),"Local loads");
                Reject(()=>Plan.Load(@"..\..\examples\frame.lira.txt","lira"),"rectangular 44");
                var torn=Plate();
                torn.Nodes.Add(new[]{4.0,1.0,0});torn.Nodes.Add(new[]{5.0,0.0,0});torn.Nodes.Add(new[]{5.0,1.0,0});
                torn.Elements.Add(new Element{Type=44,Property=1,Nodes=new[]{2,6,5,7}});
                Reject(()=>Plan.Import(torn),"Hanging node");
                PreviewChecks(root);
                MultiLevelChecks(root);
                PolygonChecks();
                BeamChecks(root);
                LocalChecks(root);
                SampleChecks(root);
                TipChecks(root);
                JunctionChecks(root);
                ChoiceChecks(root);
                Application.EnableVisualStyles();
                using(var dialog=new CompareForm())
                {
                    Test(dialog.LoadSummary(root)==1,"Comparison table render");
                    var meshes=dialog.Controls.OfType<NumericUpDown>().Single(x=>x.Name=="Meshes");
                    meshes.Value=2;
                    Test(dialog.LoadSummary(root)==1 && !dialog.Controls.OfType<DataGridView>().Single().Columns[10].Visible,"Pair mode hides trends");
                    meshes.Value=6;
                    Test(dialog.LoadSummary(Path.Combine(root,"long-study"))==1,"Six-mesh table render");
                    Test(dialog.ShowExample()==36 && meshes.Value==3,"Built-in comparison from three solved models");
                    var grid=dialog.Controls.OfType<DataGridView>().Single();
                    Test(grid.Rows.Cast<DataGridViewRow>().Count(r=>r.Cells[10].Value.ToString()=="larger")==18,"Solved example preserves growing changes");
                    var limit=(NumericUpDown)dialog.Controls.Find("Limit",true).Single();
                    var message=dialog.Controls["Decision"];
                    Test(limit.Value==5 && message.Text.Contains("No candidate") && message.Text.Contains("40.96%"),"Default example decline");
                    limit.Value=41;
                    Test(message.Text.Contains("Candidate for review") && message.Text.Contains("#1"),"Interactive offline threshold");
                    limit.Value=5;
                    string example=Environment.GetEnvironmentVariable("MESHER_COMPARISON");
                    if(!string.IsNullOrEmpty(example))
                    {
                        Directory.CreateDirectory(example);
                        dialog.ShowInTaskbar=false;dialog.StartPosition=FormStartPosition.Manual;
                        dialog.Location=new Point(-16000,-16000);dialog.Show();dialog.PerformLayout();
                        using(var image=new Bitmap(dialog.Width,dialog.Height))
                        {
                            dialog.DrawToBitmap(image,new Rectangle(0,0,image.Width,image.Height));
                            var target=Path.Combine(example,"comparison.png");
                            if(!File.Exists(target))image.Save(target,System.Drawing.Imaging.ImageFormat.Png);
                        }
                    }
                }
                using(var form=new Desk())
                {
                    Test(form.Current!=null && form.Current.Floors.Count==3 && form.Current.AllCells.Count()==1287,"Windows form and embedded example");
                    form.ShowInTaskbar=false;
                    form.StartPosition=FormStartPosition.Manual;
                    form.Location=new Point(-16000,-16000);
                    form.Show();
                    form.PerformLayout();
                    using(var image=new Bitmap(form.Width,form.Height))
                    {
                        form.DrawToBitmap(image,new Rectangle(0,0,image.Width,image.Height));
                        Test(image.Width>900 && Enumerable.Range(20,105).Any(y=>image.GetPixel(920,y).ToArgb()==Output.Ink.ToArgb()),"Desktop render");
                        var path=Environment.GetEnvironmentVariable("MESHER_RENDER");
                        if(!string.IsNullOrEmpty(path) && !File.Exists(path))image.Save(path,System.Drawing.Imaging.ImageFormat.Png);
                    }
                    var box=form.Controls.OfType<Panel>().SelectMany(panel=>panel.Controls.OfType<ComboBox>()).Single();
                    var viewport=form.Controls.OfType<Panel>().SelectMany(panel=>panel.Controls.OfType<Viewport>()).Single();
                    box.SelectedIndex=3;
                    Test(!viewport.AssemblyMode && viewport.Level==2 && form.Current.Floors.Count==3,"Roof selection retains entire export");
                    box.SelectedIndex=0;
                    Test(viewport.AssemblyMode,"Return to all levels");
                    var buttons=form.Controls.OfType<Panel>().SelectMany(panel=>panel.Controls.OfType<Button>()).ToArray();
                    buttons.Single(btn=>btn.Text=="Plan").PerformClick();
                    Test(form.Current!=null && Near(form.Current.Area,210.6) && form.Current.Applied==2 && !box.Visible,"Switch to the editable polygon example");
                }
                Languages(root,CheckSeries(root));
                Console.WriteLine(count+" checks passed.");return 0;
            }
            catch(Exception e){Console.Error.WriteLine(e);return 1;}
            finally{Directory.Delete(root,true);}
        }
    }
}
