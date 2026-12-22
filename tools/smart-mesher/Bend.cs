using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        // A bent strip has four end corners and a bend on either side.
        // Discrete harmonic coordinates with sliding boundary stations
        // produce a fan-free baseline for the two local grading passes.
        bool Bend(out V[] v)
        {
            v=null;
            if(outer.Length!=6 || hole!=null || HasFaces || restrained.Count!=0)return false;
            for(int i=0;i<6;i++)
            {
                V[] a=Enumerable.Range(0,6).Select(k=>outer[(k+i)%6]).ToArray();
                if(Math.Abs(a[1].y-a[0].y)>1e-8 || a[1].x<=a[0].x ||
                   Math.Abs(a[2].x-a[1].x)>1e-8 || Math.Abs(a[5].x-a[0].x)>1e-8 ||
                   a[2].y<=a[1].y || a[5].y<=a[0].y)continue;
                if(!Inclined(a[3]-a[2]) || !Inclined(a[4]-a[3]) || !Inclined(a[5]-a[4]))continue;
                v=a;return true;
            }
            return false;
        }
        void BendRows(V[] v,double step)
        {
            V a=v[0],b=v[1],c=v[2],d=v[3],e=v[4],f=v[5];
            double left=(f-a).Len+(e-f).Len,right=(c-b).Len+(d-c).Len;
            double ratio=Math.Sqrt((b-a).Len*(d-e).Len/(left*right));
            int nx=Math.Max(6,(int)Math.Round(Math.Sqrt(Area(v)*ratio)/step));
            int ny=Math.Max(6,(int)Math.Round(Math.Sqrt(Area(v)/ratio)/step));
            Plan.Check((long)nx*ny<=120000,"Contour cell budget exceeded.");
            int stride=nx+1;
            var p=new V[stride*(ny+1)];
            var tangent=new V[p.Length];
            int jf=Math.Max(1,Math.Min(ny-1,(int)Math.Round(ny*(f-a).Len/left)));
            int jc=Math.Max(1,Math.Min(ny-1,(int)Math.Round(ny*(c-b).Len/right)));
            // Redistribute the short side if the two spacings at the
            // reentrant bend differ by more than half a correction step.
            for(int attempt=0;attempt<5;attempt++)
            {
                for(int j=0;j<=ny;j++)
                {
                    V l=j<jf?At(a,f,(double)j/jf):At(f,e,(double)(j-jf)/(ny-jf));
                    V r=j<jc?At(b,c,(double)j/jc):At(c,d,(double)(j-jc)/(ny-jc));
                    for(int i=0;i<=nx;i++)p[j*stride+i]=At(l,r,(double)i/nx);
                }
                for(int j=0;j<=ny;j++)for(int i=0;i<=nx;i++)
                {
                    int k=j*stride+i;
                    int t=i==0 || i==nx?stride:1;
                    if(j==0 || j==ny){if(i==0 || i==nx)continue;}
                    else if(i!=0 && i!=nx)continue;
                    V axis=p[k+t]-p[k-t];
                    Plan.Check(axis.Len>1e-10,"Degenerate wing boundary.");
                    tangent[k]=axis*(1/axis.Len);
                }
                for(int iter=0;iter<Math.Min(1200,12*(nx+ny));iter++)
                {
                    double max=0;
                    for(int j=0;j<=ny;j++)for(int i=0;i<=nx;i++)
                    {
                        int k=j*stride+i;
                        V u=p[k+(i>0?-1:1)]+p[k+(i<nx?1:-1)]+p[k+(j>0?-stride:stride)]+p[k+(j<ny?stride:-stride)];
                        V move=u*.25-p[k];
                        if(i==0 || i==nx || j==0 || j==ny)
                        {
                            if((i==0 || i==nx) && (j==0 || j==ny))continue;
                            if(i==0 && j==jf || i==nx && j==jc)continue;
                            move=tangent[k]*Dot(move,tangent[k]);
                        }
                        p[k]+=move*1.65;max=Math.Max(max,move.Len);
                    }
                    if(max<step*1e-7)break;
                }
                double err=(f-p[(jf-1)*stride]).Len-Dot(p[(jf+1)*stride]-f,e-f)/(e-f).Len;
                int shift=(int)Math.Round(err/(step*.47));
                if(shift==0)break;
                jf=Math.Max(1,Math.Min(ny-1,jf+shift));
            }
            for(int j=0;j<ny;j++)for(int i=0;i<nx;i++)
            {
                int k=j*stride+i;
                Quad(p[k],p[k+1],p[k+1+stride],p[k+stride]);
            }
            finished=nodes.ToArray();
            BentGrade();
        }
        bool ContinuousRows()
        {
            var degree=new int[nodes.Count];
            foreach(var q in quads)foreach(int i in q)degree[i]++;
            return degree.Count(d=>d==1)==4 && degree.All(d=>d==1 || d==2 || d==4);
        }
        bool bent;
        void BentGrade()
        {
            bent=true;
            var count=new Dictionary<long,int>();
            foreach(var q in quads)for(int j=0;j<4;j++)
            {
                long edge=Edge(q[j],q[(j+1)%4]);
                int n;count.TryGetValue(edge,out n);count[edge]=n+1;
            }
            var rim=new bool[finished.Length];
            foreach(var e in count)if(e.Value==1)rim[(int)(e.Key>>32)]=rim[(int)e.Key]=true;
            Slide(finished,rim,count);
            nodes=finished.ToList();
            CheckEdges();
        }
        // Keep the guide rows and all vertices on the input boundary fixed.
        // A cell touching both sides of an acute physical corner cannot
        // exceed that angle. Retain its review flag and report it explicitly.
        internal static HashSet<int> SteepRows(Grid g)
        {
            var job=new Paving{edgeLimit=g.Step};
            var p=new V[g.Result.Nodes.Count];
            var pins=new bool[p.Length];
            var count=new Dictionary<long,int>();
            foreach(var c in g.Cells)
            {
                var ids=g.Result.Elements[c.Id-1].Nodes;
                int[] q={ids[0]-1,ids[1]-1,ids[3]-1,ids[2]-1};
                job.quads.Add(q);
                var a=c.Points();
                for(int j=0;j<4;j++)
                {
                    p[q[j]]=new V(a[j][0],a[j][1]);
                    if(c.Support || c.Corners!=null)pins[q[j]]=true;
                    long edge=Edge(q[j],q[(j+1)%4]);
                    int n;count.TryGetValue(edge,out n);count[edge]=n+1;
                }
            }
            foreach(var e in count)if(e.Value==1)pins[(int)(e.Key>>32)]=pins[(int)e.Key]=true;
            var start=(V[])p.Clone();
            job.Slide(p,pins,new Dictionary<long,int>());
            var forced=new HashSet<int>();
            for(int k=0;k<job.quads.Count;k++)
            {
                var q=job.quads[k];var c=g.Cells[k];
                if(q.Any(i=>(p[i]-start[i]).Len>0))
                {
                    c.Area=0;
                    Plan.Check(Local.Measure(c,q.Select(i=>p[i].Pair()).ToArray(),g.Step,131),"Steep cell size or angle exceeds limits.");
                    foreach(int i in q)g.Result.Nodes[i]=g.Input.World(p[i].x,p[i].y);
                }
                if(c.MinAngle>=60-1e-7 && c.MaxAngle<=120.0000001)continue;
                for(int j=0;j<4;j++)
                {
                    int i=q[j],a=q[(j+1)%4],b=q[(j+3)%4];
                    V u=p[a]-p[i],v=p[b]-p[i];
                    double angle=Math.Atan2(Cross(u,v),Dot(u,v))*180/Math.PI;
                    if(angle>=60-1e-7 && angle<=120.0000001)continue;
                    Plan.Check(count[Edge(i,a)]==1 && count[Edge(i,b)]==1 && angle>=50-1e-7 && angle<=130.0000001,
                        "Unresolved steep transition.");
                    forced.Add(c.Id);
                }
                Plan.Check(forced.Contains(c.Id),"Unresolved steep transition.");
            }
            g.Area=g.Cells.Sum(c=>c.Area);
            if(forced.Count>0)g.Result.Notes.Add("Review steep contour corner elements "+string.Join(", ",forced)+".");
            return forced;
        }
    }
}
