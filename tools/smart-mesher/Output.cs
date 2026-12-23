using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using ScadLira;

namespace SmartMesher
{
    internal static class Output
    {
        public static readonly Color Ink=Color.FromArgb(21,43,66), Teal=Color.FromArgb(0,115,109);
        public static readonly Color Edge=Color.FromArgb(142,195,247), Supported=Color.FromArgb(108,210,182);
        public static readonly Color Interior=Color.FromArgb(228,237,245), Alert=Color.FromArgb(247,153,83);
        public static PointF Local(Grid g,Rectangle bounds,PointF p)
        {
            double w=g.Us.Last()-g.Us[0],h=g.ViewTop-g.ViewBottom;
            double s=Math.Min(bounds.Width/w,bounds.Height/h);
            return new PointF((float)((p.X-bounds.X-bounds.Width*.5)/s+w/2+g.Us[0]),
                (float)((bounds.Y+bounds.Height*.5-p.Y)/s+h/2+g.ViewBottom));
        }

        public static void Draw(Graphics ctx,Grid g,Rectangle bounds,Cell selected,EdgeRun run=null,bool showField=false)
        {
            double w=g.Us.Last()-g.Us[0],h=g.ViewTop-g.ViewBottom;
            double s=Math.Min(bounds.Width/w,bounds.Height/h);
            Func<double,float> x=u=>(float)(bounds.X+bounds.Width*.5+(u-g.Us[0]-w/2)*s);
            Func<double,float> y=v=>(float)(bounds.Y+bounds.Height*.5-(v-g.ViewBottom-h/2)*s);
            Func<Box,RectangleF> rect=b=>RectangleF.FromLTRB(x(b.L),y(b.T),x(b.R),y(b.B));
            using(var line=new Pen(Color.FromArgb(76,111,135),.85f))
            using(var wall=new Pen(Ink,3))
            using(var brush=new SolidBrush(Interior))
            {
                foreach(var c in g.Cells)
                {
                    var r=rect(c.Shape);
                    if(c.Corners==null && g.Input.Outline==null && !ctx.VisibleClipBounds.IntersectsWith(r))continue;
                    brush.Color=c==selected?Color.Gold:c.Review?Alert:c.Support?Supported:c.Border?Edge:Interior;
                    if(c.Corners!=null || g.Input.Outline!=null)
                    {
                        var corners=c.Points().Select(p=>new PointF(x(p[0]),y(p[1]))).ToArray();
                        ctx.FillPolygon(brush,corners);
                        if(r.Width>2 && r.Height>2)ctx.DrawPolygon(line,corners);
                    }
                    else
                    {
                        ctx.FillRectangle(brush,r);
                        if(r.Width>2 && r.Height>2)ctx.DrawRectangle(line,r.Left,r.Top,r.Width,r.Height);
                    }
                }
                brush.Color=Ink;
                if(g.Input.Paved!=null && g.Input.Paved.HasFaces)
                using(var facePen=new Pen(Color.FromArgb(21,62,132),2.1f))
                    foreach(var poly in g.Input.Paved.FaceContours)
                        ctx.DrawPolygon(facePen,poly.Select(p=>new PointF(x(p[0]),y(p[1]))).ToArray());
                foreach(var guide in g.Input.Guides)
                {
                    var b=rect(guide);
                    if(b.Height==0 && b.Width==0)ctx.FillEllipse(brush,b.Left-4,b.Top-4,8,8);
                    else if(guide.Area==0)ctx.DrawLine(wall,b.Left,b.Bottom,b.Right,b.Top);
                    else ctx.DrawRectangle(wall,b.X,b.Y,b.Width,b.Height);
                }
                using(var beam=new Pen(Color.FromArgb(154,75,25),4))
                    foreach(var c in g.BeamsAtLevel)
                    {
                        var b=rect(c.Trace);
                        ctx.DrawLine(beam,b.Left,b.Bottom,b.Right,b.Top);
                    }
                foreach(var c in g.ColumnsAtLevel)
                {
                    var b=rect(c.Trace);
                    ctx.FillRectangle(brush,b.Left-6,b.Top-6,12,12);
                    ctx.DrawRectangle(Pens.White,b.Left-4,b.Top-4,8,8);
                }
                if(showField && g.Field!=null)
                using(var pen=new Pen(Color.FromArgb(86,28,133),1.6f))
                {
                    var used=new HashSet<Tuple<int,int>>();
                    foreach(var c in g.Cells)
                    {
                        var pts=c.Corners;
                        float a=x((pts[0][0]+pts[1][0]+pts[2][0]+pts[3][0])*.25);
                        float b=y((pts[0][1]+pts[1][1]+pts[2][1]+pts[3][1])*.25);
                        if(!ctx.VisibleClipBounds.Contains(a,b) || !used.Add(Tuple.Create((int)(a/19),(int)(b/19))))continue;
                        double angle=g.Field.Target(c.Id-1);
                        float dx=(float)Math.Cos(angle)*6,dy=-(float)Math.Sin(angle)*6;
                        ctx.DrawLine(pen,a-dx,b-dy,a+dx,b+dy);ctx.DrawLine(pen,a-dy,b+dx,a+dy,b-dx);
                    }
                }
                if(run!=null)run.Draw(ctx,x,y);
            }
        }

        public static void Image(Grid g,string path,bool showField=false)
        {
            using(var bitmap=new Bitmap(1500,1030))
            using(var ctx=Graphics.FromImage(bitmap))
            using(var title=new Font("Segoe UI",25,FontStyle.Bold))
            using(var text=new Font("Segoe UI",14))
            using(var ink=new SolidBrush(Ink))
            {
                ctx.Clear(Color.White);
                ctx.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                string detail=g.Cells.Count+" slab quads   /   "+g.Area.ToString("0.###",CultureInfo.InvariantCulture)+" m²";
                ctx.DrawString("Smart Mesher   /   Z = "+Numbers.F(g.Input.Z)+" m   /   "+detail,title,ink,40,22);
                ctx.DrawString("SCAD LIRA     /     LOCAL U–V PLAN     /     rotation "+Numbers.F(g.Input.Angle)+"°     /     target "+Numbers.F(g.Step)+" m",text,ink,44,82);
                Draw(ctx,g,new Rectangle(64,144,1372,780),null,null,showField);
                if(showField)ctx.DrawString("Violet +   /   target axes",text,Brushes.Indigo,1160,82);
                string[] tags={"Perimeter and openings","Support contact","Span","Review","Guides"};
                Color[] colors={Edge,Supported,Interior,Alert,Ink};
                int[] pos={50,435,760,990,1230};
                for(int i=0;i<tags.Length;i++)
                {
                    ink.Color=colors[i];ctx.FillRectangle(ink,pos[i],963,25,25);ink.Color=Ink;
                    ctx.DrawString(tags[i],text,ink,pos[i]+36,961);
                }
                bitmap.Save(path,ImageFormat.Png);
            }
        }

        static void Archive(Grid grid,string dir,Dialect dialect)
        {
            string key=dialect==Dialect.Lira?"lira":"scad";
            string path=Path.Combine(dir,"mesh."+key+".txt");
            Writer.Save(grid.Result,dialect,path);
            var check=Audit.Compare(grid.Result,Reader.Read(path,dialect));
            Plan.Check(check.Passed,"Failed to read back "+key+" archive: "+string.Join(" ",check.Issues.Take(3)));
            check.Write(Path.Combine(dir,key+"-readback.csv"));
        }
        public static void Export(Grid g,string name,Action<string> addFiles=null)
        {
            string dir=Path.GetFullPath(name).TrimEnd(Path.DirectorySeparatorChar);
            Plan.Check(!File.Exists(dir) && !Directory.Exists(dir),"Choose a new output directory. Existing exports are protected.");
            string parent=Path.GetDirectoryName(dir);
            Plan.Check(Directory.Exists(parent),"The parent directory must exist.");
            string tmp=Path.Combine(parent,".smart-mesher-"+Path.GetRandomFileName());
            Directory.CreateDirectory(tmp);
            try
            {
                Archive(g,tmp,Dialect.Lira);
                Archive(g,tmp,Dialect.Scad);
                if(g.Field!=null)g.Field.Write(tmp);
                if(g.WingTrials!=null)File.WriteAllLines(Path.Combine(tmp,"wing-options.csv"),g.WingTrials);
                if(g.Input.Paved!=null && g.Input.Paved.HasFaces)g.Input.Paved.InspectFaces(g,null,tmp,true);
                SolvedMesh.Record(g,tmp);
                if(g.Input.Recipe!=null) File.WriteAllText(Path.Combine(tmp,"source.mesh"),g.Input.Recipe);
                Image(g,Path.Combine(tmp,"preview.png"));
                if(g.Field!=null)Image(g,Path.Combine(tmp,"directions.png"),true);
                using(var w=new StreamWriter(Path.Combine(tmp,"levels.csv"),false,new UTF8Encoding(true)))
                {
                    w.WriteLine("level,z_m,first_slab_fe,last_slab_fe,quads,area_m2,boundary_m,perimeter_cells,support_cells,worst_perimeter_ratio,worst_support_ratio,review");
                    for(int i=0;i<g.Floors.Count;i++)
                    {
                        var floor=g.Floors[i];var cells=floor.Cells;
                        var rim=cells.Where(c=>c.Border).ToArray();
                        var support=cells.Where(c=>c.Support).ToArray();
                        w.WriteLine((i+1)+","+Numbers.F(floor.Input.Z)+","+cells.First().Id+","+cells.Last().Id+","+cells.Count+","+
                            Numbers.F(floor.Area)+","+Numbers.F(floor.Rim)+","+rim.Length+","+support.Length+","+Numbers.F(rim.Max(c=>c.Ratio))+","+
                            (support.Length>0?Numbers.F(support.Max(c=>c.Ratio)):"")+","+cells.Count(c=>c.Review));
                        if(g.Floors.Count>1)Image(floor,Path.Combine(tmp,"level-"+(i+1).ToString("00")+".png"));
                    }
                }
                if(g.Input.Members.Contacts.Count>0)AssemblyView.Save(g,Path.Combine(tmp,"assembly.png"));
                using(var w=new StreamWriter(Path.Combine(tmp,"quality.csv"),false,new UTF8Encoding(true)))
                {
                    w.WriteLine("element,parent,zone,u_min_m,v_min_m,u_max_m,v_max_m,area_m2,aspect,review,min_angle_deg,max_angle_deg,min_scaled_jacobian,v_bl,v_br,v_tr,v_tl,z_m,u_bl,u_br,u_tr,u_tl");
                    foreach(var floor in g.Floors)
                    foreach(var c in floor.Cells)
                    {
                        var pts=c.Points();
                        w.WriteLine(c.Id+","+c.Shape.Parent+","+c.Zone+","+string.Join(",",new[]{pts.Min(p=>p[0]),pts.Min(p=>p[1]),pts.Max(p=>p[0]),pts.Max(p=>p[1]),c.Area,c.Ratio}.Select(Numbers.F))+","+c.Review+","+
                            string.Join(",",new[]{c.MinAngle,c.MaxAngle,c.Scaled,c.BL,c.BR,c.TR,c.TL,floor.Input.Z}.Concat(pts.Select(p=>p[0])).Select(Numbers.F)));
                    }
                }
                using(var w=new StreamWriter(Path.Combine(tmp,"contacts.csv"),false,new UTF8Encoding(true)))
                {
                    w.WriteLine("kind,source_element,slab_node_a,slab_node_b,far_z_m,first_element,last_element,contact_segments,vertical_rows,base_z_m,both_ends_on_slabs,base_attached,far_attached");
                    foreach(var c in g.Members.Contacts)
                        w.WriteLine(c.Kind+","+c.Parent+","+c.Start+","+c.End+","+Numbers.F(c.Z)+","+c.First+","+c.Last+","+(c.Column?0:c.Along)+","+c.Height+","+Numbers.F(c.BaseZ)+","+c.Both+","+c.BaseAttached+","+c.FarAttached);
                }
                File.WriteAllLines(Path.Combine(tmp,"balance.csv"),new[]{"case,side,applications,Fx_tf,Fy_tf,Fz_tf,Mx_tf_m,My_tf_m,Mz_tf_m"}.Concat(g.Balance));
                File.WriteAllLines(Path.Combine(tmp,"level-balance.csv"),new[]{"case,z_min_m,z_max_m,side,applications,Fx_tf,Fy_tf,Fz_tf,Mx_tf_m,My_tf_m,Mz_tf_m"}.Concat(g.LevelBalance));
                if(g.LocalMode)File.WriteAllLines(Path.Combine(tmp,"patches.csv"),
                    new[]{"z_m,center_u_m,center_v_m,status,offset_fraction,kind,axial_shift_m,front_ratio_before,front_ratio_after"}.Concat(g.Floors.SelectMany(f=>f.Patches)));
                EdgeRun.Save(g,tmp);
                if(g.Repair!=null)Perimeter.Save(g,tmp);
                if(g.Input.Direction!=null)g.Input.Direction.Save(g,tmp);
                if(g.JunctionStudy!=null)g.JunctionStudy.Save(tmp);
                var notes=new StringBuilder();

                notes.AppendLine("# Smart Mesher / geometric checks").AppendLine().AppendLine(g.Summary()).AppendLine();
                notes.AppendLine("Total boundary length including cutouts in metres = "+g.Floors.Sum(f=>f.Rim).ToString("0.########",CultureInfo.InvariantCulture));
                if(g.Input.Direction!=null)
                {
                    notes.AppendLine("Automatic direction. Global U bearing in degrees from +X = "+Numbers.F(g.Input.Angle)+
                        ". See [direction.csv](direction.csv) and [corner checks](corners.csv). The preview uses the selected local axes.");
                    if(g.Repair!=null)notes.AppendLine("Boundary flags after the first pass = "+g.Repair.FirstPass+
                        ". After local alignment = "+g.Repair.After+". Nodes adjusted during local alignment = "+g.Repair.Steered+".");
                }
                if(g.Repair!=null)
                {
                    if(g.JunctionStudy!=null)notes.AppendLine("The junction pass in edge-checks.csv precedes perimeter repair. Use edge-inspection.csv for the final mesh.");
                    notes.AppendLine("Perimeter repair improved "+g.Floors.Sum(f=>f.Repair.Changed)+" runs. Flagged boundary cells changed from "+
                        g.Floors.Sum(f=>f.Repair.Before)+" to "+g.Floors.Sum(f=>f.Repair.After)+". See [edge-repair.csv](edge-repair.csv).");
                    if(g.Repair.RolledBack)notes.AppendLine("The final verification failed. The export keeps the validated mesh from before perimeter repair. "+g.Repair.Reason);
                }
                notes.AppendLine("See [edge-inspection.csv](edge-inspection.csv) for the ranked boundary runs and selected elements on each level.");
                notes.AppendLine("See [edge-warnings.csv](edge-warnings.csv) for each flagged boundary element in inspector order. X and Y are the mean global coordinates of its four nodes.");
                if(g.LocalMode)notes.AppendLine("Local grading applied at "+g.Floors.Sum(f=>f.Applied)+" of "+g.Floors.Sum(f=>f.Patches.Count)+" support zones. See patches.csv for the two front cells at each free wall tip and any skipped zones.");
                else if(g.Input.Paved!=null && g.Input.Paved.HasFaces)notes.AppendLine("Fitted physical faces and centrelines. See faces.csv, face-edges.csv and face-cells.csv. Overlapping contacts are reported separately. Face geometry creates no restraints, stiffness changes or loads.");
                else if(g.Input.Paved!=null)notes.AppendLine("Fitted contour. Graded opening stations and boundary optimization are automatic. The step is a target. Q1 to Q4 identify local sides.");
                else if(g.Split==0)notes.AppendLine("Enhanced support refinement = "+(g.Refine?"on":"off")+".");
                if(g.JunctionStudy!=null)
                    notes.AppendLine("Wall junctions and columns improved in the initial grading pass = "+g.JunctionStudy.Gains+". Change in element count = "+g.JunctionStudy.ElementDelta+
                        ". See [junctions.csv](junctions.csv), [edge-checks.csv](edge-checks.csv) and [strip-trials.csv](strip-trials.csv).");
                notes.AppendLine("Slab levels = "+g.Floors.Count+". See levels.csv for overlapping perimeter and support counts.");
                notes.AppendLine().AppendLine("| Level | Z (m) | Quads | Area (m²) | Boundary (m) | Review |").AppendLine("| --- | ---: | ---: | ---: | ---: | ---: |");
                int level=0;
                foreach(var f in g.Floors)
                    notes.AppendLine(string.Format(CultureInfo.InvariantCulture,"| {0} | {1:0.#####} | {2} | {3:0.###} | {4:0.###} | {5} |",
                        ++level,f.Input.Z,f.Cells.Count,f.Area,f.Rim,f.Cells.Count(c=>c.Review)));
                notes.AppendLine();
                notes.AppendLine("Rotation in degrees = "+Numbers.F(g.Input.Angle));
                notes.AppendLine("Target spacing in metres = "+Numbers.F(g.Step));
                notes.AppendLine("Slab minimum angle in degrees = "+g.AllCells.Min(c=>c.MinAngle).ToString("0.00",CultureInfo.InvariantCulture));
                notes.AppendLine("Slab minimum scaled Jacobian = "+g.AllCells.Min(c=>c.Scaled).ToString("0.000",CultureInfo.InvariantCulture));
                notes.AppendLine("Beams = "+g.Members.Beams+". Nested split factor = "+g.Split+".");
                notes.AppendLine("Detected vertical bars = "+g.Input.Members.Columns+". Wall panels = "+g.Input.Members.Walls+". See contacts.csv.");
                notes.AppendLine("The region counts below cover the slab only. Total exported elements = "+g.Result.Elements.Count+".");
                notes.AppendLine("Triangles = 0. Review flags = "+g.AllCells.Count(c=>c.Review)+".");
                notes.AppendLine().AppendLine("| Region | Cells | Maximum edge ratio |").AppendLine("| --- | ---: | ---: |");
                foreach(var set in g.AllCells.GroupBy(c=>c.Zone))
                    notes.AppendLine("| "+set.Key+" | "+set.Count()+" | "+set.Max(c=>c.Ratio).ToString("0.000",CultureInfo.InvariantCulture)+" |");
                notes.AppendLine().AppendLine("The preview uses local axes. TXT files contain global coordinates.");
                if(g.Input.Recipe!=null) notes.AppendLine("Geometry only. Guides add no restraints, spring stiffness, physical columns or walls.");
                else notes.AppendLine("Original point restraints and nodal springs stay at their original nodes. No new line restraints are inferred.");
                notes.AppendLine(g.Result.Loads.Count==0?"No explicit loads to verify.":"Input and refined global force and moment sums agree within the software tolerances. See balance.csv and level-balance.csv.");
                notes.AppendLine("Check the exported model in the destination solver. Review materials, support idealization and convergence separately.");
                foreach(var note in g.Result.Notes) notes.AppendLine("- "+note);
                File.WriteAllText(Path.Combine(tmp,"report.md"),notes.ToString());
                if(addFiles!=null)addFiles(tmp);
                Directory.Move(tmp,dir);
            }
            finally
            {
                if(Directory.Exists(tmp)) Directory.Delete(tmp,true);
            }
        }
    }

    internal static class Command
    {
        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                if(args.Length>0 && args[0]=="benchmark")return Benchmark.CommandLine(args);
                if(args.Length>0 && args[0]=="adapt"){Paving.Adapt(args);return 0;}
                if(args.Length>0 && args[0]=="study-level"){Paving.StudyLevel(args);return 0;}
                if(args.Length>0 && args[0]=="recover-check"){Console.WriteLine(Paving.RecoveryCheck(args));return 0;}
                if(args.Length>0 && args[0]=="wall-volume"){Paving.WallVolume(args);return 0;}
                if(args.Length>0 && args[0]=="wall-level"){Paving.WallLevel(args);return 0;}
                if(args.Length>0 && args[0]=="contact-level"){Paving.ContactLevel(args);return 0;}
                if(args.Length>0 && args[0]=="signed-check"){Console.WriteLine(Paving.SignedCheck(args));return 0;}
                if(args.Length>0 && args[0]=="section-check"){Console.WriteLine(Paving.SectionCheck(args));return 0;}
                if(args.Length>0 && args[0]=="study-check"){Console.WriteLine(Paving.StudyCheck(args));return 0;}
                if(args.Length>0 && args[0]=="contact-check"){Paving.ContactCheck(args);return 0;}
                if(args.Length>0 && (args[0]=="support-check" || args[0]=="face-moments")){Paving.CompareSupports(args);return 0;}
                if(args.Length>0 && args[0]=="converge")
                {
                    Plan.Check((args.Length==4 || args.Length==5),"smart-mesher converge MANIFEST NEW.csv PERCENT [PROPERTY]");
                    int filter=args.Length==5?int.Parse(args[4]):0;
                    Plan.Check(args.Length==4 || filter>0,"Expected a positive property number.");
                    MomentTrend.Run(args[1],args[2],Numbers.D(args[3]),filter);
                    Console.WriteLine("Plate moment changes: "+args[2]);return 0;
                }
                double limit=Choice.DefaultLimit;
                if(args.Length>=6 && (args[0]=="series" || args[0]=="compare") && args.Last().StartsWith("--limit=",StringComparison.Ordinal))
                {
                    limit=Numbers.D(args.Last().Substring(8));
                    Plan.Check(limit>=.01 && limit<=100,"The change limit must be between 0.01 and 100 percent.");
                    args=args.Take(args.Length-1).ToArray();
                    Plan.Check(args[0]=="compare" || args.Skip(5).Contains("--solve"),"Use --limit only with solved runs.");
                }
                if(args.Length>0 && args[0]=="impact-read")
                {
                    Plan.Check(args.Length==6,"smart-mesher impact-read BEFORE SOLVER1.txt AFTER SOLVER2.txt NEW_FOLDER");
                    var rows=RepairImpact.Read(args.Skip(1).Take(4).ToArray(),args[5]);
                    Console.WriteLine((rows.Length-1)+" groups. See comparison.md in "+args[5]);
                    return 0;
                }
                if(args.Length>0 && (args[0]=="series" || args[0]=="impact"))
                {
                    bool impact=args[0]=="impact";
                    Plan.Check(args.Length>=5 && args.Length<=8 && (!impact || !args.Skip(5).Contains("--repair")) &&
                        args.Skip(5).All(a=>a=="--refine" || a=="--local" || a=="--repair" || a=="--auto-direction" || a=="--solve") &&
                        args.Skip(5).Distinct().Count()==args.Length-5 && !(args.Contains("--refine") && args.Contains("--local")),
                        impact?"smart-mesher impact plan|lira|scad INPUT STEP_METRES NEW_FOLDER [--refine|--local] [--auto-direction] [--solve]":
                        "smart-mesher series plan|lira|scad INPUT \"0.60 0.40 0.25\" NEW_FOLDER [--refine|--local] [--repair|--auto-direction] [--solve] [--limit=5]");
                    bool solve=args.Skip(5).Contains("--solve");
                    var input=Plan.Load(args[2],args[1],args.Skip(5).Contains("--auto-direction"));
                    Plan.Check(!solve || (input.Recipe==null && input.Original.Loads.Count>0),"Automatic solution requires a loaded TXT model.");
                    var series=Series.Prepare(input,args[3],args.Skip(5).Contains("--refine"),args.Skip(5).Contains("--local"),
                        args[4],i=>Console.WriteLine("Building mesh "+(i+1)),System.Threading.CancellationToken.None,args.Skip(5).Contains("--repair") || input.Direction!=null,impact);
                    Console.WriteLine("See series.csv in "+series.Folder);
                    Console.WriteLine(impact?"Moved interior nodes = "+series.Moved+". See repair.md.":series.Geometry.Message(false));
                    if(impact && series.Moved==0){Console.WriteLine("No nodes moved. A second analysis is unnecessary.");return 0;}
                    if(solve)Console.WriteLine(series.Solve(i=>Console.WriteLine(i<series.Items.Count?"Solving mesh "+(i+1):"Comparing results"),System.Threading.CancellationToken.None,limit));
                    return 0;
                }
                if(args.Length>0 && args[0]=="compare")
                {
                    Plan.Check(args.Length>=6 && args.Length<=2*Study.Limit+2 && args.Length%2==0,
                        "smart-mesher compare EXPORT1 SOLVER1.txt EXPORT2 SOLVER2.txt [EXPORT3 SOLVER3.txt ...] NEW_FOLDER [--limit=5] (2 to 6 runs)");
                    Console.WriteLine(Study.Run(args.Skip(1).Take(args.Length-2).ToArray(),args.Last(),new Choice(true,limit)));
                    return 0;
                }
                bool field=args.LastOrDefault()=="--cross-field";
                if(field)args=args.Take(args.Length-1).ToArray();
                var flags=args.Skip(4).ToArray();
                Plan.Check(args.Length>=4 && flags.All(a=>a=="--local" || a=="--refine" || a=="--repair" || a=="--auto-direction") &&
                    flags.Distinct().Count()==flags.Length && !(flags.Contains("--local") && flags.Contains("--refine")),
                    "smart-mesher plan|lira|scad INPUT STEP_METRES NEW_FOLDER [--refine|--local] [--repair|--auto-direction] [--cross-field]");
                var inputPlan=Plan.Load(args[1],args[0],flags.Contains("--auto-direction"));
                if(field)inputPlan.EnableCross();
                var grid=Grid.Build(inputPlan,Numbers.D(args[2]),flags.Contains("--refine"),flags.Contains("--local"),repair:flags.Contains("--repair") || flags.Contains("--auto-direction"));
                Output.Export(grid,args[3]);
                Console.WriteLine(grid.Floors.Count+" level(s)   |   "+grid.Summary());
                if(grid.Input.Direction!=null)Console.WriteLine("U axis in degrees = "+Numbers.F(grid.Input.Angle)+"   |   See direction.csv");
                if(grid.LocalMode)Console.WriteLine("Local patches applied: "+grid.Floors.Sum(f=>f.Applied)+" of "+grid.Floors.Sum(f=>f.Patches.Count));
                if(grid.JunctionStudy!=null)Console.WriteLine("Improved junctions and columns = "+grid.JunctionStudy.Gains+
                    "   |   FE change = "+grid.JunctionStudy.ElementDelta+"   |   See junctions.csv and edge-checks.csv");
                if(grid.Repair!=null)Console.WriteLine(grid.Repair.RolledBack?"Repair rolled back after verification.":
                    "Improved runs = "+grid.Floors.Sum(f=>f.Repair.Changed)+"   |   Boundary flags = "+grid.Floors.Sum(f=>f.Repair.Before)+
                    " -> "+grid.Floors.Sum(f=>f.Repair.After)+"   |   See edge-repair.csv");
                Console.WriteLine("See report.md and quality.csv in "+args[3]);
                return 0;
            }
            catch(Exception e){Console.Error.WriteLine("Stopped: "+e.Message);return 2;}
        }
    }
}
