using System;
using System.Collections.Generic;
using System.Linq;
using ScadLira;

namespace SmartMesher
{
    // Statistics refer to actual generated elements. Overlapping zones are intentional.
    internal sealed class Zone
    {
        public readonly string Name;
        public int Count,Flags,RatioId,AngleId;
        public double Ratio,Angle,RatioZ,AngleZ;
        public Zone(string name){Name=name;}
        public void Add(int id,double z,double ratio,double angle,double angleLimit,double ratioLimit)
        {
            Count++;
            if(ratio>ratioLimit+1e-8 || angle>angleLimit+1e-7)Flags++;
            if(Count==1 || ratio>Ratio){Ratio=ratio;RatioId=id;RatioZ=z;}
            if(Count==1 || angle>Angle){Angle=angle;AngleId=id;AngleZ=z;}
        }
        public string Csv()
        {
            return Name+","+Count+","+Flags+","+(Count==0?",,,,,":
                Numbers.F(Ratio)+","+RatioId+","+Numbers.F(RatioZ)+","+Numbers.F(Angle)+","+AngleId+","+Numbers.F(AngleZ));
        }
    }

    internal sealed class Priority
    {
        public readonly Zone Rim=new Zone("perimeter"),Ends=new Zone("wall_ends_and_junctions"),
            Columns=new Zone("columns"),Contact=new Zone("all_supports"),Faces=new Zone("wall_rows"),
            Ring=new Zone("next_ring"),Span=new Zone("span");
        public readonly double Step;
        public readonly int Elements;
        public IEnumerable<Zone> Zones {get{return new[]{Rim,Ends,Columns,Contact,Faces,Ring,Span};}}
        public bool Clear {get{return Rim.Flags+Ends.Flags+Columns.Flags+Contact.Flags+Faces.Flags==0;}}
        public Priority(Grid g,Action<Grid,int[,]> collect=null)
        {
            Step=g.Step;Elements=g.Result.Elements.Count;
            foreach(var f in g.Floors)Inspect(f,g.Members.Contacts,collect);
            foreach(var wall in g.Members.Contacts.Where(c=>c.IsWall))
            {
                // In each wall strip children are numbered along the trace, then through the height.
                for(int u=0;u<wall.Along;u++)
                {
                    int first=wall.First+u*wall.Height;
                    if(wall.BaseAttached)WallCell(g,first,wall.BaseZ);
                    if(wall.FarAttached && (!wall.BaseAttached || wall.Height>1))
                        WallCell(g,first+wall.Height-1,wall.Z);
                }
            }
        }
        void WallCell(Grid g,int id,double z)
        {
            var n=g.Result.Elements[id-1].Nodes;
            var a=g.Result.Nodes[n[0]-1];var b=g.Result.Nodes[n[3]-1];
            double width=Math.Max(Math.Abs(a[0]-b[0]),Math.Abs(a[1]-b[1])),height=Math.Abs(a[2]-b[2]);
            Plan.Check(width>0 && height>0,"Invalid wall row.");
            Faces.Add(id,z,Math.Max(width/height,height/width),0,0,1.6);
        }

        // Encode incident directions on each side of the slab separately. Straight
        // panel seams (left + right or up + down) are neither ends nor junctions.
        static void Trace(Grid f,Box b,int[,] mask,int shift)
        {
            int l=Array.BinarySearch(f.Us,b.L),r=Array.BinarySearch(f.Us,b.R);
            int s=Array.BinarySearch(f.Vs,b.B),t=Array.BinarySearch(f.Vs,b.T);
            Plan.Check(l>=0 && r>=l && s>=0 && t>=s,"Missing support station.");
            for(int i=l;i<r;i++){mask[i,s]|=1<<shift;mask[i+1,s]|=2<<shift;}
            for(int j=s;j<t;j++){mask[l,j]|=4<<shift;mask[l,j+1]|=8<<shift;}
        }
        internal static bool End(int bits){return bits!=0 && bits!=3 && bits!=12;}
        static void MarkColumn(Grid f,Box b,bool[,] mark)
        {
            int l=Array.BinarySearch(f.Us,b.L),r=Array.BinarySearch(f.Us,b.R);
            int s=Array.BinarySearch(f.Vs,b.B),t=Array.BinarySearch(f.Vs,b.T);
            Plan.Check(l>=0 && r>=l && s>=0 && t>=s,"Missing support station.");
            for(int i=Math.Max(0,l-1);i<=Math.Min(f.Nx-1,r);i++)
                for(int j=Math.Max(0,s-1);j<=Math.Min(f.Ny-1,t);j++)mark[i,j]=true;
        }
        internal static int[,] WallMask(Grid f,List<Structure.Contact> members,bool[,] col)
        {
            double z=f.Input.Z;
            var mask=new int[f.Nx+1,f.Ny+1];
            if(f.Input.Recipe!=null)
            {
                foreach(var guide in f.Input.Guides)
                    if(guide.Area>0)MarkColumn(f,guide,col);
                    else Trace(f,guide,mask,0);
            }
            else foreach(var c in members)
            {
                bool atBase=c.BaseAttached && c.BaseZ==z;
                if(!atBase && !(c.FarAttached && c.Z==z))continue;
                if(c.Column)MarkColumn(f,c.Trace,col);
                if(c.IsWall)Trace(f,c.Trace,mask,(atBase?c.Z:c.BaseZ)>z?0:4);
            }
            return mask;
        }
        void Inspect(Grid f,List<Structure.Contact> members,Action<Grid,int[,]> collect)
        {
            double z=f.Input.Z;
            if(f.Input.Paved!=null || f.CornerBlocks)
            {
                foreach(var q in f.Cells)
                {
                    double skew=Math.Max(90-q.MinAngle,q.MaxAngle-90);
                    if(q.Border)Rim.Add(q.Id,z,q.Ratio,skew,15,1.6);
                    if(q.Support)Contact.Add(q.Id,z,q.Ratio,skew,15,1.6);
                    if(!q.Support && !q.Border)Span.Add(q.Id,z,q.Ratio,skew,15,2);
                }
                return;
            }
            var col=new bool[f.Nx,f.Ny];
            var mask=WallMask(f,members,col);
            var end=new bool[f.Nx,f.Ny];
            var rim=new bool[f.Nx,f.Ny];
            var ring=new bool[f.Nx,f.Ny];
            // One or three occupied quadrants identify boundary corners. Two adjacent
            // quadrants identify a straight edge, including the edges of openings.
            for(int i=0;i<=f.Nx;i++)for(int j=0;j<=f.Ny;j++)
            {
                int bits=mask[i,j];
                bool joint=End(bits&15) || End(bits>>4);
                int l=Math.Max(i-1,0),r=Math.Min(i,f.Nx-1),s=Math.Max(j-1,0),t=Math.Min(j,f.Ny-1);
                int filled=0;
                for(int u=l;u<=r;u++)for(int v=s;v<=t;v++)if(f.Map[u,v]!=null)filled++;
                if(filled==0 || (filled==4 && !joint))continue;
                for(int u=l;u<=r;u++)for(int v=s;v<=t;v++)
                {
                    if(filled<4)rim[u,v]=true;
                    if(joint)end[u,v]=true;
                }
            }
            if(collect!=null)collect(f,mask);
            for(int i=0;i<f.Nx;i++)for(int j=0;j<f.Ny;j++)
                if(f.Map[i,j]!=null && (end[i,j] || col[i,j]))
                    for(int u=Math.Max(0,i-1);u<=Math.Min(f.Nx-1,i+1);u++)
                        for(int v=Math.Max(0,j-1);v<=Math.Min(f.Ny-1,j+1);v++)ring[u,v]=true;
            for(int i=0;i<f.Nx;i++)for(int j=0;j<f.Ny;j++)
            {
                var cell=f.Map[i,j];if(cell==null)continue;
                double ratio=cell.Ratio,angle=Math.Max(90-cell.MinAngle,cell.MaxAngle-90);
                int id=cell.Id;
                if(rim[i,j])Rim.Add(id,z,ratio,angle,15,1.6);
                if(end[i,j])Ends.Add(id,z,ratio,angle,.00001,1.6);
                if(col[i,j])Columns.Add(id,z,ratio,angle,.00001,1.6);
                if(cell.Support)Contact.Add(id,z,ratio,angle,.00001,1.6);
                if(ring[i,j] && !end[i,j] && !col[i,j])Ring.Add(id,z,ratio,angle,15,2);
                if(!rim[i,j] && !cell.Support && !col[i,j] && !end[i,j])Span.Add(id,z,ratio,angle,15,2);
            }
        }
        // A band is measured from the best remaining value, never from the
        // previous candidate. This avoids order-dependent chains of near ties.
        internal static int Best(IList<Priority> items,List<int> pool,List<string> reasons)
        {
            if(pool.Count==0)return -1;
            var data=items.Select(m=>m.Order()).ToArray();
            double[] bands={.1,.01,.01,.01,.01,.1,.01,0,0};
            string[] names={"rim_angle","rim_ratio","end_or_column_ratio","support_ratio","wall_row_ratio",
                "ring_angle","ring_ratio","span_flag_fraction","element_count"};
            for(int k=0;k<bands.Length && pool.Count>1;k++)
            {
                double best=pool.Min(i=>data[i][k]);
                double ceiling=best+bands[k]+(bands[k]==0?0:1e-8);
                foreach(int i in pool)if(data[i][k]>ceiling)reasons[i]="higher_"+names[k];
                pool.RemoveAll(i=>data[i][k]>ceiling);
            }
            return pool[0];
        }
        double[] Order()
        {
            return new[]{Rim.Angle,Rim.Ratio,Math.Max(Ends.Ratio,Columns.Ratio),
                Contact.Ratio,Faces.Ratio,Ring.Angle,Ring.Ratio,Span.Flags/(double)Math.Max(1,Span.Count),Elements};
        }
    }
}
