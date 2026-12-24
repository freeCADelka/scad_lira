using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        // X1 runs from local node 1 to 2. Y1 is the in-plane left normal.
        // Use raw element axes only. No user-aligned axes are supported.
        internal static double[] NormalForces(double x,double y,double mx,double my,double mxy,double qx,double qy)
        {
            return new[]{mx*x*x+2*mxy*x*y+my*y*y,qx*x+qy*y};
        }

        sealed class ResultField
        {
            public double[][] M;
            public V[] Q;
            public double[] Z;
        }
        static Dictionary<int,ResultField> ReadFields(Deck deck,string dir)
        {
            int n=deck.Plates.Count;
            var map=deck.Cases.Keys.ToDictionary(i=>i,i=>new ResultField{
                M=new double[n][],Q=new V[n],Z=Enumerable.Repeat(double.NaN,deck.Points.Count).ToArray()});
            var expected=new[]{"case,element,type,section_count,Mx,My,Mxy","case,element,type,section_count,Qx,Qy","load_case_id,node_id,x_raw,y_raw,z_raw"};
            int t=0;
            foreach(string name in new[]{"moments.csv","shears.csv","displacements.csv"})
            {
                string path=Path.Combine(dir,name),hash=SolvedMesh.Digest(path);
                int max=t==2?deck.Points.Count:n;
                var seen=new HashSet<long>();
                Plan.Check(File.ReadLines(path).First()==expected[t],"Unexpected result columns in "+name);
                foreach(string line in File.ReadLines(path).Skip(1))
                {
                    var r=line.Split(',');
                    Plan.Check(r.Length==7-t && (t==2 || (r[2]=="44" && r[3]=="1")),"Expected single-section Q4 results and XYZ displacements.");
                    int c=Numbers.I(r[0]),id=Numbers.I(r[1])-1;
                    Plan.Check(map.ContainsKey(c) && id>=0 && id<max && seen.Add(((long)c<<32)+(uint)id),"Repeated or invalid result ID in "+name);
                    double[] v=r.Skip(t==2?2:4).Select(Numbers.D).ToArray();
                    Plan.Check(v.All(x=>Math.Abs(x)<1e100),"Non-finite or excessive result.");
                    if(t==0)map[c].M[id]=v;
                    if(t==1)map[c].Q[id]=new V(v[0],v[1]);
                    if(t==2)map[c].Z[id]=v[2];
                }
                Plan.Check(seen.Count==(long)map.Count*max && hash==SolvedMesh.Digest(path),"Incomplete or changed table "+name);
                t++;
            }
            return map;
        }

        double[] Integrals(SectionLine cut,ResultField field,int[] ids)
        {
            V d=cut.B-cut.A,n=d.Normal*(1/d.Len);
            double mn=0,qn=0;
            foreach(var pair in cut.Weights)
            {
                int k=pair.Key,id=ids[k]-1;
                var q=quads[k];V u=nodes[q[1]]-nodes[q[0]];u=u*(1/u.Len);
                var m=field.M[id];var s=field.Q[id];
                double[] pairValue=NormalForces(Dot(n,u),Dot(n,u.Normal),m[0],m[1],m[2],s.x,s.y);
                mn+=pairValue[0]*pair.Value;qn+=pairValue[1]*pair.Value;
            }
            return new[]{mn,qn};
        }

        // A counterclockwise rectangle gives inward normals. The shear integral
        // is compared with downward nodal loads minus upward spring reactions.
        sealed class LocalBox
        {
            public SectionLine[] Boundary;
            public List<int> Inside=new List<int>();
            public bool Complete;
        }
        LocalBox ControlBox(double[] strip,Deck deck,int[] ids)
        {
            V a=new V(strip[0],strip[1]),b=new V(strip[2],strip[3]),d=b-a;
            double radius=strip[4],half=.5*d.Len+radius;
            V mid=(a+b)*.5,u=d.Len<1e-8?new V(1,0):d*(1/d.Len);
            V e=u*half,w=u.Normal*radius;
            V[] r={mid-e-w,mid+e-w,mid+e+w,mid-e+w};
            var box=new LocalBox();
            box.Boundary=Enumerable.Range(0,4).Select(j=>TraceSectionLine(r[j],r[(j+1)%4])).ToArray();
            box.Complete=box.Boundary.All(l=>Math.Abs(l.Length-(l.B-l.A).Len)<1e-7);
            var index=Enumerable.Repeat(-1,nodes.Count).ToArray();
            for(int k=0;k<ids.Length;k++)
                for(int j=0;j<4;j++)index[quads[k][j]]=deck.Plates[ids[k]-1][j+1];
            for(int i=0;i<nodes.Count;i++)
            {
                V v=nodes[i]-mid;
                if(Math.Abs(Dot(v,u))>half+1e-9 || Math.Abs(Dot(v,u.Normal))>radius+1e-9)continue;
                int id=index[i];string dof;
                if(id<0 || (deck.Fixed.TryGetValue(id,out dof) && dof.Split(' ').Contains("3")))box.Complete=false;
                else box.Inside.Add(id);
            }
            if(box.Inside.Count==0)box.Complete=false;
            return box;
        }

        internal static string PeakRisk(double[] h,double[] peak,double[] mean,double limit)
        {
            if(peak.All(x=>x==0))return "NO_SIGNAL";
            if(h[1]>.95*h[0] || h[2]>.95*h[1])return "INSUFFICIENT_REFINEMENT";
            if(peak[2]>peak[1] && peak[1]>peak[0] && DeltaPct(peak[0],peak[1])>limit &&
                DeltaPct(peak[1],peak[2])>limit && Stability(h,mean,limit)=="STABLE")return "POSSIBLE_SINGULARITY";
            return Stability(h,peak,limit);
        }

        sealed partial class SectionStudy
        {
            public bool Signed;
            void SignedValues(Paving mesh,Deck deck,int[] ids,string dir,int level,int[] selected)
            {
                var fields=ReadFields(deck,dir);
                if(Radii!=null)Recovery(mesh,deck,ids,fields,selected,level);
                foreach(int j in selected)
                {
                    var cuts=mesh.SectionLines(mesh.strips[j-1]);
                    var box=mesh.ControlBox(mesh.strips[j-1],deck,ids);
                    foreach(var kv in fields)
                    {
                        int lc=kv.Key;var field=kv.Value;
                        double step=data[Tuple.Create(j,lc,"Q_mean")][level-First].H;
                        Action<string,string,double,SectionLine> save=(key,unit,value,cut)=>{
                            var k=Tuple.Create(j,lc,key);
                            if(!data.ContainsKey(k))data[k]=new Observation[3];
                            var o=new Observation{Unit=unit,H=step,Value=value};
                            if(cut!=null){o.A=cut.A;o.B=cut.B;o.Length=cut.Length;}
                            else if(!box.Complete)o.Length=-1;
                            data[k][level-First]=o;
                        };
                        for(int i=0;i<cuts.Length;i++)
                        {
                            var v=mesh.Integrals(cuts[i],field,ids);
                            save("Mn_line"+(i+1),"tf m",v[0],cuts[i]);
                            save("Qn_line"+(i+1),"tf",v[1],cuts[i]);
                        }
                        double applied=0,reaction=0;
                        foreach(int id in box.Inside)
                        {
                            double f,k;
                            if(deck.Cases[lc].TryGetValue(id,out f))applied+=f;
                            if(deck.Springs.TryGetValue(id,out k))reaction-=k*field.Z[id];
                        }
                        double flux=box.Boundary.Sum(c=>mesh.Integrals(c,field,ids)[1]);
                        save("box_applied","tf",applied,null);
                        save("box_reaction","tf",reaction,null);
                        save("box_inward","tf",flux,null);
                        save("box_residual","tf",applied-reaction-flux,null);
                        save("box_error","pct",DeltaPct(applied-reaction,flux),null);
                    }
                }
            }
        }
        public static string SignedCheck(string[] args)
        {
            Plan.Check(args.Length==5 || (args.Length==6 && args[5]=="--last"),
                "signed-check ROOT TOLERANCE_PERCENT MONITOR_IDS NEW.csv [--last]");
            return CompareLevels(new[]{"study-check",args[1],args[2],args[4]},
                new SectionStudy{Spec=args[3],First=args.Length==6?1:0,Signed=true});
        }
    }
}
