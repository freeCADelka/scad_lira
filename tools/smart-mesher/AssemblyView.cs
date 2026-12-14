using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using ScadLira;

namespace SmartMesher
{
    internal static class AssemblyView
    {
        public static void Draw(Graphics ctx,Grid g,Rectangle bounds)
        {
            var model=g.Result;
            double[] us=model.Nodes.Select(n=>n[0]-.67*n[1]).ToArray();
            double[] vs=model.Nodes.Select(n=>n[2]+.32*n[0]+.47*n[1]).ToArray();
            double u0=us.Min(),v0=vs.Min(),width=us.Max()-u0,height=vs.Max()-v0;
            double scale=Math.Min(bounds.Width/width,bounds.Height/height);
            double x=bounds.X+(bounds.Width-width*scale)/2,y=bounds.Y+(bounds.Height+height*scale)/2;
            var pts=us.Select((u,i)=>new PointF((float)(x+(u-u0)*scale),(float)(y-(vs[i]-v0)*scale))).ToArray();
            var old=ctx.SmoothingMode;
            ctx.SmoothingMode=model.Elements.Count<15000?SmoothingMode.AntiAlias:SmoothingMode.None;
            using(var line=new Pen(Color.FromArgb(110,Output.Ink),1))
            using(var edge=new Pen(Output.Teal,3))
            using(var beam=new Pen(Color.FromArgb(154,75,25),4))
            using(var column=new Pen(Output.Ink,6))
            using(var shell=new SolidBrush(Color.FromArgb(137,Output.Edge)))
            using(var wall=new SolidBrush(Color.FromArgb(155,Output.Supported)))
            using(var outline=new SolidBrush(Output.Ink))
            {
                foreach(var c in g.Members.Contacts.Where(k=>k.IsWall))
                    for(int i=c.First-1;i<c.Last;i++)
                    {
                        var e=model.Elements[i];var n=e.Nodes;
                        var poly=new[]{pts[n[0]-1],pts[n[1]-1],pts[n[3]-1],pts[n[2]-1]};
                        ctx.FillPolygon(wall,poly);
                        ctx.DrawPolygon(line,poly);
                    }
                foreach(var c in g.AllCells)
                {
                    var n=model.Elements[c.Id-1].Nodes;
                    var poly=new[]{pts[n[0]-1],pts[n[1]-1],pts[n[3]-1],pts[n[2]-1]};
                    shell.Color=Color.FromArgb(c.Support||c.Border?164:96,c.Support?Output.Supported:Output.Edge);
                    ctx.FillPolygon(shell,poly);
                    ctx.DrawPolygon(line,poly);
                }
                foreach(var c in g.Members.Contacts)
                {
                    var a=pts[c.Start-1];
                    if(c.Beam)ctx.DrawLine(beam,a,pts[c.End-1]);
                    else if(c.IsWall)
                    {
                        if(c.BaseAttached)ctx.DrawLine(edge,a,pts[c.End-1]);
                        if(c.FarAttached)
                        {
                            var trace=g.Input.Original.Elements[c.Parent-1].Nodes.Where(id=>model.Nodes[id-1][2]==c.Z).ToArray();
                            ctx.DrawLine(edge,pts[trace[0]-1],pts[trace[1]-1]);
                        }
                    }
                    else
                    {
                        var b=pts[c.Other-1];
                        ctx.DrawLine(column,a,b);
                        if(c.Both)
                        {
                            ctx.FillEllipse(outline,b.X-6,b.Y-6,12,12);
                            ctx.DrawEllipse(Pens.White,b.X-4,b.Y-4,8,8);
                        }
                        ctx.FillEllipse(outline,a.X-6,a.Y-6,12,12);
                        ctx.DrawEllipse(Pens.White,a.X-4,a.Y-4,8,8);
                    }
                }
            }
            ctx.SmoothingMode=old;
        }

        public static void Save(Grid g,string file)
        {
            using(var bmp=new Bitmap(1400,920))
            using(var ctx=Graphics.FromImage(bmp))
            using(var title=new Font("Segoe UI",24,FontStyle.Bold))
            using(var body=new Font("Segoe UI",14))
            using(var ink=new SolidBrush(Output.Ink))
            {
                ctx.Clear(Color.White);
                ctx.DrawString("Smart Mesher   /   Slab connections   /   "+g.Floors.Count+" level(s)",title,ink,40,26);
                ctx.DrawString(g.Summary()+"    /    "+g.Input.Members.Columns+" vertical bars    /    "+g.Input.Members.Walls+" wall panels    /    "+g.Members.Beams+" beams",body,ink,44,86);
                Draw(ctx,g,new Rectangle(65,150,1270,665));
                ctx.DrawString("Transparent view    /    Blue: slab     •     Green: walls and contact cells     •     Dark: column axes and joints",body,ink,44,860);
                bmp.Save(file,ImageFormat.Png);
            }
        }
    }
}
