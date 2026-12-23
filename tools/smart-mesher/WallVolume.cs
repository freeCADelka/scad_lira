using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using ScadLira;

namespace SmartMesher
{
    internal sealed partial class Paving
    {
        // Geometry only. Extrude the shared contact grid in the global +Z
        // direction. A single layer schedule keeps adjacent wall ends stitched.
        public static void WallVolume(string[] args)
        {
            Plan.Check(args.Length==5,"wall-volume LEVEL HEIGHT_M MAX_STEP_M NEW_FOLDER");
            double h=Numbers.D(args[2]),step=Numbers.D(args[3]);
            Plan.Check(h>1e-5 && h<1000 && step>1e-5 && step<=h && h/step<=500,"Invalid extrusion height or layer spacing.");
            int count=(int)Math.Ceiling(h/step);
            string path=Path.Combine(args[1],"interface.csv"),file=Path.Combine(args[1],"loaded.lira.txt");
            var study=File.ReadAllLines(Path.Combine(args[1],"study.txt"));
            Plan.Check(study.Length==11 && study[7].StartsWith("wall:") && study[9]==SolvedMesh.Digest(file),"Wrong wall input.");
            var deck=Deck.Read(file);
            var plan=Plan.Load(Path.Combine(args[1],"source.mesh"),"plan");
            var faces=new HashSet<string>(deck.Plates.Where(q=>q[0]==Numbers.I(study[1])).Select(q=>string.Join(",",q.Skip(1).Select(i=>i+1).OrderBy(i=>i))));
            var nodes=new SortedSet<int>();
            var blocks=new List<int[]>();var used=new HashSet<string>();
            var rows=File.ReadLines(path).Skip(1).Select(s=>s.Split(',')).GroupBy(r=>Numbers.I(r[0])).ToArray();
            Plan.Check(rows.Select(g=>g.Key).OrderBy(i=>i).SequenceEqual(Bearings(study[3],plan.Paved.strips.Count).OrderBy(i=>i)),"Missing interface.");
            foreach(var wall in rows)
            {
                var m=new Dictionary<Tuple<int,int>,int>();
                foreach(var row in wall)
                {
                    int i=Numbers.I(row[1]),j=Numbers.I(row[2]),id=Numbers.I(row[3]);
                    Plan.Check(i>=0 && j>=0 && id>=1 && id<=deck.Points.Count && !m.ContainsKey(Tuple.Create(i,j)),"Invalid interface index.");
                    double[] pt=plan.World(Numbers.D(row[4]),Numbers.D(row[5]));
                    Plan.Check(pt.Zip(deck.Points[id-1],(x,y)=>Math.Abs(x-y)).Max()<1e-7,"Wall foot moved.");
                    nodes.Add(id);m.Add(Tuple.Create(i,j),id);
                }
                int nr=m.Keys.Max(k=>k.Item1),nc=m.Keys.Max(k=>k.Item2);
                Plan.Check(nr>=1 && nc>=1 && (nr+1L)*(nc+1L)==m.Count,"Incomplete interface grid.");
                for(int i=0;i<nr;i++)for(int j=0;j<nc;j++)
                {
                    int[] ids={m[Tuple.Create(i,j)],m[Tuple.Create(i+1,j)],m[Tuple.Create(i+1,j+1)],m[Tuple.Create(i,j+1)]};
                    string key=string.Join(",",ids.OrderBy(k=>k));
                    V[] p=ids.Select(k=>new V(deck.Points[k-1][0],deck.Points[k-1][1])).ToArray();
                    Plan.Check(faces.Contains(key) && used.Add(key) && Area(p)>1e-10,"Interface does not match a unique slab face.");
                    blocks.Add(new[]{wall.Key}.Concat(ids).ToArray());
                }
            }
            Plan.Check((long)count*nodes.Count<=2000000,"Too many wall nodes.");
            string output=Path.GetFullPath(args[4]);
            Plan.Check(!File.Exists(output) && !Directory.Exists(output) && Directory.Exists(Path.GetDirectoryName(output)),"Choose a new wall folder.");
            var offsets=nodes.Select((id,i)=>new{id,i}).ToDictionary(p=>p.id,p=>p.i);
            Func<int,int,int> node=(n,k)=>k==0?n:deck.Points.Count+1+offsets[n]+(k-1)*nodes.Count;
            string temp=output+"-"+Guid.NewGuid().ToString("N")+".tmp";
            Directory.CreateDirectory(temp);
            try
            {
                using(var sw=new StreamWriter(Path.Combine(temp,"wall-nodes.csv")))
                {
                    sw.WriteLine("node,base_node,layer,x_m,y_m,z_m");
                    for(int k=0;k<=count;k++)foreach(int n in nodes)
                    {
                        var p=deck.Points[n-1];
                        sw.WriteLine(node(n,k)+","+n+","+k+","+Numbers.F(p[0])+","+Numbers.F(p[1])+","+Numbers.F(p[2]+h*k/count));
                    }
                }
                using(var sw=new StreamWriter(Path.Combine(temp,"wall-hex.csv")))
                {
                    sw.WriteLine("bearing,layer,b1,b2,b3,b4,t1,t2,t3,t4");
                    for(int k=0;k<count;k++)foreach(var b in blocks)
                        sw.WriteLine(b[0]+","+k+","+string.Join(",",b.Skip(1).Select(n=>node(n,k)).Concat(b.Skip(1).Select(n=>node(n,k+1)))));
                }
                File.WriteAllText(Path.Combine(temp,"README.txt"),"Geometry only. Bottom and top faces use cyclic order. Layer zero reuses deck node IDs. Do not combine added wall stiffness and equivalent contact loads without a new structural model.");
                Directory.Move(temp,output);
            }
            finally{if(Directory.Exists(temp))Directory.Delete(temp,true);}
        }
    }
}
