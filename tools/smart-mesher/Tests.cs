using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        internal static void EquilibriumChecks(Action<bool,string> check)
        {
            var a=new WeakCell(0,new[]{1,0,0,0},new[]{new V(0,0),new V(2,0),new V(2,1),new V(0,1)});
            check(Math.Abs(a.Area-2)<1e-10 && (a.G[0]-new V(-.5,-1)).Len<1e-10,"Q4 area and integrated shape gradient on a 2 by 1 plate");
            check(Math.Abs(a.S[0]-5.0/6)<1e-10 && Math.Abs(a.S.Take(4).Sum())<1e-10,"Analytic weak recovery operator and constant null mode");
            var list=new List<WeakCell>{a};
            check(Math.Abs(Multipliers(list,new[]{0.0,5})[1]-6)<1e-10 && Multipliers(list,new[]{0.0,0})[1]==0,
                "Preserve an equilibrated shear and correct a nonzero nodal residual");
            check(TipStation(0,6)==0 && Math.Abs(TipStation(6,6)-1)<1e-10 &&
                TipStation(1,6)<1.0/6 && Math.Abs(TipStation(1,6)+TipStation(5,6)-1)<1e-10,"Symmetric refinement at wall ends");
            var plan=Plan.Parse("plate 1000 .2 .3\ncontour 0 0 24 0 24 20 0 20\nbearing 6 10 12 10 1.5\nbearing 12 10 18 10 1.5\ncross-field");
            var job=plan.Paved;
            for(int x=0;x<24;x++)for(int y=0;y<20;y++)
                job.Quad(new V(x,y),new V(x+1,y),new V(x+1,y+1),new V(x,y+1));
            job.finished=job.nodes.ToArray();
            var walls=new List<WallRun>{new WallRun{A=new V(6,10),B=new V(12,10),W=2,Zone=1,Cuts={0,6}},
                new WallRun{A=new V(12,10),B=new V(18,10),W=2,Zone=2,Cuts={0,6}}};
            var log=job.AlignWalls(plan,walls,0,2).Skip(1).Select(line=>line.Split(',')).ToArray();
            var one=log.Where(r=>r[0]=="1").Select(r=>r[3]);
            check(one.Intersect(log.Where(r=>r[0]=="2").Select(r=>r[3])).Count()==3,"Connected straight walls reuse their full interface row");
            check(log.All(r=>Math.Abs(Numbers.D(r[5])-9-Numbers.I(r[2]))<1e-8),"Interface nodes are on both wall faces and centreline");
            var field=new ResultField{Q=job.quads.Select(q=>new V(-2,3)).ToArray(),Z=new double[job.nodes.Count]};
            var deck=new Deck();
            foreach(var q in job.quads)deck.Plates.Add(new[]{1}.Concat(q).ToArray());
            deck.Cases.Add(1,new SortedDictionary<int,double>());
            var fit=job.Reconstruct(new Dictionary<int,ResultField>{{1,field}},deck,Enumerable.Range(1,job.quads.Count).ToArray(),new[]{1,2});
            check(fit[1].Q.All(q=>(q-new V(-2,3)).Len<1e-9),"Constant global shear survives a graded contact mesh");
        }

        static void RerouteChecks(Action<bool,string> check)
        {
            // Deliberately turn an internal row in a 4 by 2 block. The
            // independently known regular solution has no singular vertices.
            var plan=Plan.Parse("plate 1000 .2 .3\ncontour 0 0 16 0 16 16 0 16\nbearing 3 8.13 13 8.13 3\ncross-field");
            var job=plan.Paved;
            for(int x=0;x<16;x++)for(int y=0;y<16;y++)
                if(x<6 || x>=10 || y<7 || y>=9)
                    job.Quad(new V(x,y),new V(x+1,y),new V(x+1,y+1),new V(x,y+1));
            V[] ring={new V(10,7),new V(10,8),new V(10,9),new V(9,9),new V(8,9),new V(7,9),
                new V(6,9),new V(6,8),new V(6,7),new V(7,7),new V(8,7),new V(9,7)};
            for(int s=0;s<2;s++)
            {
                var row=Enumerable.Range(0,7).Select(j=>ring[(j+6*s)%12]).Concat(new[]{new V(8,8)}).ToArray();
                for(int j=0;j<8;j+=2)job.Quad(row[j],row[j+1],new V(9-2*s,8.5-s),row[(j+7)%8]);
            }
            var neighbours=job.nodes.Select(v=>new HashSet<int>()).ToArray();
            foreach(var q in job.quads)for(int j=0;j<4;j++)neighbours[q[j]].Add(q[(j+1)%4]);
            var boundary=job.nodes.Select(v=>v.x==0 || v.y==0 || v.x==16 || v.y==16).ToArray();
            job.finished=job.nodes.ToArray();
            for(int sweep=0;sweep<60;sweep++)for(int i=0;i<job.nodes.Count;i++)if(!boundary[i])
                job.finished[i]=neighbours[i].Aggregate(new V(),(a,b)=>a+job.finished[b])*(1.0/neighbours[i].Count);
            var before=(V[])job.finished.Clone();
            var grid=new Grid(plan,1,true,new Model());
            job.Finish(grid,job.finished);
            grid.Field=new CrossField(grid,job.restrained);
            check(job.Inspect(plan).Wall==4,"Synthetic turned row creates two three/five pairs");
            job.restrained.Add(job.Node(ring[0]));job.restrained.Add(job.Node(ring[6]));
            check(new Reroute(job,grid).Run().Count==1 && job.finished.SequenceEqual(before),"Pinned fan endpoints block reconnection");
            job.restrained.Clear();
            int pin=job.Node(new V(4,4));job.restrained.Add(pin);
            var log=new Reroute(job,grid).Run();
            var after=new Grid(plan,1,true,new Model());job.Finish(after,job.finished);
            check(log.Count==2 && job.Inspect(plan).Rows.Count==1 && job.quads.Count==256 &&
                Math.Abs(after.Area-256)<1e-8,"Reconnect two subdivided quads and remove both transition pairs");
            check(before[pin].Equals(job.finished[pin]) && Enumerable.Range(0,before.Length).Where(i=>boundary[i]).All(i=>before[i].Equals(job.finished[i])) &&
                job.Evaluate(after,0,0,false).Severity.Sum()==0,"Exact perimeter and no severe full or solver precision defects");
            check(new Reroute(job,after).Run().Count==1,"No additional operation on a regular topology");
        }

        static bool NearGrade(string row,double aspect,double growth)
        {
            var fields=row.Split(',');
            return Math.Abs(Numbers.D(fields[3])-aspect)<1e-8 && Math.Abs(Numbers.D(fields[5])-growth)<1e-8;
        }
        internal static void StructuredChecks(Action<bool,string> check,Action<Action,string> reject)
        {
            reject(()=>Adapt(new[]{"adapt","--reroute"}),"requires --structured");
            reject(()=>Adapt(new[]{"adapt","--structured-fine","--reroute"}),"requires --structured");
            RerouteChecks(check);
            var large=Plan.Parse("plate 1000 .2 .3\ncontour 0 0 24 0 24 24 0 24\nbearing 3 3 3 3 1");
            var patch=large.Paved;
            for(int x=0;x<24;x++)for(int y=0;y<24;y++)
                patch.Quad(new V(x,y),new V(x+1,y),new V(x+1,y+1),new V(x,y+1));
            int distant=patch.Node(new V(20,20));
            patch.finished=patch.nodes.ToArray();
            patch.finished[distant]=new V(20.3,20);
            patch.Grade(large,new HashSet<int>{patch.Node(new V(3,3))});
            check(patch.finished[distant].Equals(new V(20.3,20)),
                "A remote angle flag cannot seed smoothing during local refinement");
            var pair=new Paving();
            pair.Quad(new V(0,0),new V(1,0),new V(1,1),new V(0,1));
            pair.Quad(new V(1,0),new V(2.6,0),new V(2.6,1),new V(1,1));
            pair.finished=pair.nodes.ToArray();
            var rectangle=Plan.Parse("plate 1000 .2 .3\ncontour 0 0 2.6 0 2.6 1 0 1");
            var metrics=pair.GradeReport(rectangle,0);
            check(metrics.Count==3 && metrics.Skip(1).All(r=>NearGrade(r,1.6,Math.Sqrt(1.6))),
                "Shared-edge growth uses square root of the area and accepts the exact aspect limit");
            pair.finished[4]=new V(2.601,0);
            reject(()=>pair.GradeReport(rectangle,0),"Grading limits");
            var pinned=new[]{true,true,true,true,true,true};
            var start=(V[])pair.finished.Clone();
            var a=pair.quads[0];var b=pair.quads[1];
            double error=pair.GradePair(pair.finished,a,b,pinned,1.2,true);
            check(error>0 && pair.finished.SequenceEqual(start),"A size jump cannot move pinned vertices");
            pinned[1]=pinned[2]=false;
            pair.GradePair(pair.finished,b,a,pinned,1.2,true);
            check(pair.GradePair(pair.finished,a,b,pinned,1.2,false)<error && pair.finished[1].x>1,
                "Shared edge moves toward the larger cell independent of input order");
            var field=new SortedDictionary<int,double>{{0,1},{1,1.0000001}};
            check(Transfer.GroupSprings(field,2,1)==0 && field[1]!=1,"Small spring field stays exact");
            for(int i=2;i<32768;i++)field.Add(i,1+i*1e-10);
            field.Add(32768,1.0000002);
            double sum=field.Values.Sum(),err=Transfer.GroupSprings(field,32768,2);
            check(err>0 && err<1e-5 && field[32768]==1.0000002 && Math.Abs(field.Values.Sum()-sum)<1e-6,
                "Conserve large spring field and skip secondary plate");
            for(int i=0;i<32768;i++)field[i]=i+1;
            reject(()=>Transfer.GroupSprings(field,32768,2),"Too many stiffness IDs");
            check(!Transfer.MatchesExport(0,1e-18) && !Transfer.MatchesExport(1.00001,1),"Detect lost or changed values");
            var plan=Plan.Parse("plate 1000 .2 .3\ncontour 0 0 20 0 20 18 0 18\nvoid 8 7 15 7 15 11 8 11\nbearing 8 2 8 16 .3\nbearing 6 6 6 6 .5");
            var mesh=plan.Paved;
            for(double x=0;x<20;x+=.5)for(double y=0;y<18;y+=.5)
                if(x<8 || x>=15 || y<7 || y>=11)mesh.Quad(new V(x,y),new V(x+.5,y),new V(x+.5,y+.5),new V(x,y+.5));
            mesh.finished=mesh.nodes.ToArray();
            var collar=new Collar(mesh,new V(8,7));
            var core=collar.Find();
            check(core!=null && core.quads.Count==1328,"Match rectangular seam and preserve opening");
            foreach(bool fine in new[]{false,true})
            {
                var job=collar.Ribbons(core,fine);
                var grid=new Grid(plan,1,true,new Model());
                collar.Grade(job,plan);
                job.Finish(grid,job.finished);
                check(Math.Abs(grid.Area-332)<1e-7 && job.Inspect(plan).Rows.Count==1 &&
                    (fine?job.quads.Count==1328*9:job.quads.Count>1328*4 && job.quads.Count<1328*9),
                    "Conforming graded strips and no interior transitions, fine="+fine);
            }
        }
    }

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
        static void AdaptiveChecks(string root)
        {
            var grid=Grid.Build(Plan.Parse("plate 1000 .2 .3\ncontour 0 0 6 0 6 6 0 6"),.3);
            string start=Path.Combine(root,"adaptive0"),next=Path.Combine(root,"adaptive1");
            Output.Export(grid,start);
            string source=Path.Combine(start,"source.mesh"),mesh=Path.Combine(start,"mesh.lira.txt");
            string moments=Path.Combine(root,"moments.csv");
            string header="case,element,type,section_count,Mx,My,Mxy";
            var records=grid.Cells.Select(q=>"3,"+q.Id+",44,1,"+(q.Id==190?"15":"2")+",1,0").ToArray();
            string[] args={"adapt",source,mesh,mesh,moments,"1","3","2",next};
            File.WriteAllLines(moments,new[]{header}.Concat(records.Skip(1)));
            Reject(()=>Paving.Adapt(args),"Missing plate");
            File.WriteAllLines(moments,new[]{header}.Concat(records).Concat(records.Take(1)));
            Reject(()=>Paving.Adapt(args),"Repeated");
            File.WriteAllLines(moments,new[]{header}.Concat(records));
            var changed=Path.Combine(root,"wrong.mesh");
            File.WriteAllText(changed,"plate 1000 .2 .3\ncontour 2 0 8 0 8 6 2 6");
            args[1]=changed;Reject(()=>Paving.Adapt(args),"contour and previous");
            args[1]=source;Paving.Adapt(args);
            var refined=Reader.Read(Path.Combine(next,"mesh.lira.txt"),Dialect.Lira);
            Test(refined.Elements.All(v=>v.Type==44) && refined.Elements.Count>400 && refined.Elements.Count<1600,
                "Moment-driven local Q4 subdivision");
            var log=File.ReadAllLines(Path.Combine(next,"adaptive.csv")).Skip(1).Select(l=>l.Split(',')).ToArray();
            Test(log.Length==refined.Elements.Count && log.Count(l=>l[1]=="190" && l[5]=="1")==4 &&
                log.Select(l=>l[1]).Distinct().Count()==400,"Adaptive provenance and marked cell split");
            Test(File.Exists(Path.Combine(next,"rounded-review.csv")),"Adaptive solver precision audit");
            Test(File.ReadAllLines(Path.Combine(next,"adaptive-options.csv")).Length==5,
                "Four distinct base options when the patch is clear of bearings and edges");
            Reject(()=>Paving.Adapt(args),"new output");
            string alignedDir=Path.Combine(root,"adaptive-field");
            Paving.Adapt(args.Take(8).Concat(new[]{alignedDir,"--cross-field"}).ToArray());
            var alignedMesh=Reader.Read(Path.Combine(alignedDir,"mesh.lira.txt"),Dialect.Lira);
            Test(refined.Elements.Select(e=>e.Key).SequenceEqual(alignedMesh.Elements.Select(e=>e.Key)) &&
                File.ReadLines(Path.Combine(alignedDir,"directions.csv")).Count()==refined.Elements.Count+1,
                "Align the adaptive winner without changing its element topology");
            using(var form=new AdaptiveForm())Test(form.Controls.Count>=20,"Adaptive desktop controls");
            PrecisionChecks(root);
            TransferChecks(root);
            SpanChecks(root);
            RegularizationChecks(root);
            Paving.StructuredChecks(Test,Reject);
            Reject(()=>Paving.Adapt(args.Take(8).Concat(new[]{Path.Combine(root,"no-opening"),"--structured"}).ToArray()),"four-corner opening");
            foreach(bool russian in new[]{false,true})
            {
                Ui.Russian=russian;
                using(var form=new AdaptiveForm())
                {
                    var modes=form.Controls.OfType<ComboBox>().Single();
                    Test(modes.SelectedIndex==0 && modes.Items.Count==4 &&
                        modes.Items[2].ToString().Contains(russian?"сгущение":"fine check"),"Structured choices and default "+russian);
                    modes.SelectedIndex=3;
                    var autoField=form.Controls.OfType<CheckBox>().Single(b=>b.Name=="CrossField");
                    Test(autoField.Checked && !autoField.Enabled && modes.Text.Contains(russian?"перенос":"rerouting"),
                        "Rerouting selects the field and localized label "+russian);
                    modes.SelectedIndex=1;
                    Test(autoField.Enabled && !autoField.Checked,"Restore field option after rerouting");
                }
            }
            Ui.Russian=false;
        }

        static void WingChecks(string root)
        {
            foreach(int id in new[]{5,245})
            {
                var c=new PlanCase(26026,id);
                var g=Grid.Build(Plan.Parse(c.Text,true),c.Step);
                Test(Near(g.Area,c.Area) && Near(g.Rim,c.Length) &&
                    g.Cells.All(q=>q.MinAngle>=59.99 && q.MaxAngle<=120.01 && q.Ratio<=2.5),
                    "Wing without severe distortions "+id);
                var dir=Path.Combine(root,"wing-"+id);
                Output.Export(g,dir);
                var log=File.ReadAllLines(Path.Combine(dir,"wing-options.csv"));
                var rows=log.Skip(1).Select(a=>a.Split(',')).ToArray();
                Test(rows.Length>=13 && rows.All(r=>r.Length==10) &&
                    rows.Single(r=>r[0]=="1")[1]==g.WingStrategy &&
                    rows.Single(r=>r[0]=="1")[3]=="0","Audited winner at both precisions "+id);
                var valid=rows.Where(r=>r[2]=="valid");
                var first=valid.OrderBy(r=>string.Join("",r.Skip(3).Select(n=>int.Parse(n).ToString("D10"))),
                    StringComparer.Ordinal).First();
                Test(first[0]=="1" && int.Parse(first[9])==g.Cells.Count,"Best valid wing score "+id);
                var again=Grid.Build(Plan.Parse(c.Text,true),c.Step);
                Test(again.WingTrials.SequenceEqual(log) && g.Result.Nodes.SelectMany(v=>v)
                    .SequenceEqual(again.Result.Nodes.SelectMany(v=>v)),"Repeatable wing coordinates "+id);
            }
            Test(Grid.Build(Plan.Parse("plate 1000 .2 .3\ncontour 0 0 6 0 6 6 0 6"),.5).WingTrials==null,
                "No wing search for a rectangular contour");
        }

        static void BendChecks(string root)
        {
            foreach(var c in new[]{new PlanCase(26026,804),new PlanCase(982933,874),
                new PlanCase(982933,479),new PlanCase(982933,859)})
            {
                var g=Grid.Build(Plan.Parse(c.Text,true),c.Step,false,true,repair:true);
                Test(Near(g.Area,c.Area) && Near(g.Rim,c.Length) &&
                    g.Cells.All(q=>q.Scaled>0 && q.Ratio<=2.5),"Former refusal, area and orientation "+c.Key);
                var severe=g.Cells.Where(q=>q.MinAngle<59.99 || q.MaxAngle>120.01).ToArray();
                if(c.Shape=="footprints")
                {
                    Test(severe.Length==0 && g.Result.Notes.Any(n=>n.Contains("Fitted rows rebuilt")),
                        "Recover the rotated face without suppressing validation "+c.Key);
                    g.Input.Paved.InspectFaces(g,null,null,true);
                }
                else if(c.Shape=="ridge")
                {
                    Test(g.CornerBlocks && severe.Length==0 && g.Cells.Where(q=>q.Support).All(q=>q.MinAngle>89.9999),
                        "Three blocks at an obtuse corner preserve orthogonal supports");
                    var target=Path.Combine(root,"corner-blocks");
                    Output.Export(g,target);
                    Test(File.ReadAllLines(Path.Combine(target,"corners.csv")).Length==7 &&
                        Near(EdgeRun.Scan(g).Sum(r=>r.Length),c.Length),"Rebuilt corner inspection and perimeter");
                }
                else Test(severe.Length==1 && severe[0].Border && !severe[0].Support &&
                    g.Result.Notes.Any(n=>n.Contains("Review steep contour corner")) &&
                    g.Cells.Where(q=>q.Support).All(q=>q.MinAngle>89.9999),"Isolate a steep physical corner "+c.Key);
            }
            Reject(()=>Plan.Parse("plate 1000 .2 .3\npolygon 0 0 10 0 10 6 8 8 0 6"),"40 degrees");
            var wing=new PlanCase(26026,5);
            var input=Grid.Build(Plan.Parse(wing.Text,true),wing.Step);
            Test(input.WingStrategy=="structured" && input.WingTrials.Any(r=>r.Contains(",plain,valid,")),
                "Score both the original and the continuous layout at initial generation");
            int count=0,last=0;
            double[] previous=null;
            Paving.ExerciseStudy(input,(level,mesh,sizes)=>{
                Test(level==count++ && mesh.Cells.Count>last && Near(mesh.Area,wing.Area) && Near(mesh.Rim,wing.Length) &&
                    mesh.Cells.All(q=>q.MinAngle>=59.99 && q.MaxAngle<=120.01 && q.Ratio<=1.60000001),
                    "Conforming graded wing L"+level);
                if(previous!=null)Test(sizes.Zip(previous,(a,b)=>a<=.95*b).All(x=>x),"Resolution at every bearing L"+level);
                previous=sizes;last=mesh.Cells.Count;
            });
            Test(count==3,"Complete wing series");
            foreach(var other in new[]{new PlanCase(26026,1),new PlanCase(982933,15)})
            {
                var test=Grid.Build(Plan.Parse(other.Text,true),other.Step);
                double[] h=null;
                Paving.ExerciseStudy(test,(level,mesh,sizes)=>{
                    if(h!=null)Test(sizes.Zip(h,(a,b)=>a<=b*.95).All(ok=>ok),"Adaptive strip coverage "+other.Key+" L"+level);
                    h=sizes;
                });
            }
            var source=Path.Combine(root,"wing-source");
            Output.Export(input,source);
            string path=Path.Combine(source,"mesh.lira.txt"),solver=Path.Combine(source,"solver.txt");
            File.WriteAllText(solver,File.ReadAllText(path).Replace("2;5/","2;5/ 5;1/")+
                "(6/ 55 0 3 1 1/ 152 0 3 2 1/ ) (7/ 1 10/ 2 -7/ )");
            string dest=Path.Combine(root,"wing-selected");
            Paving.StudyLevel(new[]{"study-level",Path.Combine(source,"source.mesh"),path,solver,"1","1","1,3","2",dest});
            var balance=File.ReadAllLines(Path.Combine(dest,"transfer-balance.csv")).Skip(1).Select(a=>a.Split(',')).ToArray();
            Test(Near(Numbers.D(balance.Single(r=>r[2]=="Fz_tf")[5]),3) &&
                balance.All(r=>Near(Numbers.D(r[7]),0)),"Wing remapping preserves force and global moments");
        }

        static void BenchmarkChecks(string root)
        {
            var suite=Enumerable.Range(1,1000).Select(i=>new PlanCase(26026,i)).ToArray();
            Test(suite.Count(c=>c.Holdout)==200 && suite.GroupBy(c=>c.Family)
                .All(g=>g.Count(c=>c.Holdout)*5==g.Count()),"Stratified one-in-five control sample");
            Test(suite.GroupBy(c=>c.Family).Select(g=>g.Count()).OrderBy(x=>x)
                .SequenceEqual(new[]{100,100,200,200,200,200}),"Six benchmark family sizes");
            Test(suite.Select(c=>string.Join("\n",c.Text.Split('\n').Skip(3))).Distinct().Count()==1000,
                "Unique local geometry without IDs, frame or material");
            Test(suite.All(c=>c.Area>0 && c.Length>0 && c.Step>0 && c.Text==new PlanCase(26026,c.Id).Text),
                "Regenerate all cases independently by ID");
            Test(suite[0].Text!=new PlanCase(26027,1).Text && suite[999].Text!=new PlanCase(26027,1000).Text,
                "New seed changes both partitions");
            Test(Near(suite[0].Area,195) && Near(suite[0].Length,56.2),"Independent rectangle area and length");
            Reject(()=>new PlanCase(-1,1),"Invalid benchmark");
            Reject(()=>new PlanCase(0,1001),"Invalid benchmark");
            Reject(()=>Benchmark.Run(root,0,"all",(x,y)=>{},System.Threading.CancellationToken.None),"new output");
            Reject(()=>Benchmark.Run(root,0,"missing",(x,y)=>{},System.Threading.CancellationToken.None),"split");
            foreach(int id in new[]{1,3,6,9,10,805,999})
            {
                var c=suite[id-1];
                var g=Grid.Build(Plan.Parse(c.Text,true),c.Step,false,true,repair:true);
                Test(Near(c.Area,g.Area) && Near(c.Length,g.Rim) && g.Result.Elements.All(e=>e.Type==44),
                    "Benchmark geometry in metres "+c.Key);
                if(id==1)
                {
                    var sizes=new List<int>();
                    Paving.ExerciseStudy(g,(l,mesh,h)=>{
                        sizes.Add(mesh.Cells.Count);
                        Test(h.Length==4 && h.All(x=>x>0 && x<1),"Measured physical band sizes L"+l);
                    });
                    Test(sizes.Count==3 && sizes[0]<sizes[1] && sizes[1]<sizes[2],"Three graded diagnostic levels");
                }
            }
            foreach(bool russian in new[]{true,false})
            {
                Ui.Russian=russian;
                using(var f=new BenchmarkForm())
                {
                    Test(f.Controls.OfType<ComboBox>().Single().Items.Count==3 &&
                        f.Controls.OfType<NumericUpDown>().Single().Value==26026 &&
                        f.Text==(russian?"Испытания сетки":"Mesh benchmark"),"Benchmark UI and seed "+f.Text);
                }
            }
            Ui.Russian=false;
        }

        static void StudyChecks(string root)
        {
            double[] h={1,.8,.5};
            Test(Paving.Stability(h,new double[]{100,95,96},5)=="STABLE","Inclusive symmetric percentage threshold");
            Test(Paving.Stability(h,new double[]{100,80,81},5)=="LAST_STEP_ONLY","One stable step is insufficient");
            Test(Paving.Stability(h,new double[]{100,101,110},5)=="REVIEW","Reject rising peak");
            Test(Paving.Stability(h,new double[3],5)=="NO_SIGNAL","No convergence claim for zero moments");
            Test(Paving.Stability(new double[]{1,.6,.59},new double[]{10,10,10},5)=="INSUFFICIENT_REFINEMENT",
                "Unchanged local resolution blocks agreement");
            string example="transfer-example",dir=Path.Combine(root,"study");
            Directory.CreateDirectory(dir);
            string plan=Path.Combine(dir,"plan.mesh");
            File.WriteAllText(plan,"plate 1000 0.2 0.3\ncontour 0 0 6 0 6 6 0 6\nbearing 3 3 3 3 1.1");
            string[] a={"study-level",plan,Path.Combine(example,"mesh.lira.txt"),Path.Combine(example,"solver.txt"),"1","1","1,1","0",dir+"-rejected"};
            Reject(()=>Paving.StudyLevel(a),"unique bearing");
            a[6]="1";
            for(int i=0;i<3;i++)
            {
                string folder=Path.Combine(dir,"L"+i);a[7]=i.ToString();a[8]=folder;
                Paving.StudyLevel(a);
                var grade=File.ReadAllLines(Path.Combine(folder,"grading.csv")).Skip(1).Select(r=>r.Split(',')).ToArray();
                Test(grade.Length==2 && grade.All(r=>Numbers.D(r[3])<=1.60000001 && Numbers.D(r[5])<=1.50000001 &&
                    r[4]=="0" && r[6]=="0"),"Full and solver precision grading on L"+i);
                string loaded=Path.Combine(folder,"loaded.lira.txt");
                File.Copy(loaded,Path.Combine(folder,"solver.txt"));
                int count=MomentTrend.Records(File.ReadAllText(loaded),1).Count(r=>r[0]=="44");
                using(var writer=new StreamWriter(Path.Combine(folder,"moments.csv")))
                {
                    writer.WriteLine("case,element,type,section_count,Mx,My,Mxy");
                    for(int lc=1;lc<=2;lc++)for(int k=1;k<=count;k++)
                        writer.WriteLine(lc+","+k+",44,1,3,-3,4");
                }
            }
            var args=new[]{"study-check",dir,"5",Path.Combine(dir,"summary.csv")};
            Paving.StudyCheck(args);
            var rows=File.ReadAllLines(args[3]).Skip(1).Select(line=>line.Split(',')).ToArray();
            Test(rows.Length==4 && rows.All(r=>r.Last()=="STABLE" && Near(Numbers.D(r[7]),5) && Near(Numbers.D(r[9]),5)),
                "Two load cases and three levels recover principal magnitude five");
            for(int i=0;i<3;i++)
            {
                string folder=Path.Combine(dir,"L"+i);
                int count=MomentTrend.Records(File.ReadAllText(Path.Combine(folder,"solver.txt")),1).Count(r=>r[0]=="44");
                using(var writer=new StreamWriter(Path.Combine(folder,"shears.csv")))
                {
                    writer.WriteLine("case,element,type,section_count,Qx,Qy");
                    for(int lc=1;lc<=2;lc++)for(int k=1;k<=count;k++)
                        writer.WriteLine(lc+","+k+",44,1,"+(i==2 && lc==2?6:3)+",4");
                }
            }
            var sectionArgs=new[]{"section-check",dir,"5","1",Path.Combine(dir,"sections.csv"),"--refine",a[2],a[3],"-"};
            Paving.SectionCheck(sectionArgs);
            var fixedRows=File.ReadAllLines(sectionArgs[4]).Skip(1).Select(line=>line.Split(',')).ToArray();
            Test(fixedRows.Length==16 && fixedRows.All(r=>r.Length==19),"Point bearing has two fixed diameters and region measures");
            Test(fixedRows.Where(r=>r[2].Contains("line")).All(r=>Near(Numbers.D(r[8]),2.2) && Near(Numbers.D(r[12]),5)),
                "Constant principal and shear fields integrate exactly along coincident edges");
            Test(fixedRows.Count(r=>r.Last()=="REVIEW")==4 && File.ReadAllText(Path.Combine(dir,"L3","shear-targets.txt"))=="1",
                "Shear from a non-reference case selects the refinement band and creates L3");
            var pressure=a.Concat(new[]{"--pressure",a[3]}).ToArray();
            pressure[8]=dir+"-pressure";pressure[7]="0";
            Paving.StudyLevel(pressure);
            Test(File.ReadAllLines(Path.Combine(pressure[8],"study.txt"))[7].StartsWith("pressure:") &&
                File.ReadAllLines(Path.Combine(pressure[8],"pressure-loads.csv")).Length>2,"Pressure projection is opt-in and recorded");
            Test(File.ReadAllLines(Path.Combine(pressure[8],"transfer-balance.csv")).Skip(1).All(r=>Math.Abs(Numbers.D(r.Split(',')[6]))<1e-7),
                "Pressure projection preserves signed totals and first moments");
            var normal=Paving.NormalForces(.6,.8,4,1,-2,3,-4);
            Test(Near(normal[0],.16) && Near(normal[1],-1.4),"Signed normal bending, twisting and shear transformation");
            var reversed=Paving.NormalForces(-.6,-.8,4,1,-2,3,-4);
            Test(Near(normal[0],reversed[0]) && Near(normal[1],-reversed[1]),"Reverse normal changes shear sign only");
            Test(Paving.PeakRisk(h,new[]{10.0,12,16},new[]{3.0,3,3},5)=="POSSIBLE_SINGULARITY" &&
                Paving.PeakRisk(h,new[]{10.0,8,16},new[]{3.0,3,3},5)=="REVIEW","Distinguish growth from an oscillating peak");
            string faces=Path.Combine(dir,"contacts.csv");
            string header="part,kind,case,u1,v1,u2,v2,width_m,force_tf,source_node,contribution_tf\n";
            File.WriteAllText(faces,header+"1,W,1,0.3,0.5,0.7,0.5,0.4,1,3,1\n2,P,2,0.4,0.4,0.6,0.6,0.2,-2,3,-2\n");
            var faceCmd=new[]{"contact-level",pressure[8],a[3],faces,dir+"-faces"};
            Paving.ContactLevel(faceCmd);
            Test(SolvedMesh.Digest(Path.Combine(pressure[8],"mesh.lira.txt"))==SolvedMesh.Digest(Path.Combine(faceCmd[4],"mesh.lira.txt")) &&
                File.ReadAllLines(Path.Combine(faceCmd[4],"contact-weights.csv")).Skip(1).GroupBy(line=>line.Split(',')[0]).All(g=>Near(1,g.Sum(line=>Numbers.D(line.Split(',')[2])))),
                "Frozen mesh and unit contact weights for rotated and straight rectangles");
            Test(File.ReadAllLines(Path.Combine(faceCmd[4],"transfer-balance.csv")).Skip(1).All(r=>Math.Abs(Numbers.D(r.Split(',')[6]))<1e-7),
                "Contact replacement preserves resultant and both first moments");
            var faceLevel=pressure.Take(9).Concat(new[]{"--contacts",a[3],faces}).ToArray();
            faceLevel[8]=dir+"-contact-study";
            Paving.StudyLevel(faceLevel);
            Test(File.ReadAllLines(Path.Combine(faceLevel[8],"study.txt"))[7].StartsWith("contact:") &&
                File.ReadAllLines(Path.Combine(faceLevel[8],"contact-audit.csv")).Length==3,
                "Contact study binds both inputs and records one row per part and case");
            faceCmd[4]=dir+"-bad-face";
            File.WriteAllText(faces,header+"1,C,1,0.2,0.5,0.7,0.5,0.4,1,3,1\n");
            Reject(()=>Paving.ContactLevel(faceCmd),"first moments");
            File.WriteAllText(faces,header+"1,C,1,-0.5,0.5,1.5,0.5,0.4,1,3,1\n");
            Reject(()=>Paving.ContactLevel(faceCmd),"fully covered");
            Test(!Directory.Exists(faceCmd[4]),"Reject clipped and eccentric contacts without an export");
            for(int i=0;i<3;i++)
            {
                string folder=Path.Combine(dir,"L"+i);
                int n=MomentTrend.Records(File.ReadAllText(Path.Combine(folder,"solver.txt")),4).Count();
                using(var sw=new StreamWriter(Path.Combine(folder,"displacements.csv")))
                {
                    sw.WriteLine("load_case_id,node_id,x_raw,y_raw,z_raw");
                    for(int lc=1;lc<=2;lc++)for(int k=1;k<=n;k++)sw.WriteLine(lc+","+k+",0,0,0");
                }
            }
            var signedCmd=new[]{"signed-check",dir,"5","1",Path.Combine(dir,"signed.csv")};
            Paving.SignedCheck(signedCmd);
            var recovered=new[]{"recover-check",dir,"5","1","0.1,0.12",Path.Combine(dir,"recovered.csv")};
            Paving.RecoveryCheck(recovered);
            Test(File.ReadAllLines(recovered[5]).Count(line=>line.Contains("_all_contours,"))==4,"Separate all-offset gates per case for raw and recovered shears");
            recovered[4]="0.1,0.1";
            Reject(()=>Paving.RecoveryCheck(recovered),"different positive");
            Reject(()=>Paving.WallVolume(new[]{"wall-volume",dir,"2","-1",dir}),"layer spacing");
            var signedRows=File.ReadAllLines(signedCmd[4]).Skip(1).Select(line=>line.Split(',')).ToArray();
            Test(signedRows.Count(r=>r[2].StartsWith("Mn_"))==4 && signedRows.Count(r=>r[2]=="box_error")==2,"Two signed diameters and independent control perimeter per case");
            string shearFile=Path.Combine(dir,"L2","shears.csv");
            File.AppendAllText(shearFile,"1,1,44,1,3,4\n");
            sectionArgs[4]=Path.Combine(dir,"bad-section.csv");
            Reject(()=>Paving.SectionCheck(sectionArgs),"repeated shear");
            Test(!File.Exists(sectionArgs[4]),"Invalid shear table cannot publish a check");
            Reject(()=>Paving.StudyCheck(args),"new comparison file");
            args[3]=Path.Combine(dir,"invalid.csv");
            string target=Path.Combine(dir,"L1","moments.csv");
            File.AppendAllText(target,"1,1,44,1,3,-3,4\n");
            Reject(()=>Paving.StudyCheck(args),"repeated result");
            File.AppendAllText(Path.Combine(dir,"L0","source.mesh"),"\n");
            Reject(()=>Paving.StudyCheck(args),"export changed");
            Test(!File.Exists(args[3]),"Invalid series creates no result file");
            using(var form=new StudyForm(plan,a[2],a[3],"",1,1))
                Test(form.Controls.OfType<NumericUpDown>().Single().Value==5 && form.Controls.Find("Bearings",true).Length==1,
                    "Desktop local convergence threshold and selector");
        }

        static void FieldChecks(string root)
        {
            double rad=Math.PI/180;
            Test(Near(Paving.CrossField.Wrap(89*rad),-rad) && Near(Paving.CrossField.Wrap(-88*rad),2*rad) &&
                Near(Paving.CrossField.Wrap(180*rad),0),"Cross-field wrap preserves quarter-turn equivalence");
            string block="plate 1000 .2 .3\ncontour 0 0 8 0 8 8 0 8\n";
            Reject(()=>Plan.Parse(block+"cross-field 1"),"without arguments");
            Reject(()=>Plan.Parse(block+"cross-field\ncross-field"),"once");
            Reject(()=>Plan.Parse(Base+"cross-field"),"contour plan");
            var plain=Grid.Build(Plan.Parse(block),.5);
            var aligned=Grid.Build(Plan.Parse(block+"cross-field"),.5);
            Test(plain.Field==null && aligned.Field!=null && plain.Result.Nodes.SelectMany(v=>v).SequenceEqual(
                aligned.Result.Nodes.SelectMany(v=>v)),"No drift in an orthogonal mesh");
            var guided=Grid.Build(Plan.Parse(block+"bearing 1 1 7 5 .8\ncross-field"),.5);
            Test(guided.Cells.Any(c=>Math.Abs(guided.Field.Target(c.Id-1))>10*rad),"Finite wall steers the local field");
            foreach(string file in new[]{"wings.mesh","faces.mesh"})
            {
                var p=Plan.Load(file,"plan");double spacing=file=="wings.mesh"?.3:.2;
                var original=Grid.Build(p,spacing);
                var other=Plan.Load(file,"plan");other.EnableCross();
                var g=Grid.Build(other,spacing);
                var dir=Path.Combine(root,file+"-field");
                Output.Export(g,dir);
                var table=File.ReadAllLines(Path.Combine(dir,"field-check.csv")).Skip(1).Select(s=>s.Split(',')).ToArray();
                Test(table.Length==2 && Enumerable.Range(1,5).All(i=>Numbers.D(table[1][i])<=Numbers.D(table[0][i])) &&
                    Numbers.D(table[1][2])<Numbers.D(table[0][2]) && int.Parse(table[1][6])>0,"Field, turns and shape guards "+file);
                Test(Near(original.Area,g.Area) && Near(original.Rim,g.Rim) && original.Result.Elements.Select(t=>t.Key)
                    .SequenceEqual(g.Result.Elements.Select(t=>t.Key)),"Preserve connectivity and area "+file);
                var owners=new Dictionary<Tuple<int,int>,int>();
                foreach(var e in original.Result.Elements)
                {
                    int[] t={e.Nodes[0],e.Nodes[1],e.Nodes[3],e.Nodes[2]};
                    for(int i=0;i<4;i++)
                    {
                        int a=t[i],b=t[(i+1)%4];var edge=Tuple.Create(Math.Min(a,b),Math.Max(a,b));
                        int n;owners.TryGetValue(edge,out n);owners[edge]=n+1;
                    }
                }
                Test(owners.Where(e=>e.Value==1).All(e=>new[]{e.Key.Item1,e.Key.Item2}.All(i=>
                    original.Result.Nodes[i-1].SequenceEqual(g.Result.Nodes[i-1]))),"Exact rim and hole coordinates "+file);
                Test(File.ReadLines(Path.Combine(dir,"directions.csv")).Count()==g.Cells.Count+1 &&
                    File.Exists(Path.Combine(dir,"directions.png")) && Plan.Load(Path.Combine(dir,"source.mesh"),"plan").Cross,
                    "Reproducible field export "+file);
            }
        }

        static void FootprintChecks(string root)
        {
            string block="plate 1000 .2 .3\ncontour 0 0 8 0 8 8 0 8\n";
            var plan=Plan.Load("faces.mesh","plan",true);
            var g=Grid.Build(plan,.2);
            Test(Near(g.Area,136) && g.Result.Supports.Count==0 && g.Result.Loads.Count==0 &&
                g.Cells.All(c=>!c.Review && c.Scaled>0) && g.Result.Elements.All(e=>e.Type==44),
                "Structured contact example with crossing walls, opening and rotated pier");
            string dir=Path.Combine(root,"faces");
            Output.Export(g,dir);
            var report=File.ReadAllLines(Path.Combine(dir,"faces.csv")).Skip(1).Select(s=>s.Split(',')).ToArray();
            double[] expected={2,2.8,1.6,.16,.48,.16};
            Test(report.Length==6 && report.Select((r,i)=>Near(Numbers.D(r[3]),expected[i]) &&
                Near(Numbers.D(r[7]),Numbers.D(r[8])) && r[9]=="1" && r[10]=="1" && r[5]=="0").All(x=>x),
                "Independent area, face perimeter and both centre axes");
            var before=File.ReadAllLines(Path.Combine(dir,"face-edges.csv")).Skip(1).Select(s=>s.Split(',')).ToArray();
            Test(before.Where(r=>r[0]=="5" && r[1]=="side1").All(r=>Near(Math.Abs((Numbers.D(r[7])-Numbers.D(r[5]))/
                (Numbers.D(r[6])-Numbers.D(r[4]))),Math.Tan(25*Math.PI/180))) &&
                before.Any(r=>r[0]=="5" && r[1]=="side1"),"Pier angle measured independently of rotated world frame");
            Test(g.Result.Nodes.Any(a=>a.Zip(plan.World(10,5),(x,y)=>Near(x,y)).All(x=>x)),
                "Preserve exact centre node on pier");
            var tilted=Grid.Build(Plan.Parse(block+"column-face 15 4 4 .4 .8 -30"),.2);
            Test(tilted.Cells.Any(c=>c.Support) && Near(tilted.Area,64),"Independently rotated column");
            var wall=Grid.Build(Plan.Parse(block+"wall-face 18 3 3.9 5 4.1 .4"),.2);
            Test(wall.Cells.Any(c=>c.Support) && Near(wall.Area,64),"Oblique wall with straight end caps");
            var slab=Grid.Build(Plan.Parse(Base+"opening 2 1 3 2\ncolumn-face 9 1 1 .4 .4 0",true),.2);
            Test(Near(slab.Area,11) && slab.Cells.Any(c=>c.Support),"Rectangular plan and opening with face constraints");
            Reject(()=>Plan.Parse(block+"wall-face 1 1 1 1 1 .3"),"Face dimensions");
            Reject(()=>Plan.Parse(block+"column-face 1 1 1 1 1 0\npier-face 1 3 3 1 1 0"),"unique face");
            Reject(()=>Plan.Parse(block+"column-face 1 2 2 .3 .4 NaN"),"numeric");
            Reject(()=>Plan.Parse(block+"column-face 1 2 2 .3 .4 400"),"face angle");
            Reject(()=>Grid.Build(Plan.Parse(block+"pier-face 1 .2 .2 1 .4 35"),.2),"clearance");
            Reject(()=>Grid.Build(Plan.Parse(block+"void 2 2 4 2 4 4 2 4\ncolumn-face 1 2 2 .4 .4 0"),.2),"Unfitted face");
            Reject(()=>Grid.Build(Plan.Parse(block+"column-face 1 0 4 .4 .4 0"),.2),"Unfitted face");
            Reject(()=>Grid.Build(Plan.Parse(block+"column-face 1 1 1 .4 .4 0\ncolumn-face 2 1.0001 3 .4 .4 0"),.2),"Conflicting face");
            var bare=Grid.Build(Plan.Parse(block),.5);
            string raw=Path.Combine(root,"bare"),trace=Path.Combine(root,"trace.mesh"),audit=Path.Combine(root,"contact-audit");
            Output.Export(bare,raw);
            File.WriteAllText(trace,block+"pier-face 24 4 4 1.2 .4 25\ncolumn-face 25 0 2 .4 .4 0");
            string q4=Path.Combine(raw,"mesh.lira.txt");
            string[] cmd={"contact-check",trace,q4,q4,"1",audit};
            Paving.ContactCheck(cmd);
            var aRows=File.ReadAllLines(Path.Combine(audit,"faces.csv")).Skip(1).Select(r=>r.Split(',')).ToArray();
            Test(Near(Numbers.D(aRows[0][3]),.48) && int.Parse(aRows[0][5])>0 && aRows[0][10]=="0" &&
                Near(Numbers.D(aRows[1][3]),.08) && aRows[1][10]=="0","Clip rotated and edge footprints on an independent grid");
            Reject(()=>Paving.ContactCheck(cmd),"new output");
            string mesh=Path.Combine(dir,"mesh.lira.txt"),source=Path.Combine(dir,"source.mesh");
            string values=Path.Combine(root,"face-results.csv"),dst=Path.Combine(root,"nested-faces");
            File.WriteAllLines(values,new[]{"case,element,type,section_count,Mx,My,Mxy"}.Concat(
                g.Cells.Select(e=>"1,"+e.Id+",44,1,"+(e.Id==100?"50":"3")+",4,0")));
            string[] args={"adapt",source,mesh,mesh,values,"1","1","2",dst};
            var job=Paving.Adapt(args);
            Test(job.Quads>g.Cells.Count && File.ReadLines(Path.Combine(dst,"faces.csv")).Skip(1).All(r=>r.EndsWith(",1,1")) &&
                File.ReadLines(Path.Combine(dst,"input-face-moments.csv")).Count()==7,"Moment refinement retains fitted rows");
            string compare=Path.Combine(root,"matched-faces.csv");
            Paving.CompareSupports(new[]{"face-moments",source,mesh,mesh,values,mesh,mesh,values,"1","1",compare});
            Test(File.ReadLines(compare).Skip(1).All(r=>r.EndsWith(",0,0")) &&
                File.ReadLines(compare).Skip(1).Any(r=>Near(Numbers.D(r.Split(',')[6]),4)),"Integrate principal moments over fixed faces");
            string example="transfer-example",fitted=Path.Combine(root,"direct-faces.mesh"),direct=Path.Combine(root,"direct-faces");
            File.WriteAllText(fitted,File.ReadAllText(Path.Combine(example,"source.mesh"))+"\ncolumn-face 10 3 3 1 1 0");
            var loaded=Paving.Adapt(new[]{"adapt",fitted,Path.Combine(example,"mesh.lira.txt"),Path.Combine(example,"solver.txt"),
                Path.Combine(example,"moments.csv"),"1","1","2",direct,"--transfer","--original",Path.Combine(example,"original.txt")});
            Test(loaded.Direct && File.Exists(Path.Combine(direct,"loaded.lira.txt")) &&
                File.ReadLines(Path.Combine(direct,"face-loads.csv")).Skip(1).First()=="1,10,column,1,25,169,9,169,160",
                "Project original forces, springs and restraints through nested face rows");
            var withField=direct+"-field";
            Paving.Adapt(new[]{"adapt",fitted,Path.Combine(example,"mesh.lira.txt"),Path.Combine(example,"solver.txt"),
                Path.Combine(example,"moments.csv"),"1","1","2",withField,"--transfer","--original",Path.Combine(example,"original.txt"),"--cross-field"});
            var initialMesh=Reader.Read(Path.Combine(example,"mesh.lira.txt"),Dialect.Lira);
            var movedMesh=Reader.Read(Path.Combine(withField,"mesh.lira.txt"),Dialect.Lira);
            Test(initialMesh.Nodes.All(a=>movedMesh.Nodes.Any(b=>a.SequenceEqual(b))) &&
                File.ReadAllLines(Path.Combine(direct,"face-loads.csv")).SequenceEqual(File.ReadAllLines(Path.Combine(withField,"face-loads.csv"))),
                "Cross field retains original nodes and fixed-face transfer totals");
        }

        static void RegularizationChecks(string root)
        {
            foreach(int n in new[]{12,18})
            {
                var loop=Enumerable.Range(0,n).ToArray();
                var inside=Enumerable.Range(n,n==12?6:11).ToList();
                var cells=Paving.StripCells(loop,inside);
                var edges=cells.SelectMany(q=>Enumerable.Range(0,4).Select(j=>Tuple.Create(q[j],q[(j+1)%4]))).ToList();
                Test(cells.Length==(n==12?11:19) && cells.All(q=>q.Distinct().Count()==4) &&
                    cells.SelectMany(q=>q).Distinct().Count()==n+inside.Count,"Use every node in the "+n+"-edge Q4 template");
                Test(loop.All(i=>edges.Remove(Tuple.Create(i,(i+1)%n))) && edges.Distinct().Count()==edges.Count &&
                    edges.All(e=>edges.Contains(Tuple.Create(e.Item2,e.Item1))),"Directed seam and paired interior edges for loop "+n);
                Test(Enumerable.Range(1,n==12?3:5).All(i=>cells.Count(q=>q.Contains(i))==2),
                    "Two quads per intermediate straight boundary vertex for loop "+n);
            }
            string start=Path.Combine(root,"span-source");
            string plan=Path.Combine(start,"source.mesh"),mesh=Path.Combine(start,"mesh.lira.txt");
            string skew=Path.Combine(root,"mild.lira.txt");
            File.WriteAllText(skew,File.ReadAllText(mesh).Replace("\n1.58 1.555 0/","\n1.55 1.54 0/"));
            string dest=Path.Combine(root,"mild-result");
            string[] args={"adapt",plan,skew,skew,Path.Combine(root,"span-load.csv"),"1","1","2",dest};
            var report=Paving.Adapt(args);
            var counts=File.ReadLines(Path.Combine(dest,"review-counts.csv")).Skip(1).Select(r=>r.Split(',')).ToArray();
            Test(report.PriorReview>report.TotalReview && report.PriorReview==counts.Sum(r=>int.Parse(r[1])) &&
                report.TotalReview==counts.Sum(r=>int.Parse(r[2])),"Reduce review flags with unchanged thresholds");
            Test(counts.Take(2).All(r=>int.Parse(r[1])>=int.Parse(r[2])) &&
                File.ReadAllLines(Path.Combine(dest,"rounded-review.csv")).Length==1,"Guard rim and bearing counts and rounded severity");
            var moves=File.ReadLines(Path.Combine(dest,"regularized-nodes.csv")).Skip(1).Select(l=>l.Split(',')).ToArray();
            Test(moves.Length>0 && moves.All(r=>Numbers.D(r[1])>0 && Numbers.D(r[1])<6 && Numbers.D(r[2])>0 &&
                Numbers.D(r[2])<6 && Math.Abs(Numbers.D(r[1])-.25)>1e-8),"Keep the boundary and bearing centreline fixed");
            Ui.Russian=true;
            try{Test(report.Describe().Contains("до и после"),"Russian regularization summary");}
            finally{Ui.Russian=false;}
            Test(File.ReadAllLines(Path.Combine(root,"span-no-repair","regularized-nodes.csv")).Length==1,
                "Skip regularization when a severe bearing defect remains");
        }

        static void SpanChecks(string root)
        {
            // Deliberately skew a single interior node away from the peak.
            // The input has no springs or loads. A separate case locks the defect.
            string start=Path.Combine(root,"span-source");
            var g=Grid.Build(Plan.Parse("plate 1000 .2 .3\ncontour 0 0 6 0 6 6 0 6\nbearing .25 0 .25 6 .1"),.25);
            Output.Export(g,start);
            var mesh=Path.Combine(start,"mesh.lira.txt");
            string initial=File.ReadAllText(mesh);
            string skewed=initial.Replace("\n1.5 1.5 0/","\n1.58 1.555 0/");
            Test(initial!=skewed,"Construct a skewed interior fan on a square plate");
            File.WriteAllText(mesh,skewed);
            string csv=Path.Combine(root,"span-load.csv");
            File.WriteAllLines(csv,new[]{"case,element,type,section_count,Mx,My,Mxy"}.Concat(g.Cells.Select(
                c=>"1,"+c.Id+",44,1,"+(c.Id==450?"20":"1")+",0,0")));
            string[] args={"adapt",Path.Combine(start,"source.mesh"),mesh,mesh,csv,"1","1","2",Path.Combine(root,"span-result")};
            var result=Paving.Adapt(args);
            Test(result.BeforeSpan>0 && result.Span==0 && result.Bearing+result.Rim==0,"Clear severe span flags without moving them to protected regions");
            var moves=File.ReadLines(Path.Combine(args[8],"span-moves.csv")).Skip(1).Select(s=>s.Split(',')).ToArray();
            Test(moves.Length>0 && moves.All(r=>Numbers.D(r[1])>.35 && Numbers.D(r[1])<6 &&
                Numbers.D(r[2])>0 && Numbers.D(r[2])<6 && Numbers.D(r[5])<62.51),"Bound corrections and fix bearing and rim nodes");
            var model=Reader.Read(Path.Combine(args[8],"mesh.lira.txt"),Dialect.Lira);
            Test(model.Elements.All(e=>e.Type==44) && File.ReadAllLines(Path.Combine(args[8],"rounded-review.csv")).Length==1,
                "Only Q4 elements after span repair and five-place rounding");
            var before=File.ReadAllLines(Path.Combine(args[8],"span-before-rounded.csv"));
            Test(before.Length==result.BeforeSpan+1 && before.Skip(1).All(r=>r.Contains(",span,")),"Archive the original failed cells");
            string locked=Path.Combine(root,"span-locked.mesh");
            File.WriteAllText(locked,File.ReadAllText(args[1])+"\nbearing 1.58 1.555 1.58 1.555 .05\n");
            args[1]=locked;args[8]=Path.Combine(root,"span-no-repair");
            var fixedResult=Paving.Adapt(args);
            Test(fixedResult.Bearing>0 && File.ReadAllLines(Path.Combine(args[8],"span-moves.csv")).Length==1,
                "Leave protected defects visible instead of moving a bearing");
        }

        static void TransferChecks(string root)
        {
            string path=Path.Combine(root,"transferred"),dir="transfer-example";
            string file=Path.Combine(dir,"solver.txt");
            string[] args={"adapt",Path.Combine(dir,"source.mesh"),Path.Combine(dir,"mesh.lira.txt"),
                file,Path.Combine(dir,"moments.csv"),"1","1","2",path,"--transfer"};
            var summary=Paving.Adapt(args);
            Test(summary.Transferred && summary.Describe().Contains("loaded.lira.txt"),"Opt-in adaptive transfer output");
            string text=File.ReadAllText(Path.Combine(path,"loaded.lira.txt"));
            var pts=MomentTrend.Records(text,4).Select(a=>a.Select(Numbers.D).ToArray()).ToArray();
            var fe=MomentTrend.Records(text,1).ToArray();
            var props=MomentTrend.Records(text,3).ToDictionary(a=>a[0]);
            var values=MomentTrend.Records(text,7).ToDictionary(a=>a[0],a=>Numbers.D(a[1]));
            Test(fe.Count(q=>q[0]=="44")==summary.Quads+1 && fe.Count(q=>q[0]=="44" && q[1]=="2")==1 &&
                props["1"][6]=="2.5","Preserve the independent second slab and material density");
            var springs=fe.Where(r=>r[0]=="56").ToDictionary(r=>int.Parse(r[2])-1,r=>Numbers.D(props[r[1]][3]));
            Test(springs.Count==pts.Length-4 && springs.Values.All(k=>k>0) && Near(springs.Values.Sum(),3600),
                "Uniform vertical field covers the new nodes and preserves total Kz");
            // Integrate the bilinear shape functions independently at 2x2 Gauss points.
            var integral=new double[pts.Length];
            double[] stations={.5-.5/Math.Sqrt(3),.5+.5/Math.Sqrt(3)};
            foreach(var r in fe.Where(x=>x[0]=="44" && x[1]=="1"))
            {
                var ids=r.Skip(2).Select(v=>int.Parse(v)-1).ToArray();
                foreach(double u in stations)foreach(double v in stations)
                {
                    var a=pts[ids[0]];var b=pts[ids[1]];var c=pts[ids[2]];var d=pts[ids[3]];
                    Func<int,double> du=j=>(1-v)*(b[j]-a[j])+v*(d[j]-c[j]);
                    Func<int,double> dv=j=>(1-u)*(c[j]-a[j])+u*(d[j]-b[j]);
                    double jac=du(0)*dv(1)-du(1)*dv(0);
                    var shape=new[]{(1-u)*(1-v),u*(1-v),(1-u)*v,u*v};
                    for(int i=0;i<4;i++)integral[ids[i]]+=25*jac*shape[i];
                }
            }
            Test(springs.All(kv=>Near(integral[kv.Key],kv.Value)),"Q4 tributary stiffness agrees with Gauss integration");
            var fix=MomentTrend.Records(text,5).Select(r=>Numbers.Words(pts[int.Parse(r[0])-1])+" "+string.Join(" ",r.Skip(1))).ToArray();
            Test(fix.Length==4 && fix.Contains("3 1 0 2") && fix.Contains("8 0 0 1 2"),"Preserve interior and secondary plate restraint coordinates and axes");
            var totals=new double[2,3];
            foreach(var r in MomentTrend.Records(text,6))
            {
                int lc=int.Parse(r[4])-1;var p=pts[int.Parse(r[0])-1];double f=values[r[3]];
                totals[lc,0]+=f;totals[lc,1]+=p[1]*f;totals[lc,2]-=p[0]*f;
            }
            Test(Near(totals[0,0],180) && Near(totals[0,1],507) && Near(totals[0,2],-515),"Repeated nodal forces and global first moments");
            Test(Near(totals[1,0],10) && Near(totals[1,1],-20) && Near(totals[1,2],-50),"Opposite signed forces in a non-controlling load case");
            var map=File.ReadAllLines(Path.Combine(path,"transfer-map.csv")).Skip(1).Select(a=>a.Split(',')).GroupBy(r=>r[0]).ToArray();
            Test(map.Length==173 && map.Any(g=>g.Count()==4) && map.All(g=>g.All(a=>Numbers.D(a[2])>=0) &&
                Near(g.Sum(a=>Numbers.D(a[2])),1)),"Nonnegative interpolation with partition of unity");
            Test(File.ReadAllLines(Path.Combine(path,"transfer-balance.csv")).Length==15,"Separate case and spring balances per property");
            var forces=File.ReadLines(Path.Combine(path,"transfer-forces.csv")).Skip(1).Select(a=>a.Split(',')).ToArray();
            Test(forces.GroupBy(r=>r[0]+"-"+r[2]).All(g=>Near(g.Sum(r=>Numbers.D(r[10])),Numbers.D(g.First()[9]))) &&
                forces.GroupBy(r=>r[0]+"-"+r[3]).All(g=>Near(g.Sum(r=>Numbers.D(r[10])),Numbers.D(g.First()[11]))),
                "Per-node contribution ledger reproduces both ends of each transfer");
            using(var form=new AdaptiveForm())
            {
                var box=form.Controls.OfType<CheckBox>().Single(b=>b.Name=="TransferLoads");
                Test(!form.Controls.OfType<CheckBox>().Single(b=>b.Name=="CrossField").Checked,"Adaptive field opt-in");
                Test(!box.Checked && box.Text.Contains("vertical nodal forces"),"Geometry-only default in the desktop app");
                box.Checked=true;
                Test(form.Controls.OfType<Label>().Any(l=>l.Text.Contains("All load cases")),"Desktop transfer scope hint");
                var original=form.Controls.OfType<TextBox>().Single(t=>t.AccessibleName=="Original loads (optional)");
                original.Text="original.txt";
                Test(original.Enabled && form.Controls.OfType<Label>().Any(l=>l.Text.Contains("original LIRA TXT")),"Direct input mode in the desktop app");
                box.Checked=false;
                Test(!original.Enabled,"Disable original forces when transfer is off");
            }
            OriginalChecks(root,args);
            string source=File.ReadAllText(file);
            args[3]=Path.Combine(root,"invalid-transfer.txt");args[8]=Path.Combine(root,"refused");
            Action<string,string> refuse=(s,why)=>{
                File.WriteAllText(args[3],s);
                Reject(()=>Paving.Adapt(args),why);
            };
            refuse(source.Replace("1 0 3 1 1/","1 0 2 1 1/"),"vertical nodal forces only");
            refuse(source.Replace("3 0 0 25 ","3 0 0 15 "),"not uniform");
            refuse(source.Replace("56 5 1/",""),"Incomplete spring");
            refuse(source.Replace("56 5 1/","56 5 1/56 5 1/"),"Duplicate or invalid vertical");
            refuse(source.Replace("3 0 0 25 ","3 0 1 25 "),"positive vertical");
            refuse(source.Replace("44 2 170 ","44 2 1 "),"separate nodes");
            refuse(source.Replace("44 2 170 ","42 2 170 "),"Transfer requires Q4");
            refuse(source.Replace("M 1 CM","M 100 CM"),"metre and tonne-force");
            refuse(source+"(10/ 1 2 3/)\n","Unsupported or duplicate");
            refuse(source.Replace("1 0 3 1 1/","1 0 3 999 1/"),"Invalid load case");
            Test(!Directory.Exists(args[8]),"No partial transfer folder on rejection");
            File.WriteAllLines(args[3],source.Split('\n').Where(s=>!s.StartsWith("56 ")));
            args[8]=Path.Combine(root,"no-springs");
            Paving.Adapt(args);
            Test(MomentTrend.Records(File.ReadAllText(Path.Combine(args[8],"loaded.lira.txt")),1).All(r=>r[0]=="44"),
                "Do not invent springs on a plate without a foundation field");
            args[9]="--unknown";
            Reject(()=>Paving.Adapt(args),"smart-mesher adapt");
        }

        static void OriginalChecks(string root,string[] basis)
        {
            string original=Path.Combine("transfer-example","original.txt");
            string[] args=basis.Concat(new[]{"--original",original}).ToArray();
            args[8]=Path.Combine(root,"direct");
            var summary=Paving.Adapt(args);
            Test(summary.Direct && summary.Describe().Contains("Direct transfer"),"Direct projection from a different source mesh");
            Func<string,string[]> lines=name=>File.ReadAllLines(Path.Combine(args[8],name)).Skip(1).ToArray();
            var ledger=lines("transfer-forces.csv").Select(s=>s.Split(',')).ToArray();
            Test(ledger.Where(r=>r[1]=="1").All(r=>r[12]=="original" && int.Parse(r[2])<=9)
                && ledger.Where(r=>r[1]=="2").All(r=>r[12]=="current"),"Distinct force provenance for each plate");
            Test(Near(ledger.Where(r=>r[0]=="1" && r[1]=="1" && r[2]=="5").Sum(r=>Numbers.D(r[10])),169)
                && Near(ledger.Where(r=>r[0]=="1").Sum(r=>Numbers.D(r[10])),180),"Anchor loads replace the previous distribution exactly once");
            Test(lines("transfer-balance.csv").All(r=>Near(Numbers.D(r.Split(',')[6]),0)),"All direct load cases and springs balance");
            Test(lines("projection-delta.csv").Any(r=>Math.Abs(Numbers.D(r.Split(',')[6]))>1),"Detect local redistribution despite identical resultants");
            var supports=lines("support-loads.csv");
            Test(supports.Length==2 && Near(Numbers.D(supports[0].Split(',')[7]),169),"Direct nodal force in the bearing band");
            var region=lines("input-support-moments.csv").Single().Split(',');
            Test(Near(Numbers.D(region[8]),4.2) && Near(Numbers.D(region[9]),1+49*.175/4.2)
                && Near(Numbers.D(region[10]),50),"Exact partial-cell area and moment mean for a straight strip");
            Test(File.ReadAllLines(Path.Combine(args[8],"transfer.txt")).Any(l=>l.Contains(SolvedMesh.Digest(original))),"Fingerprint the immutable load source");
            var other=Path.Combine(root,"double-moments.csv");
            File.WriteAllLines(other,File.ReadAllLines(args[4]).Select(r=>r.Replace(",50,0,0",",100,0,0")));
            var compare=new[]{"support-check",args[1],args[2],args[3],args[4],args[2],args[3],other,"1","1",Path.Combine(root,"bearing.csv")};
            Paving.CompareSupports(compare);
            var delta=File.ReadAllLines(compare[10])[1].Split(',');
            Test(Near(Numbers.D(delta[17]),50*.175/4.2) && Near(Numbers.D(delta[18]),50),"Compare bearing peaks and clipped means between two solves");
            Reject(()=>Paving.CompareSupports(compare),"new comparison file");
            args[8]=Path.Combine(root,"reject-direct");args[11]=Path.Combine(root,"bad-original.txt");
            string source=File.ReadAllText(original);
            Action<string,string> refuse=(s,why)=>{File.WriteAllText(args[11],s);Reject(()=>Paving.Adapt(args),why);};
            refuse(source.Replace("2 169/","2 170/"),"force or moment totals");
            refuse(source.Replace("5 0 3 2 1/","6 0 3 2 1/"),"force or moment totals");
            refuse(source.Replace("3 3 0/","8 3 0/"),"Invalid original quadrilateral");
            refuse(source.Replace("1000 0.2","2000 0.2"),"Original plate material");
            refuse(source.Replace("6 6 0/","6.1 6 0/"),"contour and previous");
            Test(!Directory.Exists(args[8]),"Reject incompatible original models without partial export");
        }

        static void PrecisionChecks(string root)
        {
            var grid=Grid.Build(Plan.Parse("plate 1000 .2 .3\nframe 14.233752 -8.121724 0 31\n"+
                "contour 0 0 1 0 1 1 0 1\nbearing .5 0 .5 1 .18"),.05);
            string start=Path.Combine(root,"fine-start"),next=Path.Combine(root,"fine-adapted");
            Output.Export(grid,start);
            string mesh=Path.Combine(start,"mesh.lira.txt"),values=Path.Combine(root,"fine.csv");
            File.WriteAllLines(values,new[]{"case,element,type,section_count,Mx,My,Mxy"}.Concat(
                grid.Cells.Select(c=>"1,"+c.Id+",44,1,"+(c.Id==190?"15":"2")+",1,0")));
            string[] args={"adapt",Path.Combine(start,"source.mesh"),mesh,mesh,values,"1","1","2",next};
            var summary=Paving.Adapt(args);
            var table=File.ReadAllLines(Path.Combine(next,"adaptive-options.csv")).Skip(1)
                .Select(s=>s.Split(',').Select(int.Parse).ToArray()).ToArray();
            var chosen=table.Single(a=>a[0]==1);
            Test(table.Length>4 && table.Any(a=>a[3]==1) && table.Length==summary.Layouts,
                "Try additional bearing-aware transition layouts");
            Test(table.Any(a=>a[5]>0),"Adjust nodes on a rotated fine mesh at solver precision");
            Test(chosen==table.OrderBy(a=>a[6]).ThenBy(a=>a[7]).ThenBy(a=>a[9]).ThenBy(a=>a[10])
                .ThenBy(a=>a[8]).ThenBy(a=>a[12]).ThenBy(a=>a[13]).ThenBy(a=>a[14]).ThenBy(a=>a[4]).First(),
                "Choose severe rim and bearing counts before span and review counts");
            var final=Reader.Read(Path.Combine(next,"mesh.lira.txt"),Dialect.Lira);
            Test(grid.Result.Nodes.Where((p,i)=>grid.Result.Elements.Where(e=>e.Nodes.Contains(i+1)).Count()<4)
                .All(p=>final.Nodes.Any(q=>Near(p[0],q[0]) && Near(p[1],q[1]))),"Keep all original rim coordinates");
            var flags=new List<int>();
            for(int i=0;i<final.Elements.Count;i++)
            {
                var ids=final.Elements[i].Nodes;
                var p=new[]{0,1,3,2}.Select(j=>final.Nodes[ids[j]-1].Select(v=>Math.Round(v,5)).ToArray()).ToArray();
                double lo=double.MaxValue,hi=0;bool severe=false;
                for(int j=0;j<4;j++)
                {
                    var a=p[j];var b=p[(j+1)%4];var c=p[(j+3)%4];
                    double x=b[0]-a[0],y=b[1]-a[1],u=c[0]-a[0],v=c[1]-a[1];
                    double ab=Math.Sqrt(x*x+y*y),ac=Math.Sqrt(u*u+v*v);
                    if(x*v<=y*u)throw new Exception("Inverted rounded cell");
                    lo=Math.Min(lo,ab);hi=Math.Max(hi,ab);
                    if(Math.Abs(x*u+y*v)>Math.Cos(59.99*Math.PI/180)*ab*ac)severe=true;
                }
                if(severe || hi>2.5*lo)flags.Add(i+1);
            }
            Test(flags.SequenceEqual(File.ReadAllLines(Path.Combine(next,"rounded-review.csv"))
                .Skip(1).Select(s=>int.Parse(s.Split(',')[0]))),"Independent rounded angle and aspect check by element ID");
            Test(summary.Rim+summary.Bearing+summary.Span==flags.Count && summary.Review==chosen[12]+chosen[13]
                && final.Elements.Count==summary.Quads,"Adaptive summary uses disjoint regions");
            Ui.Russian=true;
            try{Test(summary.Describe().Contains("в пролёте"),"Russian precision summary");}
            finally{Ui.Russian=false;}
            args[8]=Path.Combine(root,"fine-repeat");
            Paving.Adapt(args);
            Test(new[]{"mesh.lira.txt","adaptive-options.csv","rounded-review.csv"}.All(file=>
                File.ReadAllBytes(Path.Combine(next,file)).SequenceEqual(File.ReadAllBytes(Path.Combine(args[8],file)))),
                "Repeatable candidate ordering and rounded repairs");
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
            var inspected=File.ReadLines(Path.Combine(path,"edge-inspection.csv")).Skip(1).Select(line=>line.Split(',')).GroupBy(r=>r[0]);
            Test(inspected.Count()==3 && inspected.All(group=>group.First()[1]=="1"),"Restart edge ranking on each level");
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
            Reject(()=>Grid.Build(stack,.6,repair:true),"nested wall rows");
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
        static bool FixedEdges(Grid a,Grid b)
        {
            if(a.Result.Nodes.Count!=b.Result.Nodes.Count || a.Result.Elements.Count!=b.Result.Elements.Count ||
                !a.Result.Elements.Zip(b.Result.Elements,(p,q)=>p.Nodes.SequenceEqual(q.Nodes)).All(ok=>ok))return false;
            var locked=new HashSet<int>(Enumerable.Range(1,a.Input.Original.Nodes.Count));
            foreach(var f in a.Floors)
            {
                foreach(var c in f.Cells.Where(c=>c.Support))
                    locked.UnionWith(a.Result.Elements[c.Id-1].Nodes);
                foreach(var r in EdgeRun.Scan(f,true))
                {
                    var indices=r.Face=="-U"?new[]{0,2}:r.Face=="+U"?new[]{1,3}:r.Face=="-V"?new[]{0,1}:new[]{2,3};
                    foreach(var c in r.Cells)
                        foreach(int k in indices)locked.Add(a.Result.Elements[c.Id-1].Nodes[k]);
                }
            }
            return locked.All(id=>a.Result.Nodes[id-1].SequenceEqual(b.Result.Nodes[id-1]));
        }
        static void ImpactChecks(string root)
        {
            var token=System.Threading.CancellationToken.None;
            var input=Plan.Load("repair-test.lira.txt","lira");
            string dest=Path.Combine(root,"impact");
            var pair=Series.Prepare(input,"0,60",true,true,dest,i=>{},token,impact:true);
            pair.Validate(token);
            Test(pair.Items.Count==2 && pair.Impact && pair.Moved==87 && pair.CanSolve && pair.Decision==null &&
                pair.Items.All(item=>item.Cells==888 && item.Nodes==1192 && Near(item.Step,.6)) &&
                File.ReadLines(Path.Combine(dest,"node-changes.csv")).Count()==88 &&
                !File.Exists(Path.Combine(dest,"selection.md")),"Prepare a fixed-spacing pair without a convergence decision");
            var a=SolvedMesh.Rebuild(pair.Items[0].Folder);
            var b=SolvedMesh.Rebuild(pair.Items[1].Folder);
            Test(FixedEdges(a,b) && a.Balance.Count==6 && b.LevelBalance.Count==6 &&
                a.Members.Columns==4 && a.Members.Beams==1 && a.Members.Walls==1,"Pair protects all boundary and support nodes on the LIRA benchmark");
            Reject(()=>RepairImpact.Check(b,a),"original mesh first");
            Reject(()=>RepairImpact.Check(a,Grid.Build(input,.4,true,true,repair:true)),"same spacing");
            Reject(()=>SolvedMesh.Pair(a,b),"same refinement mode");
            int id=b.Cells.First(c=>c.Support).Id;
            int k=b.Result.Elements[id-1].Nodes[0]-1;
            var original=b.Result.Nodes[k];
            b.Result.Nodes[k]=new[]{original[0]+.02,original[1],original[2]};
            Reject(()=>RepairImpact.Check(a,b),"protected node");
            b.Result.Nodes[k]=original;
            var load=b.Result.Loads.First(l=>l.Kind==16);
            double f=load.Value;
            load.Value+=.001;
            Reject(()=>RepairImpact.Check(a,b),"loads or restraints");
            load.Value=f;
            var element=b.Result.Elements[0];int first=element.Nodes[0];
            element.Nodes[0]=element.Nodes[1];
            Reject(()=>RepairImpact.Check(a,b),"topology");
            element.Nodes[0]=first;
            Test(RepairImpact.Check(a,b)==87,"Restored inputs reproduce all node changes");
            string solver="FESolver.exe 2024.2.3.0";
            string options="( 0/1; Test/ 28; 1 0 / 52; 0.001 /)";
            Test(RepairImpact.Settings(options,solver)==RepairImpact.Settings(options.Replace("Test","Other"),solver) &&
                RepairImpact.Settings(options,solver)!=RepairImpact.Settings(options.Replace("0.001","0.1"),solver) &&
                RepairImpact.Settings(options,solver)!=RepairImpact.Settings(options,solver+"1"),
                "Compare active solver settings and builds independently of model titles");
            var listA=new[]{new Sample(1,"node",1,1,1,0,"DX","mm",-2),new Sample(1,"node",2,2,2,0,"DX","mm",5),
                new Sample(1,"node",1,1,1,0,"DZ","mm",0)};
            var listB=new[]{new Sample(1,"node",1,1,1,0,"DX","mm",-4),new Sample(1,"node",2,2,2,0,"DX","mm",6),
                new Sample(1,"node",1,1,1,0,"DZ","mm",.005)};
            var text=new StringWriter();
            var summary=Comparison.Compare(listA,listB,input.Original,text,true);
            var line=summary[1].Split(',');
            Test(line[5]=="2" && line[6]=="5" && line[7]=="40" && line[10]=="-2" && line[11]=="-4" &&
                text.ToString().Contains("after_minus_before") && text.ToString().Contains(",-2,-4,-2,2") && summary[2].Split(',')[7]=="",
                "Report signed changes with the original peak and leave zero denominators blank");
            var unchanged=Series.Prepare(Plan.Import(Beams()),".60",true,true,Path.Combine(root,"no-movement"),i=>{},token,impact:true);
            Test(!unchanged.CanSolve && unchanged.Moved==0,"Avoid redundant solver runs for unchanged nodes");
            Reject(()=>unchanged.Validate(token),"No nodes moved");
            var plan=Series.Prepare(Plan.Load("edge-review.mesh","plan"),".50",false,false,Path.Combine(root,"plan-pair"),i=>{},token,impact:true);
            Test(plan.Moved>0 && !plan.CanSolve && File.Exists(Path.Combine(plan.Folder,"repair.md")),"Allow plan-only before and after reports");
            File.AppendAllText(Path.Combine(pair.Items[0].Folder,"mesh.lira.txt"),"\n");
            Reject(()=>pair.Validate(token),"prepared series has changed");
        }

        static void ImpactScreens(string root)
        {
            using(var example=new ImpactForm())
            {
                example.ShowInTaskbar=false;example.StartPosition=FormStartPosition.Manual;
                example.Location=new Point(-16000,-16000);example.Show();
                var table=example.Controls.OfType<DataGridView>().Single();
                var filter=example.Controls.OfType<ComboBox>().Single();
                Test(table.Rows.Count==27 && Near((double)table.Rows[2].Cells[6].Value,.00010196786481514453),"Load all groups of the embedded LIRA benchmark");
                filter.SelectedIndex=1;
                Test(table.Rows.Count==9 && table.Rows.Cast<DataGridViewRow>().All(row=>row.Cells[0].Value.ToString()=="1"),"Limit the sample table to one load case");
                table.CurrentCell=table.Rows[2].Cells[6];
                var detail=example.Controls["SignedChange"];
                Test(detail.Text.Contains(Ui.F("{0:G7}",.00010196786481514453)) && detail.Text.EndsWith(" 3"),
                    "Match signed difference and node to selected row");
                Capture(example,Ui.Russian?"impact-ru":"impact");
                filter.SelectedIndex=3;
                Test(table.Rows.Count==9 && table.Rows[0].Cells[0].Value.ToString()=="3","Switch the displayed result case");
                filter.SelectedIndex=0;
                Test(table.Rows.Count==27,"Restore every original result group");
            }
            var p=Plan.Load("repair-test.lira.txt","lira");
            var batch=Series.Prepare(p,".6",true,true,Path.Combine(root,Ui.Russian?"pair-ui-ru":"pair-ui"),
                i=>{},System.Threading.CancellationToken.None,impact:true);
            using(var form=new SeriesForm(Grid.Build(p,.6,true,true)))
            {
                form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;
                form.Location=new Point(-16000,-16000);form.Show();
                form.Display(batch);
                var toggle=form.Controls.OfType<CheckBox>().Single();
                var field=form.Controls.OfType<TextBox>().Single(b=>!b.ReadOnly);
                var table=form.Controls.OfType<DataGridView>().Single();
                Test(toggle.Checked && table.Rows.Count==2 && table.Rows[1].Cells[0].Value.ToString()==Ui.T("After") &&
                    !form.Controls.OfType<NumericUpDown>().Single().Visible,"Use the impact table without a convergence limit");
                Capture(form,Ui.Russian?"pair-ru":"pair");
                toggle.Checked=false;
                Test(table.Rows.Count==0 && Series.Parse(field.Text).Length==3,"Discard the previous pair and restore the original series steps");
            }
        }

        static void DirectionChecks(string root)
        {
            var profile=Plan.Load("bearing.mesh","plan",true);
            Test(Near(profile.Angle,48.869897645844) && Near(profile.Direction.Offset,36.869897645844) &&
                profile.Direction.Error<5e-8 && profile.Recipe==File.ReadAllText("bearing.mesh"),
                "Derive a polygon axis relative to its drawing frame and retain the original text");
            Test(profile.Guides.Count==1 && Near(profile.Guides[0].L,2) && Near(profile.Guides[0].R,6) && Near(profile.Guides[0].B,3),
                "Transform the wall and outline with the same basis");
            var straight=Grid.Build(profile,.5,true,true);
            var fixedMesh=Grid.Build(profile,.5,true,true,repair:true);
            Test(!fixedMesh.Repair.RolledBack && fixedMesh.Repair.After<=4 && fixedMesh.Repair.Steered>0 &&
                Near(fixedMesh.Area,53.6) && FixedEdges(straight,fixedMesh) && Incidence(fixedMesh,0),
                "Preserve the sloped pentagon through local corner alignment");
            var frame=new Plan{X=10,Y=-7,Z=3.2,Angle=12};
            var coords=new[]{0,0,6.4,4.8,2.8,9.6,-1.24,8.32,-3.6,4.8,-.2,3.6,3,6};
            for(int i=0;i<coords.Length;i+=2)
            {
                var point=frame.World(coords[i],coords[i+1]);
                Test(fixedMesh.Result.Nodes.Any(n=>n.Zip(point,Near).All(eq=>eq)),"Recover world vertex or wall end "+i/2);
            }
            var output=Path.Combine(root,"bearing-pair");
            var series=Series.Prepare(profile,"0.50",true,true,output,i=>{},System.Threading.CancellationToken.None,impact:true);
            Test(series.Moved==fixedMesh.Repair.Moved && series.Items.Last().Cells==fixedMesh.Cells.Count &&
                File.ReadAllText(Path.Combine(output,"after","source.mesh"))==profile.Recipe,
                "Rebuild the selected basis for both members of the comparison");
            var corners=File.ReadLines(Path.Combine(output,"after","corners.csv")).Skip(1).ToArray();
            Test(corners.Length==5 && File.ReadLines(Path.Combine(output,"after","direction.csv")).Last().StartsWith("polygon_returns,") &&
                File.ReadLines(Path.Combine(output,"after","edge-repair.csv")).Skip(1).Sum(r=>int.Parse(r.Split(',')[6]))==series.Moved,
                "Report actual turns and count each displaced node once");
            var tall=Plan.Parse("plate 3000000 .2 .3\npolygon 0 0 4 0 4 10 0 10\nopening 1 4 3 6\ncolumn 1 2 .6 .4",true);
            Test(Near(tall.Angle,90) && Near(tall.Guides[0].R-tall.Guides[0].L,.4) &&
                Near(tall.Guides[0].T-tall.Guides[0].B,.6) && Near(Grid.Build(tall,.4).Area,36),
                "Choose the longer orthogonal direction and swap pier dimensions without rotating the building");
            Reject(()=>Plan.Parse(profile.Recipe+"column 2 3 .5 .5",true),"wall must follow");
            Reject(()=>Plan.Parse(profile.Recipe+"slab 0 0 1 1",true),"wall must follow");
            Reject(()=>Plan.Load("repair-test.lira.txt","lira",true),"plan inputs only");
            var steep=Plan.Load("steep.mesh","plan",true);
            var high=Grid.Build(steep,.58,true,true,repair:true);
            Test(high.Repair.FirstPass==142 && high.Repair.After<=64 && !high.Repair.RolledBack &&
                high.Cells.All(c=>!c.Support || !c.Review) && Incidence(high),
                "Correct opposing 29 degree facets while protecting an opening and two piers");
            var highDir=Path.Combine(root,"steep");
            Output.Export(high,highDir);
            var turns=File.ReadLines(Path.Combine(highDir,"corners.csv")).Skip(1).Select(a=>a.Split(',')).ToArray();
            Test(turns.Length==10 && turns.Count(row=>Near(Numbers.D(row[4]),270))==4 &&
                turns.All(row=>int.Parse(row[7])>=int.Parse(row[8])),"Measure all exterior and opening corners exactly once");
            var bay=Plan.Load("edge-bays.mesh","plan",true);
            var first=Grid.Build(Plan.Load("edge-bays.mesh","plan"),.60,true,true,repair:true);
            var after=Grid.Build(bay,.60,true,true,repair:true);
            Test(Near(after.Input.Angle,17) && after.Repair.FirstPass==first.Repair.After && after.Repair.After<=10 &&
                FixedEdges(first,after) && Near(first.Area,after.Area) && Near(first.Rim,after.Rim) && Incidence(after,2),
                "Keep two openings and all four piers while clearing residual corner warnings");
            Test(after.Cells.All(c=>c.Scaled>0 && (!c.Review || first.Cells[c.Id-1].Review) &&
                Near(Geometry.Measure(after.Result,after.Result.Elements[c.Id-1])[0],c.Area)),
                "Do not move a warning into a clear span cell or invert a corner");
            Test(after.Cells.Max(c=>c.Ratio)<=first.Cells.Max(c=>c.Ratio)+1e-7 &&
                after.Cells.Min(c=>c.Scaled)>=first.Cells.Min(c=>c.Scaled)-1e-7,
                "Keep the global worst aspect ratio and scaled Jacobian within the previous envelope");
        }

        static void RepairChecks(string root)
        {
            var profile=Plan.Load("edge-review.mesh","plan");
            var old=Grid.Build(profile,.5);
            var fixedMesh=Grid.Build(profile,.5,repair:true);
            Test(old.Repair==null && !fixedMesh.Repair.RolledBack && fixedMesh.Repair.Before==18 &&
                fixedMesh.Repair.After==8 && fixedMesh.Repair.Changed==1 && fixedMesh.Repair.Moved>0,
                "Fewer flagged boundary cells on the sloping profile");
            Test(FixedEdges(old,fixedMesh) && Near(old.Area,fixedMesh.Area) && Near(old.Rim,fixedMesh.Rim) && Incidence(fixedMesh,0) &&
                fixedMesh.Cells.All(c=>c.Scaled>0 && (!c.Review || old.Cells[c.Id-1].Review)),
                "Keep every boundary vertex, orientation, incidence and previously clear cell");
            var edge=EdgeRun.Ranked(fixedMesh).Single(r=>r.Face=="+V");
            Test(fixedMesh.Repair.Previous(edge).Flags==16 && edge.Quality.Flags==6 &&
                Near(fixedMesh.Repair.Previous(edge).Angle,edge.Quality.Angle),
                "Compare a repaired run by face and FE, including residual corner warnings");
            var lower=Grid.Build(Plan.Parse("plate 3000000 .2 .3\noutline 0 1 3 0 6 1 6 6 0 6"),.5,repair:true);
            Test(lower.Repair.Changed>0 && lower.Repair.After<lower.Repair.Before && Near(lower.Area,33),
                "Reverse the correction direction on the lower chain");
            var p=Plan.Load("local.mesh","plan");
            var a=Grid.Build(p,.6,true,true);
            var b=Grid.Build(p,.6,true,true,repair:true);
            Test(b.Repair.Changed>=4 && b.Repair.After==0 && Incidence(b) && FixedEdges(a,b) && a.Applied==b.Applied &&
                b.Cells.All(c=>Near(c.Area,Geometry.Measure(b.Result,b.Result.Elements[c.Id-1])[0])),
                "Preserve the opening, column patches and element areas on the rectangular example");
            Test(EdgeRun.Scan(b).Zip(EdgeRun.Scan(a),(x,y)=>x.Quality.Angle<=3.000001 && x.Quality.Ratio<=y.Quality.Ratio+1e-7 &&
                Near(x.Length,y.Length)).All(ok=>ok) && new Priority(b).Rim.Ratio<new Priority(a).Rim.Ratio,
                "A straight-edge taper stays under three degrees and lowers the worst ratio");
            string folder=Path.Combine(root,"outer-and-inner");
            Output.Export(b,folder);
            var audit=File.ReadLines(Path.Combine(folder,"edge-repair.csv")).Skip(1).Select(line=>line.Split(',')).ToArray();
            Test(audit.Length==8 && audit.All(row=>row.Length==17) && audit.Count(row=>row[5]=="improved")==b.Repair.Changed &&
                audit.Where(row=>row[5]=="improved").All(row=>Numbers.D(row[16])<Numbers.D(row[15]) &&
                    Numbers.D(row[10])<=Numbers.D(row[9])-.01+1e-7) &&
                audit.Any(row=>row[5]=="improved" && Numbers.D(row[2])>0 && Numbers.D(row[2])<12),
                "Report accepted changes around the opening and the outer rim");
            var joint=Plan.Load("junctions.mesh","plan");
            var before=Grid.Build(joint,.6,true,true);
            var after=Grid.Build(joint,.6,true,true,repair:true);
            Test(after.Repair.Changed>0 && after.JunctionStudy.Gains==before.JunctionStudy.Gains && FixedEdges(before,after) &&
                after.Cells.All(c=>c.Scaled>0 && Near(c.Area,Geometry.Measure(after.Result,after.Result.Elements[c.Id-1])[0])),
                "Protect all rotated wall junctions and pier cells after perimeter repair");
            var plan=Plan.Load("edge-bays.mesh","plan");
            var original=Grid.Build(plan,.6,true,true);
            var bays=Grid.Build(plan,.6,true,true,repair:true);
            Test(bays.Repair.Before==156 && bays.Repair.After<=34 && bays.Repair.Changed>=1 &&
                bays.Cells.Count(c=>c.Review)<original.Cells.Count(c=>c.Review),
                "Adapt the return depth and back off at tight stations on the large sloping perimeter");
            Test(Incidence(bays,2) && Near(bays.Area,328) && FixedEdges(original,bays) &&
                bays.Cells.All(c=>c.Scaled>0 && (!c.Review || original.Cells[c.Id-1].Review)),
                "Recessed slab keeps two voids, four piers and all three wall junctions");
            var slope=EdgeRun.Ranked(bays).Single(e=>e.Face=="+V" && Near(e.Line,15));
            Test(slope.Quality.Flags<=24 && slope.Cells.Average(c=>Math.Max(90-c.MinAngle,c.MaxAngle-90))<12 &&
                bays.Cells.Count(c=>c.Review)<=518 && bays.Cells.Max(c=>c.Ratio)<1.87,
                "Coordinate adjacent columns on inclined edges without excessive span distortion");
            Test(RepairImpact.Check(original,bays)==bays.Repair.Moved && bays.Cells.Where(c=>c.Support).All(
                c=>Near(c.Area,original.Cells[c.Id-1].Area) && Near(c.MinAngle,original.Cells[c.Id-1].MinAngle)),
                "Protect all contact cells while releasing remote projections of guide stations");
            string checkedPath=Path.Combine(root,"adaptive-edge");
            Output.Export(bays,checkedPath);
            var ordered=EdgeRun.Warnings(EdgeRun.Ranked(bays)).ToArray();
            var warnings=File.ReadLines(Path.Combine(checkedPath,"edge-warnings.csv")).Skip(1).Select(r=>r.Split(',')).ToArray();
            Test(warnings.Length==bays.Repair.After && warnings.Select(r=>r[4]).Distinct().Count()==bays.Repair.After &&
                warnings.Select((r,i)=>int.Parse(r[1])==i+1 && int.Parse(r[2])==ordered[i].Edge+1 &&
                int.Parse(r[4])==ordered[i].Cell.Id && r[5]=="angle").All(b1=>b1),
                "List every flagged perimeter FE once in exact navigation order");
            Test(warnings.All(r=>{
                var c=bays.Cells[int.Parse(r[4])-1];
                var center=plan.World(c.Points().Average(p1=>p1[0]),c.Points().Average(p1=>p1[1]));
                return Near(Numbers.D(r[6]),center[0]) && Near(Numbers.D(r[7]),center[1]) &&
                    Near(Numbers.D(r[8]),c.MinAngle) && Near(Numbers.D(r[11]),c.Scaled);
            }),"Export global positions and element shape measures on a rotated plan");
            Test(File.ReadLines(Path.Combine(folder,"edge-warnings.csv")).Count()==1,"An unflagged floor exports only the warning header");
            var twin=Plan.Parse("plate 3000000 .2 .3\noutline 0 1.4 4 0 8 1.4 8 7 4 8.4 0 7\ncolumn 4 4 .5 .5");
            var twinBase=Grid.Build(twin,.45,true,true);
            var twinFix=Grid.Build(twin,.45,true,true,repair:true);
            Test(twinFix.Repair.After<twinFix.Repair.Before && !twinFix.Repair.RolledBack && FixedEdges(twinBase,twinFix) && Incidence(twinFix,0) &&
                twinFix.Cells.All(c=>c.Scaled>0 && (!c.Review || twinBase.Cells[c.Id-1].Review)),
                "Protect opposing mapped edges and an interior column");
            var quality=new Priority(bays);
            quality.Rim.Flags++;
            Reject(()=>Perimeter.Verify(new Priority(bays),quality),"final zone checks");
            var protectedCells=new Priority(bays);
            protectedCells.Columns.Ratio+=.1;
            Reject(()=>Perimeter.Verify(new Priority(bays),protectedCells),"protected contact");
            var locked=Grid.Build(Plan.Parse(Base+"wall 0 0 4 0\nwall 0 3 4 3\nwall 0 0 0 3\nwall 4 0 4 3"),.4,true,true,repair:true);
            Test(locked.Repair.Moved==0 && !locked.Repair.RolledBack,"Closed wall supports keep a locked perimeter");
            var series=Series.Prepare(profile,"0.50 0.35",false,false,Path.Combine(root,"edge-series"),
                i=>{},System.Threading.CancellationToken.None,true);
            Test(series.Items.All(item=>File.Exists(Path.Combine(item.Folder,"edge-repair.csv"))),
                "Apply the requested repair independently to each mesh of a series");
        }

        static void EdgeChecks(string root)
        {
            var mesh=Grid.Build(Plan.Load("junctions.mesh","plan"),.6,true,true);
            var list=EdgeRun.Ranked(mesh);
            Test(list.Length==12 && list.All(r=>r.Worst.Border && r.Cells.Count==r.Quality.Count &&
                Near(r.Quality.Ratio,r.Cells.Max(c=>c.Ratio))) && list.SelectMany(r=>r.Cells).Distinct().Count()==mesh.Cells.Count(c=>c.Border),
                "Inspector covers all exterior and opening cells exactly by exposed runs");
            Test(list.All(r=>r.Severity<=list[0].Severity+1e-8) && list.GroupBy(r=>r.Face).All(group=>group.Count()==3),
                "Rank the worst perimeter run first and keep all four directions");
            var faceted=Grid.Build(Plan.Load("edge-review.mesh","plan"),.5);
            var runs=EdgeRun.Ranked(faceted);
            var top=runs.Single(r=>r.Face=="+V");
            Test(Near(runs.Sum(r=>r.Length),faceted.Rim) && Near(top.Length,2*Math.Sqrt(10)) &&
                Near(list.Sum(r=>r.Length),mesh.Rim),"Sum physical lengths on sloping boundaries and cutouts");
            string dest=Path.Combine(root,"inspect-profile");
            Output.Export(faceted,dest);
            var report=File.ReadLines(Path.Combine(dest,"edge-inspection.csv")).Skip(1).Select(a=>a.Split(',')).ToArray();
            Test(report.Length==runs.Length && report.Select((r,i)=>r.Length==15 && int.Parse(r[1])==i+1 &&
                int.Parse(r[14])==runs[i].WorstId && Near(Numbers.D(r[6]),runs[i].Length)).All(b=>b) &&
                report.Single(r=>r[2]=="+V")[13]=="angle","The report uses the same ranked cells as the viewer without local grading");
            Test(runs[0].Quality.Flags>0 && top.Quality.Angle>15 && top.WorstId==top.Quality.AngleId,
                "The angle limit can drive inspection on a sloping outline");
            using(var bitmap=new Bitmap(620,620))
            using(var ctx=Graphics.FromImage(bitmap))
            {
                ctx.Clear(Color.White);
                top.Draw(ctx,x=>(float)(10+100*x),y=>(float)(610-100*y));
                Test(bitmap.GetPixel(310,10).R>150 && bitmap.GetPixel(310,10).G<110 &&
                    bitmap.GetPixel(310,110).ToArgb()==Color.White.ToArgb(),"Overlay follows the actual roof profile");
            }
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
            var repaired=Grid.Build(input,.4,true,true,repair:true);
            var unrepaired=Grid.Build(input,.4,true,true);
            Test(repaired.Repair.Moved>0 && !repaired.Repair.RolledBack && FixedEdges(unrepaired,repaired) &&
                repaired.Balance.Count==2 && repaired.LevelBalance.Count==2,
                "Repair a loaded slab without moving its wall connection or original nodes");
            var repairedFolder=Path.Combine(root,"loaded-repair");
            Output.Export(repaired,repairedFolder);
            var again=SolvedMesh.Rebuild(repairedFolder);
            Test(again.Repair!=null && again.Repair.Moved==repaired.Repair.Moved &&
                Audit.Compare(Reader.Read(Path.Combine(repairedFolder,"mesh.scad.txt"),Dialect.Scad),
                    Reader.Read(Path.Combine(repairedFolder,"mesh.lira.txt"),Dialect.Lira)).State=="MATCH",
                "Rebuild a 0.9 repaired export and compare both static archives");
            Reject(()=>SolvedMesh.Pair(g,again),"same refinement mode");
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
                window.Controls.OfType<TextBox>().Single(t=>t.ReadOnly).Text=window.Controls.OfType<CheckBox>().Single().Checked?"Repair-pair":"Mesh-series";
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
                    var check=controls.OfType<Button>().Single(b=>b.Name=="InspectEdges");
                    check.PerformClick();
                    var before=view.Run;
                    button.PerformClick();
                    Test(view.Run==before && check.Text=="Закрыть проверку" &&
                        form.Controls.Find("ZoomEdge",true).Single().Text=="К элементу","Translate edge controls without losing the selection");
                    Capture(form,"edge-ru");
                    Test(Ui.Russian && button.Text=="RU → EN" && controls.Any(c=>c.Text=="Построить сетку"),"Russian UI switch");
                    Test(grid==form.Current && levels.SelectedIndex==3 && !view.AssemblyMode && view.Level==2,"Language preserves model and floor");
                    Ui.Russian=false;Ui.Load();
                    Test(Ui.Russian && Ui.F("Z = {0} m",3.2)=="Z = 3,2 м","Preference reload and Russian decimal display");
                    Test(Ui.Diagnostic("Line 4 | Unknown keyword test").Contains("Неизвестная команда test"),"Localize diagnostics with line number");
                    Test(Ui.Diagnostic("Wall 27 must share an entire source edge with the slab.").StartsWith("Стена 27"),"Russian diagnostics keep member IDs");
                    levels.SelectedIndex=0;
                    Capture(form,"desktop-ru");
                    controls.OfType<Button>().Single(b=>b.Text=="План").PerformClick();
                    var repair=(CheckBox)form.Controls.Find("RepairEdges",true).Single();
                    var auto=(CheckBox)form.Controls.Find("AutoDirection",true).Single();
                    Test(auto.Visible && auto.Checked && auto.Text.Contains("Автовыбор") && !repair.Enabled,
                        "Enable automatic direction on plans with the local corner pass");
                    auto.Checked=false;
                    Test(form.Current==null && repair.Enabled,"Return to manual repair without stale results");
                    var editor=controls.OfType<TextBox>().Single(b=>b.Multiline);
                    editor.Text=File.ReadAllText("edge-review.mesh").Replace("\r","").Replace("\n",Environment.NewLine);
                    controls.OfType<TextBox>().Single(b=>!b.Multiline).Text="0,50";
                    repair.Checked=true;
                    Test(form.Current==null && repair.Text.Contains("проёмов"),"Repair option invalidates the previous model in the localized viewer");
                    controls.OfType<Button>().Single(b=>b.Text=="Построить сетку").PerformClick();
                    Test(form.Current.Repair.After==8 && controls.OfType<Label>().Any(l=>l.Text.Contains("18 → 8")),
                        "Show unique boundary warnings before and after repair");
                    check.PerformClick();
                    Test(controls.OfType<Label>().Any(l=>l.Text.Contains("16 → 6")),"Show warnings on the selected run in Russian");
                    Capture(form,"repair-ru");
                    var jump=(Button)form.Controls.Find("NextWarning",true).Single();
                    var order=EdgeRun.Warnings(EdgeRun.Ranked(form.Current)).Select(w=>w.Cell.Id).ToArray();
                    jump.PerformClick();
                    Test(view.Run.Selected!=null && view.Run.Highlighted.Id==order[0] &&
                        jump.Text.Contains("замечание"),"Jump to the first unique flagged element in Russian");
                    form.StepWarning(-1);
                    Test(view.Run.Highlighted.Id==order.Last(),"Previous warning wraps to the last element");
                    var seen=new List<int>();
                    for(int i=0;i<order.Length;i++){jump.PerformClick();seen.Add(view.Run.Highlighted.Id);}
                    Test(seen.SequenceEqual(order),"Navigate every flagged cell once, including corners");
                    jump.PerformClick();jump.PerformClick();
                    Capture(form,"warning-ru");
                    button.PerformClick();
                    Test(view.Run.Highlighted.Id==order[1] && jump.Text.Contains("Next flagged"),"Keep the chosen warning on language switch");
                    Capture(form,"warning");
                    button.PerformClick();
                    ((Button)form.Controls.Find("NextEdge",true).Single()).PerformClick();
                    ((Button)form.Controls.Find("PreviousEdge",true).Single()).PerformClick();
                    Test(view.Run.Selected==null && view.Run.Highlighted==view.Run.Worst,"Restore the worst FE when selecting an edge");
                    ImpactScreens(root);
                    button.PerformClick();
                    Test(view.Run!=null && controls.OfType<Label>().Any(l=>l.Text.Contains("Flags 16 → 6")),
                        "Refresh the before and after line on language switch");
                    Capture(form,"repair-plan");
                    auto.Checked=true;
                    editor.Text=File.ReadAllText("bearing.mesh").Replace("\r","").Replace("\n",Environment.NewLine);
                    controls.OfType<Button>().Single(b=>b.Text=="Build mesh").PerformClick();
                    Test(form.Current.Input.Direction!=null && controls.OfType<Label>().Any(l=>l.Text.Contains("48.87")),
                        "Display automatic global direction in the English inspector");
                    Capture(form,"bearing");
                    button.PerformClick();
                    Test(controls.OfType<Label>().Any(l=>l.Text.Contains("48,87")) && form.Current.Repair.After<=4,
                        "Keep automatic bearing and result visible in Russian");
                    Capture(form,"bearing-ru");
                    form.UseLevels();
                    Test(!auto.Visible && form.Current.Input.Direction==null && repair.Enabled &&
                        form.Current.Floors.Count==3,"Keep the original TXT workflow when leaving automatic plan mode");
                    button.PerformClick();
                    ImpactScreens(root);
                    button.PerformClick();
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
                Paving.EquilibriumChecks(Test);
                AdaptiveChecks(root);
                FootprintChecks(root);
                FieldChecks(root);
                StudyChecks(root);
                BenchmarkChecks(root);
                WingChecks(root);
                BendChecks(root);
                var wing=Plan.Load("wings.mesh","plan");
                var paved=Grid.Build(wing,.3);
                Test(Near(paved.Area,142.002) && paved.Cells.All(tile=>tile.Area>0 && tile.Scaled>0) &&
                    paved.Result.Elements.All(elt=>elt.Type==44),"Native cap, skewed opening and positive quad Jacobians");
                Test(paved.Cells.Any(tile=>tile.Support) && paved.Cells.Any(tile=>tile.Border && !tile.Support) &&
                    Near(EdgeRun.Scan(paved).Sum(edgeItem=>edgeItem.Length),paved.Rim),"Paved boundary coverage and bearing classification");
                var pavedAgain=Grid.Build(wing,.3);
                Test(pavedAgain.Result.Nodes.SelectMany(coord=>coord).SequenceEqual(paved.Result.Nodes.SelectMany(coord=>coord)),"Repeatable paving");
                var rectangular=Grid.Build(Plan.Parse("plate 1000 .2 .2\ncontour 0 0 8 0 8 5 0 5\nvoid 2 2 4 2 4 3 2 3"),.25);
                Test(rectangular.Cells.Where(tile=>tile.Corners.Any(coord=>Near(coord[0],2)&&Near(coord[1],2))).Max(tile=>tile.Area)<.25*.25*.8,
                    "Opening corners automatically receive shorter intervals");
                Reject(()=>Plan.Parse("plate 1000 .2 .2\ncontour 0 0 4 4 4 0 0 4"),"Crossing");
                Test(Near(MomentTrend.Principal(3,-1,0),3) && Near(MomentTrend.Principal(1,1,2),3) &&
                    Near(MomentTrend.Change(100,96),4) && double.IsInfinity(MomentTrend.Change(0,1)),"Rotated principal moments and zero baseline");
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
                EdgeChecks(root);
                RepairChecks(root);
                DirectionChecks(root);
                ImpactChecks(root);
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
                    buttons.Single(btn=>btn.Name=="FaceExample").PerformClick();
                    Test(form.Current!=null && form.Current.Input.Paved.HasFaces && Near(form.Current.Area,136),"Desktop footprint example");
                    var cross=(CheckBox)form.Controls.Find("CrossField",true).Single();
                    Test(cross.Visible && !cross.Checked,"Offer local field for fitted contours");
                    form.UseLevels();
                    buttons.Single(btn=>btn.Text=="Plan").PerformClick();
                    Test(form.Current!=null && Near(form.Current.Area,210.6) && form.Current.Applied==2 && !box.Visible,"Switch to the editable polygon example");
                    var inspect=buttons.Single(btn=>btn.Name=="InspectEdges");
                    var next=(Button)form.Controls.Find("NextEdge",true).Single();
                    var prev=(Button)form.Controls.Find("PreviousEdge",true).Single();
                    var zoom=(Button)form.Controls.Find("ZoomEdge",true).Single();
                    int normalHeight=viewport.Height;
                    inspect.PerformClick();
                    var first=viewport.Run;
                    Test(first!=null && next.Visible && viewport.Height<normalHeight,"Open boundary inspection on the active plan");
                    next.PerformClick();
                    Test(first!=viewport.Run,"Step to the next edge");
                    prev.PerformClick();
                    Test(first==viewport.Run,"Restore the preceding edge");
                    var corner=form.Current.Map[0,0];
                    viewport.PickEdge(corner);
                    var side=viewport.Run;
                    viewport.PickEdge(corner);
                    Test(viewport.Run!=side && side.Cells.Contains(corner) && viewport.Run.Cells.Contains(corner),"Cycle through both faces at a corner");
                    viewport.PickEdge(form.Current.Cells.First(c=>c.Border && c.Shape.L>7 && c.Shape.R<11 && c.Shape.B>3 && c.Shape.T<9));
                    Test(viewport.Run.Line>0 && viewport.Run.Line<12,"Pick the edge of the opening");
                    Capture(form,"edge-plan");
                    var picked=viewport.Run;
                    zoom.PerformClick();
                    Capture(form,"edge-zoom");
                    using(var sample=new Bitmap(viewport.Width,viewport.Height))
                    {
                        viewport.DrawToBitmap(sample,viewport.ClientRectangle);
                        Test(viewport.Run==picked && sample.GetPixel(sample.Width/2,sample.Height/2).R>246 &&
                            sample.GetPixel(sample.Width/2,sample.Height/2).B<90,"Zoom to the highlighted finite element");
                    }
                    inspect.PerformClick();
                    Test(viewport.Run==null && normalHeight==viewport.Height && !next.Visible,"Close inspector and restore the whole plan");
                    inspect.PerformClick();
                    form.UseLevels();
                    Test(viewport.Run==null && viewport.AssemblyMode,"Changing models resets edge inspection");
                    inspect.PerformClick();
                    Test(viewport.Run!=null && !viewport.AssemblyMode && box.SelectedIndex==1,"Enter inspection from the assembly");
                    box.SelectedIndex=3;
                    Test(viewport.Run!=null && viewport.Run.Z==form.Current.Floors[2].Input.Z &&
                        form.Current.Floors[2].Cells.Contains(viewport.Run.Worst),"Switch the inspector to the new floor");
                    box.SelectedIndex=0;
                    Test(viewport.AssemblyMode && viewport.Run==null,"No edge selection persists in 3D");
                }
                Languages(root,CheckSeries(root));
                Console.WriteLine(count+" checks passed.");return 0;
            }
            catch(Exception e){Console.Error.WriteLine(e);return 1;}
            finally{Directory.Delete(root,true);}
        }
    }
}
