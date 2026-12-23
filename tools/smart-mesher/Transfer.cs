using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using ScadLira;

namespace SmartMesher
{
    // Deliberately narrow import contract. Do not strip unknown calculation records.
    internal sealed partial class Paving
    {
        sealed class Deck
        {
            public string Header;
            public readonly List<double[]> Points=new List<double[]>();
            public readonly List<int[]> Plates=new List<int[]>(); // property followed by four zero-based nodes in contour order
            public readonly SortedDictionary<int,string> Materials=new SortedDictionary<int,string>();
            public readonly SortedDictionary<int,double> Springs=new SortedDictionary<int,double>();
            public readonly SortedDictionary<int,string> Fixed=new SortedDictionary<int,string>();
            public readonly SortedDictionary<int,SortedDictionary<int,double>> Cases=new SortedDictionary<int,SortedDictionary<int,double>>();
            public int[] Owner;
            public void Add(int lc,int i,double f)
            {
                SortedDictionary<int,double> loads;
                if(!Cases.TryGetValue(lc,out loads))Cases.Add(lc,loads=new SortedDictionary<int,double>());
                double prev;loads.TryGetValue(i,out prev);loads[i]=prev+f;
            }
            int Index(string s)
            {
                int i=Numbers.I(s)-1;
                Plan.Check(i>=0 && i<Points.Count,"Invalid transfer node.");
                return i;
            }
            public static Deck Read(string file)
            {
                string text=File.ReadAllText(file,Encoding.GetEncoding(1251));
                var model=new Deck();
                var sections=new HashSet<int>();
                var pattern=new Regex(@"\(\s*(\d+)\s*/([^()]*)\)");
                foreach(Match m in pattern.Matches(text))
                {
                    int n=Numbers.I(m.Groups[1].Value);
                    Plan.Check(new[]{0,1,3,4,5,6,7}.Contains(n) && sections.Add(n),"Unsupported or duplicate transfer section.");
                    if(n==0)model.Header=m.Value;
                }
                Plan.Check(pattern.Replace(text,"").Trim().Length==0 && model.Header!=null,"Invalid transfer file.");
                var header=new Dictionary<int,string>();
                foreach(string item in model.Header.Split('/').Skip(1).TakeWhile(t=>t.Trim()!=")"))
                {
                    int j=item.IndexOf(';');
                    Plan.Check(j>0,"Invalid transfer header.");
                    int k=Numbers.I(item.Substring(0,j).Trim());
                    Plan.Check(new[]{1,2,5,28,33,39,50,51,52,53,54,55}.Contains(k) && !header.ContainsKey(k),
                        "Unsupported transfer header.");
                    header.Add(k,Regex.Replace(item.Substring(j+1).Trim(),@"\s+"," "));
                }
                Plan.Check(header.ContainsKey(2) && header[2]=="5" &&
                    (!header.ContainsKey(33) || header[33]=="M 1 CM 100 T 1 C 1") &&
                    (!header.ContainsKey(28) || header[28].TrimEnd(';')=="0 0 1 1 0 0 0 1 0"),"Use scheme 5 with default metre and tonne-force units.");
                foreach(var r in MomentTrend.Records(text,4))
                {
                    Plan.Check(r.Length==3,"Expected XYZ coordinates.");
                    model.Points.Add(r.Select(Numbers.D).ToArray());
                }
                model.Owner=new int[model.Points.Count];
                var kz=new Dictionary<int,double>();
                foreach(var r in MomentTrend.Records(text,3))
                {
                    int id=Numbers.I(r[0]);
                    Plan.Check(id>0 && !model.Materials.ContainsKey(id) && !kz.ContainsKey(id),"Duplicate or invalid property.");
                    if((r.Length==5 || (r.Length==7 && r[5]=="RO" && Numbers.D(r[6])>=0)) && r[1]=="GEI")
                    {
                        Plan.Check(Numbers.D(r[2])>0 && Numbers.D(r[3])> -1 && Numbers.D(r[3])<.5 && Numbers.D(r[4])>0,"Invalid plate property.");
                        model.Materials.Add(id,string.Join(" ",r));
                    }
                    else
                    {
                        Plan.Check(r.Length==7 && new[]{1,2,4,5,6}.All(j=>Numbers.D(r[j])==0) && Numbers.D(r[3])>0,
                            "Only positive vertical springs are supported.");
                        kz.Add(id,Numbers.D(r[3]));
                    }
                }
                Plan.Check(model.Materials.Keys.SequenceEqual(Enumerable.Range(1,model.Materials.Count)),"Number plate properties from 1 without gaps.");
                foreach(var r in MomentTrend.Records(text,1))
                {
                    Plan.Check(r.Length>=3,"Invalid transfer element.");
                    int prop=Numbers.I(r[1]);
                    if(r[0]=="56" && r.Length==3)
                    {
                        int i=model.Index(r[2]);
                        Plan.Check(kz.ContainsKey(prop) && !model.Springs.ContainsKey(i),"Duplicate or invalid vertical spring.");
                        model.Springs.Add(i,kz[prop]);continue;
                    }
                    Plan.Check(r[0]=="44" && r.Length==6 && model.Materials.ContainsKey(prop),"Transfer requires Q4 plates and optional type 56 springs.");
                    int[] q={prop,model.Index(r[2]),model.Index(r[3]),model.Index(r[5]),model.Index(r[4])};
                    foreach(int i in q.Skip(1))
                    {
                        Plan.Check(model.Owner[i]==0 || model.Owner[i]==prop,"Plate properties must have separate nodes.");
                        Plan.Check(model.Points[i][2]==model.Points[q[1]][2],"Transfer requires horizontal plates.");
                        model.Owner[i]=prop;
                    }
                    model.Plates.Add(q);
                }
                Plan.Check(model.Owner.All(id=>id>0),"Unattached node in transfer file.");
                if(sections.Contains(5))foreach(var r in MomentTrend.Records(text,5))
                {
                    int i=model.Index(r[0]);
                    var axes=r.Skip(1).Select(Numbers.I).ToArray();
                    Plan.Check(!model.Fixed.ContainsKey(i) && axes.Length>0 && axes.All(a=>a>=1 && a<=6)
                        && axes.Distinct().Count()==axes.Length,"Invalid or duplicate restraint.");
                    model.Fixed.Add(i,string.Join(" ",axes));
                }
                var values=new Dictionary<int,double>();
                foreach(var r in MomentTrend.Records(text,7))
                {
                    int id=Numbers.I(r[0]);
                    Plan.Check(id>0 && !values.ContainsKey(id) && (r.Length==2 || (r.Length==3 && Numbers.D(r[2])==0)),
                        "Unsupported load value.");
                    values.Add(id,Numbers.D(r[1]));
                }
                foreach(var r in MomentTrend.Records(text,6))
                {
                    Plan.Check(r.Length==5 && r[1]=="0" && r[2]=="3","Transfer supports vertical nodal forces only.");
                    int v=Numbers.I(r[3]),lc=Numbers.I(r[4]);
                    Plan.Check(lc>0 && values.ContainsKey(v),"Invalid load case or value reference.");
                    model.Add(lc,model.Index(r[0]),values[v]);
                }
                Plan.Check(model.Cases.Count>0,"No nodal forces to transfer.");
                if(header.ContainsKey(5))Plan.Check(model.Cases.Keys.Max()<=Numbers.I(header[5]),"Load case outside header.");
                return model;
            }
            public void Write(string file)
            {
                var props=Materials.Values.ToList();
                var elements=Plates.Select(q=>"44 "+q[0]+" "+(q[1]+1)+" "+(q[2]+1)+" "+(q[4]+1)+" "+(q[3]+1)).ToList();
                var ids=new Dictionary<double,int>();
                foreach(var kv in Springs)
                {
                    int id;
                    if(!ids.TryGetValue(kv.Value,out id))
                    {
                        id=props.Count+1;ids.Add(kv.Value,id);
                        props.Add(id+" 0 0 "+Numbers.F(kv.Value)+" 0 0 0");
                    }
                    elements.Add("56 "+id+" "+(kv.Key+1));
                }
                var loads=new List<string>();var values=new List<string>();
                foreach(var lc in Cases)foreach(var load in lc.Value)
                {
                    int id=loads.Count+1;
                    loads.Add((load.Key+1)+" 0 3 "+id+" "+lc.Key);
                    values.Add(id+" "+Numbers.F(load.Value));
                }
                using(var w=new StreamWriter(file,false,new UTF8Encoding(true)))
                {
                    w.WriteLine(Header);
                    Action<int,IEnumerable<string>> section=(id,lines)=>{
                        w.WriteLine("( "+id+"/");
                        foreach(string l in lines)w.WriteLine(l+" /");
                        w.WriteLine(")");
                    };
                    section(1,elements);section(3,props);section(4,Points.Select(Numbers.Words));
                    if(Fixed.Count!=0)section(5,Fixed.Select(r=>(r.Key+1)+" "+r.Value));
                    section(6,loads);section(7,values);
                }
            }
        }

        // Integral of each bilinear shape function times the affine Jacobian on [0,1]^2.
        static double[] Weights(V[] p,List<int[]> cells)
        {
            var a=new double[p.Length];var det=new double[4];
            foreach(int[] q in cells)
            {
                double sum=0;
                for(int j=0;j<4;j++)
                {
                    V origin=p[q[j]];
                    det[j]=Cross(p[q[(j+1)%4]]-origin,p[q[(j+3)%4]]-origin);
                    Plan.Check(det[j]>1e-12,"Invalid spring integration cell.");
                    sum+=det[j];
                }
                for(int j=0;j<4;j++)a[q[j]]+=(2*det[j]+sum)/24;
            }
            Plan.Check(a.All(v=>v>0),"Unattached node in transfer file.");
            return a;
        }
        static double[] ShapeAt(V[] p,int[] q,V point)
        {
            V a=p[q[0]],b=p[q[1]]-a,c=p[q[3]]-a,d=p[q[2]]-a-b-c;
            double u=.5,v=.5;
            for(int j=0;j<14;j++)
            {
                V r=point-a-b*u-c*v-d*(u*v),du=b+d*v,dv=c+d*u;
                if(r.Len<1e-12)break;
                double det=Cross(du,dv);
                if(det<=1e-14)return null;
                u+=Cross(r,dv)/det;v+=Cross(du,r)/det;
            }
            if(u< -1e-8 || v< -1e-8 || u>1+1e-8 || v>1+1e-8)return null;
            u=Math.Max(0,Math.Min(1,u));v=Math.Max(0,Math.Min(1,v));
            if((point-a-b*u-c*v-d*(u*v)).Len>1e-10)return null;
            return new[]{(1-u)*(1-v),u*(1-v),u*v,(1-u)*v};
        }

        sealed partial class Transfer
        {
            readonly Deck input;
            readonly int property;
            readonly Paving old;
            readonly int[] local;
            readonly double[][] exact;
            readonly double totalK;
            public Transfer(Paving before,int prop,string mesh,string solver,int chosenCase)
            {
                old=before;property=prop;input=Deck.Read(solver);
                Plan.Check(input.Cases.ContainsKey(chosenCase),"Missing load case in transfer file.");
                string text=File.ReadAllText(mesh);
                exact=MomentTrend.Records(text,4).Select(r=>r.Select(Numbers.D).ToArray()).ToArray();
                local=Enumerable.Repeat(-1,input.Points.Count).ToArray();
                var used=Enumerable.Repeat(-1,exact.Length).ToArray();
                int k=0;
                foreach(var q in input.Plates.Where(q=>q[0]==prop))
                {
                    for(int j=0;j<4;j++)
                    {
                        int i=q[j+1],a=old.quads[k][j];
                        Plan.Check((local[i]==-1 || local[i]==a) && (used[a]==-1 || used[a]==i),"Ambiguous source connectivity.");
                        local[i]=a;used[a]=i;
                    }
                    k++;
                }
                Plan.Check(used.All(i=>i>=0),"Unattached node in transfer file.");
                int count=used.Count(input.Springs.ContainsKey);
                if(count==0)return;
                Plan.Check(count==used.Length,"Incomplete spring field on selected plate.");
                var weights=Weights(old.nodes.ToArray(),old.quads);
                totalK=used.Sum(i=>input.Springs[i]);
                double modulus=totalK/weights.Sum();
                for(int a=0;a<used.Length;a++)
                {
                    double actual=input.Springs[used[a]],expected=modulus*weights[a];
                    // Allow only the limited precision of a rounded stiffness table.
                    Plan.Check(Math.Abs(actual-expected)<=Math.Min(.005*expected,.00055+.00001*expected),
                        "Spring distribution is not uniform by tributary area.");
                }
            }
            public void Pin(Paving job)
            {
                foreach(int i in input.Fixed.Keys)if(local[i]>=0)
                {
                    int id=job.Node(old.nodes[local[i]]);
                    job.adjustable.Remove(id);job.restrained.Add(id);
                }
            }
            static string Line(params object[] values)
            {
                return string.Join(",",values.Select(x=>x is double?Numbers.F((double)x):x.ToString()));
            }
            struct Share
            {
                public int Id;
                public double Factor;
                public Share(int i,double f){Id=i;Factor=f;}
            }
            Share[] Locate(int i,Paving job,V[] p,List<int>[] children)
            {
                V x=old.nodes[i];int n=job.Node(x);
                if((p[n]-x).Len<1e-11)return new[]{new Share(n,1)};
                // First search the children of incident parents. Smoothing may
                // shift the containing cell into another parent's patch.
                foreach(var list in new IEnumerable<int>[]{children[i],Enumerable.Range(0,job.quads.Count)})
                foreach(int k in list)
                {
                    int[] q=job.quads[k];
                    double[] a=ShapeAt(p,q,x);
                    if(a!=null)return Enumerable.Range(0,4).Where(j=>a[j]>0).Select(j=>new Share(q[j],a[j])).ToArray();
                }
                throw new InvalidDataException("A loaded node is outside the refined mesh.");
            }
            static Index CellIndex(Paving mesh,V[] uv)
            {
                var boxes=mesh.quads.Select(q=>new Box(q.Min(i=>uv[i].x),q.Min(i=>uv[i].y),
                    q.Max(i=>uv[i].x),q.Max(i=>uv[i].y))).ToArray();
                return new Index(Enumerable.Range(0,boxes.Length).ToArray(),boxes);
            }
            // Legacy .NET can round the "R" decimal a few ULPs away.
            // Require exactly the expected parse and a tight relative bound.
            internal static bool MatchesExport(double actual,double expected)
            {
                return actual==expected || (Math.Abs(actual-expected)<=2e-15*Math.Abs(expected) &&
                    actual==Numbers.D(Numbers.F(expected)));
            }
            public static List<int> SourceCells(Paving source,Paving target)
            {
                V[] uv=source.nodes.ToArray();
                var tree=CellIndex(source,uv);
                var options=new List<int>();var parents=new List<int>();
                foreach(int[] q in target.quads)
                {
                    V center=new V();
                    foreach(int i in q)center+=target.finished[i]*.25;
                    options.Clear();tree.Search(center,options);
                    int k=options.FindIndex(j=>ShapeAt(uv,source.quads[j],center)!=null);
                    Plan.Check(k>=0,"Structured cell lies outside the source mesh.");
                    parents.Add(options[k]);
                }
                return parents;
            }
            // Some LIRA 2024 imports wrap stiffness IDs above signed Int16.
            // Keep each six-significant-digit class and its exact sum to
            // floating-point precision. Only regroup the newly sampled field.
            internal static double GroupSprings(SortedDictionary<int,double> field,int nodes,int materials)
            {
                if(field.Values.Distinct().Count()+materials<=short.MaxValue)return 0;
                var culture=System.Globalization.CultureInfo.InvariantCulture;
                var groups=field.Where(k=>k.Key<nodes).GroupBy(k=>k.Value.ToString("G6",culture)).ToArray();
                double error=0;
                foreach(var group in groups)
                {
                    if(group.Select(r=>r.Value).Distinct().Take(2).Count()<2)continue;
                    double mean=group.Average(k=>k.Value);
                    Plan.Check(mean>0 && mean.ToString("G6",culture)==group.Key,"Spring precision class changed.");
                    foreach(var kv in group)
                    {
                        error=Math.Max(error,Math.Abs(mean-kv.Value)/kv.Value);
                        field[kv.Key]=mean;
                    }
                }
                Plan.Check(error<=1e-5 && field.Values.Distinct().Count()+materials<=short.MaxValue,
                    "Too many stiffness IDs for LIRA 2024. Use a smaller mesh.");
                return error;
            }
            public void Export(string dir,Paving job,Grid grid)
            {
                var result=new Deck{Header=Regex.Replace(input.Header,@"(/\s*1\s*;)[^/]*","$1 SmartMesher_Adapted")};
                foreach(var m in input.Materials)result.Materials.Add(m.Key,m.Value);
                result.Points.AddRange(grid.Result.Nodes);
                var p=grid.Result.Nodes.Select(a=>new V(a[0],a[1])).ToArray();
                double angle=grid.Input.Angle*Math.PI/180,cs=Math.Cos(angle),sn=Math.Sin(angle);
                V[] uv=p.Select(w=>new V((w.x-grid.Input.X)*cs+(w.y-grid.Input.Y)*sn,
                                         (w.y-grid.Input.Y)*cs-(w.x-grid.Input.X)*sn)).ToArray();
                var children=Enumerable.Range(0,exact.Length).Select(i=>new List<int>()).ToArray();
                for(int k=0;k<job.parents.Count;k++)
                    foreach(int i in old.quads[job.parents[k]])children[i].Add(k);
                if(totalK>0)
                {
                    double[] area=Weights(uv,job.quads);
                    double stiffness=totalK/area.Sum();
                    for(int j=0;j<p.Length;j++)result.Springs.Add(j,area[j]*stiffness);
                }
                var map=new Share[local.Length][];
                var tree=job.structured?CellIndex(job,uv):null;
                var candidates=new List<int>();
                var log=new List<string>{"source_node,target_node,weight,restraint_dofs"};
                for(int i=0;i<local.Length;i++)
                {
                    if(local[i]<0)
                    {
                        int next=result.Points.Count;
                        result.Points.Add(input.Points[i]);map[i]=new[]{new Share(next,1)};
                        if(input.Springs.ContainsKey(i))result.Springs.Add(next,input.Springs[i]);
                    }
                    else if(job.structured && input.Fixed.ContainsKey(i))
                    {
                        int pin=job.restrained.Single(id=>(uv[id]-old.nodes[local[i]]).Len<1e-10);
                        map[i]=new[]{new Share(pin,1)};
                    }
                    else map[i]=job.structured?Project(old.nodes[local[i]],tree,job,uv,candidates):Locate(local[i],job,uv,children);
                    string dofs;
                    if(input.Fixed.TryGetValue(i,out dofs))
                    {
                        Plan.Check(map[i].Length==1 && Enumerable.Range(0,3).All(j=>Math.Abs(
                            result.Points[map[i][0].Id][j]-Source(i)[j])<1e-9),"Restraint position changed.");
                        result.Fixed.Add(map[i][0].Id,dofs);
                    }
                    var xyz=Source(i);
                    Plan.Check(map[i].All(part=>part.Factor>=0) && Math.Abs(map[i].Sum(part=>part.Factor)-1)<1e-12
                        && Enumerable.Range(0,3).All(j=>Math.Abs(map[i].Sum(part=>part.Factor*
                            (result.Points[part.Id][j]-xyz[j])))<=1e-9),"Transfer weights do not reproduce the source node.");
                    foreach(var part in map[i])log.Add(Line(i+1,part.Id+1,part.Factor,dofs??""));
                }
                foreach(var q in job.quads)result.Plates.Add(new[]{property,q[0],q[1],q[2],q[3]});
                foreach(var q in input.Plates)if(q[0]!=property)
                    result.Plates.Add(new[]{q[0]}.Concat(q.Skip(1).Select(i=>map[i][0].Id)).ToArray());
                foreach(var lc in input.Cases)foreach(var load in lc.Value)
                    foreach(var part in map[load.Key])result.Add(lc.Key,part.Id,load.Value*part.Factor);
                var direct=original==null?null:Direct(dir,job,uv,result);
                string file=Path.Combine(dir,"loaded.lira.txt");
                double springError=GroupSprings(result.Springs,uv.Length,result.Materials.Count);
                result.Write(file);
                Deck check=Deck.Read(file);
                Plan.Check(check.Header==result.Header && check.Materials.SequenceEqual(input.Materials)
                    && check.Fixed.SequenceEqual(result.Fixed) && check.Springs.Keys.SequenceEqual(result.Springs.Keys)
                    && check.Springs.All(kv=>MatchesExport(kv.Value,result.Springs[kv.Key]))
                    && check.Points.Count==result.Points.Count && check.Points.Select((v,i)=>v.Length==3 &&
                        v.Select((x,j)=>MatchesExport(x,result.Points[i][j])).All(ok=>ok)).All(b=>b)
                    && check.Plates.Count==result.Plates.Count && check.Plates.Select((v,i)=>v.SequenceEqual(result.Plates[i])).All(b=>b)
                    && check.Cases.Keys.SequenceEqual(input.Cases.Keys),
                    "Transferred model readback mismatch.");
                foreach(var lc in check.Cases)
                {
                    var loads=result.Cases[lc.Key];
                    Plan.Check(lc.Value.Keys.SequenceEqual(loads.Keys),"Transferred load nodes differ.");
                    // Legacy Framework can parse the "R" representation a few
                    // ULPs away. No absolute floor: zero must remain zero.
                    foreach(var kv in lc.Value)
                        Plan.Check(Math.Abs(kv.Value-loads[kv.Key])<=2e-15*Math.Abs(loads[kv.Key]),"Transferred load value differs.");
                }
                File.WriteAllLines(Path.Combine(dir,"transfer-map.csv"),log);
                using(var writer=new StreamWriter(Path.Combine(dir,"transfer-forces.csv")))
                {
                    writer.WriteLine("case,property,source_node,target_node,source_x_m,source_y_m,target_x_m,target_y_m,weight,source_tf,contribution_tf,target_total_tf,source_file");
                    foreach(var deck in new[]{input,original}.Where(d=>d!=null))
                    foreach(var lc in deck.Cases)foreach(var load in lc.Value)
                    {
                        int prop=deck.Owner[load.Key];
                        bool useOriginal=original!=null && prop==property;
                        if(useOriginal!=(deck==original) || (Pressure && useOriginal))continue;
                        var a=useOriginal?original.Points[load.Key]:Source(load.Key);
                        foreach(var part in (useOriginal?direct:map)[load.Key])
                        {
                            var b=check.Points[part.Id];
                            writer.WriteLine(Line(lc.Key,prop,load.Key+1,part.Id+1,a[0],a[1],b[0],b[1],
                                part.Factor,load.Value,load.Value*part.Factor,check.Cases[lc.Key][part.Id],useOriginal?"original":"current"));
                        }
                    }
                }
                Audit(dir,check);
                if(springError>0)File.AppendAllLines(Path.Combine(dir,"transfer.txt"),new[]{
                    "LIRA 2024 spring grouping at six significant digits. Maximum relative change: "+Numbers.F(springError),
                    "Total stiffness IDs: "+(result.Materials.Count+result.Springs.Values.Distinct().Count())});
            }
            double[] Source(int i){return local[i]<0?input.Points[i]:exact[local[i]];}
            static double[] Totals(Deck deck,int prop,IEnumerable<KeyValuePair<int,double>> entries,Func<int,double[]> point)
            {
                double[] t=new double[6];
                foreach(var item in entries)
                {
                    if(deck.Owner[item.Key]!=prop)continue;
                    double[] xyz=point(item.Key);
                    double f=item.Value;
                    t[0]+=f;t[1]+=xyz[1]*f;t[2]-=xyz[0]*f;
                    t[3]+=Math.Abs(f);t[4]+=Math.Abs(xyz[1]*f);t[5]+=Math.Abs(xyz[0]*f);
                }
                return t;
            }
            void Audit(string dir,Deck check)
            {
                var rows=new List<string>{"property,case,quantity,solver_source,source_at_mesh_coordinates,exported,delta_mesh,delta_solver"};
                foreach(int prop in input.Materials.Keys)
                {
                    foreach(var lc in input.Cases)
                    {
                        bool direct=original!=null && prop==property;
                        var raw=direct?Totals(original,prop,original.Cases[lc.Key],i=>original.Points[i]):Totals(input,prop,lc.Value,i=>input.Points[i]);
                        var src=direct?raw:Totals(input,prop,lc.Value,Source);
                        var dst=Totals(check,prop,check.Cases[lc.Key],i=>check.Points[i]);
                        for(int j=0;j<3;j++)
                        {
                            double diff=dst[j]-src[j];
                            Plan.Check(Math.Abs(diff)<=1e-8+1e-10*src[3+j]+(direct && j>0?Gap*src[3]:0) &&
                                Math.Abs(dst[j]-raw[j])<=1e-8+1e-10*src[3+j]+(j==0?0:.0000052*src[3]),
                                "Transfer force or moment imbalance.");
                            rows.Add(Line(prop,lc.Key,new[]{"Fz_tf","Mx_tf_m","My_tf_m"}[j],raw[j],src[j],dst[j],diff,dst[j]-raw[j]));
                        }
                    }
                    double a=Totals(input,prop,input.Springs,Source)[0],b=Totals(check,prop,check.Springs,i=>check.Points[i])[0];
                    Plan.Check(Math.Abs(a-b)<=1e-8+1e-10*a,"Transfer spring stiffness imbalance.");
                    rows.Add(Line(prop,0,"Kz_tf_per_m",a,a,b,b-a,b-a));
                }
                File.WriteAllLines(Path.Combine(dir,"transfer-balance.csv"),rows);
                File.WriteAllLines(Path.Combine(dir,"transfer.txt"),new[]{
                    "Import loaded.lira.txt into LIRA. mesh.lira.txt is the selected geometry only.",
                    "Property "+property+". Cases: "+input.Cases.Count+". Restraint nodes: "+check.Fixed.Count+". Vertical springs: "+check.Springs.Count+".",
                    "Selected spring field: "+(totalK>0?"uniform by Q4 tributary area, total stiffness conserved.":"none."),
                    "Fz follows the input record sign. Mx = y Fz, My = -x Fz about the global origin.",
                    FrozenContacts?"Frozen geometry. See source-pressure.csv for residual pressure and pressure-loads.csv for combined loads.":
                    original==null?"Selected XYZ restored from the matched mesh before interpolation. Both coordinate bases are reported.":
                        (Pressure?"Consistent pressure projection. See source-pressure.csv and pressure-loads.csv. Direct and sequential files are point-load controls only. transfer-forces.csv excludes the pressure plate.":"Direct projection.")+" Selected forces and balance use original XYZ. Other properties and all restraints and springs use the current model. transfer-map.csv covers current geometry only.",
                    FrozenContacts?"The frozen geometry, springs, restraints and other plates are retained.":"See transfer-forces.csv for local redistribution. Sum contribution_tf only. Source and target totals can repeat.",
                    "Readback passed. Verify actual solver input, reactions and local results after import.",
                    SolvedMesh.Digest(Path.Combine(dir,"loaded.lira.txt"))+"  loaded.lira.txt"});
                if(Applied!=null)File.AppendAllLines(Path.Combine(dir,"transfer.txt"),new[]{originalHash+"  original load source","Contact contributions replaced once. See contact-audit.csv and contact-weights.csv."});
                if(original!=null && Applied==null)File.AppendAllLines(Path.Combine(dir,"transfer.txt"),new[]{
                    originalHash+"  original load source",
                    "Compare direct and sequential loads in projection-delta.csv and support-loads.csv. Bearing regions may overlap. Nodal sums are not support reactions."});
            }
        }
    }
}
