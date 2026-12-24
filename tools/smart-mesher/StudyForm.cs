using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Threading.Tasks;
using ScadLira;

namespace SmartMesher
{
    internal sealed class StudyForm:Form
    {
        readonly TextBox[] paths=new TextBox[5];
        readonly TextBox ids=new TextBox{Name="Bearings"};
        readonly NumericUpDown tolerance=new NumericUpDown{Minimum=.1M,Maximum=99,Value=5,DecimalPlaces=1,Increment=.5M};
        readonly TextBox contacts=new TextBox{Name="Contacts"};
        readonly CheckBox walls=new CheckBox{Name="SharedWalls"};
        readonly TextBox offsets=new TextBox{Name="Offsets"};
        readonly CheckBox signed=new CheckBox{Name="Signed"};
        readonly CheckBox pressure=new CheckBox{Name="Pressure"};
        readonly CheckBox refine=new CheckBox{Name="RefineShear"};
        readonly TextBox monitor=new TextBox{Name="Monitor"};
        readonly Label status=new Label();
        readonly Button prepare=new Button(),compare=new Button();
        readonly int property,loadCase;
        public StudyForm(string plan,string mesh,string solver,string original,int prop,int lc)
        {
            property=prop;loadCase=lc;
            Text=Ui.T("Local convergence…");
            Font=new Font("Segoe UI",10);StartPosition=FormStartPosition.CenterParent;
            ClientSize=new Size(822,702);FormBorderStyle=FormBorderStyle.FixedDialog;
            MaximizeBox=false;MinimizeBox=false;BackColor=Color.White;
            var headings=new[]{"Contour plan (.mesh)","Previous mesh.lira.txt","LIRA solver input (.txt)","Original loads (optional)","Study folder"};
            var defaults=new[]{plan,mesh,solver,original,""};
            for(int i=0;i<5;i++)
            {
                int row=i;string label=Ui.T(headings[i]);int y=18+i*42;
                Item(new Label{Text=label},20,y,226,31);
                paths[i]=new TextBox{Text=defaults[i],AccessibleName=label};
                Item(paths[i],246,y,500,31);
                var button=new Button{Text="…",AccessibleName=label};
                Item(button,752,y-2,49,32);
                button.Click+=delegate{
                    if(row==4)
                    {
                        using(var d=new FolderBrowserDialog{Description=label})
                            if(d.ShowDialog(this)==DialogResult.OK)paths[row].Text=d.SelectedPath;
                    }
                    else using(var d=new OpenFileDialog{Title=label,Filter=row==0?"Plan|*.mesh":"LIRA TXT|*.txt"})
                        if(d.ShowDialog(this)==DialogResult.OK)paths[row].Text=d.FileName;
                };
            }
            Item(new Label{Text=Ui.T("Bearing IDs (1,2,3)")},20,235,226,31);Item(ids,246,233,272,31);
            Item(new Label{Text=Ui.T("Tolerance, %")},535,235,154,31);Item(tolerance,700,233,98,31);
            Item(new Label{Text=Ui.F("Property {0}, reference case {1}. All cases are checked. Choose an empty folder to prepare L0, L1 and L2. Solve each loaded.lira.txt in LIRA. Place solver.txt and moments.csv in each level folder, then run the check.",prop,lc)},20,277,780,105);
            pressure.Text=Ui.T("Equivalent loads only: recover pressure from original TXT");
            refine.Text=Ui.T("Prepare L3 if shear changes");
            Item(pressure,20,360,485,32);Item(refine,509,360,295,32);
            Item(new Label{Text=Ui.T("Monitor IDs (optional)")},20,404,217,30);
            Item(monitor,246,402,194,30);
            Item(new Label{Text=Ui.T("For sections, add shears.csv to each level.")},450,404,350,55);
            Item(new Label{Text=Ui.T("Contact CSV (optional)")},20,452,216,30);
            Item(contacts,246,450,500,30);
            var pick=new Button{Text="…"};Item(pick,752,448,49,32);
            pick.Click+=delegate{using(var f=new OpenFileDialog{Filter="CSV|*.csv"})if(f.ShowDialog()==DialogResult.OK)contacts.Text=f.FileName;};
            signed.Text=Ui.T("Signed sections and balance (add displacements.csv, raw K44 axes only)");
            Item(signed,20,486,780,31);
            signed.CheckedChanged+=delegate{if(signed.Checked)refine.Checked=false;};
            refine.CheckedChanged+=delegate{if(refine.Checked)signed.Checked=false;};
            walls.Text=Ui.T("Fit existing contact levels to walls (monitor IDs)");
            Item(walls,20,519,460,31);
            Item(new Label{Text=Ui.T("Offsets, m")},483,524,105,30);
            Item(offsets,589,517,205,30);
            offsets.TextChanged+=delegate{if(offsets.Text.Trim().Length>0)signed.Checked=true;};
            walls.CheckedChanged+=delegate{prepare.Text=Ui.T(walls.Checked?"Fit wall contacts":"Prepare three meshes");};
            Item(status,20,553,780,77);status.ForeColor=Output.Ink;
            prepare.Text=Ui.T("Prepare three meshes");compare.Text=Ui.T("Check results");
            Item(prepare,20,633,365,45);Item(compare,404,633,394,45);
            prepare.Click+=delegate{Execute(true);};compare.Click+=delegate{Execute(false);};
            FormClosing+=delegate(object sender,FormClosingEventArgs e){if(!prepare.Enabled)e.Cancel=true;};
        }
        void Item(Control c,int x,int y,int w,int h){c.SetBounds(x,y,w,h);Controls.Add(c);}
        async void Execute(bool build)
        {
            string root=paths[4].Text.Trim(),faces=contacts.Text.Trim();
            foreach(Control c in Controls)if(!(c is Label))c.Enabled=false;
            UseWaitCursor=true;
            try
            {
                Plan.Check(Directory.Exists(root),"Choose a study folder.");
                if(build && walls.Checked)
                {
                    Plan.Check(faces.Length>0 && paths[3].Text.Trim().Length>0,"Select contacts and original forces.");
                    string zones=monitor.Text.Trim().Length>0?monitor.Text.Trim():ids.Text.Trim();
                    using(var d=new FolderBrowserDialog{Description=Ui.T("Choose an empty destination for fitted levels.")})
                    {
                        if(d.ShowDialog(this)!=DialogResult.OK)return;
                        string target=d.SelectedPath;
                        Plan.Check(!Directory.EnumerateFileSystemEntries(target).Any(),"Choose an empty study folder.");
                        int count=Directory.Exists(Path.Combine(root,"L3"))?4:3;
                        for(int i=0;i<count;i++)
                        {
                            string level="L"+i;
                            var cmd=new[]{"wall-level",Path.Combine(root,level),paths[3].Text.Trim(),faces,zones,Path.Combine(target,level)};
                            status.Text=Ui.T("Fit wall contacts")+" "+level;
                            await Task.Run(()=>Paving.WallLevel(cmd));
                        }
                        paths[4].Text=target;walls.Checked=false;signed.Checked=true;
                        status.Text=Ui.T("Review interface.csv and transitions.csv before solving each loaded deck.");
                    }
                }
                else if(build)
                {
                    Plan.Check(!Directory.EnumerateFileSystemEntries(root).Any(),"Choose an empty study folder.");
                    for(int i=0;i<3;i++)
                    {
                        status.Text=Ui.F("Preparing level {0} of 3…",i+1);
                        var a=new[]{"study-level",paths[0].Text.Trim(),paths[1].Text.Trim(),paths[2].Text.Trim(),
                            property.ToString(),loadCase.ToString(),ids.Text.Trim(),i.ToString(),Path.Combine(root,"L"+i)};
                        Plan.Check(!pressure.Checked || paths[3].Text.Trim().Length>0,Ui.T("Pressure requires original loads."));
                        if(faces.Length>0)
                        {
                            Plan.Check(paths[3].Text.Trim().Length>0,Ui.T("Pressure requires original loads."));
                            a=a.Concat(new[]{"--contacts",paths[3].Text.Trim(),faces}).ToArray();
                        }
                        else if(paths[3].Text.Trim().Length>0)a=a.Concat(new[]{pressure.Checked?"--pressure":"--original",paths[3].Text.Trim()}).ToArray();
                        await Task.Run(()=>Paving.StudyLevel(a));
                    }
                    status.Text=Ui.T("Three meshes prepared. Check shapes before solving. Use the refined levels for comparison only.");
                }
                else
                {
                    string output=Path.Combine(root,"convergence-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".csv");
                    var a=new[]{"study-check",root,Numbers.F((double)tolerance.Value),output};
                    status.Text=Ui.T("Checking solver inputs and plate moments…");
                    if(signed.Checked)
                    {
                        string zones=monitor.Text.Trim().Length>0?monitor.Text.Trim():ids.Text.Trim();
                        bool recover=offsets.Text.Trim().Length>0;
                        var cmd=recover?new[]{"recover-check",root,a[2],zones,offsets.Text.Trim(),output}:new[]{"signed-check",root,a[2],zones,output};
                        if(Directory.Exists(Path.Combine(root,"L3")))cmd=cmd.Concat(new[]{"--last"}).ToArray();
                        status.Text=await Task.Run(()=>recover?Paving.RecoveryCheck(cmd):Paving.SignedCheck(cmd))+Environment.NewLine+output;
                    }
                    else if(monitor.Text.Trim().Length==0 && !refine.Checked)
                        status.Text=await Task.Run(()=>Paving.StudyCheck(a))+Environment.NewLine+output;
                    else
                    {
                        string zones=monitor.Text.Trim().Length>0?monitor.Text.Trim():ids.Text.Trim();
                        var cmd=new[]{"section-check",root,a[2],zones,output};
                        if(Directory.Exists(Path.Combine(root,"L3")))cmd=cmd.Concat(new[]{"--last"}).ToArray();
                        else if(refine.Checked)cmd=cmd.Concat(new[]{"--refine",paths[1].Text.Trim(),paths[2].Text.Trim(),
                            paths[3].Text.Trim().Length==0?"-":paths[3].Text.Trim()}).ToArray();
                        if(cmd.Length==9 && faces.Length>0)cmd=cmd.Concat(new[]{faces}).ToArray();
                        status.Text=await Task.Run(()=>Paving.SectionCheck(cmd))+Environment.NewLine+output;
                    }
                }
            }
            catch(Exception ex){status.Text=Ui.Diagnostic(ex.Message);}
            finally{UseWaitCursor=false;foreach(Control c in Controls)c.Enabled=true;}
        }
    }
}
