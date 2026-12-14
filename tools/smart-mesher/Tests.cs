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
        static bool Incidence(Grid g)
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
            return edges.Values.All(v=>v==1 || v==2) && g.Result.Nodes.Count-edges.Count+g.Cells.Count==0;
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

        [STAThread]
        public static int Main()
        {
            string root=Path.Combine(Path.GetTempPath(),"scad-lira-test-"+Guid.NewGuid().ToString("N"));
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
                Application.EnableVisualStyles();
                using(var form=new Desk())
                {
                    Test(form.Current!=null && form.Current.Floors.Count==3 && form.Current.AllCells.Count()==891,"Windows form and embedded example");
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
                    Test(form.Current!=null && Near(form.Current.Area,192.6) && !box.Visible,"Switch to the editable polygon example");
                }
                Console.WriteLine(count+" checks passed.");return 0;
            }
            catch(Exception e){Console.Error.WriteLine(e);return 1;}
            finally{Directory.Delete(root,true);}
        }
    }
}
