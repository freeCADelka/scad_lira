using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using ScadLira;

namespace SmartMesher
{
    internal sealed class Box
    {
        public readonly double L, B, R, T;
        public readonly int Parent;
        public Box(double x, double y, double u, double v, int parent = 0)
        {
            L=Math.Min(x,u); B=Math.Min(y,v); R=Math.Max(x,u); T=Math.Max(y,v); Parent=parent;
        }
        public bool Contains(double x, double y) { return x>=L && x<=R && y>=B && y<=T; }
        public double Area { get {return (R-L)*(T-B);} }
        public bool Intersects(Box b)
        {
            return L<=b.R && R>=b.L && B<=b.T && T>=b.B;
        }
    }

    internal sealed class Plan
    {
        public readonly List<Box> Tiles=new List<Box>(), Openings=new List<Box>(), Guides=new List<Box>();
        public readonly SortedSet<double> U=new SortedSet<double>(), V=new SortedSet<double>();
        public Model Original;
        public double X,Y,Z,Angle;
        public string Recipe;

        public static void Check(bool ok,string message) { Numbers.Require(ok,message); }

        // Decimal station keys avoid microscopic gaps from operations such as 0.3 - 0.1.
        public static double Key(double x)
        {
            double k=Math.Round(x,8);
            Check(Math.Abs(x)<=1000000 && Math.Abs(x-k)<1e-10,"Use coordinates within +/-1,000,000 m, up to 8 decimals.");
            return k;
        }
        public void Add(Box box,List<Box> list)
        {
            Check(list.Count<5000,"Plan feature limit exceeded.");
            if (list!=Guides) Check(box.Area>0,"A slab or opening must have positive area.");
            list.Add(box);
            U.Add(Key(box.L)); U.Add(Key(box.R)); V.Add(Key(box.B)); V.Add(Key(box.T));
        }
        public double[] World(double u,double v)
        {
            double a=Angle*Math.PI/180, c=Math.Cos(a),s=Math.Sin(a);
            return new[]{X+c*u-s*v,Y+s*u+c*v,Z};
        }
        public static Plan Parse(string text)
        {
            var p=new Plan {Recipe=text,Original=new Model{Title="Smart Mesher",Scheme=5}};
            bool frame=false;
            int line=0;
            foreach(string raw in text.Split('\n'))
            {
                line++;
                var row=raw.Split('#')[0].Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
                if (row.Length==0) continue;
                try
                {
                    string kind=row[0].ToLowerInvariant();
                    var a=row.Skip(1).Select(Numbers.D).ToArray();
                    if(kind=="plate")
                    {
                        Check(a.Length==3 && p.Original.Properties.Count==0,"Specify plate E nu thickness once.");
                        Check(a[0]>0 && a[1]>-1 && a[1]<.5 && a[2]>0,"Invalid plate property.");
                        p.Original.Properties[1]=new PropertySet{Type="GEI",Values=a};
                        continue;
                    }
                    Check(a.Length==4,"Expected four numeric fields.");
                    double x=Key(a[0]),y=Key(a[1]),u=Key(a[2]),v=Key(a[3]);
                    var b=new Box(x,y,u,v);
                    switch(kind)
                    {
                        case "frame":
                            Check(!frame && Math.Abs(v)<=360,"Specify frame X Y Z angle once, angle within +/-360.");
                            p.X=x;p.Y=y;p.Z=u;p.Angle=v;frame=true;break;
                        case "slab": p.Add(b,p.Tiles);break;
                        case "opening": p.Add(b,p.Openings);break;
                        case "wall":
                            Check((x==u)!=(y==v),"A wall must follow U or V and have length.");
                            p.Add(b,p.Guides);break;
                        case "column":
                            Check(u>0 && v>0,"Specify column centerU centerV width depth.");
                            p.Add(new Box(Key(x-u/2),Key(y-v/2),Key(x+u/2),Key(y+v/2)),p.Guides);
                            p.U.Add(x);p.V.Add(y);break;
                        default: throw new InvalidDataException("Unknown keyword "+kind);
                    }
                }
                catch(InvalidDataException ex){throw new InvalidDataException("Line "+line+" | "+ex.Message);}
            }
            Check(p.Tiles.Count>0 && p.Original.Properties.Count==1,"At least one slab and one plate property are required.");
            return p;
        }

        public static Plan Import(Model m)
        {
            var p=new Plan{Original=m,Z=m.Nodes[0][2]};
            Check(m.Elements.Count<=10000 && m.Nodes.Count<=25000,"Source exceeds preview limits.");
            var used=new HashSet<int>();
            for(int i=0;i<m.Elements.Count;i++)
            {
                var e=m.Elements[i];
                if(e.Type==51) continue;
                Check(e.Type==44,"TXT refinement requires rectangular 44 plates with optional nodal springs.");
                var a=e.Nodes.Select(k=>m.Nodes[k-1]).ToArray();
                Check(a.All(n=>n[2]==p.Z) && a[0][0]<a[1][0] && a[0][1]<a[2][1] &&
                    a[0][1]==a[1][1] && a[0][0]==a[2][0] && a[1][0]==a[3][0] && a[2][1]==a[3][1],
                    "Plate "+(i+1)+" must lie in one XY plane with local axes +X, +Y. No projection was applied.");
                p.Add(new Box(a[0][0],a[0][1],a[3][0],a[3][1],i+1),p.Tiles);
                used.UnionWith(e.Nodes);
            }
            Check(p.Tiles.Count>0 && used.Count==m.Nodes.Count,"Orphan nodes or missing plates. No implicit connections are allowed.");
            // A hanging source node may represent a deliberate release. Never weld it silently.
            var horizontal=m.Nodes.GroupBy(n=>n[1]).ToDictionary(g=>g.Key,g=>new SortedSet<double>(g.Select(n=>n[0])));
            var vertical=m.Nodes.GroupBy(n=>n[0]).ToDictionary(g=>g.Key,g=>new SortedSet<double>(g.Select(n=>n[1])));
            foreach(var t in p.Tiles)
                Check(horizontal[t.B].GetViewBetween(t.L,t.R).Count==2 && horizontal[t.T].GetViewBetween(t.L,t.R).Count==2 &&
                    vertical[t.L].GetViewBetween(t.B,t.T).Count==2 && vertical[t.R].GetViewBetween(t.B,t.T).Count==2,
                    "Hanging node along a source plate edge. Check connectivity before refinement.");
            Check(m.Loads.All(l=>l.Kind==0 || l.Kind==16),"Local loads cannot be independently balanced in this preview.");
            var ids=new HashSet<int>(m.Supports.Keys);
            ids.UnionWith(m.Elements.Where(e=>e.Type==51).Select(e=>e.Nodes[0]));
            foreach(int id in ids)
            {
                var n=m.Nodes[id-1];
                p.Add(new Box(n[0],n[1],n[0],n[1]),p.Guides);
            }
            return p;
        }

        public static Plan Load(string path,string mode)
        {
            Check(new FileInfo(path).Length<=12*1024*1024,"Input exceeds 12 MiB.");
            switch(mode)
            {
                case "plan": return Parse(File.ReadAllText(path));
                case "scad": return Import(Reader.Read(path,Dialect.Scad));
                case "lira": return Import(Reader.Read(path,Dialect.Lira));
                default: throw new InvalidDataException("Select plan, scad or lira explicitly.");
            }
        }
    }
}
