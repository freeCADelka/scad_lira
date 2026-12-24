using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        sealed partial class Transfer
        {
            sealed class PatchLoad
            {
                public V A,B;
                public string Kind;
                public double Width;
                public Dictionary<int,double> Force=new Dictionary<int,double>();
                public Dictionary<int,Dictionary<int,double>> Source=new Dictionary<int,Dictionary<int,double>>();
            }

            // Integrate Q4 shape functions on the actual polygon intersection.
            // Triangle quadrature preserves the first moments even for skew cells.
            static Dictionary<int,double> WeightsOnFace(Paving mesh,V[] p,PatchLoad face)
            {
                V d=face.B-face.A,off=d.Normal*(face.Width*.5/d.Len);
                var poly=new[]{face.A-off,face.B-off,face.B+off,face.A+off};
                double left=poly.Min(v=>v.x),right=poly.Max(v=>v.x),bottom=poly.Min(v=>v.y),top=poly.Max(v=>v.y);
                var weights=new Dictionary<int,double>();
                double expected=face.Width*d.Len;
                foreach(var q in mesh.quads)
                {
                    int reject=15;
                    foreach(int i in q)reject&=(p[i].x<left?1:p[i].x>right?2:0)|(p[i].y<bottom?4:p[i].y>top?8:0);
                    if(reject!=0)continue;
                    var piece=ClipContact(poly,q.Select(i=>p[i]).ToArray());
                    for(int t=2;t<piece.Length;t++)
                    {
                        V a=piece[0],b=piece[t-1],c=piece[t];
                        double area=.5*Cross(b-a,c-a);
                        if(area<=1e-14)continue;
                        foreach(var corner in new[]{a,b,c})
                        {
                            var shape=ShapeAt(p,q,(a+b+c+corner*3)*(1.0/6));
                            Plan.Check(shape!=null,"Invalid contact quadrature point.");
                            for(int j=0;j<4;j++)
                            {
                                double old;weights.TryGetValue(q[j],out old);
                                weights[q[j]]=old+area*shape[j]/3;
                            }
                        }
                    }
                }
                double total=weights.Values.Sum();
                Plan.Check(total>0 && Math.Abs(total-expected)<=1e-6*expected,"Contact not fully covered by the plate.");
                V centroid=new V();
                foreach(int i in weights.Keys.ToArray())
                {
                    weights[i]/=total;
                    centroid+=p[i]*weights[i];
                }
                Plan.Check((centroid-(face.A+face.B)*.5).Len<Gap,"Contact centroid moved.");
                return weights;
            }

            public bool FrozenContacts;
            public Dictionary<int,double[]> Removed;
            public Dictionary<int,double[]> Applied;
            public void Contacts(string path,string dir,Paving mesh,V[] points)
            {
                var parts=new SortedDictionary<int,PatchLoad>();
                Plan.Check(File.ReadLines(path).First()=="part,kind,case,u1,v1,u2,v2,width_m,force_tf,source_node,contribution_tf","Unexpected contact columns.");
                foreach(string row in File.ReadLines(path).Skip(1))
                {
                    string[] r=row.Split(',');
                    Plan.Check(r.Length==11 && (r[1]=="W" || r[1]=="C" || r[1]=="P"),"Invalid contact row.");
                    int k=Numbers.I(r[0]),lc=Numbers.I(r[2]),i=Numbers.I(r[9])-1;
                    V a=new V(Numbers.D(r[3]),Numbers.D(r[4])),b=new V(Numbers.D(r[5]),Numbers.D(r[6]));
                    double w=Numbers.D(r[7]),force=Numbers.D(r[8]),value=Numbers.D(r[10]);
                    Plan.Check(k>0 && original.Cases.ContainsKey(lc) && i>=0 && i<originalUV.Length && original.Owner[i]==property &&
                        w>1e-6 && (b-a).Len>1e-6 && new[]{w,force,value,a.x,a.y,b.x,b.y}.All(v=>Math.Abs(v)<1e12),"Invalid contact data.");
                    if(!parts.ContainsKey(k))parts.Add(k,new PatchLoad{A=a,B=b,Width=w,Kind=r[1]});
                    var f=parts[k];
                    Plan.Check((a-f.A).Len==0 && (b-f.B).Len==0 && w==f.Width && f.Kind==r[1],"Contact geometry changed between rows.");
                    if(!f.Force.ContainsKey(lc))
                    {
                        f.Force.Add(lc,force);
                        f.Source.Add(lc,new Dictionary<int,double>());
                    }
                    Plan.Check(f.Force[lc]==force && !f.Source[lc].ContainsKey(i),"Duplicate or inconsistent contact load.");
                    f.Source[lc].Add(i,value);
                }
                Plan.Check(parts.Count>0,"Empty contact table.");
                Removed=original.Cases.Keys.ToDictionary(i=>i,i=>new double[originalUV.Length]);
                Applied=original.Cases.Keys.ToDictionary(i=>i,i=>new double[points.Length]);
                using(var sw=new StreamWriter(Path.Combine(dir,"contact-audit.csv")))
                using(var map=new StreamWriter(Path.Combine(dir,"contact-weights.csv")))
                {
                    sw.WriteLine("part,kind,case,area_m2,force_tf,delta_tf,delta_u_tf_m,delta_v_tf_m,target_nodes");
                    map.WriteLine("part,target_node,weight");
                    foreach(var pair in parts)
                    {
                        var f=pair.Value;var weights=WeightsOnFace(mesh,points,f);
                        foreach(var kv in weights)map.WriteLine(Line(pair.Key,kv.Key+1,kv.Value));
                        V center=(f.A+f.B)*.5;
                        foreach(var entry in f.Force)
                        {
                            int lc=entry.Key;
                            double sum=0,scale=0;V error=new V();
                            foreach(var s in f.Source[lc])
                            {
                                sum+=s.Value;scale+=Math.Abs(s.Value);
                                error+=(originalUV[s.Key]-center)*s.Value;
                                Removed[lc][s.Key]+=s.Value;
                            }
                            Plan.Check(Math.Abs(sum-entry.Value)<=1e-10*(1+scale) && error.Len<=Gap*(1+scale),
                                "Contact contributions must reproduce force and both first moments.");
                            foreach(var kv in weights)Applied[lc][kv.Key]+=entry.Value*kv.Value;
                            sw.WriteLine(Line(pair.Key,f.Kind,lc,(f.B-f.A).Len*f.Width,entry.Value,sum-entry.Value,error.x,error.y,weights.Count));
                        }
                    }
                }
            }

            public void OnFrozenMesh(string dir,string deckPath,Paving mesh)
            {
                FrozenContacts=true;
                var deck=Deck.Read(deckPath);var uv=mesh.nodes.ToArray();
                Plan.Check(local.Select((j,i)=>j==(i<uv.Length?i:-1)).All(b=>b),"Expected selected plate first in exported deck.");
                Remap(dir,CellIndex(mesh,uv),mesh,uv,deck);
                string file=Path.Combine(dir,"loaded.lira.txt");
                deck.Write(file);
                var check=Deck.Read(file);
                SameDeck(deck,check);
                Audit(dir,check);
                File.AppendAllLines(Path.Combine(dir,"transfer.txt"),new[]{
                    "Frozen geometry. Contact forces replace their declared original nodal contributions.",
                    "pressure-loads.csv compares the previous deck to the combined residual and contact loads.",
                    "Use contact-audit.csv and contact-weights.csv for the selected property."});
            }
        }

        public static void ContactLevel(string[] args)
        {
            Plan.Check(args.Length==5,"contact-level LEVEL_FOLDER ORIGINAL.txt CONTACTS.csv NEW_FOLDER");
            string folder=args[1],output=Path.GetFullPath(args[4]);
            Func<string,string> path=f=>Path.Combine(folder,f);
            string[] info=File.ReadAllLines(path("study.txt"));
            string loads=path("loaded.lira.txt"),geometry=path("mesh.lira.txt"),planFile=path("source.mesh");
            string original=SolvedMesh.Digest(args[2]),contact=SolvedMesh.Digest(args[3]);
            Plan.Check(info.Length==11 && (info[7]=="pressure:"+original || info[7]==original) &&
                info[8]==SolvedMesh.Digest(geometry) && info[9]==SolvedMesh.Digest(loads) &&
                info[10]==SolvedMesh.Digest(planFile),"Study source or export changed.");
            Plan.Check(!File.Exists(output) && !Directory.Exists(output) && Directory.Exists(Path.GetDirectoryName(output)),"Choose a new contact folder.");
            var plan=Plan.Load(planFile,"plan");
            int prop=Numbers.I(info[1]);int[] ids;Grid g;
            var mesh=Previous(plan,geometry,loads,prop,out ids,out g);
            var job=new Transfer(mesh,prop,geometry,loads,Numbers.I(info[2]));
            job.UseOriginal(args[2],plan);
            string tmp=output+"-"+Guid.NewGuid().ToString("N")+".tmp";
            Directory.CreateDirectory(tmp);
            try
            {
                job.Contacts(args[3],tmp,mesh,mesh.nodes.ToArray());
                job.OnFrozenMesh(tmp,loads,mesh);
                foreach(string file in new[]{"mesh.lira.txt","source.mesh","report.md","grading.csv","levels.csv","quality.csv","edge-warnings.csv","rounded-review.csv","shear-targets.txt"})
                    if(File.Exists(path(file)))File.Copy(path(file),Path.Combine(tmp,file));
                Plan.Check(SolvedMesh.Digest(args[3])==contact && SolvedMesh.Digest(args[2])==original &&
                    info[8]==SolvedMesh.Digest(Path.Combine(tmp,"mesh.lira.txt")) && info[9]==SolvedMesh.Digest(loads) &&
                    info[10]==SolvedMesh.Digest(Path.Combine(tmp,"source.mesh")),"Contact input changed.");
                info[7]="contact:"+original+":"+contact;
                info[9]=SolvedMesh.Digest(Path.Combine(tmp,"loaded.lira.txt"));
                File.WriteAllLines(Path.Combine(tmp,"study.txt"),info);
                Directory.Move(tmp,output);
            }
            finally{if(Directory.Exists(tmp))Directory.Delete(tmp,true);}
        }
    }
}
