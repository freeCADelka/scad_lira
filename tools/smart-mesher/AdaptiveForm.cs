using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Threading.Tasks;

namespace SmartMesher
{
    internal sealed class AdaptiveForm : Form
    {
        readonly TextBox[] files=new TextBox[5];
        readonly NumericUpDown[] values=new NumericUpDown[3];
        readonly Button run=new Button();
        readonly Label info=new Label();
        readonly Button view=new Button();
        readonly CheckBox transfer=new CheckBox();
        readonly CheckBox field=new CheckBox{Name="CrossField"};
        readonly ComboBox layout=new ComboBox();
        readonly TextBox original=new TextBox();
        readonly Button browseOriginal=new Button();
        string result;
        readonly string[] labels={"Contour plan (.mesh)","Previous mesh.lira.txt","LIRA solver input (.txt)","Plate moments (.csv)","New output folder"};
        public AdaptiveForm()
        {
            Text=Ui.T("Adaptive refinement");
            Font=new Font("Segoe UI",10);StartPosition=FormStartPosition.CenterParent;
            ClientSize=new Size(810,655);FormBorderStyle=FormBorderStyle.FixedDialog;
            MaximizeBox=false;MinimizeBox=false;BackColor=Color.White;
            var caption=new Label{Text=Ui.T("Refine a solved plate"),ForeColor=Output.Ink,Font=new Font("Segoe UI",15,FontStyle.Bold)};
            caption.SetBounds(22,16,470,40);Controls.Add(caption);
            field.Text=Ui.T("Cross field alignment");field.SetBounds(504,16,284,40);Controls.Add(field);
            for(int i=0;i<5;i++)
            {
                int row=i,y=70+i*43;
                var label=new Label{Text=Ui.T(labels[i])};label.SetBounds(24,y+3,215,29);Controls.Add(label);
                files[i]=new TextBox{AccessibleName=label.Text};files[i].SetBounds(244,y,491,29);Controls.Add(files[i]);
                var pick=new Button{Text="…",AccessibleName=label.Text};
                pick.SetBounds(742,y-1,42,29);pick.Click+=delegate{Choose(row);};Controls.Add(pick);
            }
            string[] names={"Property ID","Load case ID","Buffer rings"};
            for(int i=0;i<3;i++)
            {
                int x=24+i*259;
                var lab=new Label{Text=Ui.T(names[i])};lab.SetBounds(x,293,142,27);Controls.Add(lab);
                var n=new NumericUpDown{Minimum=i==2?2:1,Maximum=i==2?12:10000000,Value=i==2?5:1,AccessibleName=lab.Text};
                n.SetBounds(x+145,290,92,28);values[i]=n;Controls.Add(n);
            }
            transfer.Name="TransferLoads";
            transfer.Text=Ui.T("Transfer vertical nodal forces, restraints and uniform foundation springs");
            transfer.SetBounds(24,328,760,31);Controls.Add(transfer);
            var sourceLabel=new Label{Text=Ui.T("Original loads (optional)")};
            sourceLabel.SetBounds(24,370,215,29);Controls.Add(sourceLabel);
            original.AccessibleName=sourceLabel.Text;
            original.SetBounds(244,366,491,29);Controls.Add(original);
            browseOriginal.Text="…";browseOriginal.AccessibleName=sourceLabel.Text;
            browseOriginal.SetBounds(742,365,42,29);Controls.Add(browseOriginal);
            browseOriginal.Click+=delegate{
                using(var d=new OpenFileDialog{Title=sourceLabel.Text,Filter="LIRA TXT|*.txt"})
                if(d.ShowDialog(this)==DialogResult.OK)original.Text=d.FileName;
            };
            original.TextChanged+=delegate{Hint();};
            transfer.CheckedChanged+=delegate{Hint();};
            var mode=new Label{Text=Ui.T("Mesh layout")};mode.SetBounds(24,412,215,29);Controls.Add(mode);
            layout.DropDownStyle=ComboBoxStyle.DropDownList;layout.AccessibleName=mode.Text;
            layout.Items.AddRange(new object[]{Ui.T("Adaptive"),Ui.T("Structured opening and bearing zones"),
                Ui.T("Structured opening and bearing zones (fine check)"),
                Ui.T("Structured mesh with transition rerouting")});
            bool savedField=false;
            layout.SelectedIndex=0;layout.SelectedIndexChanged+=delegate{
                if(layout.SelectedIndex==3){savedField=field.Checked;field.Checked=true;field.Enabled=false;}
                else if(!field.Enabled){field.Enabled=true;field.Checked=savedField;}
                Hint();
            };
            layout.SetBounds(244,408,540,31);Controls.Add(layout);
            Hint();
            info.ForeColor=Output.Ink;info.SetBounds(24,450,760,82);Controls.Add(info);
            var suite=new Button{Name="Benchmark",Text=Ui.T("Mesh benchmark · 1,000 plans…")};
            suite.SetBounds(24,536,760,40);Controls.Add(suite);
            suite.Click+=delegate{using(var dialog=new BenchmarkForm())dialog.ShowDialog(this);};
            run.EnabledChanged+=delegate{suite.Enabled=run.Enabled;};
            run.Text=Ui.T("Refine and export");run.BackColor=Output.Teal;run.ForeColor=Color.White;run.FlatStyle=FlatStyle.Flat;
            run.SetBounds(538,588,246,42);Controls.Add(run);run.Click+=Build;
            view.Text=Ui.T("Open output folder");view.SetBounds(24,588,230,42);view.Enabled=false;Controls.Add(view);
            view.Click+=delegate{if(Directory.Exists(result))System.Diagnostics.Process.Start("explorer.exe","\""+result+"\"");};
            var study=new Button{Name="SupportStudy",Text=Ui.T("Local convergence…")};
            study.SetBounds(265,588,260,42);Controls.Add(study);
            run.EnabledChanged+=delegate{study.Enabled=run.Enabled;};
            study.Click+=delegate{
                using(var dialog=new StudyForm(files[0].Text,files[1].Text,files[2].Text,original.Text,
                    (int)values[0].Value,(int)values[1].Value))dialog.ShowDialog(this);
            };
            FormClosing+=delegate(object sender,FormClosingEventArgs e){if(!run.Enabled)e.Cancel=true;};
        }
        void Hint()
        {
            view.Enabled=false;
            original.Enabled=browseOriginal.Enabled=transfer.Checked;
            if(layout.SelectedIndex==3)
            {
                info.Text=Ui.T("Uses the cross field to rearrange rows near supports. Requires a rectangular opening and compatible rows. Check reroute.csv and repeat the solve.");
                return;
            }
            if(layout.SelectedIndex>0)
            {
                info.Text=Ui.T("Requires a rectangular opening and compatible rows. Node IDs change. Check transitions.csv and repeat the solve. Fine mode can substantially increase model size.");
                return;
            }
            if(transfer.Checked && original.Text.Trim().Length>0)
            {
                info.Text=Ui.T("Use the original LIRA TXT for forces on the selected plate in every case. Restraints, springs and other plates come from the current solver file.");
                return;
            }
            info.Text=Ui.T(transfer.Checked?
                "All load cases will be checked. Use separate horizontal Q4 plates and optional vertical type 56 springs. Verify reactions in LIRA after import.":
                "Use results from the same run. Exported geometry requires fresh loads, springs and restraints before solving.");
        }
        void Choose(int i)
        {
            if(i==4)
            {
                using(var d=new FolderBrowserDialog{Description=Ui.T("Choose a parent folder for a new export")})
                if(d.ShowDialog(this)==DialogResult.OK)
                    files[i].Text=Path.Combine(d.SelectedPath,"Adaptive-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                return;
            }
            using(var d=new OpenFileDialog{Title=Ui.T(labels[i]),Filter=i==0?"Plan|*.mesh":i==3?"CSV|*.csv":"TXT|*.txt"})
            if(d.ShowDialog(this)==DialogResult.OK)
            {
                files[i].Text=d.FileName;
                if(i==1 && files[0].Text.Length==0)
                {
                    string plan=Path.Combine(Path.GetDirectoryName(d.FileName),"source.mesh");
                    if(File.Exists(plan))files[0].Text=plan;
                }
            }
        }
        async void Build(object sender,EventArgs e)
        {
            field.Enabled=layout.Enabled=run.Enabled=view.Enabled=transfer.Enabled=original.Enabled=browseOriginal.Enabled=false;UseWaitCursor=true;
            info.Text=Ui.T("Checking the previous mesh and refining…");
            try
            {
                bool direct=transfer.Checked && original.Text.Trim().Length>0;
                var a=new string[direct?12:transfer.Checked?10:9];a[0]="adapt";
                if(transfer.Checked)a[9]="--transfer";
                if(direct){a[10]="--original";a[11]=original.Text.Trim();}
                for(int i=0;i<5;i++){Plan.Check(files[i].Text.Trim().Length>0,"Select all input files and a new folder.");a[i==4?8:i+1]=files[i].Text.Trim();}
                for(int i=0;i<3;i++)a[5+i]=values[i].Value.ToString();
                if(layout.SelectedIndex>0)
                {
                    Array.Resize(ref a,a.Length+1);
                    a[a.Length-1]=layout.SelectedIndex==2?"--structured-fine":"--structured";
                }
                if(field.Checked)
                {
                    Array.Resize(ref a,a.Length+1);a[a.Length-1]="--cross-field";
                }
                if(layout.SelectedIndex==3)
                {
                    Array.Resize(ref a,a.Length+1);a[a.Length-1]="--reroute";
                }
                var summary=await Task.Run(()=>Paving.Adapt(a));
                info.Text=summary.Describe();
                result=Path.GetFullPath(a[8]);view.Enabled=true;
            }
            catch(Exception ex){info.Text=Ui.Diagnostic(ex.Message);}
            finally{UseWaitCursor=false;field.Enabled=layout.SelectedIndex!=3;layout.Enabled=run.Enabled=transfer.Enabled=true;original.Enabled=browseOriginal.Enabled=transfer.Checked;}
        }
    }
}
