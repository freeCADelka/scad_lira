using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace SmartMesher
{
    internal sealed class SeriesForm : Form
    {
        readonly Grid model;
        readonly TextBox steps=new TextBox(),location=new TextBox();
        readonly Button prepare=new Button(),solve=new Button(),stop=new Button();
        readonly Label status=new Label();
        readonly DataGridView table=new DataGridView();
        Series batch;
        CancellationTokenSource job;
        bool completed;

        void LabelAt(string key,int x,int y,int w,int h)
        {
            var label=new Label{Text=Ui.T(key)};
            label.SetBounds(x,y,w,h);Controls.Add(label);
        }
        void ButtonAt(Button b,string key,int x,int y,int width,EventHandler click)
        {
            b.SetBounds(x,y,width,36);b.Text=Ui.T(key);b.FlatStyle=FlatStyle.Flat;
            b.FlatAppearance.BorderSize=0;b.BackColor=Output.Interior;
            b.Click+=click;b.Cursor=Cursors.Hand;Controls.Add(b);
        }
        public SeriesForm(Grid mesh)
        {
            model=mesh;
            Text="Smart Mesher   /   "+Ui.T("Mesh series");
            Font=new Font("Segoe UI",10);ForeColor=Output.Ink;BackColor=Color.White;
            StartPosition=FormStartPosition.CenterParent;AutoScaleMode=AutoScaleMode.None;
            ClientSize=new Size(810,521);FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;
            var header=new Label{Text="   "+Ui.T("Mesh series"),Dock=DockStyle.Top,Height=54,
                TextAlign=ContentAlignment.MiddleLeft,Font=new Font(Font.FontFamily,15,FontStyle.Bold),
                BackColor=Output.Ink,ForeColor=Color.White};
            Controls.Add(header);
            LabelAt("Enter 2 to 6 spacings in metres, from coarse to fine. Separate with spaces.",20,68,764,24);
            steps.SetBounds(20,101,492,28);
            steps.Text=Ui.F("{0:0.########} {1:0.########} {2:0.########}",mesh.Step,mesh.Step*2/3,mesh.Step*5/12);
            steps.TextChanged+=delegate{
                batch=null;completed=false;table.Rows.Clear();solve.Enabled=false;
                location.Clear();solve.Text=Ui.T("Solve in LIRA 2024…");status.Text=Ui.T("Input changed");
            };
            Controls.Add(steps);
            ButtonAt(prepare,"Build series…",530,96,260,Prepare);
            prepare.BackColor=Output.Teal;prepare.ForeColor=Color.White;
            table.SetBounds(20,149,770,185);table.ReadOnly=true;
            table.AllowUserToAddRows=table.AllowUserToDeleteRows=table.RowHeadersVisible=false;
            table.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;
            table.BackgroundColor=Output.Interior;table.BorderStyle=BorderStyle.None;
            table.GridColor=Color.White;table.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(239,245,249);
            table.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            table.ColumnHeadersHeight=34;table.EnableHeadersVisualStyles=false;
            table.ColumnHeadersDefaultCellStyle.BackColor=Output.Ink;table.ColumnHeadersDefaultCellStyle.ForeColor=Color.White;
            table.SelectionMode=DataGridViewSelectionMode.FullRowSelect;
            foreach(string heading in new[]{"Folder","Step (m)","Slab quads","Nodes","Max ratio","Review"})
            {
                int col=table.Columns.Add("C"+table.Columns.Count,Ui.T(heading));
                table.Columns[col].SortMode=DataGridViewColumnSortMode.NotSortable;
            }
            Controls.Add(table);
            location.SetBounds(20,345,770,27);location.ReadOnly=true;Controls.Add(location);
            status.SetBounds(20,382,770,43);status.ForeColor=Output.Teal;Controls.Add(status);
            status.Text=Ui.T("Every mesh starts from the current input and uses the selected refinement mode.");
            LabelAt("Review the exports before solving. Stop prevents further runs and leaves any active LIRA solve running.",20,428,770,38);
            ButtonAt(stop,"Stop series",20,468,159,delegate{job.Cancel();stop.Enabled=false;status.Text=Ui.T("Stopping…");});
            ButtonAt(solve,"Solve in LIRA 2024…",530,468,260,Solve);
            solve.Enabled=stop.Enabled=false;
            FormClosing+=delegate(object sender,FormClosingEventArgs e)
            {
                if(job!=null){e.Cancel=true;status.Text=Ui.T("Stop the series before closing.");}
            };
        }

        void Prepare(object sender,EventArgs e)
        {
            string values=steps.Text;
            try{Series.Parse(values);}
            catch(Exception ex){Ui.Error(this,ex,"Mesh series");return;}
            using(var dlg=new SaveFileDialog{Title=Ui.T("Choose a new folder for the series."),FileName="Mesh-series",AddExtension=false,OverwritePrompt=false})
            {
                if(dlg.ShowDialog(this)!=DialogResult.OK)return;
                string dir=dlg.FileName;
                location.Text=dir;table.Rows.Clear();batch=null;completed=false;solve.Text=Ui.T("Solve in LIRA 2024…");
                Execute(delegate(CancellationToken token){
                    var result=Series.Prepare(model.Input,values,model.Refine,model.LocalMode,dir,
                        i=>Progress(Ui.F("Building mesh {0}…",i+1)),token);
                    return delegate{Display(result);};
                });
            }
        }
        internal void Display(Series series)
        {
            batch=series;location.Text=series.Folder;table.Rows.Clear();
            foreach(var item in batch.Items)
                table.Rows.Add(Path.GetFileName(item.Folder),Ui.F("{0}",item.Step),item.Cells,item.Nodes,Ui.F("{0:0.000}",item.Ratio),item.Review);
            table.ClearSelection();
            solve.Enabled=batch.Loaded;
            status.Text=Ui.T(batch.Loaded?"Ready. Check series.csv and the report.md in each folder.":"Meshes saved. Only TXT models with loads can run automatically.");
        }

        void Solve(object sender,EventArgs e)
        {
            if(completed){ViewResults();return;}
            if(MessageBox.Show(this,Ui.F("Start {0} analyses in LIRA-SAPR 2024 using new copies? Leave LIRA untouched until the series finishes. Documents will remain open.",batch.Items.Count),
                Ui.T("Mesh series"),MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
            Execute(delegate(CancellationToken token){
                batch.Solve(i=>Progress(i==batch.Items.Count?Ui.T("Comparing results…"):Ui.F("Solving mesh {0} of {1}…",i+1,batch.Items.Count)),token);
                return delegate{
                    completed=true;solve.Text=Ui.T("View results…");
                    status.Text=Ui.T("Comparison saved in the comparison folder.");ViewResults();
                };
            });
        }
        void ViewResults()
        {
            try{using(var dialog=new CompareForm(batch))dialog.ShowDialog(this);}
            catch(Exception ex){Ui.Error(this,ex,"Comparison stopped");}
        }
        void Progress(string message){BeginInvoke((Action)delegate{status.Text=message;});}
        void Execute(Func<CancellationToken,Action> work)
        {
            job=new CancellationTokenSource();steps.Enabled=prepare.Enabled=solve.Enabled=false;stop.Enabled=true;
            status.Text=Ui.T("Checking inputs…");
            var thread=new Thread(new ThreadStart(delegate{
                Action done;
                try{done=work(job.Token);}
                catch(OperationCanceledException){done=delegate{status.Text=Ui.T("Series stopped. Check LIRA for any active run.");};}
                catch(Exception ex){done=delegate{status.Text=Ui.T("Series stopped. Check the last run before retrying.");Ui.Error(this,ex,"Mesh series");};}
                BeginInvoke((Action)delegate{
                    job.Dispose();job=null;stop.Enabled=false;steps.Enabled=prepare.Enabled=true;
                    solve.Enabled=batch!=null && batch.Loaded;
                    done();
                });
            }));
            thread.SetApartmentState(ApartmentState.STA);thread.IsBackground=true;thread.Start();
        }
    }
}
