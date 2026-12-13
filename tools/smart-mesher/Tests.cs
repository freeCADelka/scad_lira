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
                Application.EnableVisualStyles();
                using(var form=new Desk())
                {
                    Test(form.Current!=null && form.Current.Cells.Count==g.Cells.Count,"Windows form and embedded example");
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
