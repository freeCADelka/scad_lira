using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ScadLira;

namespace SmartMesher
{
    // Propose subdivisions on locked intervals, then validate the actual regenerated
    // mesh. One interval can cross several floors, openings and vertical members.
    internal sealed class Junctions
    {
        const double Eps=1e-7;
        internal sealed class Change
        {
            public readonly HashSet<double> U=new HashSet<double>(),V=new HashSet<double>();
            public readonly HashSet<int> Splits=new HashSet<int>();
        }
        sealed class Site
        {
            public double Z,U,V,Ratio;
            public string Kind,Side;
            public int Id,Count;
        }

        sealed class Edge
        {
            public double Z,Line,Start,End;
            public string Face;
            public readonly Zone Quality=new Zone("edge");
        }

        sealed class Survey
        {
            public readonly List<Site> Sites=new List<Site>();
            public readonly Dictionary<int,double> Offers=new Dictionary<int,double>();
            public readonly List<Edge> Boundary=new List<Edge>();
            public readonly Priority Quality;
            public Survey(Grid grid){Quality=new Priority(grid,Level);}
            static string Kind(int bits)
            {
                if(!Priority.End(bits))return null;
                if(bits==15)return "cross";
                if((bits&3)==3 || (bits&12)==12)return "tee";
                return (bits&3)!=0 && (bits&12)!=0?"corner":"end";
            }
            void Level(Grid f,int[,] mask)
            {
                for(int i=0;i<=f.Nx;i++)for(int j=0;j<=f.Ny;j++)
                {
                    if(mask[i,j]!=0)
                    {
                        int lo=mask[i,j]&15,hi=mask[i,j]>>4;
                        // Do not turn two unrelated runs above and below a floor into a cross.
                        string kind=Kind(lo);
                        if(kind!=null)Inspect(f,kind,i,i,j,j,f.Input.Recipe!=null?"plan":lo==hi?"both":"above");
                        if(hi!=lo && Kind(hi)!=null)Inspect(f,Kind(hi),i,i,j,j,"below");
                    }
                }
                Edges(f,true,-1);Edges(f,true,1);Edges(f,false,-1);Edges(f,false,1);
                var columns=f.Input.Recipe!=null?f.Input.Guides.Where(b=>b.Area>0):f.ColumnsAtLevel.Select(m=>m.Trace);
                foreach(var c in columns.GroupBy(b=>new{b.L,b.R,b.B,b.T}).Select(group=>group.First()))
                    Inspect(f,c.Area>0?"footprint":"column",Array.BinarySearch(f.Us,c.L),Array.BinarySearch(f.Us,c.R),
                        Array.BinarySearch(f.Vs,c.B),Array.BinarySearch(f.Vs,c.T),"axis");
            }
            // Scan each face of each continuous boundary run separately. Scan
            // order is stable because the source geometry and voids stay fixed.
            void Edges(Grid f,bool alongU,int side)
            {
                int rows=alongU?f.Ny:f.Nx,cols=alongU?f.Nx:f.Ny;
                for(int r=0;r<rows;r++)
                {
                    int next=r+side;
                    Edge run=null;
                    for(int i=0;i<cols;i++)
                    {
                        var c=alongU?f.Map[i,r]:f.Map[r,i];
                        if(c==null || (next>=0 && next<rows && (alongU?f.Map[i,next]:f.Map[next,i])!=null))
                        {run=null;continue;}
                        var along=alongU?f.Us:f.Vs;
                        if(run==null)
                        {
                            run=new Edge{Z=f.Input.Z,Start=along[i],Face=alongU?(side<0?"-V":"+V"):(side<0?"-U":"+U"),
                                Line=(alongU?f.Vs:f.Us)[side<0?r:r+1]};
                            Boundary.Add(run);
                        }
                        run.End=along[i+1];
                        run.Quality.Add(c.Id,f.Input.Z,c.Ratio,Math.Max(90-c.MinAngle,c.MaxAngle-90),15,1.6);
                    }
                }
            }
            void Inspect(Grid f,string kind,int l,int r,int b,int t,string side)
            {
                var s=new Site{Z=f.Input.Z,U=.5*(f.Us[l]+f.Us[r]),V=.5*(f.Vs[b]+f.Vs[t]),Kind=kind,Side=side};
                for(int i=Math.Max(0,l-1);i<=Math.Min(f.Nx-1,r);i++)
                    for(int j=Math.Max(0,b-1);j<=Math.Min(f.Ny-1,t);j++)
                    {
                        var cell=f.Map[i,j];if(cell==null)continue;
                        s.Count++;
                        if(cell.Ratio>s.Ratio){s.Ratio=cell.Ratio;s.Id=cell.Id;}
                        if(kind=="end" || cell.Ratio<=1.2+Eps)continue;
                        var box=cell.Shape;
                        bool u=box.R-box.L>box.T-box.B;
                        int k=f.Strip(u?.5*(box.L+box.R):.5*(box.B+box.T),u);
                        int n=f.Divisions(k);
                        double reduced=cell.Ratio*n/(n+1);
                        double gain=cell.Ratio-Math.Max(reduced,1/reduced);
                        if(gain<.01)continue;
                        double prior;
                        if(!Offers.TryGetValue(k,out prior) || gain>prior)Offers[k]=gain;
                    }
                if(s.Count>0)Sites.Add(s);
            }
            static bool Worse(Zone a,Zone b)
            {
                return b.Flags>a.Flags || b.Angle>a.Angle+Eps || b.Ratio>a.Ratio+Eps;
            }
            public string Check(Survey trial)
            {
                if(Worse(Quality.Rim,trial.Quality.Rim))return "perimeter";
                if(trial.Sites.Count!=Sites.Count || trial.Boundary.Count!=Boundary.Count)return "topology";
                for(int i=0;i<Boundary.Count;i++)
                {
                    var a=Boundary[i];var b=trial.Boundary[i];
                    if(a.Z!=b.Z || a.Face!=b.Face || a.Line!=b.Line || a.Start!=b.Start || a.End!=b.End)return "topology";
                    if(Worse(a.Quality,b.Quality))return "edge";
                }
                bool improved=false;
                for(int i=0;i<Sites.Count;i++)
                {
                    var a=Sites[i];var b=trial.Sites[i];
                    if(a.Kind!=b.Kind || a.Side!=b.Side || a.Z!=b.Z || a.U!=b.U || a.V!=b.V)return "topology";
                    if(b.Ratio>a.Ratio+Eps)return "other_site";
                    if(a.Kind!="end" && a.Ratio-b.Ratio>=.01)improved=true;
                }
                if(!improved)return "no_gain";
                if(Worse(Quality.Contact,trial.Quality.Contact) || Worse(Quality.Columns,trial.Quality.Columns) ||
                    Worse(Quality.Ends,trial.Quality.Ends))return "support";
                if(Worse(Quality.Faces,trial.Quality.Faces))return "wall_rows";
                if(trial.Quality.Ring.Flags>Quality.Ring.Flags || trial.Quality.Span.Flags>Quality.Span.Flags)return "transition";
                return "accepted";
            }
        }

        readonly Survey baseline;
        Survey current;
        readonly HashSet<int> extra=new HashSet<int>();
        readonly List<string> trials=new List<string>{"trial,axis,start_m,end_m,prior_divisions,total_elements,result"};
        public int Gains {get{return baseline.Sites.Where((s,i)=>s.Kind!="end" && s.Ratio-current.Sites[i].Ratio>=.01).Count();}}
        public int ElementDelta {get{return current.Quality.Elements-baseline.Quality.Elements;}}
        public int Attempts {get;private set;}
        Junctions(Grid g){current=baseline=new Survey(g);}
        public static Grid Improve(Grid g)
        {
            var study=new Junctions(g);
            // Bound total work for large models. Prefer high predicted gains, with
            // deterministic ties. A joint can need two splits to improve its maximum.
            int budget=Math.Max(1,Math.Min(6,180000/g.Result.Elements.Count));
            var keys=study.baseline.Offers.OrderByDescending(p=>p.Value).ThenBy(p=>p.Key)
                .Take(8).Select(p=>p.Key).ToArray();
            if(study.current.Sites.Any(site=>site.Kind!="end" && site.Ratio>1.2+Eps) &&
                study.current.Sites.Any(site=>site.Kind!="footprint"))g=study.Try(g,new[]{0});
            if(study.extra.Count==0 && keys.Length>1 && study.Attempts<budget)g=study.Try(g,keys);
            if(study.extra.Count==0)
                foreach(int key in keys)
                {
                    if(study.Attempts>=budget)break;
                    g=study.Try(g,new[]{key});
                }
            g.JunctionStudy=study;
            return g;
        }
        Grid Try(Grid previous,int[] keys)
        {
            Attempts++;
            var selection=new Change();
            if(keys[0]==0)
            {
                foreach(var site in baseline.Sites.Where(s=>s.Kind!="footprint"))
                {
                    selection.U.Add(site.U);
                    selection.V.Add(site.V);
                }
            }
            else
            {
                selection.Splits.UnionWith(extra);
                selection.Splits.UnionWith(keys);
            }
            Grid trial=null;
            string reason;
            try
            {
                trial=Grid.BuildCore(previous.Input,previous.Step,true,true,3,selection);
            }
            catch(InvalidDataException)
            {
                // Infeasible spacing, failed load checks and invalid members never
                // replace the last fully checked mesh.
            }
            if(trial==null)reason="invalid_trial";
            else if(20L*trial.Result.Elements.Count>21L*baseline.Quality.Elements)reason="element_budget";
            else
            {
                var candidate=new Survey(trial);
                reason=current.Check(candidate);
                if(reason=="accepted"){current=candidate;extra.UnionWith(keys);}
            }
            foreach(int key in keys)
                trials.Add(Attempts+","+(key==0?"UV,,,":previous.StripBounds(key)+","+previous.Divisions(key))+","+
                    (trial==null?"":trial.Result.Elements.Count.ToString())+","+reason);
            return reason=="accepted"?trial:previous;
        }
        public void Save(string dir)
        {
            var rows=new List<string>{"z_m,u_m,v_m,kind,quads_before,quads_after,ratio_before,ratio_after,worst_fe_after,result,side"};
            for(int i=0;i<baseline.Sites.Count;i++)
            {
                var a=baseline.Sites[i];var b=current.Sites[i];
                rows.Add(Numbers.F(a.Z)+","+Numbers.F(a.U)+","+Numbers.F(a.V)+","+a.Kind+","+a.Count+","+b.Count+","+
                    Numbers.F(a.Ratio)+","+Numbers.F(b.Ratio)+","+b.Id+","+(a.Ratio>b.Ratio+Eps?"improved":"retained")+","+a.Side);
            }
            File.WriteAllLines(Path.Combine(dir,"junctions.csv"),rows);
            File.WriteAllLines(Path.Combine(dir,"strip-trials.csv"),trials);
            rows.Clear();
            rows.Add("z_m,exposed_side,line_m,start_m,end_m,edges_before,edges_after,ratio_before,ratio_after,angle_deviation_before_deg,angle_deviation_after_deg,flags_before,flags_after,worst_ratio_fe_after");
            for(int i=0;i<baseline.Boundary.Count;i++)
            {
                var edge=baseline.Boundary[i];
                var a=edge.Quality;var b=current.Boundary[i].Quality;
                rows.Add(Numbers.F(edge.Z)+","+edge.Face+","+Numbers.F(edge.Line)+","+Numbers.F(edge.Start)+","+Numbers.F(edge.End)+","+
                    a.Count+","+b.Count+","+Numbers.F(a.Ratio)+","+Numbers.F(b.Ratio)+","+Numbers.F(a.Angle)+","+Numbers.F(b.Angle)+","+
                    a.Flags+","+b.Flags+","+b.RatioId);
            }
            File.WriteAllLines(Path.Combine(dir,"edge-checks.csv"),rows);
        }
    }
}
