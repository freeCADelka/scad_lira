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
        public readonly List<Plan> Floors=new List<Plan>();
        public readonly HashSet<int> SlabNodes=new HashSet<int>();
        public Plan(){Floors.Add(this);}
        public Model Original;
        public double X,Y,Z,Angle;
        public string Recipe;
        public Boundary Outline;
        public Paving Paved;
        public bool Cross;
        public void EnableCross()
        {
            Check(Paved!=null,"Cross field needs a contour plan or fitted footprints.");
            if(!Cross){Cross=true;Recipe+=Environment.NewLine+"cross-field"+Environment.NewLine;}
        }
        public Axes Direction;
        public readonly Structure Members=new Structure();
        public double Map(double u,double v){return Outline==null?v:Outline.Map(u,v);}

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
        public static Plan Parse(string text,bool automatic=false)
        {
            if(automatic && !text.Split('\n').Any(s=>{
                var key=s.Split('#')[0].Split((char[])null,StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                return key!=null && (key.Equals("contour",StringComparison.OrdinalIgnoreCase) || key.EndsWith("-face",StringComparison.OrdinalIgnoreCase));
            }))return Axes.Choose(text);
            var p=new Plan {Recipe=text,Original=new Model{Title="Smart Mesher",Scheme=5}};
            bool frame=false;
            double[] polygon=null;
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
                    if(kind=="cross-field")
                    {
                        Check(!p.Cross && a.Length==0,"Specify cross-field once without arguments.");
                        p.Cross=true;continue;
                    }
                    if(kind=="wall-face" || kind=="column-face" || kind=="pier-face")
                    {
                        if(p.Paved==null)p.Paved=new Paving();
                        p.Paved.AddFace(kind,a);continue;
                    }
                    if(kind=="contour" || kind=="void" || kind=="bearing")
                    {
                        if(p.Paved==null)p.Paved=new Paving();
                        p.Paved.Add(kind,a);continue;
                    }
                    if(kind=="polygon")
                    {
                        Check(polygon==null,"Specify only one polygon.");
                        polygon=a;
                        continue;
                    }
                    if(kind=="outline")
                    {
                        Check(p.Outline==null,"Specify only one outline.");
                        p.Outline=new Envelope(a);
                        continue;
                    }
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
            if(p.Paved!=null)
            {
                Check(polygon==null,"Use contour without polygon.");
                if(p.Paved.HasFaces && p.Tiles.Count==1 && p.Openings.Count<=1)
                {
                    foreach(var b in p.Tiles.Concat(p.Openings))
                        p.Paved.Add(b==p.Tiles[0]?"contour":"void",new[]{b.L,b.B,b.R,b.B,b.R,b.T,b.L,b.T});
                    p.Tiles.Clear();p.Openings.Clear();
                }
                p.Paved.Check(p);return p;
            }
            Check(!p.Cross,"Cross field needs a contour plan or fitted footprints.");
            if(polygon!=null)Polygon.Attach(p,polygon);
            else if(p.Outline!=null)((Envelope)p.Outline).Attach(p);
            Check(p.Tiles.Count>0 && p.Original.Properties.Count==1,"At least one slab and one plate property are required.");
            return p;
        }

        public static Plan Import(Model m)
        {
            var p=new Plan{Original=m};
            Check(m.Elements.Count<=10000 && m.Nodes.Count<=25000,"Source exceeds preview limits.");
            Check(m.Loads.All(l=>l.Kind==0 || l.Kind==16),"Local loads cannot be independently balanced in this preview.");
            p.Members.Read(p,m);
            return p;
        }

        public static Plan Load(string path,string mode,bool automatic=false)
        {
            Check(!automatic || mode=="plan","Automatic direction is available for plan inputs only.");
            Check(new FileInfo(path).Length<=12*1024*1024,"Input exceeds 12 MiB.");
            switch(mode)
            {
                case "plan": return Parse(File.ReadAllText(path),automatic);
                case "scad": return Import(Reader.Read(path,Dialect.Scad));
                case "lira": return Import(Reader.Read(path,Dialect.Lira));
                default: throw new InvalidDataException("Select plan, scad or lira explicitly.");
            }
        }
    }
}
