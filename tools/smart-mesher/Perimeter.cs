using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ScadLira;

namespace SmartMesher
{
    // All proposals move existing interior nodes. Reject an entire proposal
    // before writing any node or cell if a neighbour fails its checks.
    internal sealed partial class Perimeter
    {
        const double Eps=1e-7;
        readonly Grid floor;
        readonly int[,] ids;
        readonly HashSet<int> corners=new HashSet<int>();
        readonly List<string> rows=new List<string>();
        // Addresses remain stable when inspection order changes after repair.
        readonly Dictionary<Tuple<string,int>,Zone> prior=new Dictionary<Tuple<string,int>,Zone>();
        public Zone Previous(EdgeRun run)
        {
            Zone zone;
            return prior.TryGetValue(Tuple.Create(run.Face,run.Cells[0].Id),out zone)?zone:run.Quality;
        }
        public int Before,After,Changed,Moved;
        public string Reason {get;private set;}
        public bool RolledBack {get{return Reason!=null;}}
        public static void Verify(Priority prior,Priority after)
        {
            Plan.Check(prior.Zones.Zip(after.Zones,(a,b)=>a.Count==b.Count && b.Flags<=a.Flags).All(ok=>ok)
                && after.Rim.Ratio<=prior.Rim.Ratio+Eps,
                "Perimeter repair failed the final zone checks.");
            foreach(var pair in new[]{prior.Contact,prior.Ends,prior.Columns,prior.Faces}
                .Zip(new[]{after.Contact,after.Ends,after.Columns,after.Faces},(a,b)=>new{a,b}))
                Plan.Check(pair.b.Ratio<=pair.a.Ratio+Eps && pair.b.Angle<=pair.a.Angle+Eps,
                    "Perimeter repair changed a protected contact.");
        }
        public Perimeter(Grid f,int[,] nodes)
        {
            floor=f;ids=nodes;
            After=Before=f.Cells.Count(c=>c.Border && c.Review);
        }
        public void Rollback(string reason)
        {
            Reason=reason;FirstPass=Before;
            foreach(var run in EdgeRun.Ranked(floor))Record(run,"validation_rollback",0);
        }
        public void Run()
        {
            var runs=EdgeRun.Ranked(floor);
            var visited=new HashSet<int>();
            foreach(var run in runs)
                foreach(var c in run.Cells)if(!visited.Add(c.Id))corners.Add(c.Id);
            bool steer=floor.Input.Direction!=null && floor.Input.Outline!=null && floor.Input.Recipe!=null;
            var patches=steer?new HashSet<int>(floor.Cells.Where(c=>c.Corners!=null).Select(c=>c.Id)):null;
            foreach(var run in runs)Adjust(run);
            if(steer)Align(runs,patches);
            else FirstPass=floor.Cells.Count(c=>c.Border && c.Review);
            After=floor.Cells.Count(c=>c.Border && c.Review);
            double area=floor.Cells.Sum(c=>c.Area);
            Plan.Check(Numbers.Near(area,floor.Area),"Local grading changed the slab area.");
            floor.Area=area;
        }
        static double Deviation(Cell c){return Math.Max(c.MaxAngle-90,90-c.MinAngle);}
        static double Score(Cell c)
        {
            double a=Deviation(c)/15,r=(c.Ratio-1)/.6;
            return a*a+r*r;
        }
        // Every incident cell of a moved node must exist. This fixes all
        // exterior, cutout and reentrant vertices, including diagonal contacts.
        bool Free(int i,int j,bool shiftU,HashSet<int> target,bool mappedStrip=false)
        {
            if(i<=0 || j<=0 || i>=floor.Nx || j>=floor.Ny || ids[i,j]<=floor.Input.Original.Nodes.Count)return false;
            if(!mappedStrip && (shiftU?floor.Input.U.Contains(floor.Us[i]):floor.Input.V.Contains(floor.Vs[j])))return false;
            for(int u=i-1;u<=i;u++)for(int v=j-1;v<=j;v++)
            {
                var c=floor.Map[u,v];
                if(c==null || c.Support || c.Corners!=null || corners.Contains(c.Id) || (c.Border && !target.Contains(c.Id)))return false;
            }
            return true;
        }

        sealed class Proposal
        {
            public readonly Dictionary<int,double[]> Nodes=new Dictionary<int,double[]>();
            public readonly Dictionary<int,Cell> Cells=new Dictionary<int,Cell>();
            public double Gain;
            public int Resolved;
        }
        // Remain parallel where a return shift would exceed the original
        // angle. Ease back only where neighbouring cells have angular margin.
        void Tilt(int k,int inner,int inward,double distance,HashSet<int> target,
            Dictionary<int,double[]> offsets,Dictionary<int,Cell> adjacent)
        {
            double shift=0;
            for(int d=0;d<32;d++)
            {
                int j=inner+d*inward;
                if(!Free(k,j,true,target))break;
                if(d<3)shift=distance*(d==0?.55:d==1?.91:1);
                else
                {
                    int r=inward>0?j-1:j;
                    double angle=Math.Max(Deviation(floor.Map[k-1,r]),Deviation(floor.Map[k,r]));
                    double margin=Math.Max(0,14.9-angle)*Math.PI/180;
                    double allowance=.8*floor.Map[k,r].Left*Math.Tan(margin);
                    if(Math.Abs(shift)<=allowance+1e-10)break;
                    shift-=Math.Sign(shift)*allowance;
                }
                Add(k,j,shift,offsets,adjacent);
            }
        }
        void Adjust(EdgeRun run)
        {
            bool alongU=run.Face[1]=='V';
            int inward=run.Face[0]=='-'?1:-1;
            var along=alongU?floor.Us:floor.Vs;
            var across=alongU?floor.Vs:floor.Us;
            int start=Array.BinarySearch(along,run.Start),line=Array.BinarySearch(across,run.Line);
            var q=run.Quality;
            bool sloping=alongU && q.Angle>5;
            bool shiftU=sloping || !alongU;
            var target=new HashSet<int>(run.Cells.Select(c=>c.Id));
            var offsets=new Dictionary<int,double[]>();
            var adjacent=new Dictionary<int,Cell>();
            var widths=new double[run.Cells.Count+1];
            if(!sloping && q.Ratio<=1.25+Eps){Record(run,"within_target",0);return;}
            for(int a=0;a<=run.Cells.Count;a++)
            {
                int k=start+a;
                double left=a>0?along[k]-along[k-1]:along[k+1]-along[k];
                double right=a<run.Cells.Count?along[k+1]-along[k]:left;
                int inner=line+inward;
                if(sloping)
                {
                    if(a==0 || a==run.Cells.Count)continue;
                    double v=across[line],y=floor.Input.Map(along[k],v);
                    double slope=(floor.Input.Map(along[k+1],v)-floor.Input.Map(along[k-1],v))/(left+right);
                    if(Math.Abs(slope)<.08)continue;
                    double h=Math.Abs(floor.Input.Map(along[k],across[inner])-y);
                    // Tilt the inner columns toward the normal. Recover the
                    // original U position progressively in the transition band.
                    double distance=-inward*Math.Sign(slope)*Math.Min(.24*Math.Min(left,right),.65*h*Math.Abs(slope));
                    Tilt(k,inner,inward,distance,target,offsets,adjacent);
                }
                else
                {
                    int i=alongU?k:inner,j=alongU?inner:k;
                    if(!Free(i,j,shiftU,target))continue;
                    double h=Math.Abs(across[inner]-across[line]);
                    double delta=Math.Sqrt(left*right)-h;
                    widths[a]=inward*Math.Sign(delta)*Math.Min(Math.Abs(delta),.18*h);
                }
            }
            if(!sloping)
            {
                // Ease the change into locked ends in both directions. The
                // taper limits the slope of the first interior row to 3 degrees.
                double slope=Math.Tan(3*Math.PI/180);
                for(int a=1;a<widths.Length;a++)Limit(widths,a,a-1,slope*(along[start+a]-along[start+a-1]));
                for(int a=widths.Length-2;a>=0;a--)Limit(widths,a,a+1,slope*(along[start+a+1]-along[start+a]));
                for(int a=0;a<widths.Length;a++)
                    if(Math.Abs(widths[a])>Eps)
                        Add(alongU?start+a:line+inward,alongU?line+inward:start+a,widths[a],offsets,adjacent);
            }
            Proposal best=null;
            if(sloping && offsets.Count>0)
            {
                // A short, tight interval should not veto the whole facade.
                // Scale the entire column at an offending cell, then retest
                // every touched quad before considering any candidate.
                var reduced=offsets.ToDictionary(p=>p.Key,p=>(double[])p.Value.Clone());
                for(int pass=0;pass<12;pass++)
                {
                    var rejected=new HashSet<double>();
                    var p=Try(reduced,adjacent,shiftU,1,run,true,rejected);
                    if(rejected.Count==0){best=p;break;}
                    foreach(var node in reduced.Values)
                        if(rejected.Contains(node[0]))node[2]*=pass>=8?0:.6;
                }
            }
            if(offsets.Count>0)
                foreach(double amount in new[]{1,.85,.7,.55,.4,.25,.125})
                {
                    var p=Try(offsets,adjacent,shiftU,amount,run,sloping);
                    if(p!=null && (best==null || p.Resolved>best.Resolved ||
                        (p.Resolved==best.Resolved && p.Gain>best.Gain+Eps)))best=p;
                }
            if(sloping && q.Flags>0 && floor.Input.Recipe!=null && floor.Input.Outline!=null)
                best=SearchSlope(run,start,line,inward,target,best);
            string result=offsets.Count==0?"locked":"quality_limit";
            if(best!=null)
            {
                foreach(var pair in best.Nodes)
                {
                    floor.Result.Nodes[pair.Key-1]=floor.Input.World(pair.Value[0],pair.Value[1]);
                    if(floor.Input.Direction!=null)owner[pair.Key]=run;
                }
                foreach(var trial in best.Cells.Values)
                {
                    int i=Array.BinarySearch(floor.Us,trial.Shape.L),j=Array.BinarySearch(floor.Vs,trial.Shape.B);
                    floor.Map[i,j]=floor.Cells[trial.Id-floor.Cells[0].Id]=trial;
                }
                Changed++;Moved+=best.Nodes.Count;result="improved";
            }
            Record(run,result,best==null?0:best.Nodes.Count);
        }
        void Record(EdgeRun run,string result,int moved)
        {
            var q=run.Quality;
            prior.Add(Tuple.Create(run.Face,run.Cells[0].Id),q);
            var cells=run.Cells.Select(c=>floor.Cells[c.Id-floor.Cells[0].Id]).ToArray();
            rows.Add(Numbers.F(run.Z)+","+run.Face+","+Numbers.F(run.Line)+","+Numbers.F(run.Start)+","+Numbers.F(run.End)+","+
                result+","+moved+","+q.Flags+","+cells.Count(c=>c.Review)+","+
                Numbers.F(q.Ratio)+","+Numbers.F(cells.Max(c=>c.Ratio))+","+Numbers.F(q.Angle)+","+Numbers.F(cells.Max(c=>Deviation(c)))+","+
                Numbers.F(run.Cells.Average(c=>Deviation(c)))+","+Numbers.F(cells.Average(c=>Deviation(c)))+","+
                Numbers.F(run.Cells.Average(c=>Score(c)))+","+Numbers.F(cells.Average(c=>Score(c))));
        }
        static void Limit(double[] values,int here,int next,double cap)
        {
            double d=values[here];
            if(d==0)return;
            double near=Math.Max(0,Math.Sign(d)*values[next]);
            values[here]=Math.Sign(d)*Math.Min(Math.Abs(d),near+cap);
        }
        void Add(int i,int j,double d,Dictionary<int,double[]> offsets,Dictionary<int,Cell> adjacent)
        {
            double u=floor.Us[i],v=floor.Input.Map(u,floor.Vs[j]);
            offsets.Add(ids[i,j],new[]{u,v,d,floor.Vs[j]});
            Adjacent(i,j,adjacent);
        }
        void Adjacent(int i,int j,Dictionary<int,Cell> adjacent)
        {
            for(int a=i-1;a<=i;a++)for(int b=j-1;b<=j;b++)
            {
                var c=floor.Map[a,b];adjacent[c.Id]=c;
            }
        }
        bool Allowed(Cell c,Cell test,double[][] points,Zone zone,bool sloping)
        {
            return Local.Measure(test,points,floor.Step,120) && test.MinAngle>=60-Eps && test.Ratio<=2+Eps &&
                (!test.Review || c.Review) && Deviation(test)<=Math.Max(15,Deviation(c))+Eps &&
                (!test.Border || (test.Ratio<=Math.Min(1.8,zone.Ratio)+Eps && Deviation(test)<=Math.Max(sloping?0:3,zone.Angle)+Eps));
        }
        static readonly int[] Order={0,1,3,2};
        Proposal Try(Dictionary<int,double[]> offsets,Dictionary<int,Cell> adjacent,bool shiftU,double amount,EdgeRun run,bool sloping,HashSet<double> rejected=null)
        {
            var candidate=new Proposal();
            int axis=shiftU?0:1,digits=floor.Input.Recipe==null?5:8;
            foreach(var entry in offsets)
            {
                var source=entry.Value;
                if(source[2]==0)continue;
                var point=new[]{source[0],source[1]};
                point[axis]=Math.Round(source[axis]+source[2]*amount,digits);
                // Keep the vertex on its mapped rail, including near a ridge.
                if(sloping)point[1]=floor.Input.Map(point[0],source[3]);
                if(Math.Abs(point[axis]-source[axis])>1e-10)candidate.Nodes.Add(entry.Key,point);
            }
            return Evaluate(candidate,adjacent,run,sloping,rejected);
        }
        Proposal Evaluate(Proposal candidate,Dictionary<int,Cell> adjacent,EdgeRun run,bool sloping,HashSet<double> rejected=null)
        {
            var zone=run.Quality;
            foreach(var c in adjacent.Values)
            {
                var idsHere=floor.Result.Elements[c.Id-1].Nodes;
                var points=c.Points();
                bool modified=false;
                for(int k=0;k<4;k++)
                {
                    double[] p;
                    if(!candidate.Nodes.TryGetValue(idsHere[Order[k]],out p))continue;
                    modified=true;points[k]=p;
                }
                if(!modified)continue;
                var test=new Cell{Shape=c.Shape,Id=c.Id,Border=c.Border};
                if(!Allowed(c,test,points,zone,sloping))
                {
                    if(rejected==null)return null;
                    rejected.Add(c.Shape.L);rejected.Add(c.Shape.R);
                    continue;
                }
                if(test.Border)
                {
                    if(c.Review && !test.Review)candidate.Resolved++;
                    candidate.Gain+=Score(c)-Score(test);
                }
                candidate.Cells.Add(test.Id,test);
            }
            if((rejected!=null && rejected.Count!=0) || candidate.Gain<=.01)return null;
            // Spend a small angular allowance on straight runs only when the
            // worst ratio improves measurably. No additional flags are allowed.
            if(!sloping)
            {
                double worst=0;
                foreach(var c in run.Cells)
                {
                    Cell value;
                    worst=Math.Max(worst,candidate.Cells.TryGetValue(c.Id,out value)?value.Ratio:c.Ratio);
                }
                if(worst>zone.Ratio-.01)return null;
            }
            return candidate;
        }
        public static void Save(Grid grid,string dir)
        {
            const string header="z_m,exposed_side,line_m,start_m,end_m,result,moved_nodes,flags_before,flags_after,ratio_before,ratio_after,angle_before_deg,angle_after_deg,mean_angle_deviation_before_deg,mean_angle_deviation_after_deg,mean_score_before,mean_score_after";
            File.WriteAllLines(Path.Combine(dir,"edge-repair.csv"),new[]{header}.Concat(grid.Floors.SelectMany(f=>f.Repair.rows)));
        }
    }
}
