using System;
using System.Collections.Generic;
using System.Linq;
using ScadLira;

namespace SmartMesher
{
    // Floor connections are keyed by actual source node IDs at each elevation.
    internal sealed class Structure
    {
        internal sealed class Contact
        {
            public int Parent,Start,End,Other,Axis;
            public double BaseZ,Z;
            public bool Both,BaseAttached,FarAttached,Beam;
            public bool Column {get{return !IsWall && !Beam;}}
            public string Kind {get{return IsWall?"wall":Beam?"beam":"column";}}
            public bool IsWall,Flip,Swap;
            public Box Trace;
            public int First,Last,Along,Height;
            public Contact Copy(){return (Contact)MemberwiseClone();}
        }
        public readonly List<Contact> Contacts=new List<Contact>();
        public readonly Dictionary<int,List<int>> Children=new Dictionary<int,List<int>>();
        public bool Stacked;
        public int Columns {get{return Contacts.Count(t=>t.Column);}}
        public int Beams {get{return Contacts.Count(t=>t.Beam);}}
        public int Walls {get{return Contacts.Count(t=>t.IsWall);}}
        static long Edge(int a,int b){return ((long)Math.Min(a,b)<<32)+Math.Max(a,b);}
        static bool Horizontal(Model m,Element e)
        {
            return e.Type==44 && e.Nodes.All(i=>m.Nodes[i-1][2]==m.Nodes[e.Nodes[0]-1][2]);
        }

        public void Read(Plan p,Model m)
        {
            var zs=m.Elements.Where(e=>Horizontal(m,e)).Select(e=>m.Nodes[e.Nodes[0]-1][2])
                .Distinct().OrderBy(z=>z).ToArray();
            Plan.Check(zs.Length!=0,"TXT refinement requires rectangular 44 plates in one XY plane per level.");
            Plan.Check(zs.Length<=64,"At most 64 slab levels are supported.");
            p.Z=zs[0];
            foreach(double z in zs.Skip(1)) p.Floors.Add(new Plan{Original=m,Z=z});
            var floors=p.Floors.ToDictionary(f=>f.Z);
            var all=new HashSet<int>();
            var shellNodes=new HashSet<int>();
            var edges=new HashSet<long>();
            int i=0;
            var occupied=new HashSet<Tuple<double,double,double>>();
            foreach(var n in m.Nodes)
            {
                Plan.Check(Plan.Key(n[0])==n[0] && Plan.Key(n[1])==n[1],"Use up to eight decimal places for source XY coordinates.");
                Plan.Check(occupied.Add(Tuple.Create(n[0],n[1],n[2])),"Coincident source nodes. Check releases and joints explicitly.");
            }
            foreach(var e in m.Elements)
            {
                i++;
                if(e.Type==51)continue;
                all.UnionWith(e.Nodes);
                if(!Horizontal(m,e))continue;
                var a=e.Nodes.Select(k=>m.Nodes[k-1]).ToArray();
                var floor=floors[a[0][2]];
                Plan.Check(a[0][0]<a[1][0] && a[0][1]<a[2][1] &&
                    a[0][1]==a[1][1] && a[0][0]==a[2][0] && a[1][0]==a[3][0] && a[2][1]==a[3][1],
                    "Plate "+i+" must lie in one XY plane with local axes +X, +Y.");
                floor.Add(new Box(a[0][0],a[0][1],a[3][0],a[3][1],i),floor.Tiles);
                floor.SlabNodes.UnionWith(e.Nodes);
                shellNodes.UnionWith(e.Nodes);
                int[] q=e.Nodes;
                foreach(long k in new[]{Edge(q[0],q[1]),Edge(q[1],q[3]),Edge(q[3],q[2]),Edge(q[2],q[0])})edges.Add(k);
            }
            Plan.Check(all.Count==m.Nodes.Count,"Orphan nodes or missing plates. No implicit connections are allowed.");
            foreach(var floor in p.Floors)
            {
                var xy=floor.SlabNodes.Select(id=>m.Nodes[id-1]).ToArray();
                var rows=xy.GroupBy(n=>n[1]).ToDictionary(g=>g.Key,g=>new SortedSet<double>(g.Select(n=>n[0])));
                var cols=xy.GroupBy(n=>n[0]).ToDictionary(g=>g.Key,g=>new SortedSet<double>(g.Select(n=>n[1])));
                foreach(var t in floor.Tiles)
                    Plan.Check(rows[t.B].GetViewBetween(t.L,t.R).Count==2 && rows[t.T].GetViewBetween(t.L,t.R).Count==2 &&
                        cols[t.L].GetViewBetween(t.B,t.T).Count==2 && cols[t.R].GetViewBetween(t.B,t.T).Count==2,
                        "Hanging node along a source plate edge. Check connectivity before refinement.");

            }

            var beams=new HashSet<long>();
            var linked=new HashSet<double>();
            var occupiedEdges=new HashSet<long>();
            var columns=new HashSet<int>();
            var corners=new HashSet<int>();
            i=0;
            foreach(var e in m.Elements)
            {
                i++;
                if(e.Type==51 || Horizontal(m,e))continue;
                Plan.Check(e.Type==10 || e.Type==44,"Expected type 10 columns or beams and rectangular type 44 wall panels.");
                if(e.Type==10 && m.Nodes[e.Nodes[0]-1][2]==m.Nodes[e.Nodes[1]-1][2])
                {
                    int start=e.Nodes[0],end=e.Nodes[1];
                    var n=m.Nodes[start-1];var v=m.Nodes[end-1];
                    long key=Edge(start,end);
                    Plan.Check(edges.Contains(key),"Beam "+i+" must span a single shared source slab edge.");
                    Plan.Check(beams.Add(key),"Duplicate beam on a slab edge.");
                    var trace=new Box(n[0],n[1],v[0],v[1]);
                    Contacts.Add(new Contact{Beam=true,Both=true,Parent=i,Start=start,End=end,Other=end,Trace=trace,
                        BaseZ=n[2],Z=n[2],Axis=n[0]==v[0]?1:0,BaseAttached=true,FarAttached=true});
                    floors[n[2]].Add(trace,floors[n[2]].Guides);
                    continue;
                }
                var ends=e.Nodes.GroupBy(id=>m.Nodes[id-1][2]).OrderBy(side=>side.Key).ToArray();
                Plan.Check(ends.Length==2 && ends.All(side=>side.Count()==e.Nodes.Length/2),
                    "Expected vertical member "+i+" with two level ends.");
                double lo=ends[0].Key,hi=ends[1].Key;
                Plan.Check(hi-lo>=.0001,"Vertical member "+i+" is too short.");
                Plan.Check(!zs.Any(z0=>z0>lo && z0<hi),"Member "+i+" skips a slab level. Split at every floor.");
                bool lower=floors.ContainsKey(lo),upper=floors.ContainsKey(hi);
                Plan.Check(e.Type==44 || lower || upper,"Column "+i+" must share node IDs with a slab.");
                if(lower && upper)linked.Add(hi);
                bool up=lo>=zs[0];
                var baseIds=ends[up?0:1].ToArray();
                var away=ends[up?1:0].ToArray();
                double z=up?hi:lo,baseZ=up?lo:hi;
                int sign=up?1:-1;
                bool firstAttached=floors.ContainsKey(baseZ),lastAttached=floors.ContainsKey(z);
                Plan.Check((!firstAttached || baseIds.All(shellNodes.Contains)) && (!lastAttached || away.All(shellNodes.Contains)),
                    "Member "+i+" has a missing slab joint. Resolve source connectivity.");
                foreach(int k in baseIds)
                {
                    var n=m.Nodes[k-1];
                    Plan.Check(away.Any(j=>m.Nodes[j-1][0]==n[0] && m.Nodes[j-1][1]==n[1]),"Member "+i+" is inclined or skewed.");
                }
                var a=m.Nodes[baseIds[0]-1];var b=m.Nodes[baseIds.Last()-1];
                var c=new Contact{Parent=i,Start=baseIds[0],End=baseIds.Last(),BaseZ=baseZ,Z=z,Both=lower && upper,
                    BaseAttached=firstAttached,FarAttached=lastAttached,Other=away[0],IsWall=e.Type==44,
                    Trace=new Box(a[0],a[1],b[0],b[1])};
                if(c.IsWall)
                {
                    long edge=Edge(c.Start,c.End);
                    long far=Edge(away[0],away.Last());
                    Plan.Check((!firstAttached || edges.Contains(edge)) && (!lastAttached || edges.Contains(far)),"Wall "+i+" must share an entire source edge with the slab.");
                    Plan.Check(occupiedEdges.Add(sign*edge) && occupiedEdges.Add(-sign*far),"Duplicate wall on the same side of a slab edge.");
                    Plan.Check(a[0]==b[0] || a[1]==b[1],"Expected an axis-aligned wall.");
                    foreach(int id in away)corners.Add(-sign*id);
                    corners.Add(c.Start*sign);corners.Add(c.End*sign);
                    c.Axis=a[0]==b[0]?1:0;
                    var first=m.Nodes[e.Nodes[0]-1];var second=m.Nodes[e.Nodes[1]-1];
                    c.Swap=first[2]!=second[2];
                    c.Flip=first[2]!=baseZ;
                    // Reconstruct columns in source local order, including reversed wall axes.
                    if(first[c.Axis]!=a[c.Axis]){int k=c.Start;c.Start=c.End;c.End=k;}
                }
                else Plan.Check(columns.Add(sign*c.Start) && columns.Add(-sign*c.Other),"Duplicate vertical bar at a slab node.");
                Contacts.Add(c);
                if(firstAttached)floors[baseZ].Add(c.Trace,floors[baseZ].Guides);
                if(lastAttached)floors[z].Add(c.Trace,floors[z].Guides);
            }
            CheckStacks(zs,linked);
            Plan.Check(linked.Count==zs.Length-1,"Disconnected levels. Each adjacent floor pair needs a shared wall or bar.");
            Plan.Check(!columns.Overlaps(corners),"A column coincides with a wall end. Model that joint explicitly.");
            var points=new HashSet<int>(m.Supports.Keys);
            points.UnionWith(m.Elements.Where(e=>e.Type==51).Select(e=>e.Nodes[0]));
            foreach(int id in points.Where(shellNodes.Contains))
            {
                var n=m.Nodes[id-1];
                var floor=floors[n[2]];
                floor.Add(new Box(n[0],n[1],n[0],n[1]),floor.Guides);
            }
        }

        // A wall strip has a constant plan trace from slab to slab. Its
        // internal courses keep their own parent IDs, properties and loads.
        static int Tier(double[] zs,double z)
        {
            int k=Array.BinarySearch(zs,z);
            return k<0?~k:k+1;
        }
        void CheckStacks(double[] zs,HashSet<double> linked)
        {
            var seams=new Dictionary<Tuple<double,double,double,int>,double>();
            foreach(var group in Contacts.Where(c=>c.IsWall).GroupBy(c=>new {
                c.Trace.L,c.Trace.B,c.Trace.R,c.Trace.T,
                Tier=Tier(zs,Math.Min(c.BaseZ,c.Z))
            }))
            {
                bool below=group.Key.Tier==0;
                var strip=group.OrderBy(c=>below?-c.BaseZ:c.BaseZ).ToArray();
                Plan.Check(strip[0].BaseAttached,"Detached wall row at element "+strip[0].Parent+".");
                for(int i=1;i<strip.Length;i++)
                {
                    Plan.Check(strip[i-1].Z==strip[i].BaseZ,"Gap or overlap in a wall strip at element "+strip[i].Parent+".");
                    Stacked=true;
                }
                if(!below && group.Key.Tier<zs.Length)
                {
                    Plan.Check(strip.Last().FarAttached,"Incomplete wall strip before the next slab.");
                    linked.Add(strip.Last().Z);
                }
                foreach(var c in strip)
                    foreach(var pt in new[]{Tuple.Create(c.Trace.L,c.Trace.B),Tuple.Create(c.Trace.R,c.Trace.T)})
                    {
                        var key=Tuple.Create(pt.Item1,pt.Item2,c.BaseZ,Math.Sign(c.Z-c.BaseZ));
                        double z;
                        Plan.Check(!seams.TryGetValue(key,out z) || z==c.Z,"Incompatible wall rows at a shared corner.");
                        seams[key]=c.Z;
                    }
            }
        }

        static int FindNode(Dictionary<Tuple<double,double,double>,int> nodes,double[] point)
        {
            int id;
            Plan.Check(nodes.TryGetValue(Tuple.Create(point[0],point[1],point[2]),out id),"Beam node not found in slab.");
            return id;
        }

        void SplitBeams(Grid g,Dictionary<Tuple<double,double,double>,int> nodes,HashSet<long> edges)
        {
            foreach(var c in Contacts.Where(t=>t.Beam))
            {
                var src=g.Input.Original;
                var start=src.Nodes[c.Start-1];var end=src.Nodes[c.End-1];
                var line=c.Axis==0?g.Us:g.Vs;
                int a=Array.BinarySearch(line,start[c.Axis]),b=Array.BinarySearch(line,end[c.Axis]);
                Plan.Check(a>=0 && b>=0 && a!=b,"Missing beam station.");
                var children=new List<int>();int prev=c.Start;
                c.First=g.Result.Elements.Count+1;
                double length=0;
                for(int k=a;k!=b;)
                {
                    k+=Math.Sign(b-a);
                    var xy=(double[])start.Clone();xy[c.Axis]=line[k];
                    int id=FindNode(nodes,xy);
                    Plan.Check(edges.Contains(Edge(prev,id)),"Beam lost a shared slab edge.");
                    var child=new Element{Type=10,Property=src.Elements[c.Parent-1].Property,Nodes=new[]{prev,id}};
                    g.Result.Elements.Add(child);
                    length+=Geometry.Measure(g.Result,child)[0];
                    children.Add(g.Result.Elements.Count);prev=id;
                }
                Plan.Check(prev==c.End && Numbers.Near(length,Geometry.Measure(src,src.Elements[c.Parent-1])[0]),"Beam length changed.");
                c.Last=g.Result.Elements.Count;c.Along=children.Count;
                Children[c.Parent]=children;
            }
        }

        static int GetNode(Grid g,Dictionary<Tuple<double,double,double>,int> nodes,double[] point)
        {
            var key=Tuple.Create(point[0],point[1],point[2]);
            int id;
            if(nodes.TryGetValue(key,out id))return id;
            g.Result.Nodes.Add(point);id=g.Result.Nodes.Count;nodes.Add(key,id);return id;
        }

        public void Append(Grid g)
        {
            if(Contacts.Count==0)return;
            Children.Clear();
            var m=g.Result;var src=g.Input.Original;
            var index=new Dictionary<Tuple<double,double,double>,int>();
            for(int j=0;j<m.Nodes.Count;j++)
            {
                var n=m.Nodes[j];index.Add(Tuple.Create(n[0],n[1],n[2]),j+1);
            }
            var plateEdges=new HashSet<long>();
            foreach(var tile in m.Elements)
            {
                var q=tile.Nodes;
                plateEdges.Add(Edge(q[0],q[1]));plateEdges.Add(Edge(q[1],q[3]));
                plateEdges.Add(Edge(q[3],q[2]));plateEdges.Add(Edge(q[2],q[0]));
            }
            foreach(var c in Contacts.Where(t=>t.Column))
            {
                c.First=c.Last=m.Elements.Count+1;c.Along=c.Height=1;
                m.Elements.Add(src.Elements[c.Parent-1]);
                Children[c.Parent]=new List<int>{c.First};
            }
            SplitBeams(g,index,plateEdges);
            foreach(var side in Contacts.Where(t=>t.IsWall).GroupBy(t=>new { t.BaseZ,t.Z }))
            {
                double span=Math.Abs(side.Key.Z-side.Key.BaseZ);
                double shortest=double.MaxValue,longest=0;
                long strips=0;
                foreach(var c in side)
                {
                    var line=c.Axis==0?g.Us:g.Vs;
                    int l=Array.BinarySearch(line,Plan.Key(src.Nodes[c.Start-1][c.Axis]));
                    int r=Array.BinarySearch(line,Plan.Key(src.Nodes[c.End-1][c.Axis]));
                    Plan.Check(l>=0 && r>=0 && l!=r,"Missing wall end in refined slab.");
                    c.Along=Math.Abs(l-r);strips+=c.Along;
                    for(int i=Math.Min(l,r);i<Math.Max(l,r);i++)
                    {
                        double width=line[i+1]-line[i];
                        shortest=Math.Min(shortest,width);
                        longest=Math.Max(longest,width);
                    }
                }
                double height=Math.Max(1,Math.Ceiling(span/Math.Min(g.Step,shortest*1.65)-1e-8));
                if(g.Refine)
                {
                    // Balance the narrowest and widest common segments on this tier.
                    double best=span/Math.Sqrt(shortest*longest);
                    double lower=Math.Max(1,Math.Ceiling(span/Math.Min(g.Step,shortest*1.8)-1e-8));
                    double upper=Math.Floor(1.8*span/longest+1e-8);
                    height=Math.Max(lower,Math.Min(upper,Math.Round(best)));
                }
                if(g.Split>0)height=g.Split;
                Plan.Check(span>=.0001 && height*strips+m.Elements.Count<=220000,"Wall refinement exceeds the size or height limit.");
                int rows=(int)height;
                foreach(var c in side)
                {
                    c.Height=rows;c.First=m.Elements.Count+1;
                    var member=src.Elements[c.Parent-1];var children=new List<int>();
                    var line=c.Axis==0?g.Us:g.Vs;
                    var start=src.Nodes[c.Start-1];
                    int from=Array.BinarySearch(line,Plan.Key(start[c.Axis]));
                    int dir=Math.Sign(src.Nodes[c.End-1][c.Axis]-start[c.Axis]);
                    int[,] ids=new int[c.Along+1,rows+1];
                    for(int u=0;u<=c.Along;u++)
                        for(int v=0;v<=rows;v++)
                        {
                            double z=v==0?c.BaseZ:v==rows?c.Z:Math.Round(c.BaseZ+(c.Z-c.BaseZ)*v/rows,5);
                            double[] n={start[0],start[1],z};
                            n[c.Axis]=line[from+u*dir];
                            ids[u,v]=GetNode(g,index,n);
                        }
                    double area=0;
                    for(int u=0;u<c.Along;u++)
                    {
                        Plan.Check(!c.BaseAttached || plateEdges.Contains(Edge(ids[u,0],ids[u+1,0])),"Wall and slab refinement lost a common edge.");
                        Plan.Check(!c.FarAttached || plateEdges.Contains(Edge(ids[u,rows],ids[u+1,rows])),"Missing opposite wall and slab edge.");
                        double w=Math.Abs(line[from+u*dir]-line[from+(u+1)*dir]);
                        for(int v=0;v<rows;v++)
                        {
                            int v0=c.Flip?v+1:v,v1=c.Flip?v:v+1;
                            int a=ids[u,v0],b=ids[u+1,v0],d=ids[u,v1],e=ids[u+1,v1];
                            double h=Math.Abs(m.Nodes[a-1][2]-m.Nodes[d-1][2]);
                            double ratio=Math.Max(w/h,h/w);
                            Plan.Check(ratio<=1.8+1e-8,"Wall "+c.Parent+" exceeds the edge ratio limit. Review step and contact spacing.");
                            var child=new Element{Type=44,Property=member.Property,Nodes=c.Swap?new[]{a,d,b,e}:new[]{a,b,d,e}};
                            m.Elements.Add(child);children.Add(m.Elements.Count);
                            area+=Geometry.Measure(m,child)[0];
                        }
                    }
                    c.Last=m.Elements.Count;
                    Plan.Check(Numbers.Near(area,Geometry.Measure(src,member)[0]),"Wall area changed.");
                    Children[c.Parent]=children;
                }
            }
        }
    }
}
