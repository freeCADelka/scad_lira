using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        // Count only whole edges inside a segment. A longer edge that skips a
        // physical corner cannot certify that corner as a shared node.
        static bool Along(V a,V b,V x,V y)
        {
            V axis=b-a;double len=axis.Len;
            axis=axis*(1/len);
            double u=Dot(x-a,axis),v=Dot(y-a,axis);
            return Math.Abs(Cross(x-a,axis))<1e-8 && Math.Abs(Cross(y-a,axis))<1e-8 &&
                Math.Min(u,v)>=-1e-8 && Math.Max(u,v)<=len+1e-8;
        }
        static V[][] Sections(Face f)
        {
            var c=f.Corners;var parts=new List<V[]>();
            for(int j=0;j<4;j++)parts.Add(new[]{c[j],c[(j+1)%4]});
            parts.Add(new[]{At(c[3],c[0],.5),At(c[1],c[2],.5)});
            if(f.Kind!="wall")parts.Add(new[]{At(c[0],c[1],.5),At(c[3],c[2],.5)});
            return parts.ToArray();
        }
        static void ValidateRounded(Grid g)
        {
            V[] pts=g.Result.Nodes.Select(a=>Rounded(new V(a[0],a[1]))).ToArray();
            Plan.Check(pts.Select(v=>Tuple.Create(v.x,v.y)).Distinct().Count()==pts.Length,
                "Coincident nodes at solver precision.");
            foreach(var cell in g.Cells)
            {
                var ids=g.Result.Elements[cell.Id-1].Nodes;
                var q=new[]{ids[0]-1,ids[1]-1,ids[3]-1,ids[2]-1};
                ShapeCheck shape;
                Plan.Check(Measure(pts,q,out shape),"Invalid cell at solver precision.");
                Plan.Check(!shape.Severe && cell.MinAngle>=59.99 && cell.MaxAngle<=120.01 && cell.Ratio<=2.5,
                    "Severe distortion in fitted mesh. Check spacing and clearance.");
            }
        }
        internal void InspectFaces(Grid g,int[] ids,string folder,bool requireFit)
        {
            if(requireFit)ValidateRounded(g);
            var report=new List<string>{"id,kind,area_m2,on_slab_m2,intersected_cells,cut_cells,review_inside,matched_edges_m,perimeter_m,axes_aligned,fit"};
            var edges=new List<string>{"id,line,node1,node2,u1_m,v1_m,u2_m,v2_m,length_m"};
            var cells=new List<string>{"id,element,overlap_m2,cell_fraction,cut"};
            int records=0;
            foreach(var f in footprints)
            {
                var lines=Sections(f);
                var seen=new HashSet<long>();var lengths=new double[lines.Length];
                double area=0;int cuts=0,n=0,review=0;
                foreach(var c in g.Cells)
                {
                    if(!c.Shape.Intersects(f.Bounds))continue;
                    var pts=c.Points().Select(p=>new V(p[0],p[1])).ToArray();
                    var nodes=g.Result.Elements[c.Id-1].Nodes;
                    var q=new[]{nodes[0],nodes[1],nodes[3],nodes[2]};
                    for(int i=0;i<4;i++)
                    {
                        int j=(i+1)%4;
                        if(!seen.Add(Edge(q[i],q[j])))continue;
                        for(int k=0;k<lines.Length;k++)
                        {
                            V a=pts[i],b=pts[j];
                            if(!Along(lines[k][0],lines[k][1],a,b))continue;
                            lengths[k]+=(b-a).Len;
                            if(folder!=null)edges.Add(f.Id+","+(k<4?"side"+(k+1):"axis"+(k-3))+","+q[i]+","+q[j]+","+
                                string.Join(",",new[]{a.x,a.y,b.x,b.y,(b-a).Len}.Select(Numbers.F)));
                        }
                    }
                    double part=Overlap(f.Corners,pts);
                    if(part<1e-12)continue;
                    Plan.Check(++records<=500000,"Too many overlapping face cells.");
                    bool cut=part<c.Area-Math.Max(1e-12,c.Area*1e-8);
                    if(cut)cuts++;
                    area+=part;n++;
                    if(c.Review)review++;
                    int id=ids==null?c.Id:ids[c.Id-1];
                    if(folder!=null)cells.Add(f.Id+","+id+","+Numbers.F(part)+","+Numbers.F(part/c.Area)+","+(cut?1:0));
                }
                double expected=Area(f.Corners);
                var target=lines.Select(l=>(l[1]-l[0]).Len).ToArray();
                var match=lengths.Select((x,i)=>Math.Abs(x-target[i])<=1e-7).ToArray();
                bool fit=n>0 && cuts==0 && Math.Abs(expected-area)<=Math.Max(1e-10,expected*1e-8) && match.All(b=>b);
                if(requireFit)Plan.Check(fit,"Unfitted face. Check the slab, openings and contact alignment. ID "+f.Id);
                report.Add(f.Id+","+f.Kind+","+Numbers.F(expected)+","+Numbers.F(area)+","+n+","+cuts+","+review+","+
                    Numbers.F(lengths.Take(4).Sum())+","+Numbers.F(target.Take(4).Sum())+","+
                    (match.Skip(4).All(b=>b)?1:0)+","+(fit?1:0));
            }
            if(folder==null)return;
            File.WriteAllLines(Path.Combine(folder,"faces.csv"),report);
            File.WriteAllLines(Path.Combine(folder,"face-edges.csv"),edges);
            File.WriteAllLines(Path.Combine(folder,"face-cells.csv"),cells);
        }
        public static void ContactCheck(string[] args)
        {
            Plan.Check(args.Length==6,"smart-mesher contact-check PLAN.mesh MESH.lira.txt SOLVER.txt PROPERTY NEW_FOLDER");
            var p=Plan.Load(args[1],"plan");
            Plan.Check(p.Paved!=null && p.Paved.HasFaces,"Specify at least one wall-face, column-face or pier-face.");
            int prop=Numbers.I(args[4]);
            Plan.Check(prop>0,"Use a positive property number.");
            string dir=Path.GetFullPath(args[5]);
            Plan.Check(!File.Exists(dir) && !Directory.Exists(dir),"Choose a new output directory.");
            Plan.Check(Directory.Exists(Path.GetDirectoryName(dir)),"The parent directory must exist.");
            Grid source;int[] ids;
            var old=Previous(p,args[2],args[3],prop,out ids,out source);
            string tmp=Path.Combine(Path.GetDirectoryName(dir),".smart-mesher-"+Path.GetRandomFileName());
            Directory.CreateDirectory(tmp);
            try
            {
                old.InspectFaces(source,ids,tmp,false);
                File.WriteAllText(Path.Combine(tmp,"source.mesh"),p.Recipe);
                File.WriteAllLines(Path.Combine(tmp,"readme.txt"),new[]{
                    "Geometry audit only. Physical outlines do not define supports or loads.",
                    "Overlap uses the original exported coordinates. Solver order, material and coordinate correspondence checked.",
                    "Cell IDs refer to the solver. Edge node IDs refer to the mesh export. UV in local metres.",
                    "Repeated contacts are independent. Do not add overlapping areas. Fit=0 includes partial or missing footprints.",
                    "Plate property "+prop,SolvedMesh.Digest(args[2])+"  mesh",SolvedMesh.Digest(args[3])+"  solver"});
                Directory.Move(tmp,dir);
            }
            finally{if(Directory.Exists(tmp))Directory.Delete(tmp,true);}
            Console.WriteLine("Checked "+old.footprints.Count+" footprints. See faces.csv.");
        }
    }
}
