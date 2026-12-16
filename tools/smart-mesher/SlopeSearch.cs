using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartMesher
{
    internal sealed partial class Perimeter
    {
        // A state holds the positions at one U station, starting one row
        // inside the boundary. All other nodes stay at their input positions.
        // Two consecutive states completely determine the strip between them.
        sealed class Profile
        {
            public readonly List<double[]> Points=new List<double[]>();
            public Profile Previous;
            public Value Total;
            public bool Reachable;
        }
        struct Value
        {
            public int Rim,Span;
            public double Gain;
            public bool Better(Value v)
            {
                if(Rim!=v.Rim)return Rim>v.Rim;
                if(Span!=v.Span)return Span>v.Span;
                return Gain>v.Gain+Eps;
            }
        }

        // Guide stations extend through the entire grid. On a mapped plan
        // a remote projection can be released inside a straight facet, but
        // every incident cell must pass Free. Never cross a kink in a rail.
        int Depth(int k,int line,int inward,HashSet<int> target)
        {
            var u=floor.Us;
            int d=1;
            for(;d<=32;d++)
            {
                int j=line+d*inward;
                if(!Free(k,j,true,target,true))break;
                double v=floor.Vs[j],y=floor.Input.Map(u[k],v);
                double l=(y-floor.Input.Map(u[k-1],v))/(u[k]-u[k-1]);
                double r=(floor.Input.Map(u[k+1],v)-y)/(u[k+1]-u[k]);
                if(Math.Abs(l-r)>Eps)break;
            }
            return d-1;
        }
        List<Profile> Options(int k,int line,int inward,HashSet<int> target,Proposal prior)
        {
            var options=new List<Profile>{new Profile()};
            var u=floor.Us;
            double v=floor.Vs[line],y=floor.Input.Map(u[k],v);
            double left=u[k]-u[k-1],right=u[k+1]-u[k];
            double slope=(y-floor.Input.Map(u[k-1],v))/left;
            if(prior!=null)
            {
                var old=new Profile();
                for(int d=1;d<=32;d++)
                {
                    int j=line+inward*d;
                    double[] pt;
                    if(j<=0 || j>=floor.Ny || !prior.Nodes.TryGetValue(ids[k,j],out pt))break;
                    old.Points.Add(pt);
                }
                if(old.Points.Count>0)options.Add(old);
            }
            if(Math.Abs(slope)<.08 || Math.Abs((floor.Input.Map(u[k+1],v)-y)/right-slope)>Eps)return options;
            int depth=Depth(k,line,inward,target);
            if(depth==0)return options;
            double cap=.30*Math.Min(left,right);
            double h=Math.Abs(floor.Input.Map(u[k],floor.Vs[line+inward])-y);
            double angle=Math.Atan(Math.Abs(slope));
            // Solve for the first lateral offset using the actual depth.
            // Profile choices include a conservative shift near a tight pitch
            // and larger shifts aimed closer to the boundary normal.
            foreach(double degrees in new[]{17,14.7,13,11,8,4})
            {
                double tilt=angle-degrees*Math.PI/180;
                if(tilt<=0)continue;
                double head=Math.Min(cap,h*Math.Tan(tilt)/(1+Math.Abs(slope)*Math.Tan(tilt)));
                foreach(double growth in new[]{.23,.65})
                {
                    var profile=new Profile();
                    double shift=head;
                    for(int d=1;d<=depth;d++)
                    {
                        int j=line+inward*d;
                        if(d>1)
                        {
                            int r=inward>0?j-1:j;
                            var a=floor.Map[k-1,r];var b=floor.Map[k,r];
                            double margin=14.9-Math.Max(Deviation(a),Deviation(b));
                            if(margin>0)shift-=.8*b.Left*Math.Tan(margin*Math.PI/180);
                            else if(d<=3)shift=Math.Min(cap,shift+growth*head);
                            if(shift<=Eps)break;
                        }
                        double x=Math.Round(u[k]-inward*Math.Sign(slope)*shift,8);
                        profile.Points.Add(new[]{x,floor.Input.Map(x,floor.Vs[j])});
                    }
                    if(!options.Any(p=>p.Points.Count==profile.Points.Count &&
                        p.Points.Select((pt,i)=>pt[0]==profile.Points[i][0]).All(same=>same)))options.Add(profile);
                }
            }
            return options;
        }

        bool Strip(int k,int line,int inward,Profile a,Profile b,Zone zone,Proposal prior,out Value score)
        {
            score=a.Total;
            int depth=Math.Max(a.Points.Count,b.Points.Count);
            if(depth==0)return true;
            int left=inward>0?0:3,right=inward>0?1:2;
            for(int d=0;d<=depth;d++)
            {
                int j=line+inward*d;
                var c=floor.Map[k,inward>0?j:j-1];
                if(c==null || c.Corners!=null || c.Support)return false;
                var pts=c.Points();
                if(d>0 && d<=a.Points.Count)pts[left]=a.Points[d-1];
                if(d>0 && d<=b.Points.Count)pts[right]=b.Points[d-1];
                if(d<a.Points.Count)pts[3-left]=a.Points[d];
                if(d<b.Points.Count)pts[3-right]=b.Points[d];
                var test=new Cell{Border=c.Border};
                if(!Allowed(c,test,pts,zone,true))return false;
                if(!c.Border && test.Ratio>Math.Max(1.85,c.Ratio)+Eps)return false;
                Cell old;
                if(test.Review && prior!=null && prior.Cells.TryGetValue(c.Id,out old) && !old.Review)return false;
                if(c.Review && !test.Review)
                {
                    if(c.Border)score.Rim++;else score.Span++;
                }
                if(c.Border)score.Gain+=Score(c)-Score(test);
            }
            return true;
        }

        Proposal SearchSlope(EdgeRun run,int start,int line,int inward,HashSet<int> target,Proposal prior)
        {
            // Dynamic programming keeps the best compatible prefix for each
            // end profile. Both ends of the run are fixed. The last trial is
            // validated again as one proposal before touching the model.
            var states=new List<Profile>{new Profile{Reachable=true}};
            int stop=start+run.Cells.Count;
            for(int k=start+1;k<=stop;k++)
            {
                var next=k==stop?new List<Profile>{new Profile()}:Options(k,line,inward,target,prior);
                foreach(var right in next)
                    foreach(var left in states)
                    {
                        Value score;
                        if(!left.Reachable || !Strip(k-1,line,inward,left,right,run.Quality,prior,out score))continue;
                        if(right.Reachable && !score.Better(right.Total))continue;
                        right.Reachable=true;right.Total=score;right.Previous=left;
                    }
                states=next;
            }
            var end=states[0];
            if(!end.Reachable || end.Total.Gain<=.01 || (prior!=null &&
                (end.Total.Rim<prior.Resolved || end.Total.Gain<prior.Gain-Eps)))return prior;
            var candidate=new Proposal();
            var adjacent=new Dictionary<int,Cell>();
            var current=end.Previous;
            for(int k=stop-1;k>start;k--,current=current.Previous)
                for(int d=0;d<current.Points.Count;d++)
                {
                    int j=line+inward*(d+1);
                    candidate.Nodes.Add(ids[k,j],current.Points[d]);
                    Adjacent(k,j,adjacent);
                }
            var result=Evaluate(candidate,adjacent,run,true);
            if(result==null)return prior;
            // A shorter or empty profile can omit a strip the previous pass
            // cleared. Never reopen one of those cells to win elsewhere.
            if(prior!=null)
                foreach(var c in prior.Cells.Values)
                {
                    if(c.Review || !floor.Cells[c.Id-floor.Cells[0].Id].Review)continue;
                    Cell value;
                    if(!result.Cells.TryGetValue(c.Id,out value) || value.Review)return prior;
                }
            return result;
        }
    }
}
