using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        static double StripDistance(double[] strip,V p)
        {
            V a=new V(strip[0],strip[1]),d=new V(strip[2]-a.x,strip[3]-a.y);
            double t=Dot(d,d)==0?0:Math.Min(1,Math.Max(0,Dot(p-a,d)/Dot(d,d)));
            return (p-a-d*t).Len;
        }

        // A second source supplies forces only. The previous solve remains the
        // geometry, restraint, material and foundation reference.
        sealed partial class Transfer
        {
            Deck original;
            string originalHash;
            V[] originalUV;
            const double Gap=5e-8; // metres, accommodates eight-decimal model files
            public int SupportCount {get{return old.strips.Count;}}
            public void UseOriginal(string path,Plan plan)
            {
                originalHash=SolvedMesh.Digest(path);
                original=Deck.Read(path);
                Plan.Check(originalHash==SolvedMesh.Digest(path),"Original load file changed while reading.");
                Plan.Check(original.Materials.ContainsKey(property) && original.Cases.Keys.SequenceEqual(input.Cases.Keys),
                    "Original property or load cases differ.");
                string[] mat=original.Materials[property].Split(' '),current=input.Materials[property].Split(' ');
                Plan.Check(mat.Length==current.Length && new[]{2,3,4,6}.Where(i=>i<mat.Length).All(i=>
                    Math.Abs(Numbers.D(mat[i])-Numbers.D(current[i]))<=1e-5*Math.Max(1,Math.Abs(Numbers.D(current[i])))),
                    "Original plate material differs.");
                double angle=plan.Angle*Math.PI/180,cs=Math.Cos(angle),sn=Math.Sin(angle);
                originalUV=original.Points.Select(a=>new V((a[0]-plan.X)*cs+(a[1]-plan.Y)*sn,
                    (a[1]-plan.Y)*cs-(a[0]-plan.X)*sn)).ToArray();
                var source=new Paving{outer=old.outer,hole=old.hole,nodes=originalUV.ToList()};
                double area=0,perimeter=0;
                var sides=new Dictionary<long,int>();
                foreach(var plate in original.Plates.Where(q=>q[0]==property))
                {
                    int[] q=plate.Skip(1).ToArray();
                    Plan.Check(Math.Abs(original.Points[q[0]][2]-plan.Z)<=Gap,"Original plate elevation differs.");
                    ShapeCheck shape;
                    Plan.Check(Measure(originalUV,q,out shape),"Invalid original quadrilateral.");
                    source.quads.Add(q);
                    area+=Area(q.Select(i=>originalUV[i]).ToArray());
                    for(int j=0;j<4;j++)
                    {
                        int i=q[j],n=q[(j+1)%4],sign=i<n?1:-1;
                        long key=Edge(i,n);int prev;
                        if(!sides.TryGetValue(key,out prev))sides.Add(key,sign);
                        else
                        {
                            Plan.Check(prev==-sign,"Non-manifold original mesh.");
                            sides[key]=0;
                        }
                    }
                }
                source.CheckEdges();
                foreach(var kv in sides)if(kv.Value!=0)
                    perimeter+=(originalUV[(int)(kv.Key>>32)]-originalUV[(int)(kv.Key&0xffffffff)]).Len;
                double rim=0;
                foreach(var ring in new[]{old.outer,old.hole})if(ring!=null)
                    for(int j=0;j<ring.Length;j++)rim+=(ring[j]-ring[(j+1)%ring.Length]).Len;
                Plan.Check(source.quads.Count>0 && Math.Abs(perimeter-rim)<1e-6*Math.Max(1,rim) &&
                    Math.Abs(area-Area(old.outer)+(old.hole==null?0:Area(old.hole)))<=Gap*Math.Max(1,rim),
                    "Original plate area or perimeter differs.");
                foreach(int lc in input.Cases.Keys)
                {
                    // Check moments about the footprint centre, independent of global offsets.
                    V center=new V((old.outer.Min(v=>v.x)+old.outer.Max(v=>v.x))*.5,
                        (old.outer.Min(v=>v.y)+old.outer.Max(v=>v.y))*.5);
                    var a=Resultant(original,lc,i=>originalUV[i]-center);
                    var b=Resultant(input,lc,i=>old.nodes[local[i]]-center);
                    for(int j=0;j<3;j++)
                        Plan.Check(Math.Abs(a[j]-b[j])<=1e-8+1e-5*Math.Max(a[j+3],b[j+3])+(j==0?0:6e-6*a[3]),
                            "Original and current force or moment totals differ in case "+lc);
                }
            }
            double[] Resultant(Deck d,int lc,Func<int,V> position)
            {
                return Totals(d,property,d.Cases[lc],i=>position(i).Pair());
            }

            // Divide by the median cell centre on the longest axis. Search
            // bounding boxes first, then invert the actual bilinear cell.
            sealed class Index
            {
                readonly double left,right,bottom,top;
                readonly Index a,b;
                readonly int[] ids;
                public Index(int[] cells,Box[] boxes)
                {
                    left=cells.Min(k=>boxes[k].L);right=cells.Max(k=>boxes[k].R);
                    bottom=cells.Min(k=>boxes[k].B);top=cells.Max(k=>boxes[k].T);
                    if(cells.Length<=12){ids=cells;return;}
                    bool x=right-left>=top-bottom;
                    var sorted=cells.OrderBy(k=>x?boxes[k].L+boxes[k].R:boxes[k].B+boxes[k].T).ToArray();
                    a=new Index(sorted.Take(sorted.Length/2).ToArray(),boxes);
                    b=new Index(sorted.Skip(sorted.Length/2).ToArray(),boxes);
                }
                public void Search(V p,List<int> result)
                {
                    if(p.x<left-Gap || p.x>right+Gap || p.y<bottom-Gap || p.y>top+Gap)return;
                    if(ids!=null){result.AddRange(ids);return;}
                    a.Search(p,result);b.Search(p,result);
                }
            }
            static Share[] Project(V x,Index tree,Paving job,V[] uv,List<int> candidates)
            {
                candidates.Clear();tree.Search(x,candidates);
                double best=Gap;
                Share[] edge=null;
                foreach(int k in candidates)
                {
                    int[] q=job.quads[k];
                    var w=ShapeAt(uv,q,x);
                    if(w!=null)return Enumerable.Range(0,4).Where(j=>w[j]>0).Select(j=>new Share(q[j],w[j])).ToArray();
                    for(int j=0;j<4;j++)
                    {
                        int a=q[j],b=q[(j+1)%4];V d=uv[b]-uv[a];
                        double t=Math.Max(0,Math.Min(1,Dot(x-uv[a],d)/Dot(d,d)));
                        double dist=(x-uv[a]-d*t).Len;
                        if(dist>=best)continue;
                        best=dist;
                        edge=t==0 || t==1?new[]{new Share(t==0?a:b,1)}:
                            new[]{new Share(a,1-t),new Share(b,t)};
                    }
                }
                Plan.Check(edge!=null,"An original node lies outside the refined plate.");
                return edge;
            }

            // Keep the sequential projection for diagnostics, never add it to
            // the selected property's original loads.
            Share[][] Direct(string dir,Paving job,V[] uv,Deck result)
            {
                var boxes=job.quads.Select(q=>new Box(q.Min(i=>uv[i].x),q.Min(i=>uv[i].y),
                    q.Max(i=>uv[i].x),q.Max(i=>uv[i].y))).ToArray();
                var tree=new Index(Enumerable.Range(0,boxes.Length).ToArray(),boxes);
                var candidates=new List<int>();
                var map=new Share[originalUV.Length][];
                var sequential=result.Cases.ToDictionary(k=>k.Key,k=>k.Value);
                foreach(int lc in original.Cases.Keys)
                {
                    result.Cases[lc]=new SortedDictionary<int,double>();
                    foreach(var kv in sequential[lc])if(kv.Key>=uv.Length)result.Add(lc,kv.Key,kv.Value);
                    foreach(var kv in original.Cases[lc])
                    {
                        int i=kv.Key;
                        if(original.Owner[i]!=property)continue;
                        if(map[i]==null)
                        {
                            map[i]=Project(originalUV[i],tree,job,uv,candidates);
                            V error=new V();
                            foreach(var s in map[i])error+=(uv[s.Id]-originalUV[i])*s.Factor;
                            Plan.Check(map[i].All(s=>s.Factor>=0) && Math.Abs(map[i].Sum(s=>s.Factor)-1)<1e-12 && error.Len<=Gap,
                                "Transfer weights do not reproduce the source node.");
                        }
                        foreach(var s in map[i])result.Add(lc,s.Id,kv.Value*s.Factor);
                    }
                }
                using(var w=new StreamWriter(Path.Combine(dir,"projection-delta.csv")))
                {
                    w.WriteLine("case,node,x_m,y_m,sequential_tf,direct_tf,direct_minus_sequential_tf,near_bearing");
                    foreach(int lc in original.Cases.Keys)
                    {
                        var rows=new List<KeyValuePair<double,string>>();
                        for(int i=0;i<uv.Length;i++)
                        {
                            double left,right;
                            sequential[lc].TryGetValue(i,out left);result.Cases[lc].TryGetValue(i,out right);
                            if(left==right)continue;
                            rows.Add(new KeyValuePair<double,string>(Math.Abs(right-left),Line(lc,i+1,
                                result.Points[i][0],result.Points[i][1],left,right,right-left,old.Near(uv[i])?1:0)));
                        }
                        foreach(var row in rows.OrderByDescending(r=>r.Key))w.WriteLine(row.Value);
                    }
                }
                using(var w=new StreamWriter(Path.Combine(dir,"support-loads.csv")))
                {
                    w.WriteLine("case,bearing,x1_local_m,y1_local_m,x2_local_m,y2_local_m,radius_m,original_tf,sequential_tf,direct_tf,direct_minus_sequential_tf,sum_abs_nodal_change_tf");
                    for(int j=0;j<old.strips.Count;j++)
                    {
                        var line=old.strips[j];
                        var src=Enumerable.Range(0,originalUV.Length).Where(i=>original.Owner[i]==property && StripDistance(line,originalUV[i])<=line[4]).ToArray();
                        var dst=Enumerable.Range(0,uv.Length).Where(i=>StripDistance(line,uv[i])<=line[4]).ToArray();
                        foreach(int lc in original.Cases.Keys)
                        {
                            double x=0,y=0,z=0,movement=0;
                            foreach(int i in src){double f;original.Cases[lc].TryGetValue(i,out f);x+=f;}
                            foreach(int i in dst)
                            {
                                double f,g;
                                sequential[lc].TryGetValue(i,out f);result.Cases[lc].TryGetValue(i,out g);
                                y+=f;z+=g;movement+=Math.Abs(g-f);
                            }
                            w.WriteLine(Line(lc,j+1,line[0],line[1],line[2],line[3],line[4],x,y,z,z-y,movement));
                        }
                    }
                }
                if(old.HasFaces)
                using(var w=new StreamWriter(Path.Combine(dir,"face-loads.csv")))
                {
                    w.WriteLine("case,id,kind,source_nodes,target_nodes,original_tf,sequential_tf,direct_tf,direct_minus_sequential_tf");
                    foreach(var face in old.footprints)
                    {
                        var src=Enumerable.Range(0,originalUV.Length).Where(i=>original.Owner[i]==property && face.Distance(originalUV[i])<=1e-8).ToArray();
                        var dst=Enumerable.Range(0,uv.Length).Where(i=>face.Distance(uv[i])<=1e-8).ToArray();
                        foreach(int lc in original.Cases.Keys)
                        {
                            double x=0,y=0,z=0;
                            foreach(int i in src){double f;original.Cases[lc].TryGetValue(i,out f);x+=f;}
                            foreach(int i in dst)
                            {
                                double f,g;
                                sequential[lc].TryGetValue(i,out f);result.Cases[lc].TryGetValue(i,out g);
                                y+=f;z+=g;
                            }
                            w.WriteLine(lc+","+face.Id+","+face.Kind+","+src.Length+","+dst.Length+","+
                                string.Join(",",new[]{x,y,z,z-y}.Select(Numbers.F)));
                        }
                    }
                }
                if(Pressure)Remap(dir,tree,job,uv,result);
                return map;
            }
        }
    }
}
