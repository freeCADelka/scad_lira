using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        // Inscribe 64 chords per semicircle. The straight parts of the
        // bearing buffer are exact, even on a rotated plan.
        static V[] Buffer(double[] s)
        {
            V a=new V(s[0],s[1]),b=new V(s[2],s[3]);
            double angle=Math.Atan2(b.y-a.y,b.x-a.x)-Math.PI/2;
            var poly=new List<V>();
            for(int j=0;j<2;j++)for(int k=0;k<=64;k++)
            {
                double t=angle+j*Math.PI+k*Math.PI/64;
                poly.Add((j==0?b:a)+new V(Math.Cos(t),Math.Sin(t))*s[4]);
            }
            return poly.ToArray();
        }
        // Clip the convex bearing polygon to one counter-clockwise quad.
        static double Overlap(V[] polygon,V[] quad)
        {
            var piece=ClipContact(polygon,quad);
            return piece.Length<3?0:Math.Max(0,Area(piece));
        }
        static V[] ClipContact(V[] polygon,V[] quad)
        {
            for(int j=0;j<4 && polygon.Length>=3;j++)
            {
                V origin=quad[j],side=quad[(j+1)%4]-origin;
                var next=new List<V>();
                V a=polygon[polygon.Length-1];double da=Cross(side,a-origin);
                foreach(V b in polygon)
                {
                    double db=Cross(side,b-origin);
                    if((da<0)!=(db<0))next.Add(At(a,b,da/(da-db)));
                    if(db>=0)next.Add(b);
                    a=b;da=db;
                }
                polygon=next.ToArray();
            }
            return polygon;
        }
        sealed class RegionMoment
        {
            public double Area,Peak,Sum;
            public double SizeSum;
            public double Step {get{return SizeSum/Area;}}
            public int Count,PeakId;
            public double Mean {get{return Sum/Area;}}
            public string Fields()
            {
                return Count==0?"0,0,,,":Count+","+Numbers.F(Area)+","+Numbers.F(Mean)+","+Numbers.F(Peak)+","+PeakId;
            }
        }
        RegionMoment[] Regions(int[] ids,double[] moments,bool faces=false)
        {
            var results=new RegionMoment[faces?footprints.Count:strips.Count];
            for(int j=0;j<results.Length;j++)
            {
                V[] polygon=faces?footprints[j].Corners:Buffer(strips[j]);
                var m=results[j]=new RegionMoment();
                double left=polygon.Min(v=>v.x),right=polygon.Max(v=>v.x);
                double bottom=polygon.Min(v=>v.y),top=polygon.Max(v=>v.y);
                for(int k=0;k<quads.Count;k++)
                {
                    int[] q=quads[k];int common=15;
                    foreach(int i in q)
                    {
                        V p=nodes[i];
                        common&=(p.x<left?1:p.x>right?2:0)|(p.y<bottom?4:p.y>top?8:0);
                    }
                    if(common!=0)continue;
                    double a=Overlap(polygon,q.Select(i=>nodes[i]).ToArray());
                    if(a<=1e-12)continue;
                    if(m.Count==0 || moments[k]>m.Peak){m.Peak=moments[k];m.PeakId=ids[k];}
                    m.Count++;m.Area+=a;m.Sum+=a*moments[k];
                    m.SizeSum+=a*Math.Sqrt(Area(q.Select(i=>nodes[i]).ToArray()));
                }
            }
            return results;
        }
        const string RegionHeader="bearing,case,x1_local_m,y1_local_m,x2_local_m,y2_local_m,radius_m";
        const string FaceHeader="id,kind,case,nominal_area_m2";
        string FaceKey(int j,int lc)
        {
            var face=footprints[j];
            return face.Id+","+face.Kind+","+lc+","+Numbers.F(Area(face.Corners));
        }
        const string MomentHeader="cells,area_m2,mean_abs_principal,peak_abs_principal,peak_fe";
        string RegionKey(int j,int lc)
        {
            return (j+1)+","+lc+","+string.Join(",",strips[j].Select(Numbers.F));
        }
        void WriteRegions(string dir,int[] ids,double[] moments,int lc)
        {
            if(HasFaces)File.WriteAllLines(Path.Combine(dir,"input-face-moments.csv"),new[]{FaceHeader+","+MomentHeader}
                .Concat(Regions(ids,moments,true).Select((r,j)=>FaceKey(j,lc)+","+r.Fields())));
            if(strips.Count==0)return;
            var regions=Regions(ids,moments);
            File.WriteAllLines(Path.Combine(dir,"input-support-moments.csv"),new[]{RegionHeader+","+MomentHeader}
                .Concat(regions.Select((r,j)=>RegionKey(j,lc)+","+r.Fields())));
        }
        public static void CompareSupports(string[] args)
        {
            bool faces=args[0]=="face-moments";
            Plan.Check(args.Length==11,"smart-mesher "+args[0]+" PLAN.mesh MESH_A SOLVER_A MOMENTS_A MESH_B SOLVER_B MOMENTS_B PROPERTY CASE NEW.csv");
            int prop=Numbers.I(args[8]),lc=Numbers.I(args[9]);
            Plan.Check(prop>0 && lc>0,"Use positive property and load case IDs.");
            Plan.Check(!File.Exists(args[10]) && !Directory.Exists(args[10]),"Choose a new comparison file.");
            RegionMoment[][] groups=new RegionMoment[2][];
            Paving mesh=null;
            for(int n=0;n<2;n++)
            {
                int i=2+n*3;var plan=Plan.Load(args[1],"plan");int[] ids;Grid source;
                Plan.Check(plan.Paved!=null && (faces?plan.Paved.HasFaces:plan.Paved.strips.Count>0),
                    faces?"Specify at least one wall-face, column-face or pier-face.":"Use a contour plan with bearing records.");
                mesh=Previous(plan,args[i],args[i+1],prop,out ids,out source);
                groups[n]=mesh.Regions(ids,LoadMoments(args[i+2],ids,lc),faces);
            }
            var rows=new List<string>{(faces?FaceHeader:RegionHeader)+",a_"+MomentHeader.Replace(",",",a_")+
                ",b_"+MomentHeader.Replace(",",",b_")+",mean_change,peak_change"};
            for(int j=0;j<groups[0].Length;j++)
            {
                var a=groups[0][j];var b=groups[1][j];
                Plan.Check(Math.Abs(a.Area-b.Area)<=1e-7*Math.Max(1,a.Area),"Bearing footprint mismatch.");
                rows.Add((faces?mesh.FaceKey(j,lc):mesh.RegionKey(j,lc))+","+a.Fields()+","+b.Fields()+","+
                    (a.Count==0 || b.Count==0?",":Numbers.F(b.Mean-a.Mean)+","+Numbers.F(b.Peak-a.Peak)));
            }
            using(var output=new StreamWriter(new FileStream(args[10],FileMode.CreateNew,FileAccess.Write)))
                foreach(string row in rows)output.WriteLine(row);
            Console.WriteLine("Compared "+groups[0].Length+" bearing regions. Moment units follow the input tables.");
        }
    }
}
