using System;
using System.Collections.Generic;
using System.Linq;
using ScadLira;

namespace SmartMesher
{
    // Concentrate generated nodes around a column without extending new lines
    // to the perimeter. Each trial is evaluated in local coordinates first.
    internal static class Local
    {
        public static bool Candidate(Box b){return b.Area>0 || (b.L==b.R && b.B==b.T);}
        static double Weight(int k,int a,int b)
        {
            int distance=Math.Max(0,Math.Max(a-k,k-b));
            return distance<=1?1:distance==2?.5:0;
        }
        static double Offset(double[] axis,int k,int a,int b)
        {
            if(k<a)return (axis[a]-axis[a-1])*Weight(k,a,b);
            if(k>b)return (axis[b]-axis[b+1])*Weight(k,a,b);
            return 0;
        }

        public static void Apply(Grid g,int[,] ids,bool gradeTips)
        {
            var fixedLines=g.Input.Guides.Where(b=>!Candidate(b)).ToArray();
            var visited=new HashSet<int>();
            var targets=g.Input.Guides.Where(Candidate).GroupBy(b=>new{b.L,b.R,b.B,b.T}).Select(gr=>gr.First());
            foreach(var box in targets)
            {
                string reason=Try(g,ids,box,fixedLines,visited);
                string center=Numbers.F((box.L+box.R)*.5)+","+Numbers.F((box.B+box.T)*.5);
                g.Patches.Add(Numbers.F(g.Input.Z)+","+center+","+reason+","+(box.Area>0?"footprint":"point")+",,,");
            }
            if(gradeTips)WallTips(g,ids,fixedLines);
            double area=g.Cells.Sum(c=>c.Area);
            Plan.Check(Numbers.Near(area,g.Area),"Local grading changed the slab area.");
            g.Area=area;
        }
        static string Try(Grid g,int[,] ids,Box box,Box[] walls,HashSet<int> visited)
        {
            int l=Array.BinarySearch(g.Us,box.L),r=Array.BinarySearch(g.Us,box.R);
            int b=Array.BinarySearch(g.Vs,box.B),t=Array.BinarySearch(g.Vs,box.T);
            if(l<3 || b<3 || r+3>g.Nx || t+3>g.Ny)return "boundary,0";
            if((long)(r-l+6)*(t-b+6)>4096)return "extent,0";
            var region=new Box(g.Us[l-3],g.Vs[b-3],g.Us[r+3],g.Vs[t+3]);
            if(walls.Any(w=>w.Intersects(region)))return "wall_or_beam,0";
            for(int i=l-3;i<r+3;i++)
                for(int j=b-3;j<t+3;j++)
                {
                    var c=g.Map[i,j];
                    if(c==null || c.Border)return "boundary,0";
                    if(visited.Contains(c.Id))return "overlapping_patch,0";
                    if(c.Support && !box.Intersects(c.Shape))return "other_support,0";
                    if(c.BL!=c.Shape.B || c.BR!=c.Shape.B || c.TL!=c.Shape.T || c.TR!=c.Shape.T)return "mapped_band,0";
                }

            // Keep every original plate edge in place, including the edges
            // that cross the patch without an original node inside it.
            for(int i=l-2;i<=r+2;i++)
                if((i<l || i>r) && g.Input.U.Contains(g.Us[i]))return "locked_axis,0";
            for(int j=b-2;j<=t+2;j++)
                if((j<b || j>t) && g.Input.V.Contains(g.Vs[j]))return "locked_axis,0";

            foreach(double amount in new[]{.38,.32,.26,.20,.14,.08})
            {
                var moves=new Dictionary<int,double[]>();
                for(int i=l-3;i<=r+3;i++)
                    for(int j=b-3;j<=t+3;j++)
                    {
                        double u=g.Us[i],v=g.Vs[j];
                        double dx=amount*Offset(g.Us,i,l,r)*Weight(j,b,t);
                        double dy=amount*Offset(g.Vs,j,b,t)*Weight(i,l,r);
                        int digits=g.Input.Recipe==null?5:8;
                        moves.Add(ids[i,j],new[]{dx==0?u:Math.Round(u+dx,digits),dy==0?v:Math.Round(v+dy,digits)});
                        if((dx!=0 || dy!=0) && ids[i,j]<=g.Input.Original.Nodes.Count)return "source_node,0";
                    }
                var trials=new List<Cell>();
                bool ok=true;
                for(int i=l-3;i<r+3 && ok;i++)
                    for(int j=b-3;j<t+3;j++)
                    {
                        var old=g.Map[i,j];
                        var trial=new Cell{Id=old.Id,Shape=old.Shape,Support=old.Support};
                        var n=g.Result.Elements[old.Id-1].Nodes;
                        if(!Measure(trial,new[]{moves[n[0]],moves[n[1]],moves[n[3]],moves[n[2]]},g.Step) ||
                            trial.Review || (old.Support && trial.MinAngle<89.99999))
                        {ok=false;break;}
                        trials.Add(trial);
                    }
                if(!ok)continue;
                int index=0,baseId=g.Cells[0].Id;
                for(int i=l-3;i<r+3;i++)
                    for(int j=b-3;j<t+3;j++)
                    {
                        var c=trials[index++];
                        visited.Add(c.Id);
                        g.Map[i,j]=g.Cells[c.Id-baseId]=c;
                    }
                foreach(var pair in moves)
                {
                    if(pair.Key<=g.Input.Original.Nodes.Count)continue;
                    var xy=pair.Value;
                    g.Result.Nodes[pair.Key-1]=g.Input.World(xy[0],xy[1]);
                }
                g.Applied++;
                return "applied,"+Numbers.F(amount);
            }
            return "quality_limit,0";
        }

        // Slide only the three generated nodes on the first transverse line
        // beyond a free tip. The wall edge and every node on it stay fixed.
        static void WallTips(Grid g,int[,] ids,Box[] lines)
        {
            var beams=new HashSet<Box>(g.BeamsAtLevel.Select(m=>m.Trace));
            var walls=lines.Where(w=>!beams.Contains(w)).GroupBy(w=>new{w.L,w.B,w.R,w.T})
                .Select(group=>group.First()).OrderBy(w=>w.L).ThenBy(w=>w.B).ThenBy(w=>w.R).ThenBy(w=>w.T);
            foreach(var wall in walls)
            {
                bool alongU=wall.L!=wall.R;
                foreach(int dir in new[]{-1,1})
                {
                    double u=dir<0?wall.L:wall.R,v=dir<0?wall.B:wall.T;
                    // Collinear seams, intersections, beams and other supports are locked.
                    if(g.Input.Guides.Any(w=>w.Contains(u,v) && (beams.Contains(w) ||
                        w.L!=wall.L || w.B!=wall.B || w.R!=wall.R || w.T!=wall.T)))continue;
                    int i=Array.BinarySearch(g.Us,u),j=Array.BinarySearch(g.Vs,v);
                    string result=Tip(g,ids,i,j,alongU,dir);
                    g.Patches.Add(Numbers.F(g.Input.Z)+","+Numbers.F(u)+","+Numbers.F(v)+","+result);
                }
            }
        }
        static string Tip(Grid g,int[,] ids,int i,int j,bool alongU,int dir)
        {
            const string skipped=",0,wall_tip,,,";
            int di=alongU?dir:0,dj=alongU?0:dir;
            int x=i+di,y=j+dj;
            int rx=alongU?1:2,ry=alongU?2:1;
            // Include the surrounding layer in the clearance check so a reentrant
            // corner touching a single vertex is protected just like a rim edge.
            if(x-rx<1 || x+rx>=g.Nx || y-ry<1 || y+ry>=g.Ny)return "boundary"+skipped;
            var cells=new List<Cell>();
            for(int a=x-rx-1;a<=x+rx;a++)
                for(int b=y-ry-1;b<=y+ry;b++)
                {
                    var c=g.Map[a,b];
                    if(c==null)return "boundary"+skipped;
                    if(a<x-rx || a>=x+rx || b<y-ry || b>=y+ry)continue;
                    if(c.Corners!=null)return "overlapping_patch"+skipped;
                    if(c.BL!=c.Shape.B || c.BR!=c.Shape.B || c.TL!=c.Shape.T || c.TR!=c.Shape.T)return "mapped_band"+skipped;
                    bool front=c.Shape.Contains(g.Us[i],g.Vs[j]);
                    if(c.Support!=front)return "other_support"+skipped;
                    cells.Add(c);
                }
            if(alongU?g.Input.U.Contains(g.Us[x]):g.Input.V.Contains(g.Vs[y]))return "locked_axis"+skipped;
            var axis=alongU?g.Us:g.Vs;
            var transverse=alongU?g.Vs:g.Us;
            int k=alongU?x:y,m=alongU?y:x;
            double width=Math.Abs(axis[k]-axis[k-dir]),next=Math.Abs(axis[k+dir]-axis[k]);
            // The geometric mean minimizes the worse of the two rectangular ratios.
            double goal=Math.Sqrt((transverse[m]-transverse[m-1])*(transverse[m+1]-transverse[m]));
            double before=cells.Where(c=>c.Support).Max(c=>c.Ratio);
            string unchanged=",0,wall_tip,0,"+Numbers.F(before)+","+Numbers.F(before);
            if(Math.Abs(width-goal)<1e-7)return "balanced"+unchanged;
            double cap=.25*Math.Min(width,next);
            double delta=Math.Max(-cap,Math.Min(goal-width,cap));
            foreach(double scale in new[]{1,.75,.50,.25,.125})
            {
                double position=Math.Round(axis[k]+dir*scale*delta,g.Input.Recipe==null?5:8);
                double shift=(position-axis[k])*dir;
                if(Math.Abs(shift)<1e-9)continue;
                var moves=new Dictionary<int,double[]>();
                for(int n=-1;n<=1;n++)
                {
                    int a=x+(alongU?0:n),b=y+(alongU?n:0);
                    int id=ids[a,b];
                    if(id<=g.Input.Original.Nodes.Count)return "source_node"+skipped;
                    moves.Add(id,alongU?new[]{position,g.Vs[b]}:new[]{g.Us[a],position});
                }
                var trials=new List<Cell>();
                foreach(var c in cells)
                {
                    var points=c.Points();
                    var nodes=g.Result.Elements[c.Id-1].Nodes;
                    int[] order={0,1,3,2};
                    for(int n=0;n<4;n++)
                    {
                        double[] pt;
                        if(moves.TryGetValue(nodes[order[n]],out pt))points[n]=pt;
                    }
                    var trial=new Cell{Shape=c.Shape,Id=c.Id,Support=c.Support};
                    if(!Measure(trial,points,g.Step) || trial.Review ||
                        (trial.Support && (trial.MinAngle<89.99999 || trial.Ratio>c.Ratio+1e-8)))break;
                    trials.Add(trial);
                }
                if(trials.Count!=cells.Count)continue;
                double after=trials.Where(c=>c.Support).Max(c=>c.Ratio);
                if(after>=before-1e-6)continue;
                int index=0;
                for(int a=x-rx;a<x+rx;a++)
                    for(int b=y-ry;b<y+ry;b++)
                    {
                        var trial=trials[index++];
                        g.Map[a,b]=g.Cells[trial.Id-g.Cells[0].Id]=trial;
                    }
                foreach(var move in moves)g.Result.Nodes[move.Key-1]=g.Input.World(move.Value[0],move.Value[1]);
                g.Applied++;
                return "applied,"+Numbers.F(Math.Abs(shift)/width)+",wall_tip,"+Numbers.F(shift)+","+Numbers.F(before)+","+Numbers.F(after);
            }
            return "quality_limit"+unchanged;
        }

        // Four signed corner determinants, no assumption of parallel sides.
        internal static bool Measure(Cell c,double[][] p,double step,double upper=105)
        {
            double shortest=double.MaxValue,longest=0;
            c.MinAngle=180;c.MaxAngle=0;c.Scaled=1;
            for(int i=0;i<4;i++)
            {
                var a=p[i];var b=p[(i+1)%4];var d=p[(i+3)%4];
                double x=b[0]-a[0],y=b[1]-a[1],u=d[0]-a[0],v=d[1]-a[1];
                double cross=x*v-y*u;
                if(cross<=0)return false;
                double length=Math.Sqrt(x*x+y*y),other=Math.Sqrt(u*u+v*v);
                shortest=Math.Min(shortest,length);longest=Math.Max(longest,length);
                c.Area+=cross*.25;
                c.Scaled=Math.Min(c.Scaled,cross/(length*other));
                double angle=Math.Atan2(cross,x*u+y*v)*180/Math.PI;
                c.MinAngle=Math.Min(angle,c.MinAngle);c.MaxAngle=Math.Max(angle,c.MaxAngle);
            }
            c.Corners=p;c.Ratio=longest/shortest;
            c.BL=p[0][1];c.BR=p[1][1];c.TR=p[2][1];c.TL=p[3][1];
            return longest<=step+.000011 && c.MaxAngle<=upper+.000001;
        }
    }
}
