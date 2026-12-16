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
        string result;
        readonly string[] labels={"Contour plan (.mesh)","Previous mesh.lira.txt","LIRA solver input (.txt)","Plate moments (.csv)","New output folder"};
        public AdaptiveForm()
        {
            Text=Ui.T("Adaptive refinement");
            Font=new Font("Segoe UI",10);StartPosition=FormStartPosition.CenterParent;
            ClientSize=new Size(810,490);FormBorderStyle=FormBorderStyle.FixedDialog;
            MaximizeBox=false;MinimizeBox=false;BackColor=Color.White;
            var caption=new Label{Text=Ui.T("Refine a solved plate"),ForeColor=Output.Ink,Font=new Font("Segoe UI",15,FontStyle.Bold)};
            caption.SetBounds(22,16,760,40);Controls.Add(caption);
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
            info.Text=Ui.T("Use results from the same run. Exported geometry requires fresh loads, springs and restraints before solving.");
            info.ForeColor=Output.Ink;info.SetBounds(24,337,760,73);Controls.Add(info);
            run.Text=Ui.T("Refine and export");run.BackColor=Output.Teal;run.ForeColor=Color.White;run.FlatStyle=FlatStyle.Flat;
            run.SetBounds(538,424,246,42);Controls.Add(run);run.Click+=Build;
            view.Text=Ui.T("Open output folder");view.SetBounds(24,424,230,42);view.Enabled=false;Controls.Add(view);
            view.Click+=delegate{if(Directory.Exists(result))System.Diagnostics.Process.Start("explorer.exe","\""+result+"\"");};
            FormClosing+=delegate(object sender,FormClosingEventArgs e){if(!run.Enabled)e.Cancel=true;};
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
            run.Enabled=view.Enabled=false;UseWaitCursor=true;
            info.Text=Ui.T("Checking the previous mesh and refining…");
            try
            {
                var a=new string[9];a[0]="adapt";
                for(int i=0;i<5;i++){Plan.Check(files[i].Text.Trim().Length>0,"Select all input files and a new folder.");a[i==4?8:i+1]=files[i].Text.Trim();}
                for(int i=0;i<3;i++)a[5+i]=values[i].Value.ToString();
                int flagged=await Task.Run(()=>Paving.Adapt(a));
                info.Text=Ui.F("Geometry exported. Severe edge or support flags after rounding: {0}. Check rounded-review.csv before solving.",flagged);
                result=Path.GetFullPath(a[8]);view.Enabled=true;
            }
            catch(Exception ex){info.Text=Ui.Diagnostic(ex.Message);}
            finally{UseWaitCursor=false;run.Enabled=true;}
        }
    }
}