using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        // Each split edge has exactly one endpoint of the chosen colour.
        // Every parent therefore has zero, two adjacent, or four split sides.
        // Midpoints agree across neighbouring parents without hanging nodes.
        static int[] Colours(int n,List<int[]> cells)
        {
            var graph=Enumerable.Range(0,n).Select(_=>new List<int>()).ToArray();
            foreach(var q in cells)for(int j=0;j<4;j++)
            {
                int a=q[j],b=q[(j+1)%4];graph[a].Add(b);graph[b].Add(a);
            }
            var c=new int[n];var fifo=new Queue<int>();
            for(int i=0;i<n;i++)if(c[i]==0)
            {
                c[i]=1;fifo.Enqueue(i);
                while(fifo.Count>0)
                {
                    int u=fifo.Dequeue();
                    foreach(int v in graph[u])
                    {
                        if(c[v]==0){c[v]=-c[u];fifo.Enqueue(v);}
                        Plan.Check(c[v]!=c[u],"Mesh is not bipartite.");
                    }
                }
            }
            return c;
        }
        // Project angle violations onto feasible corner positions. Keep the
        // physical perimeter and the untouched part of the source mesh fixed.
        void Settle(V[] p,bool[] locked,double angleLimit=Math.PI/6,double ratioLimit=2.35,int passes=360,HashSet<int[]> contacts=null)
        {
            var cells=quads.Where(q=>q.Any(i=>!locked[i])).ToArray();
            const double tolerance=1e-6;
            for(int pass=0;pass<passes;pass++)
            {
                double worst=0;
                foreach(var q in cells)
                for(int k=0;k<4;k++)
                {
                    int i=q[k],a=q[(k+1)%4],b=q[(k+3)%4];
                    V u=p[a]-p[i],v=p[b]-p[i];
                    double angle=Math.Atan2(Cross(u,v),Dot(u,v));
                    double delta=contacts==null?Math.Min(2*Math.PI/3,Math.Max(Math.PI/3,angle))-angle:
                        Math.Min(Math.PI/2+angleLimit,Math.Max(Math.PI/2-angleLimit,angle))-angle;
                    if(Math.Abs(delta)<tolerance)continue;
                    V da=u.Normal*(-1/Dot(u,u)),db=v.Normal*(1/Dot(v,v)),di=(da+db)*(-1);
                    double sum=(locked[a]?0:Dot(da,da))+(locked[b]?0:Dot(db,db))+(locked[i]?0:Dot(di,di));
                    if(sum<1e-16)continue;
                    worst=Math.Max(worst,Math.Abs(delta));double factor=.88*delta/sum;
                    if(!locked[i])p[i]+=di*factor;
                    if(!locked[a])p[a]+=da*factor;
                    if(!locked[b])p[b]+=db*factor;
                }
                foreach(var q in cells)
                {
                    int s=0,t=0;double lo=double.MaxValue,hi=0;
                    for(int j=0;j<4;j++)
                    {
                        double len=(p[q[j]]-p[q[(j+1)%4]]).Len;
                        if(len<lo){lo=len;s=j;}if(len>hi){hi=len;t=j;}
                    }
                    double ratio=contacts!=null && contacts.Contains(q)?1.58:ratioLimit;
                    if(hi<=lo*ratio)continue;
                    int a=q[s],b=q[(s+1)%4],c=q[t],d=q[(t+1)%4];
                    V u=(p[b]-p[a])*(1/lo),v=(p[d]-p[c])*(1/hi);
                    double move=(hi-ratio*lo)*.09;
                    if(!locked[a])p[a]-=u*move;
                    if(!locked[b])p[b]+=u*move;
                    if(!locked[c])p[c]+=v*move;
                    if(!locked[d])p[d]-=v*move;
                    worst=Math.Max(worst,move/lo);
                }
                if(worst<2*tolerance)break;
            }
        }
        HashSet<int> adjustable;
        List<int> parents;
        void AdaptivePatch(Paving old,bool[] active)
        {
            parents=new List<int>();adjustable=new HashSet<int>();
            for(int k=0;k<old.quads.Count;k++)
            {
                int[] q=old.quads[k];int i=Array.FindIndex(q,j=>active[j]);
                if(i<0)Quad(old.nodes[q[0]],old.nodes[q[1]],old.nodes[q[2]],old.nodes[q[3]]);
                else
                {
                    V a=old.nodes[q[i]],b=old.nodes[q[(i+1)%4]],c=old.nodes[q[(i+2)%4]],d=old.nodes[q[(i+3)%4]];
                    V u=At(a,b,.5),v=At(a,d,.5);
                    if(active[q[(i+2)%4]])
                    {
                        V m=(a+b+c+d)*.25,w=At(b,c,.5),t=At(c,d,.5);
                        Quad(a,u,m,v);Quad(u,b,w,m);Quad(m,w,c,t);Quad(v,m,t,d);
                    }
                    else
                    {
                        V m=At(At(a,b,.39),At(d,c,.39),.39);
                        Quad(a,u,m,v);Quad(u,b,c,m);Quad(v,m,c,d);
                        adjustable.UnionWith(new[]{Node(a),Node(b),Node(c),Node(d),Node(u),Node(v),Node(m)});
                    }
                }
                while(parents.Count<quads.Count)parents.Add(k);
            }
            for(int ring=0;ring<3;ring++)
            {
                var next=new HashSet<int>(adjustable);
                foreach(var q in quads)if(q.Any(adjustable.Contains))next.UnionWith(q);
                adjustable=next;
            }
        }
        internal static double[] Indicators(List<int[]> cells,double[] moment)
        {
            var jump=new double[moment.Length];
            var pairs=new Dictionary<long,int>();
            for(int k=0;k<cells.Count;k++)for(int i=0;i<4;i++)
            {
                long edge=Edge(cells[k][i],cells[k][(i+1)%4]);int j;
                if(!pairs.TryGetValue(edge,out j)){pairs.Add(edge,k);continue;}
                double diff=Math.Abs(moment[k]-moment[j]);
                jump[k]=Math.Max(jump[k],diff);jump[j]=Math.Max(jump[j],diff);
            }
            return moment.Select((v,i)=>v+.65*jump[i]).ToArray();
        }
        static Paving Previous(Plan plan,string mesh,string solver,int prop,out int[] ids,out Grid source)
        {
            string m=File.ReadAllText(mesh),s=File.ReadAllText(solver,Encoding.GetEncoding(1251));
            var xyz=MomentTrend.Records(m,4).Select(r=>r.Select(Numbers.D).ToArray()).ToArray();
            var pts=MomentTrend.Records(s,4).Select(r=>r.Select(Numbers.D).ToArray()).ToArray();
            var elements=MomentTrend.Records(m,1).ToArray();
            var included=MomentTrend.Records(s,1).Select((r,i)=>new{r,i}).Where(t=>int.Parse(t.r[1])==prop).ToArray();
            Plan.Check(elements.Length==included.Length && elements.Length>0 && elements.Length<=120000,"Source and solver plate counts differ.");
            var material=MomentTrend.Records(s,3).Single(r=>int.Parse(r[0])==prop);
            Plan.Check(material[1]=="GEI" && plan.Original.Properties[1].Values.Select((x,i)=>Math.Abs(Numbers.D(material[2+i])-x)<=.00001*Math.Max(1,Math.Abs(x))).All(v=>v),"Plate properties differ.");
            double angle=plan.Angle*Math.PI/180,co=Math.Cos(angle),si=Math.Sin(angle);
            Paving old=plan.Paved;
            foreach(var row in xyz)
            {
                Plan.Check(row.Length==3 && Math.Abs(row[2]-plan.Z)<1e-7,"Plan elevation mismatch.");
                double x=row[0]-plan.X,y=row[1]-plan.Y;
                old.nodes.Add(new V(x*co+y*si,y*co-x*si));
            }
            ids=included.Select(t=>t.i+1).ToArray();
            for(int k=0;k<elements.Length;k++)
            {
                string[] u=elements[k],v=included[k].r;
                Plan.Check(u.Length==6 && v.Length==6 && u[0]=="44" && v[0]=="44","Use Q4 plates only.");
                int[] q=new int[4];
                for(int i=0;i<4;i++)
                {
                    int col=i<2?i+2:7-i;
                    int a=int.Parse(u[col])-1,b=int.Parse(v[col])-1;
                    Plan.Check(Enumerable.Range(0,3).All(j=>Math.Abs(xyz[a][j]-pts[b][j])<.0000052),"Solver coordinates or numbering differ.");
                    q[i]=a;
                }
                old.quads.Add(q);
            }
            old.CheckEdges();source=new Grid(plan,1,true,new Model());old.Finish(source);
            return old;
        }
        static double[] LoadMoments(string file,int[] ids,int lc)
        {
            var byId=new Dictionary<int,double>();
            Plan.Check(File.ReadLines(file).First()=="case,element,type,section_count,Mx,My,Mxy","Unexpected plate result columns.");
            foreach(var line in File.ReadLines(file).Skip(1))
            {
                var r=line.Split(',');Plan.Check(r.Length==7,"Incomplete plate result.");
                if(int.Parse(r[0])!=lc)continue;
                int id=int.Parse(r[1]);
                Plan.Check(!byId.ContainsKey(id) && r[2]=="44" && r[3]=="1","Repeated or unsupported plate result.");
                byId[id]=MomentTrend.Principal(Numbers.D(r[4]),Numbers.D(r[5]),Numbers.D(r[6]));
            }
            Plan.Check(ids.All(byId.ContainsKey),"Missing plate result or load case.");
            return ids.Select(id=>byId[id]).ToArray();
        }
        void CheckEdges()
        {
            var count=new Dictionary<long,int>();
            foreach(var q in quads)for(int j=0;j<4;j++)
            {
                long edge=Edge(q[j],q[(j+1)%4]);
                int n;count.TryGetValue(edge,out n);count[edge]=n+1;
            }
            foreach(var pair in count.Where(kv=>kv.Value==1))
            {
                V a=nodes[(int)(pair.Key>>32)],b=nodes[(int)(pair.Key&0xffffffff)];
                foreach(V p in new[]{a,b,At(a,b,.5)})
                {
                    bool found=false;
                    foreach(var ring in new[]{outer,hole})if(ring!=null)
                    for(int j=0;j<ring.Length;j++)
                    {
                        V o=ring[j],d=ring[(j+1)%ring.Length]-o;
                        double t=Math.Max(0,Math.Min(1,Dot(p-o,d)/Dot(d,d)));
                        if((p-o-d*t).Len<1e-6){found=true;break;}
                    }
                    Plan.Check(found,"Plan contour and previous mesh differ.");
                }
            }
        }
        internal sealed class AdaptiveSummary
        {
            public int Layouts,Quads,Rim,Bearing,Span,Review,BeforeSpan,PriorReview,TotalReview;
            public bool Transferred,Direct;
            public int Trials,Swaps,BeforeSupports,AfterSupports;
            public bool Rerouted;
            public string Describe()
            {
                return Ui.F("Compared {0} layouts. Exported {1} quads. Severe after rounding: rim {2}, bearing only {3}, span {4}. Edge or bearing cells for review at either precision: {5}. See adaptive-options.csv.",
                    Layouts,Quads,Rim,Bearing,Span,Review)+(BeforeSpan>Span?" "+Ui.F("Span before repair: {0}.",BeforeSpan):"")+
                    (PriorReview>TotalReview?" "+Ui.F("Total for review after regularization: {0} to {1}.",PriorReview,TotalReview):"")+
                    (Direct?" "+Ui.T("Direct transfer checked. Import loaded.lira.txt. See support-loads.csv."):
                    Transferred?" "+Ui.T("Transfer checked. Import loaded.lira.txt."):"")+
                    (Rerouted?" "+Ui.F("Row changes: {0}. Transitions near supports: {1} to {2}. Trials: {3} of 128.",Swaps,BeforeSupports,AfterSupports,Trials):"");
            }
        }
        public static AdaptiveSummary Adapt(string[] args)
        {
            bool reroute=args.LastOrDefault()=="--reroute";
            if(reroute)args=args.Take(args.Length-1).ToArray();
            bool field=args.LastOrDefault()=="--cross-field";
            if(field)args=args.Take(args.Length-1).ToArray();
            bool dense=args.LastOrDefault()=="--structured-fine";
            bool structured=dense || args.LastOrDefault()=="--structured";
            if(structured)args=args.Take(args.Length-1).ToArray();
            Plan.Check(!reroute || (structured && !dense),"Transition rerouting requires --structured.");
            Plan.Check(args.Length==9 || (args.Length==10 && args[9]=="--transfer") ||
                (args.Length==12 && args[9]=="--transfer" && args[10]=="--original"),
                "smart-mesher adapt SOURCE.mesh MESH.lira.txt SOLVER.txt MOMENTS.csv PROPERTY CASE RINGS NEW_FOLDER [--transfer [--original ORIGINAL.txt]] [--structured|--structured-fine] [--cross-field] [--reroute]");
            var p=Plan.Load(args[1],"plan");int[] ids;
            if(field || reroute)p.EnableCross();
            int prop=int.Parse(args[5]),lc=int.Parse(args[6]),rings=int.Parse(args[7]);
            Plan.Check(p.Paved!=null && prop>0 && lc>0 && rings>=2 && rings<=12,"Use a contour plan, positive IDs and 2 to 12 rings.");
            Plan.Check(!Directory.Exists(args[8]) && !File.Exists(args[8]),"Choose a new output directory.");
            Grid source;Paving old=Previous(p,args[2],args[3],prop,out ids,out source);
            Plan.Check(!structured || !old.HasFaces,"Use Adaptive for fitted faces. Opening replacement may move face nodes.");
            Transfer transfer=args.Length>=10?new Transfer(old,prop,args[2],args[3],lc):null;
            if(args.Length==12)transfer.UseOriginal(args[11],p);
            var moments=LoadMoments(args[4],ids,lc);
            double[] score=Indicators(old.quads,moments);
            double peak=score.Max();
            Plan.Check(peak>0 && score.Min()<peak*.90,"No distinct concentration for this case.");
            var seed=Enumerable.Range(0,ids.Length).Where(i=>score[i]>=peak*.90).ToArray();
            var colours=Colours(old.nodes.Count,old.quads);
            var patch=new HashSet<int>(seed.SelectMany(i=>old.quads[i]));
            Grid best=null;Paving choice=null;Assessment winner=null;
            var options=new List<Assessment>();
            var skipped=new List<string>();
            InvalidDataException failure=null;
            double h=Math.Sqrt(seed.Average(k=>Area(old.quads[k].Select(i=>old.nodes[i]).ToArray())))/2;
            for(int layer=1;layer<=rings+1;layer++)
            {
                var next=new HashSet<int>(patch);
                foreach(var q in old.quads)for(int j=0;j<4;j++)if(patch.Contains(q[j]))
                {
                    next.Add(q[(j+1)%4]);next.Add(q[(j+3)%4]);
                }
                patch=next;if(layer<rings)continue;
                if(old.HasFaces)
                {
                    choice=old.RefineFaces(source,patch,h);
                    if(p.Cross)foreach(V vertex in old.nodes)choice.restrained.Add(choice.Node(vertex));
                    if(transfer!=null)transfer.Pin(choice);
                    best=new Grid(p,h,true,new Model());
                    choice.Finish(best,choice.finished);
                    winner=choice.Evaluate(best,layer,0,true);
                    Plan.Check(winner.Severity.Sum()==0,"Severe distortion in fitted mesh. Check spacing and clearance.");
                    options.Add(winner);
                    break;
                }
                foreach(int side in new[]{1,-1})
                {
                    var active=colours.Select((c,i)=>c==side && patch.Contains(i)).ToArray();
                    var extended=Extend(active,colours,side,source,old.quads);
                    foreach(var patchNodes in new[]{active,extended})
                    {
                        if(patchNodes==null)continue;
                        var job=new Paving{outer=old.outer,hole=old.hole,h=h};job.strips.AddRange(old.strips);
                        var trial=new Grid(p,h,true,new Model());
                        Assessment candidate;
                        try
                        {
                            job.AdaptivePatch(old,patchNodes);
                            if(job.quads.Count>=4*ids.Length)continue;
                            if(transfer!=null)transfer.Pin(job);
                            job.Finish(trial);
                            candidate=job.Evaluate(trial,layer,side,patchNodes==extended);
                        }
                        catch(InvalidDataException ex)
                        {
                            if(failure==null)failure=ex;
                            skipped.Add("Skipped rings="+layer+" colour="+side+" extended="+(patchNodes==extended)+": "+ex.Message);
                            continue;
                        }
                        options.Add(candidate);
                        if(candidate.Better(winner)){winner=candidate;best=trial;choice=job;}
                    }
                }
            }
            if(best==null && failure!=null)throw failure;
            Plan.Check(best!=null,"Selection covers the entire plate. Use global refinement.");
            var before=winner;
            var changes=choice.RepairSpans(ref best,ref winner);
            var prior=winner;
            var priorPoints=choice.finished;
            var detail=old.HasFaces?new List<string>{"operation,old_elements,new_elements"}:choice.Regularize(ref best,ref winner);
            options[options.IndexOf(before)]=winner;
            var regular=winner;
            var regularPoints=choice.finished;
            if(structured)
            {
                prior=regular;
                choice=Structured(choice,old,p,Array.IndexOf(score,peak),dense,ref best,ref winner);
                options.Add(winner);
            }
            List<string> routing=null;
            int trials=0;
            Transitions baseline=null;
            if(p.Cross)
            {
                best=Align(best,choice);
                var previous=winner;
                winner=choice.Evaluate(best,previous.Layer,previous.Side,previous.Extended);
                Plan.Check(winner.Severity.Sum()<=previous.Severity.Sum() && winner.Review.Zip(previous.Review,(a,b)=>a<=b).All(ok=>ok),
                    "Cross field changed a protected zone.");
                if(reroute)
                {
                    baseline=choice.Inspect(p);
                    var search=new Reroute(choice,best);
                    routing=search.Run();
                    trials=search.Trials;
                    if(routing.Count>1)
                    {
                        var updated=new Grid(p,h,true,new Model());
                        choice.Finish(updated,choice.finished);
                        var frozen=new HashSet<int>(Enumerable.Range(0,choice.finished.Length).Where(i=>!search.Changed.Contains(i)));
                        best=new CrossField(updated,frozen).Run(updated,choice);
                        var scoreAfter=choice.Evaluate(best,winner.Layer,winner.Side,winner.Extended);
                        var topology=choice.Inspect(p);
                        Plan.Check(topology.Support<baseline.Support && topology.Wall<=baseline.Wall &&
                            topology.Column<=baseline.Column && topology.Rows.Count<=baseline.Rows.Count &&
                            scoreAfter.Severity.Sum()==0 && scoreAfter.Review[0]<=winner.Review[0] &&
                            scoreAfter.Review[1]<=winner.Review[1] && scoreAfter.Review.Sum()<=winner.Review.Sum(),
                            "Transition rerouting failed the quality checks.");
                        winner=scoreAfter;
                    }
                    best.Result.Notes.Add("Cross-field row changes: "+(routing.Count-1)+" in "+trials+" trials (budget 128). See reroute.csv and transitions-before.csv. Field statistics describe the last alignment pass.");
                }
                options[options.IndexOf(previous)]=winner;
                if(structured)choice.parents=Transfer.SourceCells(old,choice);
            }
            var audit=winner.Rows;
            if(old.HasFaces)best.Result.Notes.Add("Fitted contact rows refined without relocating any original node. Opposite-edge splits can propagate across the whole plate.");
            int warnings=winner.RoundedFlags[0]+winner.RoundedFlags[1];
            var summary=new AdaptiveSummary{Transferred=transfer!=null,Direct=args.Length==12,Layouts=options.Count,Quads=best.Cells.Count,Rim=winner.RoundedFlags[0],
                Bearing=winner.RoundedFlags[1],Span=winner.RoundedFlags[2],BeforeSpan=before.RoundedFlags[2],Review=winner.Review[0]+winner.Review[1],
                PriorReview=prior.Review.Sum(),TotalReview=winner.Review.Sum()};
            if(reroute)
            {
                summary.Rerouted=true;summary.Swaps=routing.Count-1;summary.Trials=trials;
                summary.BeforeSupports=baseline.Support;summary.AfterSupports=choice.Inspect(p).Support;
            }
            best.Result.Notes.Add("Compared "+options.Count+" adaptive layouts. Selected "+winner.Layer+" rings, extended = "+winner.Extended+", precision adjustments = "+winner.Corrections+". See adaptive-options.csv.");
            if(structured)best.Result.Notes.Add("Structured opening block. Source IDs refer to the cell containing the new centre. See structured.csv. All earlier repair logs refer to the intermediate mesh.");
            best.Result.Notes.Add("Result-driven refinement. Step is a local estimate. See adaptive.csv for source IDs and rounded-review.csv for five-decimal coordinates.");
            best.Result.Notes.Add("Severe perimeter or bearing flags after rounding: "+warnings+". Check actual solver input before accepting another pass.");
            best.Result.Notes.Add("Severe span flags after rounding: "+summary.Span+". Edge or bearing cells for review at either precision: "+summary.Review+".");
            best.Result.Notes.AddRange(skipped);
            best.Result.Notes.Add("Span repair: "+before.Severity[2]+" to "+winner.Severity[2]+" severe cells, "+(changes.Count-1)+" moved nodes. See span-moves.csv.");
            if(transfer!=null)best.Result.Notes.Add("The geometry report covers mesh.lira.txt only. See loaded.lira.txt and transfer-balance.csv for the complete transferred model.");
            if(args.Length==12)best.Result.Notes.Add("Direct force projection from the original model. See support-loads.csv for "+transfer.SupportCount+" bearing regions.");
            if(args.Length==12 && old.HasFaces)best.Result.Notes.Add("See face-loads.csv for nodal sums including edges. These are mesh-dependent and may overlap. Do not treat them as reactions.");
            Output.Export(best,args[8],delegate(string dir){
            old.WriteRegions(dir,ids,moments,lc);
            if(structured)File.WriteAllLines(Path.Combine(dir,"transitions.csv"),choice.Inspect(p).Rows);
            if(reroute)
            {
                File.WriteAllLines(Path.Combine(dir,"reroute.csv"),routing);
                File.WriteAllLines(Path.Combine(dir,"transitions-before.csv"),baseline.Rows);
            }
            if(structured)File.WriteAllLines(Path.Combine(dir,"structured.csv"),new[]{"stage,quads,rim,support_excluding_rim,span",
                "regular,"+regular.Count+","+string.Join(",",regular.Review),
                (dense?"fine":"standard")+","+winner.Count+","+string.Join(",",winner.Review)});
            File.WriteAllLines(Path.Combine(dir,"span-moves.csv"),changes);
            File.WriteAllLines(Path.Combine(dir,"regularization.csv"),detail);
            File.WriteAllLines(Path.Combine(dir,"review-counts.csv"),new[]{"zone,before,after"}.Concat(
                new[]{"rim","support_excluding_rim","span"}.Select((name,i)=>name+","+prior.Review[i]+","+winner.Review[i])));
            using(var output=new StreamWriter(Path.Combine(dir,"regularized-nodes.csv")))
            {
                output.WriteLine("node,x_before_m,y_before_m,x_after_m,y_after_m");
                for(int i=0;i<regularPoints.Length;i++)
                {
                    if(i<priorPoints.Length && (regularPoints[i]-priorPoints[i]).Len==0)continue;
                    V a=i<priorPoints.Length?World(p,priorPoints[i]):new V(),b=World(p,regularPoints[i]);
                    output.WriteLine((i+1)+","+(i<priorPoints.Length?Numbers.F(a.x)+","+Numbers.F(a.y):",")+","+Numbers.F(b.x)+","+Numbers.F(b.y));
                }
            }
            File.WriteAllLines(Path.Combine(dir,"span-before-rounded.csv"),before.Rows);
            if(transfer!=null)transfer.Export(dir,choice,best);
            File.WriteAllLines(Path.Combine(dir,"rounded-review.csv"),audit);
            File.WriteAllLines(Path.Combine(dir,"adaptive-options.csv"),
                new[]{"selected,rings,colour,extended,quads,adjusted_nodes,severe_rim,severe_support,severe_span,rounded_rim,rounded_support,rounded_span,review_rim,review_support,review_span"}
                .Concat(options.Select(o=>o.Row(o==winner))));
            File.WriteAllLines(Path.Combine(dir,"adaptive.csv"),
                new[]{"child,source_fe,case,principal_abs,indicator,seed"}.Concat(choice.parents.Select((k,i)=>
                    (i+1)+","+ids[k]+","+lc+","+Numbers.F(moments[k])+","+Numbers.F(score[k])+","+(score[k]>=peak*.90?1:0))));
            File.WriteAllLines(Path.Combine(dir,"adaptive-inputs.txt"),args.Skip(1).Take(4).Select(s=>SolvedMesh.Digest(s)+"  "+Path.GetFileName(s))
                .Concat(new[]{"property="+prop+" case="+lc+" rings="+rings,transfer==null?
                    "Geometry only. Reapply and check loads, supports and springs before solving.":"Transfer enabled. See transfer.txt and loaded.lira.txt."}));
            });
            Console.WriteLine(summary.Describe());
            Console.WriteLine("Marked "+seed.Length+" source cells. "+ids.Length+" -> "+best.Cells.Count+" quads.");
            return summary;
        }
    }
}
