using System;
using System.IO;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SmartMesher
{
    internal sealed class BenchmarkForm:Form
    {
        readonly NumericUpDown seed=new NumericUpDown{Minimum=0,Maximum=1000000,Value=26026,Name="Seed"};
        readonly ComboBox partition=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Name="Split"};
        readonly ProgressBar bar=new ProgressBar();
        readonly Label status=new Label();
        readonly Button run=new Button(),stop=new Button();
        CancellationTokenSource cancel;

        public BenchmarkForm()
        {
            Text=Ui.T("Mesh benchmark");
            Font=new Font("Segoe UI",10);StartPosition=FormStartPosition.CenterParent;
            ClientSize=new Size(650,368);FormBorderStyle=FormBorderStyle.FixedDialog;
            MaximizeBox=false;MinimizeBox=false;BackColor=Color.White;
            Add(new Label{Text=Ui.T("Synthetic slab plans"),Font=new Font("Segoe UI",15,FontStyle.Bold),ForeColor=Output.Ink},22,16,600,36);
            Add(new Label{Text=Ui.T("Generate plans and run geometric checks. Allow time and 2 GB of free space for the full suite. No solver runs or training.")},24,59,600,55);
            Add(new Label{Text=Ui.T("Seed")},24,120,115,29);
            seed.AccessibleName=Ui.T("Seed");Add(seed,141,117,127,30);
            partition.Items.AddRange(new[]{Ui.T("All 1,000 plans"),Ui.T("Development (800)"),Ui.T("Holdout (200)")});
            partition.SelectedIndex=0;partition.AccessibleName=Ui.T("Test set");Add(partition,289,117,335,30);
            Add(bar,24,164,600,16);Add(status,24,194,600,96);
            run.Text=Ui.T("Choose folder and run…");run.BackColor=Output.Teal;run.ForeColor=Color.White;run.FlatStyle=FlatStyle.Flat;
            Add(run,24,301,352,43);run.Click+=Start;
            stop.Text=Ui.T("Stop after active cases");stop.Enabled=false;Add(stop,390,301,234,43);
            stop.Click+=delegate{stop.Enabled=false;cancel.Cancel();};
            FormClosing+=delegate(object sender,FormClosingEventArgs e){if(cancel!=null){cancel.Cancel();e.Cancel=true;}};
        }

        void Add(Control control,int x,int y,int w,int h)
        {
            control.SetBounds(x,y,w,h);Controls.Add(control);
        }

        async void Start(object sender,EventArgs e)
        {
            string root;
            using(var d=new FolderBrowserDialog{Description=Ui.T("Choose a parent folder for a new benchmark directory.")})
            {
                if(d.ShowDialog(this)!=DialogResult.OK)return;
                root=Path.Combine(d.SelectedPath,"Benchmark-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            }
            int value=(int)seed.Value;
            string split=new[]{"all","development","holdout"}[partition.SelectedIndex];
            cancel=new CancellationTokenSource();
            run.Enabled=partition.Enabled=seed.Enabled=false;stop.Enabled=true;
            bar.Value=0;status.Text=root;
            var progress=new Progress<int>(n=>{if(cancel!=null){bar.Value=n;status.Text=n+"%"+Environment.NewLine+root;}});
            try
            {
                int errors=await Task.Run(()=>Benchmark.Run(root,value,split,
                    (n,m)=>((IProgress<int>)progress).Report(n*100/m),cancel.Token));
                bar.Value=100;
                status.Text=Ui.F("Finished. Unexpected errors: {0}. See summary.md and results.csv.",errors)+Environment.NewLine+root;
            }
            catch(OperationCanceledException){status.Text=Ui.T("Stopped. Partial results remain in the output folder.")+Environment.NewLine+root;}
            catch(Exception ex){status.Text=Ui.Diagnostic(ex.GetBaseException().Message);}
            finally
            {
                cancel.Dispose();cancel=null;stop.Enabled=false;run.Enabled=partition.Enabled=seed.Enabled=true;
            }
        }
    }
}
