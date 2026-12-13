using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Globalization;
using System.Windows.Forms;
using ScadLira;

internal static class TestSuite
{
    static int checks;
    static readonly string Root=Path.Combine(Path.GetTempPath(),"scad-lira-"+Guid.NewGuid().ToString("N"));
    static string Name(string stem) {return Path.Combine(Root,stem+".txt");}
    static void Check(bool ok,string label)
    {
        if (!ok) throw new Exception("Failed: "+label);
        Console.WriteLine("OK  "+label);
        checks++;
    }
    static void Reject(string text,string name)
    {
        var path=Name(name);
        File.WriteAllText(path,text,Encoding.UTF8);
        bool failed=false;
        try {Exchange.Run(false,Dialect.Scad,path,path+".txt",path+".csv");}
        catch(InvalidDataException) {failed=true;}
        Check(failed && !File.Exists(path+".txt") && !File.Exists(path+".csv"),"Refuse "+name);
    }
    static Model ReadText(string text,Dialect dialect)
    {
        string p=Name(Guid.NewGuid().ToString("N"));
        File.WriteAllText(p,text,Encoding.UTF8);
        return Reader.Read(p,dialect);
    }
    [STAThread]
    public static void Main()
    {
        Directory.CreateDirectory(Root);
        CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("fr-FR");
        string input="examples/plate.scad.txt", frame="examples/frame.lira.txt";
        string text=File.ReadAllText(input);
        string file=Name("plate");
        var audit=Exchange.Run(false,Dialect.Scad,input,file,file+".csv");
        Check(audit.Passed && audit.Count==7 && audit.Cases.Count==3,"SCAD to LIRA");
        var p=audit.Cases;
        Check(Numbers.Near(p[0].Source[2],2.4) && Numbers.Near(p[0].Source[4],-4.8),"Uniform pressure and moment arm");
        Check(p[1].Source[2]==5 && p[2].Source[2]==-1.5,"Ranges, inherited cases and uplift");
        Check(File.ReadAllLines(file+".csv").All(line=>line.Split(',').Length>=14),"CSV structure");
        string saved=File.ReadAllText(file,Reader.Ansi);
        Check(saved.Contains("56 2 1/") && saved.Contains("1 0 3 4 3/"),"Spring map and value reference order");
        var l=Reader.Read(file,Dialect.Lira);
        var s=Reader.Read(input,Dialect.Scad);
        string back=Name("roundtrip");
        Exchange.Run(false,Dialect.Lira,file,back,back+".csv");
        Check(Audit.Compare(s,Reader.Read(back,Dialect.Scad)).Passed,"Round trip preserves canonical plate");
        var shifted=ReadText(saved.Replace("4 0 3 3 2/","3 0 3 3 2/"),Dialect.Lira);
        var diff=Audit.Compare(s,shifted);
        Check(!diff.Passed && diff.Cases[1].Source[2]==diff.Cases[1].Target[2],"Moved load with unchanged total");
        var balanced=ReadText(saved.Replace("1 0 3 2 2/","1 0 3 2 2/1 0 3 5 2/1 0 3 6 2/").Replace("4 -0.75/","4 -0.75/5 -7/6 7/"),Dialect.Lira);
        Check(!Audit.Compare(s,balanced).Passed,"Cancelling duplicate forces");
        Check(!Audit.Compare(s,ReadText(saved.Replace("4 0 3 3 2/","4 0 3 3 1/"),Dialect.Lira)).Passed,"Changed load case");
        Check(!Audit.Compare(s,ReadText(saved.Replace("4 3 0/","4 4 0/"),Dialect.Lira)).Passed,"Changed geometry");
        Check(!Audit.Compare(s,ReadText(saved.Replace("1 1 2/","1 1 3/"),Dialect.Lira)).Passed,"Changed restraints");
        Check(!Audit.Compare(s,ReadText(saved.Replace("1000","1500"),Dialect.Lira)).Passed,"Changed stiffness");
        Check(!Audit.Compare(s,ReadText(saved.Replace("Floor finish","Dead load"),Dialect.Lira)).Passed,"Changed load case name");
        Check(!Audit.Compare(s,ReadText(saved.Replace("4 -0.75/","4 0.75/"),Dialect.Lira)).Passed,"Changed load sign");
        var clean=ReadText(text.Replace("0.2 Load","0,2 Load").Replace("Floor finish","Перекрытие"),Dialect.Scad);
        string ansi=Name("encoding");Writer.Save(clean,Dialect.Lira,ansi);
        Check(Reader.Read(ansi,Dialect.Lira).Cases[1]=="Перекрытие","Cyrillic and decimal commas");
        var repeat=ReadText(text.Replace("4 0 0/","R 1 1:4 0 0/"),Dialect.Scad);
        Check(Audit.Compare(s,repeat).Passed,"Coordinate repetition");
        var alt=ReadText(text.Replace("16 3 0.2","6 3 0.2"),Dialect.Scad);
        var local=Audit.Compare(alt,alt);
        Check(local.Cases[0].Local==1 && local.Cases[0].Source[2]==0 && local.Warnings.Count>0,"Local directions reported separately");
        var m=Reader.Read(frame,Dialect.Lira);
        var target=Name("frame");
        var f=Exchange.Run(false,Dialect.Lira,frame,target,target+".csv");
        Check(f.Passed && f.Cases[0].Source[2]==4 && Numbers.Near(f.Cases[1].Source[4],-2.9),"Frame load, nodal moment and line load");
        Check(Numbers.Near(m.Properties[1].Density.Value,2.5),"Bar line weight to material density");
        Check(File.ReadAllText(target).Contains("S0 3000000 40 50 RO 2.5 NU 0.2"),"SCAD section serialization");
        var tri=ReadText(text.Replace("44 1 1 2 4 3/","42 1 1 2 3/"),Dialect.Scad);
        Check(Numbers.Near(Audit.Compare(tri,tri).Cases[0].Source[2],1.2),"Triangular plate tributary area");
        var unloaded=ReadText(text.Substring(0,text.IndexOf("(6/",StringComparison.Ordinal)),Dialect.Scad);
        Check(Audit.Compare(unloaded,unloaded).State=="NO LOADS","Empty model never produces a load match");
        Reject(text+"(8/ 1 2/ )","combinations");
        Reject(text.Replace("Type=0","Type=3"),"dynamics");
        Reject(text.Replace("0 3 1 Load","0 9 1 Load"),"unknown axis");
        Reject(text.Replace("Load=1","Load=7"),"missing case");
        Reject(text.Replace("1-3/","1-100/"),"missing target");
        Reject(text.Replace("44 1 1 2 4 3","44 1 1 2 3 4"),"crossed quadrilateral");
        Reject(text.Replace("16 3 0.2","16 3 NaN"),"nonfinite pressure");
        Reject(text.Replace("2;5/","2;5/33;M 1 CM 100 KN 9.81 C 1/"),"nondefault units");
        Reject(text.Replace("2;5/","2;5/33;M 1 CM 100 KN 1 C 1/"),"conflicting unit labels");
        Reject(text.Replace("Load=1","Load=0"),"zero load case");
        Reject(text.Replace("51 2 3/","56 2 3/"),"SCAD damper as support");
        Reject(text.Replace("16 3 0.2","17 3 0.2"),"unimplemented load");
        Reject(text.Replace("4 0 0/","R 1 3000000:1 0 0/"),"excessive repetition");
        Reject(text.TrimEnd().TrimEnd(')'),"truncated archive");
        bool blocked=false;
        try { Exchange.Run(false,Dialect.Scad,input,file,file+".new.csv"); }
        catch(InvalidDataException) {blocked=true;}
        Check(blocked && File.ReadAllText(file,Reader.Ansi)==saved,"No overwrite");
        bool dangling=false;
        try {ReadText(saved.Replace("1 16 3 1 1/","1 16 3 9 1/"),Dialect.Lira);}
        catch(InvalidDataException) {dangling=true;}
        Check(dangling,"Unknown LIRA reference");
        Application.EnableVisualStyles();
        using(var window=new MainForm())
            Check(window.Controls.Count>5 && window.AcceptButton!=null,"Desktop form initialization");
        Console.WriteLine(checks+" checks passed.");
        foreach (var pth in Directory.GetFiles(Root)) File.Delete(pth);
        Directory.Delete(Root);
    }
}
