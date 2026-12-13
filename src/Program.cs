using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ScadLira
{
    internal static class NativeLira
    {
        public static void Import(string path)
        {
            string source=Path.GetFullPath(path);
            string output=Path.ChangeExtension(source,".lir");
            Numbers.Require(!File.Exists(output),"Native file already exists. Choose a new output name.");
            Type type=Type.GetTypeFromProgID("LiraSapr.Application.2024");
            Numbers.Require(type!=null,"The LIRA-SAPR 2024 COM server is unavailable. The verified TXT is ready for manual import.");
            dynamic app=Activator.CreateInstance(type);
            dynamic doc=null;
            try
            {
                Numbers.Require((int)app.DocumentCount==0,"LIRA already has a document open. Import the verified TXT manually.");
                doc=app.ImportFile(source,"");
                Numbers.Require(doc!=null && (int)app.DocumentCount==1,"LIRA could not import the file.");
                doc.SaveAs(output,false);
                Numbers.Require(string.Equals((string)doc.PathName,output,StringComparison.OrdinalIgnoreCase) && File.Exists(output),
                                "LIRA did not confirm the requested save path.");
            }
            finally
            {
                if (doc!=null) Marshal.ReleaseComObject(doc);
                Marshal.ReleaseComObject(app);
            }
        }
    }

    internal static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
#if DESKTOP
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
#else
            Console.OutputEncoding=new UTF8Encoding(false);
            if (args.Length<4 || args.Length>5 || !(args[0]=="convert" || args[0]=="audit") ||
                !(args[1]=="scad" || args[1]=="lira") ||
                (args.Length==5 && !(args[4]=="--native" && args[0]=="convert" && args[1]=="scad")))
            {
                Console.WriteLine("scad-lira convert scad|lira source.txt destination.txt [--native]");
                Console.WriteLine("scad-lira audit scad|lira source.txt other-export.txt");
                return 2;
            }
            try
            {
                bool compare=args[0]=="audit";
                var a=Exchange.Run(compare,args[1]=="scad"?Dialect.Scad:Dialect.Lira,args[2],args[3],
                    args[3]+(compare?".comparison.csv":".audit.csv"));
                Console.WriteLine("{0} | {1} nodes | {2} elements | {3} cases | {4} loads",
                    a.State,a.Nodes,a.Elements,a.Cases.Count,a.Count);
                foreach (var r in a.Cases)
                    Console.WriteLine("Case {0} [{1}]  {2} -> {3} loads, global F/M: {4} -> {5}",
                        r.Id,r.Name,r.Before,r.After,Numbers.Words(r.Source),Numbers.Words(r.Target));
                foreach (var s in a.Warnings) Console.WriteLine("Review: "+s);
                foreach (var s in a.Issues.Take(10)) Console.Error.WriteLine(s);
                Console.WriteLine("CSV: "+a.ReportPath);
                if (!a.Passed) return 1;
                if (args.Length==5)
                {
                    NativeLira.Import(args[3]);
                    Console.WriteLine("LIRA saved "+Path.ChangeExtension(args[3],".lir")+". Audit scope: text archives only.");
                }
                return a.Count==0 ? 3 : 0;
            }
            catch (Exception e) { Console.Error.WriteLine("Stopped: "+e.Message);return 2; }
#endif
        }
    }
}
