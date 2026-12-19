using System;
using System.Collections.Generic;
using System.Linq;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        // Grow the patch across a protected parent instead of placing a
        // three-child transition inside it. Use simultaneous, bounded passes.
        static bool[] Extend(bool[] active,int[] colours,int side,Grid source,List<int[]> cells)
        {
            var result=(bool[])active.Clone();
            int initial=active.Count(x=>x);
            for(int pass=0;pass<2;pass++)
            {
                var more=(bool[])result.Clone();
                for(int k=0;k<cells.Count;k++)
                {
                    Cell c=source.Cells[k];
                    if(!c.Border && !c.Support)continue;
                    int[] q=cells[k];
                    for(int j=0;j<4;j++)if(colours[q[j]]==side && result[q[j]])
                        more[q[(j+2)%4]]=true;
                }
                if(more.Count(x=>x)>initial*2)break;
                result=more;
            }
            return result.SequenceEqual(active)?null:result;
        }

        struct ShapeCheck
        {
            public double Min,Max,Ratio;
            public bool Severe {get{return Min<59.99 || Max>120.01 || Ratio>2.5;}}
            public bool Review(bool major)
            {
                return Min<75-1e-7 || Max>105+1e-7 || Ratio>(major?1.6:2)+1e-8;
            }
            public double Excess
            {
                get
                {
                    double a=Math.Max(0,60-Min),b=Math.Max(0,Max-120),r=Math.Max(0,Ratio-2.5)*30;
                    return a*a+b*b+r*r;
                }
            }
        }
        static bool Measure(V[] p,int[] q,out ShapeCheck s)
        {
            s=new ShapeCheck{Min=180};
            double lo=double.MaxValue,hi=0;
            for(int j=0;j<4;j++)
            {
                V a=p[q[j]],u=p[q[(j+1)%4]]-a,v=p[q[(j+3)%4]]-a;
                double det=Cross(u,v);
                if(!(det>1e-12))return false;
                double angle=Math.Atan2(det,Dot(u,v))*180/Math.PI;
                s.Min=Math.Min(s.Min,angle);s.Max=Math.Max(s.Max,angle);
                lo=Math.Min(lo,u.Len);hi=Math.Max(hi,u.Len);
            }
            s.Ratio=hi/lo;
            return true;
        }
        static V Rounded(V p){return new V(Math.Round(p.x,5),Math.Round(p.y,5));}
        static V World(Plan plan,V v)
        {
            double[] w=plan.World(v.x,v.y);
            return new V(w[0],w[1]);
        }
        // A three-quad fan must have at least one angle >= 120 degrees.
        // Search the adjacent representable positions in the global frame.
        // Reject new severe defects in either geometry, including the opposite
        // side of shared edges. Do not move rim nodes or cross a bearing limit.
        int corrections;
        void Polish(Plan plan,V[] local,bool[] locked,bool[] border)
        {
            V[] world=local.Select(v=>World(plan,v)).ToArray();
            V[] rounded=world.Select(Rounded).ToArray();
            bool[] support=local.Select(Near).ToArray();
            var incident=new List<int>[local.Length];
            bool[] major=new bool[quads.Count];
            for(int k=0;k<quads.Count;k++)
            {
                major[k]=border[k] || quads[k].Any(i=>support[i]);
                foreach(int i in quads[k])if(!locked[i])
                {
                    if(incident[i]==null)incident[i]=new List<int>();
                    incident[i].Add(k);
                }
            }
            double a=plan.Angle*Math.PI/180,cs=Math.Cos(a),sn=Math.Sin(a);
            var original=(V[])local.Clone();
            var moved=new HashSet<int>();
            const double tick=.00001;
            for(int pass=0;pass<6;pass++)
            {
                var candidates=new SortedSet<int>();
                for(int k=0;k<quads.Count;k++)if(major[k])
                {
                    ShapeCheck s;
                    if(!Measure(rounded,quads[k],out s) || s.Severe)
                        foreach(int i in quads[k])if(!locked[i])candidates.Add(i);
                }
                bool changed=false;
                foreach(int i in candidates)
                {
                    V start=local[i],basePoint=rounded[i],best=start;
                    var around=incident[i];
                    var full=new ShapeCheck[around.Count];var reduced=new ShapeCheck[around.Count];
                    double low=0;
                    for(int j=0;j<around.Count;j++)
                    {
                        int k=around[j];
                        Plan.Check(Measure(local,quads[k],out full[j]),"Inverted contour cell.");
                        Plan.Check(Measure(rounded,quads[k],out reduced[j]),"Cell collapses at solver precision.");
                        if(major[k])low+=(reduced[j].Severe?1:0)+reduced[j].Excess;
                    }
                    if(low<1)continue;
                    for(int x=-2;x<=2;x++)for(int y=-2;y<=2;y++)
                    {
                        if(x==0 && y==0)continue;
                        V target=basePoint+new V(x*tick,y*tick);
                        V delta=target-world[i];
                        V d=new V(cs*delta.x+sn*delta.y,cs*delta.y-sn*delta.x);
                        V trial=start+d;
                        double dist=(trial-original[i]).Len/tick;
                        if(dist>3 || Near(trial)!=support[i])continue;
                        local[i]=trial;rounded[i]=Rounded(World(plan,trial));
                        double cost=dist*1e-9;
                        for(int j=0;j<around.Count;j++)
                        {
                            int k=around[j];ShapeCheck f,r;
                            if(!Measure(local,quads[k],out f) || !Measure(rounded,quads[k],out r)
                                || (f.Severe && !full[j].Severe) || (r.Severe && !reduced[j].Severe)
                                || (f.Review(major[k]) && !full[j].Review(major[k]))
                                || (r.Review(major[k]) && !reduced[j].Review(major[k])))
                            {cost=double.PositiveInfinity;break;}
                            if(major[k])cost+=(r.Severe?1:0)+r.Excess;
                        }
                        if(cost<low-1e-10){best=trial;low=cost;}
                    }
                    local[i]=best;world[i]=World(plan,best);rounded[i]=Rounded(world[i]);
                    if((start-best).Len>1e-12){changed=true;moved.Add(i);}
                }
                if(!changed)break;
            }
            // Moving one ray alone can push its neighbouring 120 degree
            // angle over the limit. Try coupled moves on the remaining fans.
            int budget=200000;
            for(int k=0;k<quads.Count && budget>0;k++)
            {
                ShapeCheck s;
                if(!major[k] || !Measure(rounded,quads[k],out s) || !s.Severe || s.Excess>.04)continue;
                var ids=new SortedSet<int>();
                foreach(int i in quads[k])if(!locked[i])
                {
                    ids.Add(i);
                    if(incident[i].Count==3)
                        foreach(int j in incident[i])
                        {
                            int[] q=quads[j];
                            int v=q[(Array.IndexOf(q,i)+1)%4];
                            if(!locked[v])ids.Add(v);
                        }
                }
                bool fixedCell=false;
                foreach(int i in ids)
                {
                    foreach(int j in ids)if(i<j && budget>0)
                    {
                        if(!PairMove(plan,local,original,rounded,support,major,incident,i,j,k,cs,sn,ref budget))continue;
                        moved.Add(i);moved.Add(j);fixedCell=true;break;
                    }
                    if(fixedCell || budget<=0)break;
                }
            }
            corrections=moved.Count;
        }

        bool PairMove(Plan plan,V[] p,V[] original,V[] rounded,bool[] support,bool[] major,
            List<int>[] incident,int i,int j,int goal,double cs,double sn,ref int budget)
        {
            int[] cells=incident[i].Union(incident[j]).ToArray();
            if(!cells.Contains(goal))return false;
            var before=new ShapeCheck[cells.Length];var reduced=new ShapeCheck[cells.Length];
            for(int a=0;a<cells.Length;a++)
            {
                if(!Measure(p,quads[cells[a]],out before[a]) || !Measure(rounded,quads[cells[a]],out reduced[a]))return false;
            }
            V pi=p[i],pj=p[j],ri=rounded[i],rj=rounded[j];
            var options=new List<V>[2];
            for(int t=0;t<2;t++)
            {
                int id=t==0?i:j;
                var list=options[t]=new List<V>();
                V offset=rounded[id]-World(plan,p[id]);
                for(int x=-2;x<=2;x++)for(int y=-2;y<=2;y++)
                {
                    if(x==0 && y==0)continue;
                    V d=offset+new V(x*.00001,y*.00001);
                    V pos=p[id]+new V(cs*d.x+sn*d.y,cs*d.y-sn*d.x);
                    if((pos-original[id]).Len<=.00003 && Near(pos)==support[id])list.Add(pos);
                }
                options[t]=list.OrderBy(v=>(v-original[id]).Len).ToList();
            }
            foreach(V u in options[0])
            {
                p[i]=u;rounded[i]=Rounded(World(plan,u));
                foreach(V v in options[1])
                {
                    if(--budget<0)break;
                    p[j]=v;rounded[j]=Rounded(World(plan,v));
                    ShapeCheck f,r;
                    if(!Measure(rounded,quads[goal],out r) || r.Severe)continue;
                    bool safe=true;
                    for(int a=0;a<cells.Length;a++)
                    {
                        int k=cells[a];
                        if(!Measure(p,quads[k],out f) || !Measure(rounded,quads[k],out r)
                            || (f.Severe && !before[a].Severe) || (r.Severe && !reduced[a].Severe)
                            || (f.Review(major[k]) && !before[a].Review(major[k]))
                            || (r.Review(major[k]) && !reduced[a].Review(major[k])))
                        {safe=false;break;}
                    }
                    if(safe)return true;
                }
                if(budget<=0)break;
            }
            p[i]=pi;p[j]=pj;rounded[i]=ri;rounded[j]=rj;
            return false;
        }

        sealed class Assessment
        {
            public int Layer,Side,Count,Corrections;
            public bool Extended;
            public readonly int[] Severity=new int[3],Review=new int[3],RoundedFlags=new int[3];
            public readonly List<string> Rows=new List<string>{"element,zone,min_angle_deg,max_angle_deg,ratio"};
            public int[] Rank()
            {
                return new[]{Severity[0],Severity[1],RoundedFlags[0],RoundedFlags[1],
                    Severity[2],Review[0],Review[1],Review[2],Count};
            }
            public bool Better(Assessment other)
            {
                if(other==null)return true;
                int[] x=Rank(),y=other.Rank();
                for(int j=0;j<x.Length;j++)if(x[j]!=y[j])return x[j]<y[j];
                return false;
            }
            public string Row(bool chosen)
            {
                return string.Join(",",new[]{chosen?1:0,Layer,Side,Extended?1:0,Count,Corrections}
                    .Concat(Severity).Concat(RoundedFlags).Concat(Review));
            }
        }
        Assessment Evaluate(Grid g,int layer,int side,bool extended)
        {
            var score=new Assessment{Layer=layer,Side=side,Extended=extended,Count=g.Cells.Count,Corrections=corrections};
            V[] xyz=g.Result.Nodes.Select(a=>Rounded(new V(a[0],a[1]))).ToArray();
            foreach(Cell c in g.Cells)
            {
                ShapeCheck s;
                Plan.Check(Measure(xyz,quads[c.Id-1],out s),"Cell collapses at solver precision.");
                var f=new ShapeCheck{Min=c.MinAngle,Max=c.MaxAngle,Ratio=c.Ratio};
                int zone=c.Border?0:c.Support?1:2;
                if(f.Severe || s.Severe)score.Severity[zone]++;
                if(c.Review || s.Review(zone!=2))score.Review[zone]++;
                if(!s.Severe)continue;
                score.RoundedFlags[zone]++;
                score.Rows.Add(c.Id+","+c.Zone+","+Numbers.F(s.Min)+","+Numbers.F(s.Max)+","+Numbers.F(s.Ratio));
            }
            return score;
        }
    }
}
