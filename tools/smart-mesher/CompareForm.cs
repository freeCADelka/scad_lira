using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace SmartMesher
{
    internal sealed class CompareForm : Form
    {
        readonly TextBox[] paths=new TextBox[2*Study.Limit];
        readonly Panel[] entries=new Panel[Study.Limit];
        readonly NumericUpDown count=new NumericUpDown{Minimum=2,Maximum=Study.Limit,Value=3};
        readonly Label summary=new Label();
        readonly DataGridView table=new DataGridView();
        readonly Button run=new Button();

        public CompareForm()
        {
            Text=Ui.T("Smart Mesher   /   Compare LIRA results");
            Font=new Font("Segoe UI",10);ForeColor=Output.Ink;BackColor=Color.White;
            AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.CenterParent;
            ClientSize=new Size(956,658);MinimumSize=new Size(975,620);
            var banner=new Panel{Height=54,Width=ClientSize.Width,Dock=DockStyle.Top,BackColor=Output.Ink};
            Controls.Add(banner);
            var head=new Label{Text=Ui.T("   Compare solved meshes"),BackColor=Output.Ink,ForeColor=Color.White,
                Dock=DockStyle.Left,Width=560,TextAlign=ContentAlignment.MiddleLeft,Font=new Font(Font.FontFamily,15,FontStyle.Bold)};
            banner.Controls.Add(head);
            var example=new Button{Text=Ui.T("Show solved example"),FlatStyle=FlatStyle.Flat,BackColor=Output.Teal,ForeColor=Color.White};
            example.SetBounds(ClientSize.Width-220,10,200,34);example.Anchor=AnchorStyles.Top|AnchorStyles.Right;
            example.FlatAppearance.BorderSize=0;example.Click+=delegate{ShowExample();};
            banner.Controls.Add(example);
            var intro=new Label{Text=Ui.T("Coarse to fine   /   Select refinement.txt and its solver TXT for each export of the same model.")};
            intro.SetBounds(18,66,705,25);Controls.Add(intro);
            var label=new Label{Text=Ui.T("Meshes")};label.SetBounds(746,66,62,24);Controls.Add(label);
            count.SetBounds(812,63,62,25);Controls.Add(count);
            var left=new Label{Text=Ui.T("     Export folder"),ForeColor=Output.Teal};
            var right=new Label{Text=Ui.T("LIRA solver TXT   /   Data"),ForeColor=Output.Teal};
            left.SetBounds(34,96,260,22);right.SetBounds(487,96,366,22);
            Controls.Add(left);Controls.Add(right);
            for(int i=0;i<entries.Length;i++)
            {
                var panel=entries[i]=new Panel();
                panel.SetBounds(18,120+i*34,919,33);Controls.Add(panel);
                var number=new Label{Text=(i+1).ToString()};number.SetBounds(1,4,26,23);panel.Controls.Add(number);
                for(int j=0;j<2;j++)
                {
                    int k=2*i+j,x=30+j*439;
                    var path=paths[k]=new TextBox();
                    path.SetBounds(x,2,350,25);panel.Controls.Add(path);
                    path.TextChanged+=delegate{ResetResults();};
                    var browse=new Button{Text=Ui.T("Browse…"),FlatStyle=FlatStyle.Flat,BackColor=Output.Interior};
                    browse.FlatAppearance.BorderSize=0;browse.SetBounds(x+356,1,77,27);
                    browse.Click+=delegate{Browse(k);};panel.Controls.Add(browse);
                }
            }
            run.Text=Ui.T("Compare and save…");run.SetBounds(18,262,192,35);
            run.Enabled=false;run.FlatStyle=FlatStyle.Flat;run.BackColor=Output.Teal;run.ForeColor=Color.White;run.FlatAppearance.BorderSize=0;
            run.EnabledChanged+=delegate{run.BackColor=run.Enabled?Output.Teal:Output.Interior;};
            run.BackColor=Output.Interior;
            run.Click+=Compare;Controls.Add(run);
            summary.AutoEllipsis=true;summary.SetBounds(223,266,714,32);
            summary.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;summary.ForeColor=Output.Teal;Controls.Add(summary);
            table.SetBounds(18,311,919,268);table.Anchor=summary.Anchor|AnchorStyles.Bottom;
            table.ReadOnly=true;table.AllowUserToAddRows=table.AllowUserToDeleteRows=table.RowHeadersVisible=false;
            table.DefaultCellStyle.FormatProvider=Ui.Russian?CultureInfo.GetCultureInfo("ru-RU"):CultureInfo.InvariantCulture;
            table.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;
            table.BackgroundColor=Output.Interior;table.BorderStyle=BorderStyle.None;
            table.GridColor=Color.White;table.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(239,245,249);
            table.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            table.ColumnHeadersHeight=34;table.EnableHeadersVisualStyles=false;
            table.ColumnHeadersDefaultCellStyle.BackColor=Output.Ink;table.ColumnHeadersDefaultCellStyle.ForeColor=Color.White;
            table.SelectionMode=DataGridViewSelectionMode.FullRowSelect;
            foreach(string header in new[]{"Case","Kind","Value","Unit","Last |Δ|","Fine peak","Δ / peak %","ID","Node","Prior |Δ|","Trend"})
                table.Columns.Add("C"+table.Columns.Count,Ui.T(header));
            for(int i=4;i<=6;i++)
            {
                table.Columns[i].ValueType=typeof(double);
                table.Columns[i].DefaultCellStyle.Format=i==6?"0.##":"G6";
                table.Columns[i].FillWeight=130;
            }
            table.Columns[9].ValueType=typeof(double);
            table.Columns[9].DefaultCellStyle.Format="G6";
            table.Columns[9].FillWeight=130;
            table.Columns[9].DisplayIndex=4;
            table.Columns[10].DisplayIndex=6;
            foreach(int k in new[]{0,3,7,8})table.Columns[k].FillWeight=68;
            Controls.Add(table);
            var foot=new Label{Text=Ui.T("Maxima use adjacent runs and can move. ID and node refer to the last pair. Percentages use the last group peak. See study.md for all steps. Smaller differences alone do not prove convergence.")};
            foot.SetBounds(18,594,920,57);foot.Anchor=AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right;Controls.Add(foot);
            count.ValueChanged+=delegate{ResetResults();};
            ResetResults();
        }
        void ResetResults()
        {
            int n=(int)count.Value;
            for(int i=0;i<entries.Length;i++)entries[i].Visible=i<n;
            run.Top=124+34*n;summary.Top=run.Top+5;
            table.Top=run.Top+46;table.Height=ClientSize.Height-79-table.Top;
            table.Rows.Clear();summary.Text="";
            table.Columns[9].Visible=table.Columns[10].Visible=n>2;
            run.Enabled=paths.Take(2*n).All(t=>t.Text.Trim().Length!=0);
        }
        void Browse(int i)
        {
            bool solver=i%2==1;
            using(var dlg=new OpenFileDialog{Title=solver?Ui.T("Select the original solver TXT"):Ui.T("Select refinement.txt in the export"),
                Filter=solver?Ui.T("LIRA solver (*.txt)|*.txt"):Ui.T("Export settings|refinement.txt")})
            {
                if(solver)dlg.InitialDirectory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments),"LIRA SAPR","LIRA SAPR 2024","Data");
                if(dlg.ShowDialog(this)==DialogResult.OK)paths[i].Text=solver?dlg.FileName:Path.GetDirectoryName(dlg.FileName);
            }
        }
        internal int ShowExample()
        {
            count.Value=3;
            foreach(var field in paths)field.Clear();
            using(var file=GetType().Assembly.GetManifestResourceStream("beams-summary.csv"))
            using(var reader=new StreamReader(file))
            {
                int rowCount=Fill(reader.ReadToEnd().Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries));
                summary.Text=Ui.T("Example   /   beams.lira.txt   /   0.60 → 0.40 → 0.25 m   /   744 values per mesh");
                return rowCount;
            }
        }
        internal int LoadSummary(string dir)
        {
            var trend=Path.Combine(dir,"trend.csv");
            return Fill(File.ReadLines(File.Exists(trend)?trend:Path.Combine(dir,"summary.csv")));
        }
        internal void ShowResults(string dir)
        {
            int n=LoadSummary(dir);
            summary.Text=Ui.F("Comparison saved   /   {0} groups   /   {1}",n,dir);
        }
        internal CompareForm(Series series):this()
        {
            count.Value=series.Items.Count;
            for(int i=0;i<series.Items.Count;i++)
            {
                paths[i*2].Text=series.Items[i].Folder;
                paths[i*2+1].Text=series.Items[i].SolverPath;
            }
            ShowResults(series.Report);
        }
        int Fill(System.Collections.Generic.IEnumerable<string> lines)
        {
            table.Rows.Clear();
            foreach(var line in lines.Skip(1))
            {
                var a=line.Split(',');
                bool multi=a.Length==17;
                table.Columns[9].Visible=table.Columns[10].Visible=multi;
                int row=table.Rows.Add(a[0],Ui.T(a[1]),a[2],Ui.T(a[3].Replace("tf_m","tf·m")),double.Parse(a[5],CultureInfo.InvariantCulture),
                    double.Parse(a[6],CultureInfo.InvariantCulture),a[7]==""?null:(object)double.Parse(a[7],CultureInfo.InvariantCulture),a[8],a[9],
                    multi?(object)double.Parse(a[12],CultureInfo.InvariantCulture):null,multi?Ui.T(a[13]):"");
                if(multi)
                {
                    var cell=table.Rows[row].Cells[10];
                    cell.Style.ForeColor=a[13]=="larger"?Color.FromArgb(174,65,10):Output.Teal;
                    cell.ToolTipText=Ui.F("Previous maximum at ID {0}, node {1}",a[14],a[15]);
                }
            }
            table.ClearSelection();
            return table.Rows.Count;
        }
        void Compare(object sender,EventArgs e)
        {
            using(var save=new SaveFileDialog{Title=Ui.T("Name a new comparison folder"),FileName="Mesh-comparison",AddExtension=false,OverwritePrompt=false})
            {
                if(save.ShowDialog(this)!=DialogResult.OK)return;
                try
                {
                    table.Rows.Clear();summary.Text="";UseWaitCursor=true;run.Enabled=false;
                    var p=paths.Take(2*(int)count.Value).Select(t=>t.Text.Trim().Trim('"')).ToArray();
                    Study.Run(p,save.FileName);
                    ShowResults(save.FileName);
                }
                catch(Exception ex){Ui.Error(this,ex,"Comparison stopped");}
                finally{UseWaitCursor=false;run.Enabled=true;}
            }
        }
    }
}
