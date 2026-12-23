using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        // Least change in the quadrature L2 norm subject to local weak
        // equilibrium B Q = f_down - R_up. The multipliers are zero outside
        // the patch. No section or box result is used as a fitting target.
        sealed class WeakCell
        {
            public int K;
            public int[] I;
            public double[] S=new double[16];
            public V[] G=new V[4];
            public double Area;
            public WeakCell(int k,int[] indices,V[] p)
            {
                K=k;I=indices;
                double h=1/Math.Sqrt(3);
                foreach(double x in new[]{-h,h})foreach(double y in new[]{-h,h})
                {
                    double[] a={y-1,1-y,1+y,-1-y},b={x-1,-1-x,1+x,1-x};
                    V u=new V(),v=new V();
                    for(int i=0;i<4;i++){u+=p[i]*(a[i]*.25);v+=p[i]*(b[i]*.25);}
                    double det=Cross(u,v);
                    Plan.Check(det>1e-14,"Nonpositive recovery Jacobian.");
                    Area+=det;
                    var grad=new V[4];
                    for(int i=0;i<4;i++)
                    {
                        grad[i]=(u.Normal*b[i]-v.Normal*a[i])*(.25/det);
                        G[i]+=grad[i]*det;
                    }
                    for(int i=0;i<4;i++)for(int j=0;j<4;j++)S[4*i+j]+=det*Dot(grad[i],grad[j]);
                }
            }
        }
        static double[] Multipliers(List<WeakCell> cells,double[] rhs)
        {
            int n=rhs.Length;
            var x=new double[n];var r=(double[])rhs.Clone();
            var d=new double[n];var diag=new double[n];var y=new double[n];
            foreach(var c in cells)for(int j=0;j<4;j++)diag[c.I[j]]+=c.S[5*j];
            double norm=0;
            for(int i=1;i<n;i++)
            {
                Plan.Check(diag[i]>0,"Empty recovery constraint.");
                d[i]=r[i]/diag[i];norm+=r[i]*d[i];
            }
            if(norm==0)return x;
            double start=norm;
            for(int it=0;it<1600;it++)
            {
                Array.Clear(y,0,n);
                foreach(var c in cells)for(int j=0;j<4;j++)
                {
                    double t=0;
                    for(int l=0;l<4;l++)t+=c.S[j*4+l]*d[c.I[l]];
                    y[c.I[j]]+=t;
                }
                double den=0;
                for(int i=1;i<n;i++)den+=d[i]*y[i];
                Plan.Check(den>0 && !double.IsInfinity(den),"Singular recovery system.");
                double alpha=norm/den,next=0;
                for(int i=1;i<n;i++){x[i]+=alpha*d[i];r[i]-=alpha*y[i];next+=r[i]*r[i]/diag[i];}
                if(next<start*1e-22)return x;
                for(int i=1;i<n;i++)d[i]=r[i]/diag[i]+d[i]*(next/norm);
                norm=next;
            }
            throw new InvalidDataException("Local equilibrium recovery did not converge.");
        }

        // Every complete interior star in a halo participates. Exclude open
        // boundary and restraint nodes because their edge tractions are unknown.
        Dictionary<int,ResultField> Reconstruct(Dictionary<int,ResultField> fields,Deck deck,int[] ids,int[] zones)
        {
            var border=new HashSet<long>();var map=new int[nodes.Count];
            for(int k=0;k<quads.Count;k++)for(int j=0;j<4;j++)
            {
                int i=quads[k][j];map[i]=deck.Plates[ids[k]-1][j+1];
                long e=Edge(i,quads[k][(j+1)%4]);if(!border.Add(e))border.Remove(e);
            }
            var skip=new HashSet<int>();
            foreach(long e in border){skip.Add((int)(e>>32));skip.Add((int)e);}
            var inner=new List<int>{-1};var tag=new int[nodes.Count];
            for(int i=0;i<nodes.Count;i++)
            {
                string fix;
                if(skip.Contains(i) || (deck.Fixed.TryGetValue(map[i],out fix) && fix.Split(' ').Contains("3")))continue;
                if(!zones.Any(z=>StripDistance(strips[z-1],nodes[i])<4*strips[z-1][4]))continue;
                tag[i]=inner.Count;inner.Add(map[i]);
            }
            Plan.Check(inner.Count>1,"No free interior star for shear recovery.");
            var cells=new List<WeakCell>();
            for(int k=0;k<quads.Count;k++)if(quads[k].Any(i=>tag[i]!=0))
                cells.Add(new WeakCell(k,quads[k].Select(i=>tag[i]).ToArray(),quads[k].Select(i=>nodes[i]).ToArray()));
            var result=new Dictionary<int,ResultField>();
            foreach(var kv in fields)
            {
                var old=kv.Value;
                var field=new ResultField{M=old.M,Z=old.Z,Q=(V[])old.Q.Clone()};
                double[] rhs=new double[inner.Count];
                for(int i=1;i<inner.Count;i++)
                {
                    double f,s;int id=inner[i];deck.Cases[kv.Key].TryGetValue(id,out f);deck.Springs.TryGetValue(id,out s);
                    rhs[i]=f+s*field.Z[id];
                }
                Func<int,V> axis=k=>{var q=quads[k];V u=nodes[q[1]]-nodes[q[0]];return u*(1/u.Len);};
                foreach(var c in cells)
                {
                    V u=axis(c.K),raw=old.Q[ids[c.K]-1],vec=u*raw.x+u.Normal*raw.y;
                    for(int j=0;j<4;j++)rhs[c.I[j]]-=Dot(c.G[j],vec);
                }
                var x=Multipliers(cells,rhs);
                foreach(var c in cells)
                {
                    V correction=new V(),u=axis(c.K);
                    for(int j=0;j<4;j++)correction+=c.G[j]*(x[c.I[j]]/c.Area);
                    field.Q[ids[c.K]-1]+=new V(Dot(correction,u),Dot(correction,u.Normal));
                }
                result.Add(kv.Key,field);
            }
            return result;
        }

        sealed partial class SectionStudy
        {
            public double[] Radii;
            void Recovery(Paving mesh,Deck deck,int[] ids,Dictionary<int,ResultField> fields,int[] selected,int level)
            {
                var fit=mesh.Reconstruct(fields,deck,ids,selected);
                foreach(int zone in selected)
                {
                    double[] strip=mesh.strips[zone-1];
                    Plan.Check(Radii.Max()<=2.5*strip[4],"Contour exceeds recovery halo.");
                    var lines=mesh.SectionLines(strip);
                    var boxes=Radii.Select(r=>{var t=(double[])strip.Clone();t[4]=r;return mesh.ControlBox(t,deck,ids);}).ToArray();
                    foreach(var kv in fields)
                    {
                        int lc=kv.Key;
                        double step=data[Tuple.Create(zone,lc,"Q_mean")][level-First].H;
                        Action<string,string,double,SectionLine> save=(key,unit,value,line)=>{
                            var k=Tuple.Create(zone,lc,key);
                            if(!data.ContainsKey(k))data[k]=new Observation[3];
                            var o=new Observation{Unit=unit,H=step,Value=value};
                            if(line!=null){o.A=line.A;o.B=line.B;o.Length=line.Length;}
                            data[k][level-First]=o;
                        };
                        var field=fit[lc];
                        var reg=mesh.Regions(ids,ids.Select(id=>field.Q[id-1].Len).ToArray())[zone-1];
                        save("Qr_mean","tf/m",reg.Mean,null);save("Qr_peak","tf/m",reg.Peak,null);
                        for(int i=0;i<lines.Length;i++)
                            save("Qrn_line"+(i+1),"tf",mesh.Integrals(lines[i],field,ids)[1],lines[i]);
                        for(int i=0;i<boxes.Length;i++)
                        {
                            var box=boxes[i];string suffix="_"+Numbers.F(Radii[i]);
                            double net=0;
                            foreach(int id in box.Inside)
                            {
                                double f,k;
                                deck.Cases[lc].TryGetValue(id,out f);deck.Springs.TryGetValue(id,out k);
                                net+=f+k*field.Z[id];
                            }
                            foreach(bool raw in new[]{true,false})
                            {
                                string label=raw?"raw":"fit";
                                double flux=box.Boundary.Sum(l=>mesh.Integrals(l,raw?kv.Value:field,ids)[1]);
                                save(label+"_flux"+suffix,"tf",flux,null);
                                save(label+"_error"+suffix,"pct",DeltaPct(net,flux),null);
                                if(!box.Complete)foreach(string m in new[]{"_flux","_error"})
                                    data[Tuple.Create(zone,lc,label+m+suffix)][level-First].Length=-1;
                            }
                        }
                    }
                }
            }
        }

        public static string RecoveryCheck(string[] args)
        {
            Plan.Check(args.Length==6 || (args.Length==7 && args[6]=="--last"),
                "recover-check ROOT TOLERANCE_PERCENT MONITOR_IDS RADII_M NEW.csv [--last]");
            double[] radii=args[4].Split(',').Select(Numbers.D).OrderBy(x=>x).ToArray();
            Plan.Check(radii.Length>=2 && radii.Length<=16 && radii.All(x=>x>1e-6 && x<1e5) &&
                radii.Distinct().Count()==radii.Length,"Use 2 to 16 different positive offsets in metres.");
            return CompareLevels(new[]{"study-check",args[1],args[2],args[5]},
                new SectionStudy{Spec=args[3],First=args.Length==7?1:0,Signed=true,Radii=radii});
        }
    }
}
