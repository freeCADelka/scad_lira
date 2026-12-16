using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
using ScadLira;

namespace SmartMesher
{
    internal sealed class Series
    {
        internal sealed class Item
        {
            public string Folder,Hash,RecordHash,SolverPath;
            public double Step,Ratio;
            public int Nodes,Cells,Review;
            public Priority Quality;
        }
        public string Folder;
        public bool Loaded,Impact;
        public int Moved;
        public string[] ImpactRows;
        public bool CanSolve {get{return Loaded && (!Impact || Moved>0);}}
        public readonly Choice Geometry=new Choice(false);
        public Choice Decision;
        public readonly List<Item> Items=new List<Item>();
        public string Report {get{return Path.Combine(Folder,"comparison");}}

        public static double[] Parse(string text)
        {
            var tokens=text.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
            Plan.Check(tokens.Length>=2 && tokens.Length<=Study.Limit,"Enter 2 to 6 spacings separated by spaces.");
            var values=tokens.Select(Numbers.D).ToArray();
            for(int i=0;i<values.Length;i++)
            {
                Plan.Check(values[i]>=.005 && values[i]<=100,"Maximum step must be between 0.005 and 100 m.");
                Plan.Check(i==0 || values[i]<values[i-1],"Spacings must strictly decrease.");
            }
            return values;
        }

        public static Series Prepare(Plan source,string steps,bool refine,bool local,string destination,
            Action<int> progress,CancellationToken cancel,bool repair=false,bool impact=false)
        {
            var sizes=impact?RepairImpact.Steps(steps):Parse(steps);
            Grid start=null;
            var series=new Series{Impact=impact,Folder=Path.GetFullPath(destination).TrimEnd(Path.DirectorySeparatorChar),
                Loaded=source.Recipe==null && source.Original.Loads.Count>0};
            string parent=Path.GetDirectoryName(series.Folder);
            Plan.Check(Directory.Exists(parent) && !Directory.Exists(series.Folder) && !File.Exists(series.Folder),
                "Choose a new folder for the series.");
            var tmp=Path.Combine(parent,".series-"+Path.GetRandomFileName());
            var lines=new List<string>{"folder,step_m,slab_quads,nodes,review,max_edge_ratio,mesh_sha256"};
            Directory.CreateDirectory(tmp);
            try
            {
                for(int i=0;i<sizes.Length;i++)
                {
                    cancel.ThrowIfCancellationRequested();
                    progress(i);
                    // Reconstruct contacts for each grid. Never subdivide the previous output.
                    var plan=source.Recipe==null?Plan.Import(source.Original):Plan.Parse(source.Recipe,source.Direction!=null);
                    var g=Grid.Build(plan,sizes[i],refine,local,repair:impact?i==1:repair);
                    int total=g.AllCells.Count();
                    Plan.Check(impact || i==0 || total>series.Items.Last().Cells,"The smaller spacing did not increase the slab cell count.");
                    string name=impact?(i==0?"before":"after"):"mesh-"+(i+1),path=Path.Combine(tmp,name);
                    if(impact && i==0)start=g;
                    if(impact && i==1)series.Moved=RepairImpact.Prepare(start,g,tmp);
                    Output.Export(g,path);
                    var item=new Item{Step=g.Step,Folder=Path.Combine(series.Folder,name),Cells=total,
                        Nodes=g.Result.Nodes.Count,Ratio=g.AllCells.Max(c=>c.Ratio),Review=g.AllCells.Count(c=>c.Review),
                        Hash=SolvedMesh.Digest(Path.Combine(path,"mesh.lira.txt"))};
                    if(series.Loaded)item.RecordHash=SolvedMesh.Digest(Path.Combine(path,"refinement.txt"));
                    item.Quality=new Priority(g);
                    if(!impact)series.Geometry.Add(item.Quality);
                    series.Items.Add(item);
                    lines.Add(name+","+Numbers.F(item.Step)+","+total+","+item.Nodes+","+item.Review+","+Numbers.F(item.Ratio)+","+item.Hash);
                }
                cancel.ThrowIfCancellationRequested();
                File.WriteAllLines(Path.Combine(tmp,"series.csv"),lines);
                if(!impact)series.Geometry.Save(tmp);
                Directory.Move(tmp,series.Folder);
                return series;
            }
            finally{if(Directory.Exists(tmp))Directory.Delete(tmp,true);}
        }

        internal void Validate(CancellationToken cancel)
        {
            Plan.Check(Loaded,"Automatic solution requires a loaded TXT model.");
            Plan.Check(!File.Exists(Report) && !Directory.Exists(Report),"Choose a new comparison folder.");
            if(Impact)Plan.Check(Items.Count==2 && Moved>0,"No nodes moved. A second analysis is unnecessary.");
            Grid prev=null;
            foreach(var item in Items)
            {
                cancel.ThrowIfCancellationRequested();
                Plan.Check(item.RecordHash==SolvedMesh.Digest(Path.Combine(item.Folder,"refinement.txt")) &&
                    item.Hash==SolvedMesh.Digest(Path.Combine(item.Folder,"mesh.lira.txt")),"The prepared series has changed. Build it again.");
                var next=SolvedMesh.Rebuild(item.Folder);
                if(prev!=null)
                {
                    if(Impact)RepairImpact.Validate(prev,next);
                    else SolvedMesh.Pair(prev,next);
                }
                prev=next;
            }
        }

        public string Solve(Action<int> progress,CancellationToken cancel,double limit=Choice.DefaultLimit)
        {
            var choice=new Choice(true,limit);
            Validate(cancel);
            var solver=new LiraSession();
            string stem="SM_"+Guid.NewGuid().ToString("N").Substring(0,12);
            var inputs=new List<string>();
            var paths=new List<string>{"folder,solver_name"};
            for(int i=0;i<Items.Count;i++)
            {
                var name=stem+"_"+(i+1);
                inputs.Add(Items[i].Folder);
                Items[i].SolverPath=Path.Combine(LiraSession.Root,"Data",name+".txt");
                inputs.Add(Items[i].SolverPath);
                paths.Add(Path.GetFileName(Items[i].Folder)+","+name);
            }
            File.WriteAllLines(Path.Combine(Folder,stem+".csv"),paths);
            for(int i=0;i<Items.Count;i++)
            {
                cancel.ThrowIfCancellationRequested();
                progress(i);
                solver.Run(Items[i],inputs[2*i+1],cancel);
            }
            cancel.ThrowIfCancellationRequested();
            progress(Items.Count);
            if(Impact)
            {
                ImpactRows=RepairImpact.Read(inputs.ToArray(),Report);
                return (ImpactRows.Length-1)+" result groups. See "+Path.Combine(Report,"comparison.md");
            }
            string message=Study.Run(inputs.ToArray(),Report,choice);
            Decision=choice;
            return message;
        }
    }

    // Only operate on new, uniquely named copies. No document is closed or overwritten.
    internal sealed class LiraSession
    {
        internal static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments),
            "LIRA SAPR","LIRA SAPR 2024");
        readonly dynamic server;
        string previous,previousInput;
        public LiraSession()
        {
            var type=Type.GetTypeFromProgID("LiraSapr.Application.2024");
            Plan.Check(type!=null,"LIRA-SAPR 2024 is not installed or registered.");
            server=Activator.CreateInstance(type);
        }

        static bool Same(string a,string b){return string.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
        static void Check(bool ok){Plan.Check(ok,"Unexpected or modified LIRA document. No further runs were started.");}

        public void Run(Series.Item item,string data,CancellationToken cancel)
        {
            string name=Path.GetFileNameWithoutExtension(data);
            string baseName=name+"_input",path=Path.Combine(item.Folder,baseName);
            string copy=Path.Combine(item.Folder,name+".lir");
            var work=Path.Combine(Root,"Work");
            Plan.Check(!File.Exists(data) && !File.Exists(copy) && !File.Exists(path+".lir") &&
                !Directory.EnumerateFiles(work,name+"*").Any(),"A solver file with this name already exists.");
            File.Copy(Path.Combine(item.Folder,"mesh.lira.txt"),path+".txt");
            Plan.Check(SolvedMesh.Digest(path+".txt")==item.Hash,"The prepared series has changed. Build it again.");
            int n=server.DocumentCount;
            if(n!=0)
            {
                dynamic active=server.ActiveDocument;
                Check(active!=null && !active.IsModified() && (previous==null || Same(active.PathName,previous) || Same(active.PathName,previousInput)));
            }
            cancel.ThrowIfCancellationRequested();
            dynamic doc=server.ImportFile(path+".txt","");
            Check(doc!=null && server.DocumentCount==n+1 && Same(Path.GetFileNameWithoutExtension((string)doc.Title),baseName)
                && Same((string)server.ActiveDocument.Title,(string)doc.Title));
            doc.SaveAs(path+".lir",false);
            Check(Same(doc.PathName,path+".lir") && !doc.IsModified() && Same(server.ActiveDocument.PathName,path+".lir"));
            File.Copy(path+".lir",copy);
            string message="";
            dynamic run=server.OpenDocument(copy,false,true,ref message);
            Check(run!=null && Same(run.PathName,copy) && Same(server.ActiveDocument.PathName,copy) && !run.IsModified());
            cancel.ThrowIfCancellationRequested();
            Plan.Check((bool)server.StartAnalysis(copy),"LIRA did not start the analysis.");
            // LIRA can return focus to the imported input after solving the copy.
            previous=copy;previousInput=path+".lir";
            string log=Path.Combine(work,name+"_01."+name);
            var timer=System.Diagnostics.Stopwatch.StartNew();
            while(timer.Elapsed.TotalMinutes<30)
            {
                cancel.ThrowIfCancellationRequested();
                string protocol="";
                try{if(File.Exists(log))protocol=File.ReadAllText(log,Reader.Ansi);}
                catch(IOException){/* The solver is writing the protocol. */}
                if(protocol.Contains(SolvedMesh.Success))
                {
                    SolvedMesh.Open(item.Folder,data).Verify();
                    return;
                }
                Plan.Check(!protocol.Contains("Расчет прерван") && !protocol.Contains("Расчет завершен с ошибками"),
                    "The solver reported an unsuccessful analysis. Inspect the protocol.");
                cancel.WaitHandle.WaitOne(650);
            }
            throw new InvalidDataException("Timed out waiting for the calculation protocol. Check LIRA.");
        }
    }
}
