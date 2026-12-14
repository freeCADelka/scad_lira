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
                var sample=PreviewChecks(root);
                Application.EnableVisualStyles();
                using(var form=new Desk())
                {
                    Test(form.Current!=null && form.Current.Cells.Count==sample.Cells.Count,"Windows form and embedded example");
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
                }
                Console.WriteLine(count+" checks passed.");return 0;
            }
            catch(Exception e){Console.Error.WriteLine(e);return 1;}
            finally{Directory.Delete(root,true);}
        }
    }
}
