using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.IO;
using ScadLira;

namespace SmartMesher
{
    // One uninterrupted exposed side in grid coordinates. A corner cell can
    // belong to two runs. Keep the actual mapped cells only for the viewer.
    internal sealed class EdgeRun
    {
        public double Z,Line,Start,End,Length;
        public string Face;
        int Segment=-1;
        public readonly Zone Quality=new Zone("edge");
        public List<Cell> Cells;
        public double Severity {get{return Math.Max(Quality.Angle/15,Quality.Ratio/1.6);}}
        bool ByAngle {get{return Quality.Angle/15>Quality.Ratio/1.6;}}
        public int WorstId {get{return ByAngle?Quality.AngleId:Quality.RatioId;}}
        public Cell Worst {get{return Cells.First(c=>c.Id==WorstId);}}
        public Cell Selected;
        public Cell Highlighted {get{return Selected??Worst;}}

        // A corner belongs to multiple runs. Assign the cell to the first
        // ranked run once, in the same order in the inspector and CSV.
        internal sealed class Warning
        {
            public int Edge;
            public Cell Cell;
            public string Check {get{return Cell.AngleFlag?(Cell.RatioFlag?"angle+ratio":"angle"):"ratio";}}
        }
        public static IEnumerable<Warning> Warnings(EdgeRun[] runs)
        {
            var seen=new HashSet<int>();
            for(int i=0;i<runs.Length;i++)
                foreach(var c in runs[i].Cells)
                    if(c.Review && seen.Add(c.Id))yield return new Warning{Edge=i,Cell=c};
        }
        public static List<EdgeRun> Scan(Grid f,bool keepCells=false)
        {
            var runs=new List<EdgeRun>();
            if(f.Input.Paved!=null || f.CornerBlocks)
            {
                var exposed=new Dictionary<long,Tuple<Cell,int>>();
                foreach(var c in f.Cells)
                {
                    int[] order=f.Result.Elements[c.Id-1].Nodes;
                    int[] v={order[0],order[1],order[3],order[2]};
                    for(int i=0;i<4;i++)
                    {
                        int a=v[i],b=v[(i+1)%4];
                        long key=((long)Math.Min(a,b)<<32)+(uint)Math.Max(a,b);
                        if(!exposed.Remove(key))exposed.Add(key,Tuple.Create(c,i));
                    }
                }
                foreach(var pair in exposed.Values)
                {
                    var c=pair.Item1;int i=pair.Item2;
                    var points=c.Points();var a=points[i];var b=points[(i+1)%4];
                    double x=b[0]-a[0],y=b[1]-a[1],length=Math.Sqrt(x*x+y*y);
                    var run=new EdgeRun{Face="Q"+(i+1),Z=f.Input.Z,End=length,Length=length,Segment=i};
                    if(keepCells)run.Cells=new List<Cell>{c};
                    run.Quality.Add(c.Id,f.Input.Z,c.Ratio,Math.Max(90-c.MinAngle,c.MaxAngle-90),15,1.6);
                    runs.Add(run);
                }
                return runs;
            }
            ScanSide(f,true,-1,runs,keepCells);
            ScanSide(f,true,1,runs,keepCells);
            ScanSide(f,false,-1,runs,keepCells);
            ScanSide(f,false,1,runs,keepCells);
            return runs;
        }
        public static EdgeRun[] Ranked(Grid f,bool keepCells=true)
        {
            return Scan(f,keepCells).OrderByDescending(e=>e.Quality.Flags>0)
                .ThenByDescending(e=>Math.Round(e.Severity,9)).ThenByDescending(e=>e.Quality.Flags).ToArray();
        }
        static void ScanSide(Grid f,bool alongU,int side,List<EdgeRun> runs,bool keepCells)
        {
            int rows=alongU?f.Ny:f.Nx,cols=alongU?f.Nx:f.Ny;
            var along=alongU?f.Us:f.Vs;
            for(int r=0;r<rows;r++)
            {
                int next=r+side;
                EdgeRun run=null;
                for(int i=0;i<cols;i++)
                {
                    var c=alongU?f.Map[i,r]:f.Map[r,i];
                    if(c==null || (next>=0 && next<rows && (alongU?f.Map[i,next]:f.Map[next,i])!=null))
                    {run=null;continue;}
                    if(run==null)
                    {
                        run=new EdgeRun{Z=f.Input.Z,Start=along[i],Face=alongU?(side<0?"-V":"+V"):(side<0?"-U":"+U"),
                            Line=(alongU?f.Vs:f.Us)[side<0?r:r+1]};
                        if(keepCells)run.Cells=new List<Cell>();
                        runs.Add(run);
                    }
                    run.End=along[i+1];
                    run.Length+=alongU?(side<0?c.Bottom:c.Top):(side<0?c.Left:c.Right);
                    if(keepCells)run.Cells.Add(c);
                    run.Quality.Add(c.Id,f.Input.Z,c.Ratio,Math.Max(90-c.MinAngle,c.MaxAngle-90),15,1.6);
                }
            }
        }

        public static void Save(Grid grid,string dir)
        {
            using(var warnings=new StreamWriter(Path.Combine(dir,"edge-warnings.csv")))
            using(var file=new StreamWriter(Path.Combine(dir,"edge-inspection.csv")))
            {
                warnings.WriteLine("z_m,warning,edge_rank,exposed_side,element,check,x_m,y_m,min_angle_deg,max_angle_deg,edge_ratio,min_scaled_jacobian");
                file.WriteLine("z_m,rank,exposed_side,line_m,start_m,end_m,length_m,cells,flagged,max_ratio,max_angle_deviation_deg,worst_ratio_fe,worst_angle_fe,governing_check,selected_fe");
                foreach(var floor in grid.Floors)
                {
                    int rank=0,index=0;
                    var runs=Ranked(floor);
                    foreach(var w in Warnings(runs))
                    {
                        var c=w.Cell;
                        var nodes=floor.Result.Elements[c.Id-1].Nodes.Select(n=>floor.Result.Nodes[n-1]).ToArray();
                        warnings.WriteLine(Numbers.F(floor.Input.Z)+","+(++index)+","+(w.Edge+1)+","+runs[w.Edge].Face+","+
                            c.Id+","+w.Check+","+Numbers.F(nodes.Average(p=>p[0]))+","+Numbers.F(nodes.Average(p=>p[1]))+","+
                            Numbers.F(c.MinAngle)+","+Numbers.F(c.MaxAngle)+","+Numbers.F(c.Ratio)+","+Numbers.F(c.Scaled));
                    }
                    foreach(var run in runs)
                    {
                        var q=run.Quality;
                        file.WriteLine(Numbers.F(run.Z)+","+(++rank)+","+run.Face+","+Numbers.F(run.Line)+","+
                            Numbers.F(run.Start)+","+Numbers.F(run.End)+","+Numbers.F(run.Length)+","+q.Count+","+q.Flags+","+
                            Numbers.F(q.Ratio)+","+Numbers.F(q.Angle)+","+q.RatioId+","+q.AngleId+","+
                            (run.ByAngle?"angle":"ratio")+","+run.WorstId);
                    }
                }
            }
        }

        // Use the physical polygon, including the mapped top and bottom of a
        // faceted slab. The parameter line alone would draw across the slab.
        public void Draw(Graphics ctx,Func<double,float> x,Func<double,float> y)
        {
            int first=Segment>=0?Segment:Face=="-V"?0:Face=="+U"?1:Face=="+V"?2:3;
            var ink=Quality.Flags>0?Color.FromArgb(188,49,26):Color.FromArgb(100,50,175);
            using(var line=new Pen(ink,4))
            using(var halo=new Pen(Color.White,7))
            using(var fill=new SolidBrush(Color.FromArgb(255,208,64)))
            using(var marker=new Pen(ink,2.5f))
            {
                var old=ctx.SmoothingMode;
                ctx.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var path=new PointF[Cells.Count+1];
                for(int i=0;i<Cells.Count;i++)
                {
                    var points=Cells[i].Points();
                    int k=first>=2?(first+1)%4:first;
                    var a=points[k];var b=points[first>=2?first:k+1];
                    path[i]=new PointF(x(a[0]),y(a[1]));
                    path[i+1]=new PointF(x(b[0]),y(b[1]));
                }
                ctx.DrawLines(halo,path);
                ctx.DrawLines(line,path);
                var quad=Highlighted.Points().Select(p=>new PointF(x(p[0]),y(p[1]))).ToArray();
                ctx.FillPolygon(fill,quad);
                ctx.DrawPolygon(marker,quad);
                float cx=quad.Average(p=>p.X),cy=quad.Average(p=>p.Y);
                if(quad.Max(p=>p.X)-quad.Min(p=>p.X)<19 || quad.Max(p=>p.Y)-quad.Min(p=>p.Y)<19)
                {
                    ctx.DrawEllipse(halo,cx-10,cy-10,20,20);
                    ctx.DrawEllipse(marker,cx-10,cy-10,20,20);
                }
                ctx.SmoothingMode=old;
            }
        }
    }
}
