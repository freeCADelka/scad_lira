using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using ScadLira;

namespace SmartMesher
{
    // A structured polygon requires one family of parallel returns. Rotate
    // the coordinate basis, then apply the inverse rotation in Plan.World.
    internal sealed class Axes
    {
        const double Tol=3e-8;
        public double Offset,Error;
        public int Candidates;
        public string Basis;
        sealed class Record
        {
            public string Kind;
            public double[] P;
        }
        sealed class Choice
        {
            public double Angle,Span,Skew;
        }
        static double Axis(double a)
        {
            if(a>Math.PI/2)a-=Math.PI;
            if(a<=-Math.PI/2)a+=Math.PI;
            return a;
        }
        static IEnumerable<Choice> Options(double[] points,bool squareFeatures)
        {
            int n=points.Length;
            var angles=new List<double>{0,Math.PI/2};
            if(!squareFeatures)
                for(int i=0;i<n;i+=2)
                {
                    int j=(i+2)%n;
                    double a=Axis(Math.Atan2(points[i]-points[j],points[j+1]-points[i+1]));
                    if(!angles.Any(x=>Math.Abs(x-a)<1e-12))angles.Add(a);
                }
            foreach(double angle in angles)
            {
                double c=Math.Cos(angle),s=Math.Sin(angle);
                if(angle==Math.PI/2){c=0;s=1;}
                var result=new Choice{Angle=angle};
                bool valid=true,vertical=false;
                for(int i=0;i<n;i+=2)
                {
                    int j=(i+2)%n;
                    double x=points[j]-points[i],y=points[j+1]-points[i+1];
                    double u=Math.Abs(c*x+s*y),v=Math.Abs(c*y-s*x);
                    if(u<=Tol){vertical=true;continue;}
                    if(v>u*Math.Tan(n>=10?40*Math.PI/180:Math.PI/6)+Tol){valid=false;break;}
                    if(v>Tol)result.Skew+=v*v/u;
                    result.Span+=u;
                }
                if(valid && vertical)yield return result;
            }
        }

        // Coalesce only floating point noise from projecting input stations
        // with eight decimal places. Verify every point in the source frame.
        static double Snap(SortedSet<double> stations,double value)
        {
            double x=Math.Round(value,8);
            var near=stations.GetViewBetween(x-Tol,x+Tol);
            if(near.Count!=0)return near.Min;
            stations.Add(x);return x;
        }
        static Plan Rotate(List<Record> records,double angle,out double error)
        {
            error=0;
            if(angle==0)return Plan.Parse(string.Join("\n",records.Select(r=>r.Kind+" "+Numbers.Words(r.P))));
            double c=Math.Cos(angle),s=Math.Sin(angle);
            if(angle==Math.PI/2){c=0;s=1;}
            var us=new SortedSet<double>();var vs=new SortedSet<double>();
            var lines=new List<string>();
            foreach(var record in records)
            {
                var a=(double[])record.P.Clone();
                if(record.Kind=="polygon" || record.Kind=="wall" || record.Kind=="opening" || record.Kind=="column")
                {
                    bool column=record.Kind=="column";
                    for(int i=0;i<(column?2:a.Length);i+=2)
                    {
                        double x=Plan.Key(a[i]),y=Plan.Key(a[i+1]);
                        double u=Snap(us,c*x+s*y),v=Snap(vs,c*y-s*x);
                        double dx=c*u-s*v-x,dy=s*u+c*v-y;
                        error=Math.Max(error,Math.Sqrt(dx*dx+dy*dy));
                        a[i]=u;a[i+1]=v;
                    }
                    if(column){double swap=a[2];a[2]=a[3];a[3]=swap;}
                }
                lines.Add(record.Kind+" "+Numbers.Words(a));
            }
            Plan.Check(error<5e-8,"Cannot preserve the polygon coordinates in this frame.");
            var p=Plan.Parse(string.Join("\n",lines));
            p.Angle+=angle*180/Math.PI;
            if(p.Angle>360)p.Angle-=360;
            if(p.Angle< -360)p.Angle+=360;
            return p;
        }

        public static Plan Choose(string text)
        {
            var records=new List<Record>();
            double[] polygon=null;
            bool square=false;
            foreach(string raw in text.Split('\n'))
            {
                var words=raw.Split('#')[0].Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
                if(words.Length==0)continue;
                string kind=words[0].ToLowerInvariant();
                if(kind=="slab" || kind=="outline")return Fixed(text);
                if(kind=="polygon" && polygon!=null)throw new InvalidDataException("Specify only one polygon.");
                if(kind=="column" || kind=="opening")square=true;
                if(kind=="polygon")Plan.Check(words.Length>=9 && words.Length<=1025 && words.Length%2==1,
                    "Polygon requires 4 to 512 ordered U V pairs.");
                else if(kind!="plate" && words.Length!=5)return Fixed(text);
                var values=words.Skip(1).Select(Numbers.D).ToArray();
                if(kind=="polygon")polygon=values;
                records.Add(new Record{Kind=kind,P=values});
            }
            if(polygon==null || records.Count==0)return Fixed(text);
            var choices=Options(polygon,square).OrderBy(a=>a.Skew).ThenByDescending(a=>a.Span)
                .ThenBy(a=>Math.Abs(a.Angle)).ToArray();
            foreach(var choice in choices)
            {
                try
                {
                    double error;
                    var p=Rotate(records,choice.Angle,out error);
                    p.Recipe=text;
                    p.Direction=new Axes{Offset=choice.Angle*180/Math.PI,Error=error,
                        Candidates=choices.Length,Basis=square?"orthogonal_features":"polygon_returns"};
                    return p;
                }
                catch(InvalidDataException){ /* Try the next geometrically compatible axis. */ }
            }
            return Fixed(text);
        }
        // Traverse exposed edges with material on the left. Outer corners
        // and reentrant corners (including holes) then have distinct angles.
        public void Save(Grid g,string dir)
        {
            var next=new Dictionary<int,int>();
            var prev=new Dictionary<int,int>();
            var element=new Dictionary<int,Cell>();
            foreach(var run in EdgeRun.Scan(g,true))
            {
                int a=run.Face=="-V"?0:run.Face=="+U"?1:run.Face=="+V"?3:2;
                if(g.CornerBlocks)a=new[]{0,1,3,2}[int.Parse(run.Face.Substring(1))-1];
                int b=a==0?1:a==1?3:a==3?2:0;
                foreach(var c in run.Cells)
                {
                    var n=g.Result.Elements[c.Id-1].Nodes;
                    next.Add(n[a],n[b]);prev.Add(n[b],n[a]);element.Add(n[a],c);
                }
            }
            var repair=g.Repair;
            int flags=g.Cells.Count(c=>c.Border && c.Review);
            int before=repair==null?flags:repair.Before,first=repair==null?flags:repair.FirstPass;
            int steered=repair==null?0:repair.Steered;
            var rows=new List<string>{"node,x_m,y_m,z_m,interior_angle_deg,incoming_fe,outgoing_fe,adjacent_edge_flags_first,adjacent_edge_flags_final"};
            foreach(int id in next.Keys.OrderBy(i=>i))
            {
                var a=g.Result.Nodes[prev[id]-1];var v=g.Result.Nodes[id-1];var b=g.Result.Nodes[next[id]-1];
                double x=v[0]-a[0],y=v[1]-a[1],u=b[0]-v[0],w=b[1]-v[1];
                double turn=Math.Atan2(x*w-y*u,x*u+y*w)*180/Math.PI;
                if(Math.Abs(turn)<1e-5)continue;
                var cells=new[]{element[prev[id]],element[id]};
                int end=cells.Distinct().Count(c=>c.Review);
                int start=repair==null || repair.FirstFlags==null?end:cells.Distinct().Count(c=>repair.FirstFlags.Contains(c.Id));
                rows.Add(id+","+string.Join(",",v.Select(Numbers.F))+","+Numbers.F(180-turn)+","+
                    cells[0].Id+","+cells[1].Id+","+start+","+end);
            }
            File.WriteAllLines(Path.Combine(dir,"corners.csv"),rows);
            File.WriteAllLines(Path.Combine(dir,"direction.csv"),new[]{
                "basis,axis_candidates,offset_deg,world_u_deg,max_projection_error_m,corners,boundary_flags_before,boundary_flags_first,boundary_flags_final,steered_nodes",
                Basis+","+Candidates+","+Numbers.F(Offset)+","+Numbers.F(g.Input.Angle)+","+Numbers.F(Error)+","+
                (rows.Count-1)+","+before+","+first+","+flags+","+steered});
        }

        static Plan Fixed(string text)
        {
            var p=Plan.Parse(text);
            p.Direction=new Axes{Candidates=1,Basis="plan_axes"};
            return p;
        }
    }
}
