using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using ScadLira;

namespace SmartMesher
{
    internal sealed class Cell
    {
        public Box Shape;
        public double[][] Corners;
        public double[][] Points()
        {
            return Corners??new[]{new[]{Shape.L,BL},new[]{Shape.R,BR},new[]{Shape.R,TR},new[]{Shape.L,TL}};
        }
        public bool Border, Support;
        public int Id;
        public double BL,BR,TR,TL,Area,Ratio,MinAngle,MaxAngle,Scaled;
        public double Left {get{return TL-BL;}}
        public double Right {get{return TR-BR;}}
        public double Bottom {get{return Edge(BR-BL);}}
        public double Top {get{return Edge(TR-TL);}}
        double Edge(double rise)
        {
            double width=Shape.R-Shape.L;
            return Math.Sqrt(width*width+rise*rise);
        }
        public void Measure(Plan p)
        {
            double l=Shape.L,r=Shape.R;
            BL=p.Map(l,Shape.B);BR=p.Map(r,Shape.B);
            TL=p.Map(l,Shape.T);TR=p.Map(r,Shape.T);
            Plan.Check(Left>0 && Right>0 && r>l,"Inverted or collapsed quadrilateral.");
            Area=(Left+Right)*.5*(r-l);
            var lengths=new[]{Bottom,Top,Left,Right};
            Ratio=lengths.Max()/lengths.Min();
            double slope=Math.Max(Math.Abs(TR-TL),Math.Abs(BR-BL))/(r-l);
            double deviation=Math.Atan(slope)*180/Math.PI;
            MinAngle=90-deviation;MaxAngle=90+deviation;Scaled=1/Math.Sqrt(1+slope*slope);
        }
        public bool Contains(double x,double y)
        {
            if(Corners!=null)
            {
                for(int i=0;i<4;i++)
                {
                    var a=Corners[i];var b=Corners[(i+1)%4];
                    if((b[0]-a[0])*(y-a[1])<(b[1]-a[1])*(x-a[0]))return false;
                }
                return true;
            }
            double t=(x-Shape.L)/(Shape.R-Shape.L);
            return t>=0 && t<=1 && y>=BL+(BR-BL)*t && y<=TL+(TR-TL)*t;
        }
        public string Zone { get {return Border ? (Support?"rim+support":"rim") : (Support?"support":"span");} }
        public bool RatioFlag {get{return Ratio>(Border||Support?1.6:2.0)+1e-8;}}
        public bool AngleFlag {get{return MinAngle<75-1e-7 || MaxAngle>105+1e-7;}}
        public bool Review {get{return RatioFlag || AngleFlag;}}
    }

    internal sealed class Grid
    {
        public readonly Plan Input;
        public readonly Structure Members=new Structure();
        public readonly Model Result;
        public readonly List<Grid> Floors=new List<Grid>();
        public IEnumerable<Cell> AllCells {get{return Floors.SelectMany(f=>f.Cells);}}
        public readonly bool Refine;
        public int Split,Applied;
        public bool LocalMode;
        public int LocalRevision;
        public Junctions JunctionStudy;
        public Perimeter Repair;
        public Paving.CrossField Field;
        public List<string> WingTrials;
        public string WingStrategy;
        public bool CornerBlocks;
        // A signed index addresses one original strip across all connected levels.
        internal int Strip(double coordinate,bool alongU)
        {
            int k=Array.BinarySearch(alongU?x:y,coordinate);
            int index=k<0?~k:k+1;
            return alongU?index:-index;
        }
        internal int Divisions(int key){return key>0?nx[key-1]:ny[-key-1];}
        internal string StripBounds(int key)
        {
            var a=key>0?x:y;
            int k=Math.Abs(key);
            return (key>0?"U":"V")+","+Numbers.F(a[k-1])+","+Numbers.F(a[k]);
        }
        public readonly List<string> Patches=new List<string>();
        public readonly List<Structure.Contact> BeamsAtLevel=new List<Structure.Contact>();
        public readonly List<Structure.Contact> ColumnsAtLevel=new List<Structure.Contact>();
        public readonly List<Cell> Cells=new List<Cell>();
        public double Area, Rim, Step;
        public readonly List<string> Balance=new List<string>();
        public readonly List<string> LevelBalance=new List<string>();
        public int Nx,Ny;
        public double[] Us,Vs;
        public double ViewBottom {get{return Input.Outline==null?Vs[0]:Input.Outline.Bottom;}}
        public double ViewTop {get{return Input.Outline==null?Vs.Last():Input.Outline.Top;}}
        public Cell[,] Map;
        const int Limit=120000;
        int[,] domain;
        bool[,] near;
        double[] x,y;
        int[] nx,ny;
        Dictionary<double,int> ix,iy;

        internal Grid(Plan p,double h,bool refine,Model model)
        {
            Input=p;Step=h;Refine=refine;Result=model;
            Floors.Add(this);
            Members.Contacts.AddRange(p.Members.Contacts.Select(c=>c.Copy()));
        }
        public static Grid Build(Plan p,double h,bool refine=false,bool local=false,bool gradeTips=true,bool junctions=true,bool repair=false)
        {
            if(p.Paved!=null)
            {
                Plan.Check(h>=.005 && h<=100,"Maximum step must be between 0.005 and 100 m.");
                var result=new Grid(p,h,true,new Model());
                p.Paved.Build(result);return p.Cross?Paving.Align(result):result;
            }
            int revision=!local?0:!gradeTips?1:!junctions?2:3;
            Plan.Check(!repair || !p.Members.Stacked,"Perimeter repair is unavailable for nested wall rows.");
            var grid=BuildCore(p,h,refine,local,revision,null);
            if(revision==3)grid=Junctions.Improve(grid);
            if(!repair)return Paving.Reblock(grid);
            var prior=new Priority(grid);
            try
            {
                foreach(var f in grid.Floors)
                {
                    f.Repair=new Perimeter(f,f.ids);
                    f.Repair.Run();
                }
                if(grid.Floors.Any(f=>f.Repair.Moved!=0))
                {
                    grid.Balance.Clear();grid.LevelBalance.Clear();
                    grid.VerifyResult();
                    Perimeter.Verify(prior,new Priority(grid));
                }
                return Paving.Reblock(grid);
            }
            catch(InvalidDataException ex)
            {
                // Restore the previously validated model, including its load audit.
                grid=Build(p,h,refine,local,gradeTips,junctions,false);
                if(grid.CornerBlocks)return grid;
                foreach(var f in grid.Floors)
                {
                    f.Repair=new Perimeter(f,f.ids);
                    f.Repair.Rollback(ex.Message);
                }
                return grid;
            }
        }
        internal static Grid BuildCore(Plan p,double h,bool refine,bool local,int revision,Junctions.Change change)
        {
            Plan.Check(h>=.005 && h<=100,"Maximum step must be between 0.005 and 100 m.");
            Plan.Check(!local || !p.Members.Stacked,"Use uniform nested subdivision for existing wall rows.");
            var g=new Grid(p,h,refine || local || p.Floors.Count>1,new Model());
            foreach(var f in p.Floors.Skip(1)) g.Floors.Add(new Grid(f,h,g.Refine,g.Result));

            // All levels contribute constraints before any new node is numbered.
            bool nested=p.Members.Stacked;
            var guides=p.Floors.SelectMany(f=>f.Guides).Where(b=>!nested && (!local || !Local.Candidate(b))).ToArray();
            var u=new SortedSet<double>(p.Floors.SelectMany(f=>f.U));
            var v=new SortedSet<double>(p.Floors.SelectMany(f=>f.V));
            g.x=g.Bands(u,change==null?null:change.U,guides.SelectMany(b=>new[]{b.L,b.R}));
            g.y=g.Bands(v,change==null?null:change.V,guides.SelectMany(b=>new[]{b.B,b.T}));
            Budget((long)(g.x.Length-1)*g.Floors.Count,g.y.Length-1);
            if(nested)
            {
                double longest=Math.Max(p.Floors.SelectMany(f=>f.Tiles).Max(t=>Math.Max(t.R-t.L,t.T-t.B)),
                    p.Members.Contacts.Where(c=>c.IsWall).Max(c=>Math.Abs(c.BaseZ-c.Z)));
                double splits=Math.Max(1,Math.Ceiling(longest/h-1e-8));
                Plan.Check(splits<=Limit,"Grid exceeds 120,000 candidate cells.");
                g.Split=(int)splits;
                g.nx=Enumerable.Repeat(g.Split,g.x.Length-1).ToArray();
                g.ny=Enumerable.Repeat(g.Split,g.y.Length-1).ToArray();
            }
            else {g.nx=Counts(g.x,h);g.ny=Counts(g.y,h);}
            g.CheckBudget();
            foreach(var f in g.Floors)
            {
                f.Split=g.Split;f.LocalMode=local;f.LocalRevision=revision;
                f.BeamsAtLevel.AddRange(g.Members.Contacts.Where(c=>c.Beam && c.BaseZ==f.Input.Z));
                f.ColumnsAtLevel.AddRange(g.Members.Contacts.Where(c=>c.Column &&
                    (c.BaseZ==f.Input.Z || (c.Both && c.Z==f.Input.Z))).GroupBy(c=>c.Start).Select(group=>group.First()));
                f.x=g.x;f.y=g.y;f.nx=g.nx;f.ny=g.ny;
                f.Domain();
                f.MarkStrips();
            }
            // One fixed point for all floors avoids hanging nodes at wall heads.
            for(int pass=0;!nested;pass++)
            {
                bool changed=Smooth(g.x,g.nx)|Smooth(g.y,g.ny);
                foreach(var f in g.Floors)changed|=f.Size();
                g.CheckBudget();
                if(!changed && change!=null && change.Splits.Count>0)
                {
                    foreach(int key in change.Splits)
                        if(key>0)g.nx[key-1]++;else g.ny[-key-1]++;
                    g.CheckBudget();
                    change=null;
                    continue;
                }
                if(!changed)break;
                Plan.Check(pass<48,"Spacing did not stabilize. Review the locked grid lines.");
            }
            var m=p.Original;
            g.Result.Title=m.Title;g.Result.Scheme=5;
            g.Result.Notes.AddRange(m.Notes);
            foreach(var prop in m.Properties)g.Result.Properties.Add(prop.Key,prop.Value);
            foreach(var c in m.Cases)g.Result.Cases.Add(c.Key,c.Value);
            g.Result.Nodes.AddRange(m.Nodes);
            foreach(var f in g.Floors)f.Generate(revision>=2);
            g.Transfer();
            return g;
        }
        void CheckBudget()
        {
            long rows=ny.Sum(v=>(long)v),cols=nx.Sum(v=>(long)v);
            Plan.Check(rows<=Limit && cols<=Limit,"Grid exceeds 120,000 candidate cells.");
            Budget(rows*Floors.Count,cols);
        }
        static Dictionary<double,int> Index(double[] a)
        {
            var d=new Dictionary<double,int>();
            for(int i=0;i<a.Length;i++)d.Add(Plan.Key(a[i]),i);
            return d;
        }
        static void Budget(long a,long b)
        {
            Plan.Check(a>0 && b>0 && a*b<=Limit,"Grid exceeds 120,000 candidate cells. Increase step or simplify closely spaced guides.");
        }
        int At(int i,int j)
        {
            return i<0||j<0||i>=x.Length-1||j>=y.Length-1 ? 0 : domain[i,j];
        }
        double Offset(int band,double station,ISet<double> balance)
        {
            if(band==1)return 1.05*Step;
            return (balance!=null && balance.Contains(station)?.5:.45)*Step;
        }
        double[] Bands(SortedSet<double> stations,ISet<double> balance,IEnumerable<double> support)
        {
            var a=stations.ToArray();
            var marks=new HashSet<double>(support);
            var result=new SortedSet<double>(a);
            for(int i=1;i<a.Length;i++)
            {
                double l=a[i-1],r=a[i];
                bool left=marks.Contains(l),right=marks.Contains(r);
                if(Refine && (left || right))
                {
                    // Two graded rows beside a contact, with enough space left for
                    // the span or for the matching band on the opposite side.
                    int digits=Input.Recipe==null?5:8;
                    double gap=(r-l)/Step;
                    bool pair=left && right;
                    int bands=gap>=(pair?2.75:1.75)?2:gap>=(pair?1.50:1.0)?1:0;
                    for(int k=0;k<bands;k++)
                    {
                        if(left)result.Add(Math.Round(l+Offset(k,l,balance),digits));
                        if(right)result.Add(Math.Round(r-Offset(k,r,balance),digits));
                    }
                    continue;
                }
                double d=.55*Step;
                if(r-l >= (left && right ? 3 : 2)*d)
                {
                    if(left) result.Add(Math.Round(l+d,Input.Recipe==null?5:8));
                    if(right) result.Add(Math.Round(r-d,Input.Recipe==null?5:8));
                }
            }
            return result.ToArray();
        }
        void Domain()
        {
            ix=Index(x);iy=Index(y);
            domain=new int[x.Length-1,y.Length-1];
            near=new bool[x.Length-1,y.Length-1];
            for(int k=0;k<Input.Tiles.Count;k++)
            {
                Box t=Input.Tiles[k];
                for(int i=ix[t.L];i<ix[t.R];i++)
                    for(int j=iy[t.B];j<iy[t.T];j++)
                    {
                        Plan.Check(domain[i,j]==0,"Overlapping slabs or duplicate plates.");
                        domain[i,j]=k+1;
                    }
            }
            foreach(var o in Input.Openings)
                for(int i=ix[o.L];i<ix[o.R];i++)
                    for(int j=iy[o.B];j<iy[o.T];j++)
                    {
                        Plan.Check(domain[i,j]!=0,"Openings must be disjoint and fully inside the slab envelope.");
                        domain[i,j]=0;
                    }
            // Edge connectivity and corner topology are checked on the exact station partition.
            var queue=new Queue<int>();
            var seen=new bool[x.Length-1,y.Length-1];
            int count=0;
            for(int i=0;i<x.Length;i++)
                for(int j=0;j<y.Length;j++)
                {
                    bool a=At(i,j)>0,b=At(i-1,j)>0,c=At(i-1,j-1)>0,d=At(i,j-1)>0;
                    Plan.Check(!(a==c && b==d && a!=b),"Point-only contact or pinched opening at a grid corner.");
                    if(a && count++==0){seen[i,j]=true;queue.Enqueue(i*y.Length+j);}
                }
            Plan.Check(count>0,"No slab remains after cutouts.");
            int[] dx={-1,1,0,0},dy={0,0,-1,1};
            while(queue.Count>0)
            {
                int key=queue.Dequeue();count--;
                for(int k=0;k<4;k++)
                {
                    int i=key/y.Length+dx[k],j=key%y.Length+dy[k];
                    if(At(i,j)>0 && !seen[i,j]) {queue.Enqueue(i*y.Length+j);seen[i,j]=true;}
                }
            }
            Plan.Check(count==0,"Disconnected slab regions. Mesh each region separately.");
            long effort=0;
            foreach(var b in Input.Guides)
            {
                int l=ix[b.L],r=ix[b.R],s=iy[b.B],t=iy[b.T];
                effort+=(long)(r-l+2)*(t-s+2);
                Plan.Check(effort<=5000000,"Too many overlapping guides.");
                for(int i=l;i<Math.Max(l+1,r);i++)
                    for(int j=s;j<Math.Max(s+1,t);j++)
                        Plan.Check(At(i,j)>0 || (l==r && At(i-1,j)>0) || (s==t && At(i,j-1)>0) ||
                                   (l==r && s==t && At(i-1,j-1)>0),"A wall or column leaves the slab or crosses a cutout.");
            }
        }

        // Every hard station survives. Grade line spacing near edges and supports,
        // then split long strips against perpendicular widths, critical strips first.
        static int[] Counts(double[] a,double h)
        {
            int[] n=new int[a.Length-1];
            for(int i=0;i<n.Length;i++)
            {
                double w=a[i+1]-a[i];
                Plan.Check(w>=.0001 && w>=h/40-1e-10,"Stations only "+Numbers.F(w)+" m apart. Check close lines or reduce step.");
                n[i]=Math.Max(1,(int)Math.Ceiling(w/h-1e-9));
            }
            return n;
        }
        static double Width(double[] a,int i,int[] n){return (a[i+1]-a[i])/n[i];}
        static bool Tighten(double[] a,int i,int[] n,double cap)
        {
            double required=Math.Ceiling((a[i+1]-a[i])/cap-1e-9);
            Plan.Check(required<=Limit && required>=0,"Grid exceeds 120,000 candidate cells. Review transition space and guide spacing.");
            int need=(int)required;
            if(need<=n[i])return false;
            n[i]=need;return true;
        }
        static bool Smooth(double[] a,int[] n)
        {
            bool changed=false;
            for(int i=1;i<n.Length;i++)
            {
                changed|=Tighten(a,i,n,1.55*Width(a,i-1,n));
                changed|=Tighten(a,i-1,n,1.55*Width(a,i,n));
            }
            return changed;
        }
        bool[,] critical;
        void MarkStrips()
        {
            critical=new bool[nx.Length,ny.Length];
            foreach(var b in Input.Guides)
                for(int i=Math.Max(0,ix[b.L]-1);i<=Math.Min(nx.Length-1,ix[b.R]);i++)
                    for(int j=Math.Max(0,iy[b.B]-1);j<=Math.Min(ny.Length-1,iy[b.T]);j++)
                    {
                        near[i,j]=true;
                        if(Split==0 && (Refine || (i>=ix[b.L] && i<ix[b.R] && j>=iy[b.B] && j<iy[b.T])))
                        {
                            double fraction=LocalMode && Local.Candidate(b)?.8:Refine?.50:.55;
                            Tighten(x,i,nx,fraction*Step);
                            Tighten(y,j,ny,fraction*Step);
                        }
                    }
            for(int i=0;i<nx.Length;i++)
                for(int j=0;j<ny.Length;j++)
                {
                    if(Split>0 || domain[i,j]==0) continue;
                    bool u=At(i-1,j)==0 || At(i+1,j)==0, v=At(i,j-1)==0 || At(i,j+1)==0;
                    critical[i,j]=near[i,j]||u||v;
                    if(u)Tighten(y,j,ny,.8*Step);
                    if(v)Tighten(x,i,nx,.8*Step);
                }
        }
        bool Size()
        {
            bool changed=false;
            for(int i=0;i<nx.Length;i++)
                for(int j=0;j<ny.Length;j++)
                {
                    if(domain[i,j]==0) continue;
                    double cap=critical[i,j]?(Refine?1.55:1.7):(Refine?2.0:2.3);
                    // Leave room for transition cells to grow when nearby nodes move.
                    if(LocalMode && !critical[i,j])cap=1.65;
                    double scale=1,max=1,stretch=1;
                    var env=Input.Outline;
                    if(env!=null)
                    {
                        env.Factors(x[i],x[i+1],y[j],y[j+1],out scale,out max,out stretch);
                        if(env is Polygon && ((Polygon)env).Steep)
                            cap=Math.Max(cap,1.15*Math.Sqrt(max*stretch/scale));
                        if(env is Polygon && ((Polygon)env).Steep && stretch>1)
                        {
                            changed|=Tighten(y,j,ny,.87*Step/max);
                            changed|=Tighten(x,i,nx,.87*Step/stretch);
                        }
                        changed|=Tighten(y,j,ny,Step/max);
                        changed|=Tighten(x,i,nx,Step/stretch);
                    }
                    changed|=Tighten(x,i,nx,cap*Width(y,j,ny)*scale/stretch);
                    changed|=Tighten(y,j,ny,cap*Width(x,i,nx)/max);
                }
            return changed;
        }
        double[] Expand(double[] a,int[] n,out int[] strip)
        {
            strip=new int[n.Sum()];
            var result=new double[strip.Length+1];
            int k=0;
            for(int i=0;i<n.Length;i++)
                for(int j=0;j<n[i];j++)
                {
                    strip[k]=i;
                    double point=a[i]+j*Width(a,i,n);
                    // LIRA 2024 writes solver coordinates with five fractional places.
                    // Align only generated interior stations, never move an input node.
                    if(j!=0 && Input.Recipe==null) point=Math.Round(point,5);
                    result[k++]=point;
                }
            result[k]=a.Last();
            return result;
        }
        int[,] ids;
        int Node(int i,int j)
        {
            if(ids[i,j]==0)
            {
                Result.Nodes.Add(Input.World(Us[i],Input.Map(Us[i],Vs[j])));
                ids[i,j]=Result.Nodes.Count;
            }
            return ids[i,j];
        }
        void Generate(bool gradeTips)
        {
            var m=Input.Original;
            int[] si,sj;
            Us=Expand(x,nx,out si);Vs=Expand(y,ny,out sj);
            Nx=si.Length;Ny=sj.Length;
            Map=new Cell[Nx,Ny];ids=new int[Nx+1,Ny+1];
            // Retain original nodal IDs including every point restraint and force target.
            foreach(int id in Input.SlabNodes)
            {
                var n=m.Nodes[id-1];
                int i=Array.BinarySearch(Us,Plan.Key(n[0])), j=Array.BinarySearch(Vs,Plan.Key(n[1]));
                Plan.Check(i>=0 && j>=0 && ids[i,j]==0,"Coincident or unaligned source nodes. Resolve joints explicitly.");
                ids[i,j]=id;
            }
            for(int j=0;j<Ny;j++)
                for(int i=0;i<Nx;i++)
                {
                    int u=si[i],v=sj[j],tile=domain[u,v];
                    if(tile==0) continue;
                    var t=Input.Tiles[tile-1];
                    var b=new Box(Us[i],Vs[j],Us[i+1],Vs[j+1],t.Parent);
                    Plan.Check(b.Area>0 && b.R>b.L && b.T>b.B,"Grid precision collapse.");
                    var cell=new Cell{Shape=b,Id=Result.Elements.Count+1};
                    cell.Measure(Input);
                    if(near[u,v]) cell.Support=Input.Guides.Any(g=>g.Intersects(b));
                    int prop=t.Parent==0?1:m.Elements[t.Parent-1].Property;
                    int[] nodes={Node(i,j),Node(i+1,j),Node(i,j+1),Node(i+1,j+1)};
                    Result.Elements.Add(new Element{Type=44,Property=prop,Nodes=nodes});
                    Area+=cell.Area;Map[i,j]=cell;Cells.Add(cell);
                }
            for(int j=0;j<Ny;j++)
                for(int i=0;i<Nx;i++)
                {
                    var c=Map[i,j];
                    if(c==null) continue;
                    double exposed=0;
                    if(i==0 || Map[i-1,j]==null)exposed+=c.Left;
                    if(i==Nx-1 || Map[i+1,j]==null)exposed+=c.Right;
                    if(j==0 || Map[i,j-1]==null)exposed+=c.Bottom;
                    if(j==Ny-1 || Map[i,j+1]==null)exposed+=c.Top;
                    c.Border=exposed>0;
                    Rim+=exposed;
                }
            if(LocalMode)Local.Apply(this,ids,gradeTips);
            var polygon=Input.Outline as Polygon;
            var forced=polygon!=null && polygon.Steep?Paving.SteepRows(this):new HashSet<int>();
            double gross=Input.Outline==null?Input.Tiles.Sum(b=>b.Area):Input.Outline.Area;
            Plan.Check(Numbers.Near(Area,gross-Input.Openings.Sum(b=>b.Area)),"Area conservation failed.");
            if(Input.Outline!=null)
                Plan.Check(Numbers.Near(Rim,Input.Outline.Length+Input.Openings.Sum(o=>2*((o.R-o.L)+(o.T-o.B)))),"Perimeter conservation failed.");
            if(Refine)Plan.Check(Cells.Where(c=>c.Support).All(c=>c.MinAngle>=89.99999),
                "A support contact is outside the straight band. Increase clearance before refining.");
            Plan.Check(Cells.All(c=>(c.MinAngle>=60-1e-7 || forced.Contains(c.Id)) && c.Ratio<=2.5+1e-8),"Angle or edge ratio outside mesh limits.");
            Plan.Check(!Cells.Any(c=>c.Ratio>1.8+1e-8 && (c.Support||c.Border)),"Critical aspect limit exceeded.");
        }

        static double[] Sum(Model m,IEnumerable<Load> loads)
        {
            var s=new double[6];
            foreach(var l in loads)
            {
                double f=l.Value;
                if(l.Dir>3){s[l.Dir-1]+=f;continue;}
                double[] p;
                if(l.Kind==0) p=m.Nodes[l.Target-1];
                else
                {
                    var g=Geometry.Measure(m,m.Elements[l.Target-1]);
                    f*=g[0];p=new[]{g[1],g[2],g[3]};
                }
                var force=new double[3];force[l.Dir-1]=f;
                var m0=Geometry.Cross(p,force);
                for(int k=0;k<3;k++){s[k]+=force[k];s[k+3]+=m0[k];}
            }
            return s;
        }

        void Transfer()
        {
            var m=Input.Original;
            Members.Append(this);
            foreach(var s in m.Supports) Result.Supports.Add(s.Key,s.Value);
            Result.Elements.AddRange(m.Elements.Where(e=>e.Type==51));
            var children=AllCells.ToLookup(c=>c.Shape.Parent);
            foreach(var l in m.Loads)
            {
                if(l.Kind==0) Result.Loads.Add(l);
                else
                {
                    List<int> attached;
                    IEnumerable<int> targets=Members.Children.TryGetValue(l.Target,out attached)
                        ?(IEnumerable<int>)attached:children[l.Target].Select(c=>c.Id);
                    int beforeCount=Result.Loads.Count;
                    foreach(var id in targets)
                    {
                        Result.Loads.Add(new Load{Case=l.Case,Kind=16,Dir=l.Dir,Target=id,Value=l.Value});
                        Plan.Check(Result.Loads.Count<=500000,"Too many refined loads.");
                    }
                    Plan.Check(Result.Loads.Count>beforeCount,"Missing child for load target "+l.Target);
                }
            }
            Plan.Check(Result.Elements.Count<=220000,"More than 220,000 output elements.");
            VerifyResult();
        }
        void VerifyResult()
        {
            var m=Input.Original;
            foreach(var group in AllCells.Where(c=>c.Shape.Parent!=0).GroupBy(c=>c.Shape.Parent))
                Plan.Check(Numbers.Near(group.Sum(c=>c.Area),Geometry.Measure(m,m.Elements[group.Key-1])[0]),
                    "Plate "+group.Key+" changed area during subdivision.");
            Result.Validate();
            VerifyLevelLoads();
            var before=m.Loads.ToLookup(l=>l.Case);
            var after=Result.Loads.ToLookup(l=>l.Case);
            foreach(int id in m.Cases.Keys)
            {
                var a=Sum(m,before[id]);var b=Sum(Result,after[id]);
                Plan.Check(a.Zip(b,Numbers.Near).All(equal=>equal),"Force or moment imbalance in case "+id);
                Balance.Add(id+",source,"+before[id].Count()+","+string.Join(",",a.Select(Numbers.F)));
                Balance.Add(id+",refined,"+after[id].Count()+","+string.Join(",",b.Select(Numbers.F)));
            }
        }
        // Opposite errors on different floors could cancel in a whole-building total.
        // Attribute a distributed action to its actual elevation interval, not its centroid.
        static Tuple<int,double,double> Band(Model model,Load l)
        {
            if(l.Kind==0)
            {
                double z=model.Nodes[l.Target-1][2];
                return Tuple.Create(l.Case,z,z);
            }
            var zz=model.Elements[l.Target-1].Nodes.Select(id=>model.Nodes[id-1][2]);
            return Tuple.Create(l.Case,zz.Min(),zz.Max());
        }
        void VerifyLevelLoads()
        {
            var m=Input.Original;
            var owners=new Dictionary<int,int>();
            foreach(var pair in Members.Children)
                foreach(int child in pair.Value)owners.Add(child,pair.Key);
            var before=m.Loads.ToLookup(l=>Band(m,l));
            var after=Result.Loads.ToLookup(l=>{
                int owner;
                if(l.Kind==0 || !owners.TryGetValue(l.Target,out owner))return Band(Result,l);
                return Band(m,new Load{Case=l.Case,Kind=l.Kind,Target=owner});
            });
            foreach(var key in before.Select(s=>s.Key).Union(after.Select(s=>s.Key))
                .OrderBy(k=>k.Item1).ThenBy(k=>k.Item2).ThenBy(k=>k.Item3))
            {
                var a=Sum(m,before[key]);var b=Sum(Result,after[key]);
                string tag=key.Item1+","+Numbers.F(key.Item2)+","+Numbers.F(key.Item3);
                Plan.Check(a.Zip(b,Numbers.Near).All(equal=>equal),"Force or moment imbalance on level or tier "+tag);
                LevelBalance.Add(tag+",source,"+before[key].Count()+","+string.Join(",",a.Select(Numbers.F)));
                LevelBalance.Add(tag+",refined,"+after[key].Count()+","+string.Join(",",b.Select(Numbers.F)));
            }
        }
        public string Summary()
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{0} slab quads   |   {1} nodes   |   {2:0.###} m²   |   max ratio {3:0.00}",
                Floors.Sum(f=>f.Cells.Count),Result.Nodes.Count,Floors.Sum(f=>f.Area),AllCells.Max(c=>c.Ratio));
        }
    }
}
