using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        // Length average of invariant intensities, not signed section resultants.
        // Split every coincident interval equally across both sides of an edge.
        sealed class SectionLine
        {
            public V A,B;
            public Dictionary<int,double> Weights=new Dictionary<int,double>();
            public double Length;
            public double Mean(double[] field){return Weights.Sum(e=>field[e.Key]*e.Value)/Length;}
        }
        SectionLine TraceSectionLine(V a,V b)
        {
            var cut=new SectionLine{A=a,B=b};
            V delta=b-a;
            Plan.Check(delta.Len>1e-8,"Zero-length section.");
            var segments=new List<Tuple<double,double,int>>();
            var ends=new SortedSet<double>();
            for(int k=0;k<quads.Count;k++)
            {
                var q=quads[k];double lo=0,hi=1;
                for(int j=0;j<4 && lo<hi;j++)
                {
                    V o=nodes[q[j]],side=nodes[q[(j+1)%4]]-o;
                    double f=Cross(side,a-o),d=Cross(side,delta);
                    if(Math.Abs(d)<1e-12*side.Len*delta.Len)
                    {
                        if(f< -1e-10*side.Len)hi=-1;
                    }
                    else if(d>0)lo=Math.Max(lo,-f/d);
                    else hi=Math.Min(hi,-f/d);
                }
                if(hi-lo<=1e-11)continue;
                ends.Add(lo);ends.Add(hi);segments.Add(Tuple.Create(lo,hi,k));
            }
            double prev=0;
            foreach(double end in ends)
            {
                double mid=(prev+end)*.5,len=(end-prev)*delta.Len;prev=end;
                if(len<1e-10)continue;
                var cells=segments.Where(t=>t.Item1<mid && t.Item2>mid).ToArray();
                if(cells.Length==0)continue;
                cut.Length+=len;
                foreach(var t in cells)
                {
                    double old;cut.Weights.TryGetValue(t.Item3,out old);
                    cut.Weights[t.Item3]=old+len/cells.Length;
                }
            }
            return cut;
        }

        SectionLine[] SectionLines(double[] s)
        {
            V a=new V(s[0],s[1]),b=new V(s[2],s[3]),d=b-a,c=(a+b)*.5;
            if(d.Len<1e-8)return new[]{TraceSectionLine(c-new V(s[4],0),c+new V(s[4],0)),
                                        TraceSectionLine(c-new V(0,s[4]),c+new V(0,s[4]))};
            V off=d.Normal*(s[4]/d.Len);
            return new[]{TraceSectionLine(a+off,b+off),TraceSectionLine(a-off,b-off),TraceSectionLine(c-off,c+off)};
        }

        sealed class Observation
        {
            public double H,Value,Length;
            public V A,B;
            public string Unit;
        }
        sealed partial class SectionStudy
        {
            public string Spec;
            public int First;
            public readonly HashSet<int> Retry=new HashSet<int>();
            readonly Dictionary<Tuple<int,int,string>,Observation[]> data=new Dictionary<Tuple<int,int,string>,Observation[]>();
            public void Collect(Paving mesh,Deck deck,int[] ids,string file,int level,HashSet<string> hashes)
            {
                string hash=SolvedMesh.Digest(file);
                Plan.Check(hashes.Add(hash),"Repeated shear result table.");
                var map=deck.Cases.Keys.ToDictionary(i=>i,i=>Enumerable.Repeat(-1.0,deck.Plates.Count).ToArray());
                Plan.Check(File.ReadLines(file).First()=="case,element,type,section_count,Qx,Qy","Unexpected shear columns.");
                foreach(string line in File.ReadLines(file).Skip(1))
                {
                    string[] r=line.Split(',');
                    Plan.Check(r.Length==6 && r[2]=="44" && r[3]=="1","Incomplete plate shear.");
                    int lc=Numbers.I(r[0]),id=Numbers.I(r[1])-1;
                    Plan.Check(map.ContainsKey(lc) && id>=0 && id<deck.Plates.Count && map[lc][id]<0,"Unknown or repeated shear result.");
                    double x=Numbers.D(r[4]),y=Numbers.D(r[5]);
                    map[lc][id]=Math.Sqrt(x*x+y*y);
                }
                Plan.Check(hash==SolvedMesh.Digest(file) && map.Values.All(arr=>arr.All(x=>x>=0 && !double.IsInfinity(x))),"Missing or non-finite shear result.");
                int[] selected=Bearings(Spec,mesh.strips.Count);
                var cuts=selected.ToDictionary(j=>j,j=>mesh.SectionLines(mesh.strips[j-1]));
                foreach(int lc in deck.Cases.Keys)
                {
                    var q=ids.Select(i=>map[lc][i-1]).ToArray();
                    var m=LoadMoments(Path.Combine(Path.GetDirectoryName(file),"moments.csv"),ids,lc);
                    var qr=mesh.Regions(ids,q);var mr=mesh.Regions(ids,m);
                    foreach(int j in selected)
                    {
                        double h=qr[j-1].Step;
                        Plan.Check(h>0 && !double.IsInfinity(h),"Empty bearing.");
                        for(int t=0;t<2;t++)
                        {
                            string prefix=t==0?"Q":"M",unit=t==0?"tf/m":"tf m/m";
                            var reg=(t==0?qr:mr)[j-1];
                            Action<string,double,SectionLine> save=(name,value,cut)=>{
                                var key=Tuple.Create(j,lc,prefix+"_"+name);
                                if(!data.ContainsKey(key))data[key]=new Observation[3];
                                var o=new Observation{Value=value,H=h,Unit=unit};
                                if(cut!=null){o.A=cut.A;o.B=cut.B;o.Length=cut.Length;}
                                data[key][level-First]=o;
                            };
                            save("mean",reg.Mean,null);save("peak",reg.Peak,null);
                            int index=0;
                            foreach(var cut in cuts[j])
                            {
                                index++;
                                save("line"+index,cut.Length>1e-8?cut.Mean(t==0?q:m):0,cut);
                            }
                        }
                    }
                }
                if(Signed)SignedValues(mesh,deck,ids,Path.GetDirectoryName(file),level,selected);
            }
            public string Write(string path,double tol)
            {
                var rows=new List<string>{"bearing,case,quantity,unit,u1,v1,u2,v2,length_m,h0_m,h1_m,h2_m,L"+First+",L"+(First+1)+",L"+(First+2)+",first_pct,last_pct,limit_pct,status"};
                int stable=0,allPass=0;
                var contours=new Dictionary<Tuple<int,int,string>,bool>();
                foreach(var pair in data.OrderBy(p=>p.Key))
                {
                    var key=pair.Key;var a=pair.Value;var b=a[0];
                    var h=a.Select(x=>x.H).ToArray();var v=a.Select(x=>x.Value).ToArray();
                    bool line=key.Item3.Contains("line");
                    Plan.Check(!line || a.All(x=>Math.Abs(x.Length-b.Length)<1e-6),"Different section coverage.");
                    string status=line && b.Length<=1e-8?"NO_COVERAGE":Stability(h,v,tol);
                    if(Signed && key.Item3.EndsWith("_peak"))
                        status=PeakRisk(h,v,data[Tuple.Create(key.Item1,key.Item2,key.Item3.Replace("_peak","_mean"))].Select(r=>r.Value).ToArray(),tol);
                    if(key.Item3.StartsWith("box_"))
                        status=a.Any(o=>o.Length<0)?"UNAVAILABLE":key.Item3=="box_error"?(v[2]>tol?"BALANCE_REVIEW":"WITHIN_LIMIT"):"DIAGNOSTIC";
                    if(key.Item3.StartsWith("raw_") || key.Item3.StartsWith("fit_"))
                    {
                        if(a.Any(o=>o.Length<0))status="UNAVAILABLE";
                        else if(key.Item3.Contains("_error_"))status=v.All(x=>x<=tol)?"WITHIN_LIMIT":"BALANCE_REVIEW";
                        else if(status=="STABLE" && data[Tuple.Create(key.Item1,key.Item2,key.Item3.Replace("_flux_","_error_"))].Any(o=>o.Value>tol))
                            status="BALANCE_REVIEW";
                    }
                    if(key.Item3.Contains("_flux_"))
                    {
                        var group=Tuple.Create(key.Item1,key.Item2,key.Item3.Split('_')[0]);
                        bool ok;
                        contours[group]=(!contours.TryGetValue(group,out ok) || ok) && status=="STABLE";
                    }
                    if(status=="STABLE")stable++;
                    if(key.Item3.StartsWith("Q_") && status!="NO_COVERAGE" &&
                        (DeltaPct(v[1],v[2])>tol || (h[2]>.95*h[1] && v.Any(x=>x>0))))Retry.Add(key.Item1);
                    rows.Add(key.Item1+","+key.Item2+","+key.Item3+","+b.Unit+","+
                        (line?string.Join(",",new[]{b.A.x,b.A.y,b.B.x,b.B.y,b.Length}.Select(Numbers.F)):",,,,")+","+
                        (status=="UNAVAILABLE"?string.Join(",",h.Select(Numbers.F))+",,,,,,"+Numbers.F(tol):
                        string.Join(",",h.Concat(v).Concat(new[]{DeltaPct(v[0],v[1]),DeltaPct(v[1],v[2]),tol}).Select(Numbers.F)))+","+status);
                }
                foreach(var group in contours.OrderBy(p=>p.Key))
                {
                    if(group.Value)allPass++;
                    var cols=new string[19];cols[0]=group.Key.Item1.ToString();cols[1]=group.Key.Item2.ToString();
                    cols[2]=group.Key.Item3+"_all_contours";cols[17]=Numbers.F(tol);
                    cols[18]=group.Value?"PASS":"REVIEW";rows.Add(string.Join(",",cols));
                }
                using(var sw=new StreamWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write)))
                    foreach(var line in rows)sw.WriteLine(line);
                return Ui.F("Stable on both steps: {0} of {1}. Review the remaining rows in the CSV.",stable,data.Keys.Count(k=>!k.Item3.StartsWith("box_") && !k.Item3.Contains("_error_")))+
                    (contours.Count==0?"":Ui.F(" All offsets passed: {0} of {1} groups.",allPass,contours.Count))+
                    " "+Ui.T("Shear refinement IDs")+": "+(Retry.Count==0?"—":string.Join(",",Retry.OrderBy(i=>i)));
            }
        }
        public static string SectionCheck(string[] args)
        {
            Plan.Check(args.Length==5 || (args.Length==6 && args[5]=="--last") ||
                ((args.Length==9 || args.Length==10) && args[5]=="--refine"),
                "section-check ROOT TOLERANCE_PERCENT MONITOR_IDS NEW.csv [--last | --refine MESH SOLVER ORIGINAL_OR_DASH [CONTACTS.csv]]");
            var study=new SectionStudy{Spec=args[3],First=args.Length==6?1:0};
            string result=CompareLevels(new[]{"study-check",args[1],args[2],args[4]},study);
            if(args.Length<9 || study.Retry.Count==0)return result;
            string root=args[1],source=Path.Combine(root,"L2");
            var meta=File.ReadAllLines(Path.Combine(source,"study.txt"));
            string plan=Path.Combine(source,"source.mesh");
            string[] input={"study-level",plan,args[6],args[7],meta[1],meta[2],meta[3],"3",Path.Combine(root,"L3")};
            bool pressure=meta[7].StartsWith("pressure:"),contact=meta[7].StartsWith("contact:");
            Plan.Check(contact==(args.Length==10),"For contact studies supply the matching contact table.");
            string signature=args[8]=="-"?"-":(pressure?"pressure:":contact?"contact:":"")+SolvedMesh.Digest(args[8])+
                (contact?":"+SolvedMesh.Digest(args[9]):"");
            Plan.Check(meta[4]==SolvedMesh.Digest(plan) && meta[5]==SolvedMesh.Digest(args[6]) &&
                meta[6]==SolvedMesh.Digest(args[7]) && meta[7]==signature,
                "Source inputs changed before refinement.");
            if(contact)input=input.Concat(new[]{"--contacts",args[8],args[9]}).ToArray();
            else if(meta[7]!="-")input=input.Concat(new[]{pressure?"--pressure":"--original",args[8]}).ToArray();
            StudyLevel(input,study.Retry.OrderBy(i=>i).ToArray());
            return result+" "+Ui.T("L3 ready for solving.");
        }
    }
}
