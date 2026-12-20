using System;
using System.Collections.Generic;
using System.Linq;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        readonly HashSet<int> restrained=new HashSet<int>();

        // Project angular and aspect limits onto a patch. Adjacent elements
        // participate even when only one of their corners can move.
        void RelaxSpans(V[] p,bool[] fixedNode,int[] cells,bool[] good,bool[] protectedCell,bool[] rim,int iterations)
        {
            double rad=Math.PI/180;
            for(int step=0;step<iterations;step++)
            {
                double worst=0;
                foreach(int k in cells)
                {
                    int[] q=quads[k];
                    double limit=(good[k]?14.98:30)*rad;
                    for(int j=0;j<4;j++)
                    {
                        int i=q[j],a=q[(j+1)%4],b=q[(j+3)%4];
                        V u=p[a]-p[i],v=p[b]-p[i];
                        double skew=Math.Atan2(Dot(u,v),Cross(u,v));
                        double err=skew-Math.Min(limit,Math.Max(-limit,skew));
                        if(Math.Abs(err)<1e-8)continue;
                        V da=u.Normal*(-1/Dot(u,u)),db=v.Normal*(1/Dot(v,v)),di=(da+db)*(-1);
                        double weight=(fixedNode[a]?0:Dot(da,da))+(fixedNode[b]?0:Dot(db,db))+(fixedNode[i]?0:Dot(di,di));
                        if(weight<1e-15)continue;
                        double scale=1.1*err/weight;
                        if(!fixedNode[a])p[a]+=da*scale;
                        if(!fixedNode[b])p[b]+=db*scale;
                        if(!fixedNode[i])p[i]+=di*scale;
                        worst=Math.Max(worst,Math.Abs(err));
                    }
                    double hi=0,lo=double.MaxValue;
                    int longest=0,shortest=0;
                    for(int j=0;j<4;j++)
                    {
                        double length=(p[q[j]]-p[q[(j+1)%4]]).Len;
                        if(length>hi){longest=j;hi=length;}
                        if(length<lo){shortest=j;lo=length;}
                    }
                    double ratio=good[k]?(protectedCell[k]?1.598:1.998):(rim[k]?1.93:2.35);
                    if(hi<=lo*ratio)continue;
                    int s=q[shortest],t=q[(shortest+1)%4],l=q[longest],r=q[(longest+1)%4];
                    V ds=(p[t]-p[s])*(1/lo),dl=(p[r]-p[l])*(1/hi);
                    double move=(hi-lo*ratio)*.085;
                    if(!fixedNode[s])p[s]-=ds*move;
                    if(!fixedNode[t])p[t]+=ds*move;
                    if(!fixedNode[l])p[l]+=dl*move;
                    if(!fixedNode[r])p[r]-=dl*move;
                    worst=Math.Max(worst,move/lo);
                }
                if(worst<2e-8)break;
            }
        }

        // Compare both coordinate representations cell by cell. In particular
        // a better total may not hide a new issue at a previously clear cell.
        bool SafeRepair(Plan plan,V[] trial,V[] rounded,bool[] protect,bool[] fixedNode)
        {
            var reduced=new V[trial.Length];
            for(int i=0;i<trial.Length;i++)
            {
                if(double.IsNaN(trial[i].x) || double.IsNaN(trial[i].y) ||
                    double.IsInfinity(trial[i].x) || double.IsInfinity(trial[i].y))return false;
                if((trial[i]-finished[i]).Len>0 && (fixedNode[i] || Near(trial[i])))return false;
                reduced[i]=Rounded(World(plan,trial[i]));
            }
            for(int k=0;k<quads.Count;k++)
            {
                int[] q=quads[k];
                if(q.All(i=>fixedNode[i]))continue;
                for(int j=0;j<4;j++)
                {
                    int i=q[j],a=q[(j+1)%4],b=q[(j+3)%4];
                    double limit=.25*Math.Min((finished[i]-finished[a]).Len,(finished[i]-finished[b]).Len);
                    if((trial[i]-finished[i]).Len>limit)return false;
                }
                ShapeCheck f,r,before,previous;
                if(!Measure(trial,q,out f) || !Measure(reduced,q,out r) ||
                    !Measure(finished,q,out before) || !Measure(rounded,q,out previous))return false;
                if((f.Severe && !before.Severe) || (r.Severe && !previous.Severe) ||
                    (f.Review(protect[k]) && !before.Review(protect[k])) ||
                    (r.Review(protect[k]) && !previous.Review(protect[k])))return false;
            }
            return true;
        }

        List<string> RepairSpans(ref Grid grid,ref Assessment winner)
        {
            var rows=new List<string>{"node,x_before_m,y_before_m,x_after_m,y_after_m,move_mm"};
            if(winner.Severity[2]==0)return rows;
            Plan plan=grid.Input;
            V[] p=(V[])finished.Clone();
            var rounded=p.Select(v=>Rounded(World(plan,v))).ToArray();
            var edges=new Dictionary<long,int>();
            var protect=new bool[quads.Count];var good=new bool[quads.Count];
            var band=new HashSet<int>();
            var fixedNode=p.Select(Near).ToArray();
            for(int k=0;k<quads.Count;k++)
            {
                var cell=grid.Cells[k];int[] q=quads[k];
                protect[k]=cell.Border || cell.Support;
                ShapeCheck f,r;
                Measure(p,q,out f);Measure(rounded,q,out r);
                good[k]=!f.Review(protect[k]) || !r.Review(protect[k]);
                if(!protect[k] && (f.Severe || r.Severe))band.UnionWith(q);
                for(int j=0;j<4;j++)
                {
                    long edge=Edge(q[j],q[(j+1)%4]);int n;
                    edges.TryGetValue(edge,out n);edges[edge]=n+1;
                }
            }
            foreach(var pair in edges)if(pair.Value==1)
                fixedNode[(int)(pair.Key>>32)]=fixedNode[(int)(pair.Key&0xffffffff)]=true;
            for(int ring=0;ring<2;ring++)
            {
                var next=new HashSet<int>(band);
                foreach(var q in quads)if(q.Any(band.Contains))next.UnionWith(q);
                band=next;
            }
            for(int i=0;i<p.Length;i++)fixedNode[i]|=!band.Contains(i) || restrained.Contains(i);
            int[] cells=Enumerable.Range(0,quads.Count).Where(k=>quads[k].Any(i=>!fixedNode[i])).ToArray();
            RelaxSpans(p,fixedNode,cells,good,protect,grid.Cells.Select(c=>c.Border).ToArray(),Math.Min(4500,6000000/Math.Max(1,cells.Length)));
            if(!SafeRepair(plan,p,rounded,protect,fixedNode))return rows;
            var trial=new Grid(plan,grid.Step,true,new Model());
            try{Finish(trial,p);}
            catch(System.IO.InvalidDataException){return rows;}
            Assessment candidate=Evaluate(trial,winner.Layer,winner.Side,winner.Extended);
            if(candidate.Severity[2]>=winner.Severity[2] || !candidate.Better(winner))return rows;
            for(int i=0;i<p.Length;i++)
            {
                double d=(p[i]-finished[i]).Len;
                if(d==0)continue;
                V a=World(plan,finished[i]),b=World(plan,p[i]);
                rows.Add((i+1)+","+string.Join(",",new[]{a.x,a.y,b.x,b.y,d*1000}.Select(Numbers.F)));
            }
            winner=candidate;grid=trial;finished=p;
            return rows;
        }
    }
}
