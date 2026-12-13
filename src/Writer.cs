using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;

namespace ScadLira
{
    internal static class Writer
    {
        public static void Save(Model m, Dialect dialect, string path)
        {
            bool scad=dialect==Dialect.Scad;
            using (var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using (var w=new StreamWriter(stream, Reader.Ansi))
            {
                w.WriteLine(scad ? "(0;Version=21/" : "(0/");
                w.WriteLine("1;\""+m.Title+"\"/");w.WriteLine("2;5/");
                if (!scad)
                {
                    w.WriteLine("33;M 1 CM 100 T 1 C 1/");
                    if (m.Cases.Count!=0)
                    {
                        w.WriteLine("39;");
                        foreach (var c in m.Cases) w.WriteLine(c.Key+": "+c.Value+" ;");
                        w.WriteLine("/");
                    }
                }
                w.WriteLine(")\r\n(1/");
                foreach (var e in m.Elements)
                    w.WriteLine((e.Type==51 && !scad ? 56:e.Type)+" "+e.Property+" "+string.Join(" ",e.Nodes)+"/");
                w.WriteLine(")\r\n(3/");
                foreach (var kv in m.Properties)
                {
                    var p=kv.Value;
                    string head = p.Type=="SPRING" ? (scad?"SPRING ":"") : (p.Type=="S0"?"S0 ":(scad?"GE ":"GEI "));
                    w.Write(kv.Key+" "+head+Numbers.Words(p.Values));
                    if (scad && p.Type=="SPRING") w.Write(" TYPE 51");
                    if (p.Density.HasValue)
                    {
                        double weight=p.Density.Value;
                        if (!scad && p.Type=="S0") weight*=p.Area;
                        w.Write((!scad && p.Type=="S0" ? "/\r\n0 RO ":" RO ")+Numbers.F(weight));
                    }
                    if (p.Nu.HasValue) w.Write((scad?" NU ":"/\r\n0 Mu ")+Numbers.F(p.Nu.Value));
                    w.WriteLine("/");
                }
                w.WriteLine(")\r\n(4/");
                foreach (var node in m.Nodes) w.WriteLine(Numbers.Words(node)+"/");
                w.WriteLine(")");
                if (m.Supports.Count>0)
                {
                    w.WriteLine("(5/");
                    foreach (var item in m.Supports)
                    {
                        string dirs=string.Join(" ",item.Value);
                        w.WriteLine((scad ? dirs+" : "+item.Key : item.Key+" "+dirs)+"/");
                    }
                    w.WriteLine(")");
                }
                if (m.Cases.Count==0) return;
                if (scad)
                {
                    w.WriteLine("(6/");
                    foreach (var c in m.Cases) w.WriteLine(c.Key+" Type=0 Name=\""+c.Value+"\"/");
                    w.WriteLine(")");
                    if (m.Loads.Count==0) return;
                    w.WriteLine("(7/");
                    foreach (var f in m.Loads)
                        w.WriteLine(f.Kind+" "+f.Dir+" "+Numbers.F(f.Value)+" Load="+f.Case+" : "+f.Target+"/");
                    w.WriteLine(")");
                }
                else if (m.Loads.Count>0)
                {
                    w.WriteLine("(6/");
                    var ids=new Dictionary<double,int>();
                    var list=new List<double>();
                    foreach (var f in m.Loads)
                    {
                        if (!ids.ContainsKey(f.Value))
                        {
                            list.Add(f.Value);ids.Add(f.Value,list.Count);
                        }
                        w.WriteLine(f.Target+" "+f.Kind+" "+f.Dir+" "+ids[f.Value]+" "+f.Case+"/");
                    }
                    w.WriteLine(")\r\n(7/");
                    for (int i=0;i<list.Count;i++) w.WriteLine((i+1)+" "+Numbers.F(list[i])+"/");
                    w.WriteLine(")");
                }
            }
        }
    }
}
