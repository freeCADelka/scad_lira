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
            double t=(x-Shape.L)/(Shape.R-Shape.L);
            return t>=0 && t<=1 && y>=BL+(BR-BL)*t && y<=TL+(TR-TL)*t;
        }
        public string Zone { get {return Border ? (Support?"rim+support":"rim") : (Support?"support":"span");} }
        public bool Review { get {return Ratio > (Border||Support?1.6:2.0)+1e-8 || MinAngle<75-1e-7;} }
    }

    internal sealed class Grid
    {
        public readonly Plan Input;
        public readonly Structure Members=new Structure();
        public readonly Model Result=new Model();
        public readonly List<Cell> Cells=new List<Cell>();
        public double Area, Rim, Step;
        public readonly List<string> Balance=new List<string>();
        public int Nx,Ny;
        public double[] Us,Vs;
        public Cell[,] Map;
        const int Limit=120000;
        int[,] domain;
        bool[,] near;
        double[] x,y;
        int[] nx,ny;
        Dictionary<double,int> ix,iy;

        Grid(Plan p,double h)
        {
            Input=p;Step=h;
            Members.Contacts.AddRange(p.Members.Contacts.Select(c=>c.Copy()));
        }
        public static Grid Build(Plan p,double h)
        {
            Plan.Check(h>=.005 && h<=100,"Maximum step must be between 0.005 and 100 m.");
            var g=new Grid(p,h);
            g.Domain();
            g.Size();
            g.Generate();
            g.Transfer();
            return g;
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
        double[] Bands(SortedSet<double> stations,IEnumerable<double> support)
        {
            var a=stations.ToArray();
            var marks=new HashSet<double>(support);
            var result=new SortedSet<double>(a);
            for(int i=1;i<a.Length;i++)
            {
                double l=a[i-1],r=a[i];
                bool left=marks.Contains(l),right=marks.Contains(r);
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
            x=Bands(Input.U,Input.Guides.SelectMany(b=>new[]{b.L,b.R}));
            y=Bands(Input.V,Input.Guides.SelectMany(b=>new[]{b.B,b.T}));
            Budget(x.Length-1,y.Length-1);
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
            int need=(int)Math.Ceiling((a[i+1]-a[i])/cap-1e-9);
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
        void Size()
        {
            nx=Counts(x,Step);ny=Counts(y,Step);
            Budget(nx.Sum(v=>(long)v),ny.Sum(v=>(long)v));
            var critical=new bool[nx.Length,ny.Length];
            foreach(var b in Input.Guides)
                for(int i=Math.Max(0,ix[b.L]-1);i<=Math.Min(nx.Length-1,ix[b.R]);i++)
                    for(int j=Math.Max(0,iy[b.B]-1);j<=Math.Min(ny.Length-1,iy[b.T]);j++)
                    {
                        near[i,j]=true;
                        if(i>=ix[b.L] && i<ix[b.R] && j>=iy[b.B] && j<iy[b.T])
                        {
                            Tighten(x,i,nx,.55*Step);
                            Tighten(y,j,ny,.55*Step);
                        }
                    }
            for(int i=0;i<nx.Length;i++)
                for(int j=0;j<ny.Length;j++)
                {
                    if(domain[i,j]==0) continue;
                    bool u=At(i-1,j)==0 || At(i+1,j)==0, v=At(i,j-1)==0 || At(i,j+1)==0;
                    critical[i,j]=near[i,j]||u||v;
                    if(u)Tighten(y,j,ny,.8*Step);
                    if(v)Tighten(x,i,nx,.8*Step);
                }
            for(int pass=0;pass<24;pass++)
            {
                bool changed=Smooth(x,nx)|Smooth(y,ny);
                for(int i=0;i<nx.Length;i++)
                    for(int j=0;j<ny.Length;j++)
                    {
                        if(domain[i,j]==0) continue;
                        double cap=critical[i,j]?1.7:2.3;
                        double scale=1,stretch=1;
                        var env=Input.Outline;
                        if(env!=null)
                        {
                            double ym=(y[j]+y[j+1])*.5;
                            scale=Math.Min(env.Compression(x[i],ym),env.Compression(x[i+1],ym));
                            if(ym<env.A || ym>env.B)stretch=Math.Sqrt(1+env.MaxSlope*env.MaxSlope);
                            changed|=Tighten(x,i,nx,Step/stretch);
                        }
                        changed|=Tighten(x,i,nx,cap*Width(y,j,ny)*scale/stretch);
                        changed|=Tighten(y,j,ny,cap*Width(x,i,nx));
                    }
                Budget(nx.Sum(v=>(long)v),ny.Sum(v=>(long)v));
                if(!changed)return;
            }
            throw new InvalidDataException("Spacing did not stabilize. Review the locked grid lines.");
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
        void Generate()
        {
            var m=Input.Original;
            Result.Title=m.Title;Result.Scheme=5;
            Result.Notes.AddRange(m.Notes);
            foreach(var p in m.Properties) Result.Properties.Add(p.Key,p.Value);
            foreach(var c in m.Cases) Result.Cases.Add(c.Key,c.Value);
            int[] si,sj;
            Us=Expand(x,nx,out si);Vs=Expand(y,ny,out sj);
            Nx=si.Length;Ny=sj.Length;
            Map=new Cell[Nx,Ny];ids=new int[Nx+1,Ny+1];
            // Retain original nodal IDs including every point restraint and force target.
            foreach(var n in m.Nodes)
            {
                if(n[2]!=Input.Z){Result.Nodes.Add(n);continue;}
                int i=Array.BinarySearch(Us,Plan.Key(n[0])), j=Array.BinarySearch(Vs,Plan.Key(n[1]));
                Plan.Check(i>=0 && j>=0 && ids[i,j]==0,"Coincident or unaligned source nodes. Resolve joints explicitly.");
                Result.Nodes.Add(n);ids[i,j]=Result.Nodes.Count;
            }
            for(int j=0;j<Ny;j++)
                for(int i=0;i<Nx;i++)
                {
                    int u=si[i],v=sj[j],tile=domain[u,v];
                    if(tile==0) continue;
                    var t=Input.Tiles[tile-1];
                    var b=new Box(Us[i],Vs[j],Us[i+1],Vs[j+1],t.Parent);
                    Plan.Check(b.Area>0 && b.R>b.L && b.T>b.B,"Grid precision collapse.");
                    var cell=new Cell{Shape=b,Id=Cells.Count+1};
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
            double gross=Input.Outline==null?Input.Tiles.Sum(b=>b.Area):Input.Outline.Area;
            Plan.Check(Numbers.Near(Area,gross-Input.Openings.Sum(b=>b.Area)),"Area conservation failed.");
            if(Input.Outline!=null)
                Plan.Check(Numbers.Near(Rim,Input.Outline.Length+Input.Openings.Sum(o=>2*((o.R-o.L)+(o.T-o.B)))),"Perimeter conservation failed.");
            Plan.Check(Cells.All(c=>c.MinAngle>=60-1e-7 && c.Ratio<=2.5+1e-8),"Angle or edge ratio outside mesh limits.");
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
            var children=Cells.ToLookup(c=>c.Shape.Parent);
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
            Result.Validate();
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
        public string Summary()
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{0} slab quads   |   {1} nodes   |   {2:0.###} m²   |   max ratio {3:0.00}",Cells.Count,Result.Nodes.Count,Area,Cells.Max(c=>c.Ratio));
        }
    }
}
