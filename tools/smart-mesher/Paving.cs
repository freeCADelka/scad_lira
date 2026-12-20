using System;
using System.Collections.Generic;
using System.Linq;
using ScadLira;

namespace SmartMesher
{
    // A structured core, with optional convex caps. All coordinates stay in the local frame.
    internal sealed partial class Paving
    {
        struct V
        {
            public double x,y;
            public V(double a,double b){x=a;y=b;}
            public static V operator +(V a,V b){return new V(a.x+b.x,a.y+b.y);}
            public static V operator -(V a,V b){return new V(a.x-b.x,a.y-b.y);}
            public static V operator *(V a,double b){return new V(a.x*b,a.y*b);}
            public double Len {get{return Math.Sqrt(x*x+y*y);}}
            public V Normal {get{return new V(-y,x);}}
            public double[] Pair(){return new[]{x,y};}
        }
        static double Dot(V a,V b){return a.x*b.x+a.y*b.y;}
        static double Cross(V a,V b){return a.x*b.y-a.y*b.x;}
        static V At(V a,V b,double t){return a+(b-a)*t;}
        static double Area(V[] a)
        {
            double sum=0;
            for(int i=1;i<a.Length-1;i++)sum+=Cross(a[i]-a[0],a[i+1]-a[0]);
            return sum*.5;
        }
        static V[] Ring(double[] xy)
        {
            Plan.Check(xy.Length>=8 && xy.Length<=1024 && xy.Length%2==0,"Expected an ordered contour.");
            V[] r=Enumerable.Range(0,xy.Length/2).Select(i=>new V(xy[i*2],xy[i*2+1])).ToArray();
            if(Area(r)<0)Array.Reverse(r);
            for(int i=0;i<r.Length;i++)
            {
                V a=r[i],b=r[(i+1)%r.Length],d=b-a;
                Plan.Check(d.Len>1e-6,"Duplicate contour vertex.");
                for(int j=i+1;j<r.Length;j++)
                {
                    if(j==i+1 || (i==0 && j==r.Length-1))continue;
                    V c=r[j],e=r[(j+1)%r.Length],f=e-c;
                    if(Math.Max(a.x,b.x)<Math.Min(c.x,e.x)||Math.Max(c.x,e.x)<Math.Min(a.x,b.x)||
                       Math.Max(a.y,b.y)<Math.Min(c.y,e.y)||Math.Max(c.y,e.y)<Math.Min(a.y,b.y))continue;
                    Plan.Check(Cross(d,c-a)*Cross(d,e-a)>0 || Cross(f,a-c)*Cross(f,b-c)>0,"Crossing contour edges.");
                }
            }
            Plan.Check(Area(r)>1e-8,"Zero contour area.");
            return r;
        }
        V[] outer,hole;
        readonly List<double[]> strips=new List<double[]>();
        public void Add(string kind,double[] a)
        {
            if(kind=="contour"){Plan.Check(outer==null,"Duplicate contour.");outer=Ring(a);}
            else if(kind=="void"){Plan.Check(hole==null && a.Length==8,"Use one four-corner void.");hole=Ring(a);}
            else {Plan.Check(a.Length==5 && a[4]>0 && strips.Count<5000,"Specify bearing x1 y1 x2 y2 radius.");strips.Add(a);}
        }
        public void Check(Plan p)
        {
            Plan.Check(outer!=null && p.Tiles.Count+p.Openings.Count+p.Guides.Count==0 && p.Outline==null && p.Original.Properties.Count==1,
                "Use contour with plate, optional frame, void and bearing records only.");
        }
        bool Near(V p)
        {
            foreach(var face in footprints)
                if(p.x>=face.Bounds.L-1e-8 && p.x<=face.Bounds.R+1e-8 &&
                   p.y>=face.Bounds.B-1e-8 && p.y<=face.Bounds.T+1e-8 && face.Distance(p)<1e-8)return true;
            foreach(var s in strips)
            {
                V a=new V(s[0],s[1]),d=new V(s[2]-s[0],s[3]-s[1]);
                double t=d.Len<1e-10?0:Math.Min(1,Math.Max(0,Dot(p-a,d)/Dot(d,d)));
                if((p-a-d*t).Len<=s[4])return true;
            }
            return false;
        }
        double h,phase;
        List<V> nodes=new List<V>();
        List<int[]> quads=new List<int[]>();
        Dictionary<Tuple<long,long>,int> lookup=new Dictionary<Tuple<long,long>,int>();
        int Node(V p)
        {
            var key=Tuple.Create((long)Math.Round(p.x*1e7),(long)Math.Round(p.y*1e7));int id;
            if(lookup.TryGetValue(key,out id))return id;
            lookup.Add(key,nodes.Count);nodes.Add(p);return nodes.Count-1;
        }
        void Quad(V a,V b,V c,V d)
        {
            Plan.Check(quads.Count<120000,"Contour cell budget exceeded.");
            quads.Add(new[]{Node(a),Node(b),Node(c),Node(d)});
        }
        // Split a maximal run of oblique edges at the shorter return.
        List<V[]> caps=new List<V[]>();
        static bool Inclined(V d){return Math.Min(Math.Abs(d.x),Math.Abs(d.y))>.06*d.Len;}
        V[] Cut()
        {
            int n=outer.Length;
            int k=Array.FindIndex(outer,a=>!Inclined(outer[(Array.IndexOf(outer,a)+1)%n]-a));
            Plan.Check(k>=0,"Align the core with the frame.");
            var core=new List<V>();
            for(int i=0;i<n;i++)
            {
                V a=outer[(k+i)%n];
                core.Add(a);
                if(!Inclined(outer[(k+i+1)%n]-a))continue;
                int start=i;
                while(i<n && Inclined(outer[(k+i+1)%n]-outer[(k+i)%n]))i++;
                Plan.Check(i-start>=2 && i-start<=12,"Expected a convex end cap.");
                V b=outer[(k+i)%n],l=outer[(k+start+n-1)%n],r=outer[(k+i+1)%n];
                double sign=Math.Sign(a.x-b.x);
                Plan.Check(sign!=0 && Math.Abs(l.x-a.x)<.001 && Math.Abs(b.x-r.x)<.001,"Cap needs two vertical returns.");
                double y=sign>0?Math.Min(a.y,b.y):Math.Max(a.y,b.y);
                Plan.Check((y-l.y)*sign>0 && (y-r.y)*sign>0,"Cap intersects the core.");
                V first=At(l,a,(y-l.y)/(a.y-l.y)),last=At(r,b,(y-r.y)/(b.y-r.y));
                var poly=new List<V>{last,first};
                for(int j=start;j<=i;j++)
                {
                    V p=outer[(j+k)%n];
                    if((p-first).Len>1e-7 && (p-last).Len>1e-7)poly.Add(p);
                }
                for(int j=0;j<poly.Count;j++)
                    Plan.Check(Cross(poly[(j+1)%poly.Count]-poly[j],poly[(j+2)%poly.Count]-poly[(j+1)%poly.Count])>1e-8,"Nonconvex cap.");
                caps.Add(poly.ToArray());
                core[core.Count-1]=first;
                if(i<n)core.Add(last);else core[0]=last;
            }
            return core.ToArray();
        }
        static bool Inside(V p,V[] r)
        {
            if(r==null)return false;
            bool yes=false;
            for(int i=0,j=r.Length-1;i<r.Length;j=i++)
                if((r[i].y>p.y)!=(r[j].y>p.y) && p.x<r[i].x+(p.y-r[i].y)*(r[j].x-r[i].x)/(r[j].y-r[i].y))yes=!yes;
            return yes;
        }
        static V Snap(V p){return new V(Math.Round(p.x,4),Math.Round(p.y,4));}
        static V Restore(V p,V[] ring)
        {
            if(ring==null)return p;
            for(int i=0;i<ring.Length;i++)
            {
                V a=ring[i],b=ring[(i+1)%ring.Length],u=Snap(a),v=Snap(b),d=v-u;
                double t=Dot(p-u,d)/Dot(d,d);
                if(t>=-1e-8 && t<=1.00000001 && (p-u-d*t).Len<1e-7)return At(a,b,t);
            }
            return p;
        }
        // Use the mean station of opposing hole corners; restore the actual edges after subdivision.
        static V[] Flatten(V[] ring)
        {
            if(ring==null)return null;
            var a=ring.Select(v=>v.x).OrderBy(v=>v).ToArray();
            var b=ring.Select(v=>v.y).OrderBy(v=>v).ToArray();
            return ring.Select(p=>new V(p.x<=a[1]?(a[0]+a[1])/2:(a[2]+a[3])/2,p.y<=b[1]?(b[0]+b[1])/2:(b[2]+b[3])/2)).Select(Snap).ToArray();
        }
        double[] Axis(IEnumerable<double> breaks,double[] focus)
        {
            double[] v=breaks.Distinct().OrderBy(x=>x).ToArray();
            var result=new List<double>{v[0]};
            for(int i=1;i<v.Length;i++)
            {
                double d=v[i]-v[i-1];
                bool left=focus.Contains(v[i-1]),right=focus.Contains(v[i]);
                int n=Math.Max(1,(int)Math.Round(d/h+((left?1:0)+(right?1:0))*.7));
                Plan.Check(d/h<2000,"Too many contour stations.");
                double[] w=Enumerable.Range(0,n).Select(j=>Math.Min(left?Math.Min(1,.68+.15*j):1,right?Math.Min(1,.68+.15*(n-1-j)):1)).ToArray();
                double scale=d/w.Sum();
                foreach(double step in w)result.Add(result.Last()+step*scale);
                result[result.Count-1]=v[i];
            }
            return result.ToArray();
        }
        void Core()
        {
            if(outer.Length==4 && hole==null && !HasFaces)
            {
                V a=outer[0],b=outer[1],c=outer[2],d=outer[3];
                int nx=Math.Max(1,(int)Math.Round((b-a).Len/h)),ny=Math.Max(1,(int)Math.Round((d-a).Len/h));
                Plan.Check((long)nx*ny<=120000,"Contour cell budget exceeded.");
                Func<int,int,V> pt=(i,j)=>At(At(a,b,(double)i/nx),At(d,c,(double)i/nx),(double)j/ny);
                for(int j=0;j<ny;j++)for(int i=0;i<nx;i++)Quad(pt(i,j),pt(i+1,j),pt(i+1,j+1),pt(i,j+1));
                return;
            }
            V[] core=Cut(),flat=core.Select(Snap).ToArray(),gap=Flatten(hole);
            for(int i=0;i<flat.Length;i++)
            {
                V d=flat[(i+1)%flat.Length]-flat[i];
                Plan.Check(d.Len>0 && d.x*d.y==0,"Core runs must be axis aligned.");
            }
            if(gap!=null)for(int i=0;i<4;i++)
            {
                V d=gap[(i+1)%4]-gap[i];
                Plan.Check(d.Len>0 && d.x*d.y==0 && Inside(gap[i],flat) && (hole[i]-gap[i]).Len<h*.12,"Void must be near rectangular and inside the core.");
            }
            V[] all=flat.Concat(gap??new V[0]).ToArray();
            double[] xs,ys;
            if(HasFaces)
            {
                var mx=FaceAxis(all.Select(p=>p.x),true);
                var my=FaceAxis(all.Select(p=>p.y),false);
                double narrow=Math.Min(mx.Zip(mx.Skip(1),(a,b)=>b-a).Min(),my.Zip(my.Skip(1),(a,b)=>b-a).Min());
                h=Math.Min(h,narrow*1.12);
                xs=FaceRows(mx);ys=FaceRows(my);
            }
            else
            {
                xs=Axis(all.Select(p=>p.x),(gap??new V[0]).Select(p=>p.x).ToArray());
                ys=Axis(all.Select(p=>p.y),(gap??new V[0]).Select(p=>p.y).ToArray());
            }
            foreach(V[] cap in caps)
            {
                double lo=Math.Min(cap[0].x,cap[1].x)-.0001,hi=Math.Max(cap[0].x,cap[1].x)+.0001;
                if(xs.Count(v=>v>=lo && v<=hi)%2==0)
                {
                    int j=Enumerable.Range(1,xs.Length-1).Where(i=>xs[i-1]>=lo && xs[i]<=hi).OrderByDescending(i=>xs[i]-xs[i-1]).First();
                    int l=j-1,r=j;
                    while(!HasFaces && l>0 && xs[l-1]>=lo && !all.Any(p=>p.x==xs[l]) && r-l<8)l--;
                    while(!HasFaces && r<xs.Length-1 && xs[r+1]<=hi && !all.Any(p=>p.x==xs[r]) && r-l<8)r++;
                    int n=r-l+1;
                    xs=xs.Take(l).Concat(Enumerable.Range(0,n).Select(i=>xs[l]+(xs[r]-xs[l])*i/n)).Concat(xs.Skip(r)).ToArray();
                }
            }
            Plan.Check((long)xs.Length*ys.Length<180000,"Contour station budget exceeded.");
            Func<int,int,V> point=(i,j)=>{
                V p=new V(xs[i],ys[j]);
                if(gap!=null)for(int k=0;k<4;k++)
                {
                    V a=gap[k],b=gap[(k+1)%4],d=b-a;
                    double t=Dot(p-a,d)/Dot(d,d);
                    if(t>=-1e-8 && t<=1.00000001 && (p-a-d*t).Len<1e-7)return At(hole[k],hole[(k+1)%4],t);
                }
                return Restore(p,core);
            };
            for(int i=1;i<xs.Length;i++)for(int j=1;j<ys.Length;j++)
            {
                V p=new V((xs[i]+xs[i-1])*.5,(ys[j]+ys[j-1])*.5);
                if(Inside(p,flat) && !Inside(p,gap))Quad(point(i-1,j-1),point(i,j-1),point(i,j),point(i-1,j));
            }
            foreach(V[] cap in caps)
            {
                V a=cap[0],b=cap[1],d=b-a;
                V[] seam=nodes.Where(p=>Math.Abs(p.y-a.y)<1e-7 && Dot(p-a,p-b)<1e-7).OrderBy(p=>Dot(p-a,d)).ToArray();
                Plan.Check(seam.Length>=5,"Reduce step for cap.");
                Cap(cap,seam);
            }
        }
        static long Edge(int i,int j){return ((long)Math.Min(i,j)<<32)+(uint)Math.Max(i,j);}
        struct Triangle
        {
            public int a,b,c;
            public V center;
            public double radius;
            public Triangle(int i,int j,int k,List<V> xy)
            {
                a=i;b=j;c=k;
                V u=xy[j]-xy[i],v=xy[k]-xy[i];
                double d=2*Cross(u,v);
                V delta=(u.Normal*Dot(v,v)-v.Normal*Dot(u,u))*(1/d);
                center=xy[i]+delta;radius=Dot(delta,delta);
            }
            public int[] Ids(){return new[]{a,b,c};}
        }
        // Incremental empty-circle triangulation is internal only; pairs and
        // remaining triangles are split at shared edge midpoints into Q4s.
        static List<int[]> Faces(List<V> p,int boundary)
        {
            int n=p.Count;
            Plan.Check(n<6500,"Cap seed limit exceeded.");
            double span=(p.Max(a=>a.x)-p.Min(a=>a.x)+p.Max(a=>a.y)-p.Min(a=>a.y))*120;
            V o=p[0];p.Add(o+new V(-span,-span));p.Add(o+new V(span,-span));p.Add(o+new V(0,span));
            var tris=new List<Triangle>{new Triangle(n,n+1,n+2,p)};
            for(int i=0;i<n;i++)
            {
                var rim=new Dictionary<long,int[]>();
                for(int j=tris.Count-1;j>=0;j--)
                {
                    var t=tris[j];V d=p[i]-t.center;
                    if(Dot(d,d)>=t.radius-1e-12)continue;
                    tris[j]=tris[tris.Count-1];tris.RemoveAt(tris.Count-1);
                    var v=t.Ids();
                    for(int k=0;k<3;k++)
                    {
                        int a=v[k],b=v[(k+1)%3];long id=Edge(a,b);
                        if(!rim.Remove(id))rim.Add(id,new[]{a,b});
                    }
                }
                foreach(var e in rim.Values)
                    if(Cross(p[e[1]]-p[e[0]],p[i]-p[e[0]])>1e-12)tris.Add(new Triangle(e[0],e[1],i,p));
            }
            p.RemoveRange(n,3);
            int[][] faces=tris.Where(t=>t.a<n && t.b<n && t.c<n).Select(t=>t.Ids()).ToArray();
            Plan.Check(faces.Length==2*n-2-boundary,"Cap triangulation failed. Try another step.");
            var adj=new Dictionary<long,int[]>();
            var pairs=new List<Tuple<double,int,int,int[]>>();
            for(int i=0;i<faces.Length;i++)for(int j=0;j<3;j++)
            {
                var t=faces[i];int a=t[j],b=t[(j+1)%3],c=t[(j+2)%3];
                long key=Edge(a,b);int[] other;
                if(!adj.TryGetValue(key,out other)){adj.Add(key,new[]{i,c});continue;}
                var q=new[]{a,other[1],b,c};double score=0;
                for(int k=0;k<4;k++)
                {
                    V u=p[q[(k+1)%4]]-p[q[k]],v=p[q[(k+3)%4]]-p[q[k]];
                    if(Cross(u,v)<=0){score=10;break;}
                    score=Math.Max(score,Math.Abs(Dot(u,v))/(u.Len*v.Len)+.12*Math.Abs(Math.Log(u.Len/v.Len)));
                }
                if(score<.8)pairs.Add(Tuple.Create(score,i,other[0],q));
            }
            var used=new bool[faces.Length];var result=new List<int[]>();
            foreach(var pair in pairs.OrderBy(x=>x.Item1))
                if(!used[pair.Item2] && !used[pair.Item3])
                {
                    used[pair.Item2]=used[pair.Item3]=true;result.Add(pair.Item4);
                }
            result.AddRange(faces.Where((a,i)=>!used[i]));
            return result;
        }
        void Cap(V[] cap,V[] seam)
        {
            Plan.Check(seam.Length%2==1,"Incompatible seam parity.");
            double step=h*2;
            var seeds=new List<V>();var mid=new Dictionary<long,V>();
            for(int i=0;i<cap.Length;i++)
            {
                V a=cap[i],b=cap[(i+1)%cap.Length];
                int n=i==0?seam.Length/2:Math.Max(1,(int)Math.Round((b-a).Len/step));
                for(int j=0;j<n;j++)
                {
                    if(i==0)mid.Add(Edge(j,j+1),seam[2*j+1]);
                    seeds.Add(i==0?seam[2*j]:At(a,b,(double)j/n));
                }
            }
            int boundary=seeds.Count;
            int side=Enumerable.Range(1,cap.Length-1).OrderByDescending(i=>(cap[(i+1)%cap.Length]-cap[i]).Len).First();
            V origin=cap[side],axis=cap[(side+1)%cap.Length]-origin;
            double pitch=axis.Len/Math.Max(1,Math.Round(axis.Len/step));
            axis=axis*(1/axis.Len);
            int nx=(int)Math.Ceiling(cap.Max(v=>(v-origin).Len)/pitch)+1;
            Plan.Check(nx<160,"Change step for cap size.");
            for(int i=-nx;i<=nx;i++)for(int j=1;j<=nx;j++)
            {
                V p=origin+(axis*i+axis.Normal*(j+phase))*pitch;
                bool ok=true;
                for(int k=0;k<cap.Length;k++)
                {
                    V d=cap[(k+1)%cap.Length]-cap[k];
                    if(Cross(d,p-cap[k])<.74*step*d.Len){ok=false;break;}
                }
                if(ok)seeds.Add(p);
            }
            var faces=Faces(seeds,boundary);
            Func<int,int,V> midpoint=(a,b)=>{
                V v;return mid.TryGetValue(Edge(a,b),out v)?v:At(seeds[a],seeds[b],.5);
            };
            foreach(var f in faces)
            {
                V center=new V();int m=f.Length;
                foreach(int i in f)center+=seeds[i]*(1.0/m);
                for(int i=0;i<m;i++)Quad(seeds[f[i]],midpoint(f[i],f[(i+1)%m]),center,midpoint(f[i],f[(i+m-1)%m]));
            }
        }
        // Penalize deviation from orthogonality using cot(angle) and
        // (a²-b²)/J. Positive Jacobians are mandatory at all four corners.
        double Energy(V[] x,V[] grad,double[] weights,int[] affected)
        {
            double total=0;
            if(grad!=null)Array.Clear(grad,0,grad.Length);
            foreach(int k in affected)
            {
                int[] q=quads[k];double w=weights[k];
                for(int j=0;j<4;j++)
                {
                    int i=q[j],a=q[(j+1)%4],b=q[(j+3)%4];
                    V u=x[a]-x[i],v=x[b]-x[i];double det=Cross(u,v);
                    if(det<=1e-12)return double.PositiveInfinity;
                    double g=Dot(u,v)/det,r=(Dot(u,u)-Dot(v,v))/det;
                    double l=g*g+.055*r*r,ag=Math.Max(0,Math.Abs(g)-(w>1?.42:.53)),ar=Math.Max(0,Math.Abs(r)-1.45);
                    total+=w*(l+2*l*l+55*ag*ag+3*ar*ar);
                    if(grad==null)continue;
                    double du=w*(2*g*(1+4*l)+110*ag*Math.Sign(g))/det;
                    double dv=w*(.11*r*(1+4*l)+6*ar*Math.Sign(r))/det;
                    double dj=-du*g-dv*r;
                    V da=v*du+u*(2*dv)-v.Normal*dj,db=u*du-v*(2*dv)+u.Normal*dj;
                    grad[a]+=da;grad[b]+=db;grad[i]-=da+db;
                }
            }
            return total;
        }
        void Improve(V[] p,bool[] locked,double[] weights)
        {
            // Fully locked cells contribute only a constant to the line search.
            int[] affected=Enumerable.Range(0,quads.Count).Where(k=>quads[k].Any(i=>!locked[i])).ToArray();
            var grad=new V[p.Length];var prev=new V[p.Length];var trial=new V[p.Length];var dir=new V[p.Length];
            double step=h*h*.002,oldNorm=0;
            for(int n=0;n<115;n++)
            {
                double E=Energy(p,grad,weights,affected),norm=0,numer=0;
                Plan.Check(!double.IsInfinity(E),"Invalid initial cap. Adjust step.");
                for(int i=0;i<p.Length;i++)if(!locked[i])
                {
                    norm+=Dot(grad[i],grad[i]);numer+=Dot(grad[i],grad[i]-prev[i]);
                }
                if(norm<1e-12)return;
                double beta=oldNorm==0?0:Math.Min(.95,Math.Max(0,numer/oldNorm)),slope=0;
                for(int i=0;i<p.Length;i++)if(!locked[i])
                {
                    dir[i]=dir[i]*beta-grad[i];slope+=Dot(grad[i],dir[i]);
                }
                if(slope>=0)for(int i=0;i<p.Length;i++)if(!locked[i])dir[i]=grad[i]*(-1);
                step*=1.6;
                for(;;)
                {
                    for(int i=0;i<p.Length;i++)trial[i]=p[i]+dir[i]*step;
                    if(Energy(trial,null,weights,affected)<E)break;
                    step*=.5;if(step<h*h*1e-12)return;
                }
                Array.Copy(trial,p,p.Length);
                var swap=prev;prev=grad;grad=swap;oldNorm=norm;
            }
        }
        public void Build(Grid g)
        {
            if(HasFaces){Fit(g);return;}
            Grid best=null;
            long score=long.MaxValue;
            foreach(double shift in new[]{0.0,.38,-.38,.65})
            {
                var job=new Paving{outer=outer,hole=hole,h=g.Step,phase=shift};
                job.strips.AddRange(strips);
                var trial=new Grid(g.Input,g.Step,true,new Model());
                try{job.Core();job.Finish(trial);}
                catch(System.IO.InvalidDataException){if(best==null)throw;continue;}
                int severe=0,review=0,other=0;
                foreach(var c in trial.Cells)
                {
                    bool poor=c.MinAngle<59.99 || c.MaxAngle>120.01 || c.Ratio>2.5;
                    if(c.Border || c.Support)
                    {
                        if(poor)severe++;
                        if(c.Review)review++;
                    }
                    else if(poor)other++;
                }
                long rank=severe*100000000000L+review*200000L+other;
                if(rank<score){score=rank;best=trial;}
                if(severe==0 || job.caps.Count==0)break;
            }
            g.Area=best.Area;g.Rim=best.Rim;g.Us=best.Us;g.Vs=best.Vs;
            g.Result.Title=best.Result.Title;g.Result.Scheme=5;
            g.Result.Properties.Add(1,best.Result.Properties[1]);
            g.Result.Nodes.AddRange(best.Result.Nodes);g.Result.Elements.AddRange(best.Result.Elements);
            g.Cells.AddRange(best.Cells);
        }
        // Three incident quads share 360 degrees. Their least possible worst
        // angle is 120 degrees, reached at the Fermat point of the neighbours.
        void BalanceFans(V[] p,bool[] locked)
        {
            var incident=Enumerable.Range(0,p.Length).Select(i=>new List<int[]>()).ToArray();
            foreach(var q in quads)foreach(int i in q)incident[i].Add(q);
            for(int iter=0;iter<5;iter++)for(int i=0;i<p.Length;i++)
            {
                if(locked[i] || incident[i].Count!=3)continue;
                V[] v=incident[i].Select(q=>p[q[(Array.IndexOf(q,i)+1)%4]]).ToArray();
                double[] mass=new double[3];
                for(int k=0;k<3;k++)
                {
                    V u=v[(k+1)%3]-v[k],w=v[(k+2)%3]-v[k];
                    double d=Math.Abs(Cross(u,w))+Math.Sqrt(3)*Dot(u,w);
                    if(d>0)mass[k]=1/d;
                }
                if(mass.Min()<=0)continue;
                V old=p[i];p[i]=(v[0]*mass[0]+v[1]*mass[1]+v[2]*mass[2])*(1/mass.Sum());
                bool safe=true;
                foreach(var q in incident[i])for(int j=0;j<4;j++)
                {
                    V a=p[q[j]],u=p[q[(j+1)%4]]-a,b=p[q[(j+3)%4]]-a;
                    if(Cross(u,b)<=0 || Math.Abs(Dot(u,b))>.5000001*u.Len*b.Len || Math.Max(u.Len,b.Len)>2.38*Math.Min(u.Len,b.Len))safe=false;
                }
                if(!safe)p[i]=old;
            }
        }
        V[] finished;
        void Finish(Grid g,V[] repaired=null)
        {
            V[] p=repaired??nodes.ToArray();var count=new Dictionary<long,int>();
            var border=new bool[quads.Count];var locked=new bool[p.Length];var weights=new double[quads.Count];
            foreach(int[] q in quads)for(int i=0;i<4;i++)
            {
                long edge=Edge(q[i],q[(i+1)%4]);int n;count.TryGetValue(edge,out n);
                Plan.Check(n<2,"Non-manifold edge.");count[edge]=n+1;
            }
            for(int k=0;k<quads.Count;k++)
            {
                int[] q=quads[k];
                for(int i=0;i<4;i++)
                {
                    int a=q[i],b=q[(i+1)%4];if(count[Edge(a,b)]!=1)continue;
                    locked[a]=locked[b]=border[k]=true;
                    g.Rim+=(p[a]-p[b]).Len;
                }
                weights[k]=border[k]?5:q.Any(i=>Near(p[i]))?3:1;
            }
            double length=0;
            foreach(var ring in new[]{outer,hole})if(ring!=null)
                for(int i=0;i<ring.Length;i++)length+=(ring[i]-ring[(i+1)%ring.Length]).Len;
            Plan.Check(Math.Abs(length-g.Rim)<1e-6 && p.Length-count.Count+quads.Count==(hole==null?1:0),"Unmatched contour seam.");
            if(adjustable!=null)for(int i=0;i<p.Length;i++)locked[i]|=!adjustable.Contains(i);
            if(repaired==null && (caps.Count>0 || adjustable!=null)){Improve(p,locked,weights);BalanceFans(p,locked);}
            if(repaired==null && adjustable!=null)
            {
                Settle(p,locked);
                Polish(g.Input,p,locked,border);
            }
            if(repaired==null && adjustable!=null)finished=p;
            g.Us=new[]{p.Min(v=>v.x),p.Max(v=>v.x)};g.Vs=new[]{p.Min(v=>v.y),p.Max(v=>v.y)};
            g.Result.Title=g.Input.Original.Title;g.Result.Scheme=5;
            g.Result.Properties.Add(1,g.Input.Original.Properties[1]);
            foreach(V v in p)g.Result.Nodes.Add(g.Input.World(v.x,v.y));
            for(int k=0;k<quads.Count;k++)
            {
                int[] q=quads[k];var a=q.Select(i=>p[i]).ToArray();
                var cell=new Cell{Id=k+1,Corners=a.Select(v=>v.Pair()).ToArray(),Border=border[k],Support=a.Any(Near),
                    Area=Area(a),MinAngle=180,Scaled=1,Shape=new Box(a.Min(v=>v.x),a.Min(v=>v.y),a.Max(v=>v.x),a.Max(v=>v.y))};
                double min=double.MaxValue,max=0;
                for(int j=0;j<4;j++)
                {
                    V u=a[(j+1)%4]-a[j],v=a[(j+3)%4]-a[j];
                    double det=Cross(u,v);Plan.Check(det>1e-12,"Inverted contour cell.");
                    double ang=Math.Atan2(det,Dot(u,v))*180/Math.PI;
                    min=Math.Min(min,u.Len);max=Math.Max(max,u.Len);
                    cell.MinAngle=Math.Min(cell.MinAngle,ang);cell.MaxAngle=Math.Max(cell.MaxAngle,ang);
                    cell.Scaled=Math.Min(cell.Scaled,det/(u.Len*v.Len));
                }
                cell.BL=a[0].y;cell.BR=a[1].y;cell.TR=a[2].y;cell.TL=a[3].y;
                cell.Ratio=max/min;g.Cells.Add(cell);g.Area+=cell.Area;
                g.Result.Elements.Add(new Element{Type=44,Property=1,Nodes=new[]{q[0]+1,q[1]+1,q[3]+1,q[2]+1}});
            }
            Plan.Check(Math.Abs(g.Area-Area(outer)+(hole==null?0:Area(hole)))<1e-6,"Contour area mismatch.");
        }
    }
}
