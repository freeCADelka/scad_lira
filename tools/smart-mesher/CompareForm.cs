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
        readonly NumericUpDown limit=LimitBox();
        readonly Label decision=new Label{Name="Decision"};
        Choice demo;
        internal static NumericUpDown LimitBox()
        {
            return new NumericUpDown{Name="Limit",Minimum=.01M,Maximum=100,DecimalPlaces=2,
                Value=(decimal)Choice.DefaultLimit,Increment=.5M};
        }
        readonly NumericUpDown count=new NumericUpDown{Name="Meshes",Minimum=2,Maximum=Study.Limit,Value=3};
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
                Dock=DockStyle.Left,Width=430,TextAlign=ContentAlignment.MiddleLeft,Font=new Font(Font.FontFamily,15,FontStyle.Bold)};
            banner.Controls.Add(head);
            var pct=new Label{Text=Ui.T("Change limit (%)"),ForeColor=Color.White,TextAlign=ContentAlignment.MiddleRight};
            pct.SetBounds(436,12,164,29);banner.Controls.Add(pct);
            limit.SetBounds(610,14,92,26);banner.Controls.Add(limit);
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
            decision.SetBounds(18,562,920,43);
            decision.Anchor=AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right;
            decision.Font=new Font(Font.FontFamily,10,FontStyle.Bold);Controls.Add(decision);
            var foot=new Label{Text=Ui.T("The table shows adjacent steps. Selection checks every pair from the candidate onward and needs two finer meshes. The limit is a screening setting. Review local results separately.")};
            foot.SetBounds(18,608,920,48);foot.Anchor=AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right;Controls.Add(foot);
            count.ValueChanged+=delegate{ResetResults();};
            limit.ValueChanged+=delegate{
                if(demo==null)ResetResults();
                else{demo.SetLimit((double)limit.Value);demo.Evaluate();ShowDecision(demo);}
            };
            ResetResults();
        }
        void ResetResults()
        {
            demo=null;decision.Text="";
            int n=(int)count.Value;
            for(int i=0;i<entries.Length;i++)entries[i].Visible=i<n;
            run.Top=124+34*n;summary.Top=run.Top+5;
            table.Top=run.Top+46;table.Height=ClientSize.Height-109-table.Top;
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
            // The built-in example runs the same screen as a live study, offline.
            var choice=new Choice(true,(double)limit.Value);
            ScadLira.Model source;
            using(var stream=GetType().Assembly.GetManifestResourceStream("beams.lira.txt"))
            using(var reader=new BinaryReader(stream))
                source=ScadLira.Reader.ReadBytes(reader.ReadBytes((int)stream.Length),ScadLira.Dialect.Lira);
            string[][] raw;
            using(var file=GetType().Assembly.GetManifestResourceStream("beams-values.tsv"))
            using(var reader=new StreamReader(file))
                raw=reader.ReadToEnd().Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
                    .Skip(1).Select(line=>line.Split('\t')).ToArray();
            var sets=new Sample[3][];
            var steps=new[]{.60,.40,.25};
            for(int i=0;i<3;i++)
            {
                sets[i]=raw.Select(a=>new Sample(int.Parse(a[0]),a[1],int.Parse(a[2]),int.Parse(a[3]),
                    int.Parse(a[2]),0,a[4],a[5],double.Parse(a[6+i],CultureInfo.InvariantCulture))).ToArray();
                choice.Add(new Priority(Grid.Build(Plan.Import(source),steps[i])),sets[i]);
            }
            choice.Evaluate();ShowDecision(choice);
            summary.Text=Ui.T("Example   /   beams.lira.txt   /   0.60 → 0.40 → 0.25 m   /   744 values per mesh");
            demo=choice;
            return Fill(Study.Trend(Comparison.Compare(sets[0],sets[1],source,TextWriter.Null),
                                    Comparison.Compare(sets[1],sets[2],source,TextWriter.Null)));
        }
        void ShowDecision(Choice choice)
        {
            decision.ForeColor=choice.Pick<0?Color.FromArgb(174,65,10):Output.Teal;
            decision.Text=choice.Message(true);
        }
        internal int LoadSummary(string dir)
        {
            var trend=Path.Combine(dir,"trend.csv");
            return Fill(File.ReadLines(File.Exists(trend)?trend:Path.Combine(dir,"summary.csv")));
        }
        internal void ShowResults(string dir,Choice choice)
        {
            int n=LoadSummary(dir);ShowDecision(choice);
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
            limit.Value=(decimal)series.Decision.Limit;
            ShowResults(series.Report,series.Decision);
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
                    table.Rows.Clear();decision.Text=summary.Text="";UseWaitCursor=true;run.Enabled=false;
                    var p=paths.Take(2*(int)count.Value).Select(t=>t.Text.Trim().Trim('"')).ToArray();
                    var choice=new Choice(true,(double)limit.Value);
                    Study.Run(p,save.FileName,choice);
                    ShowResults(save.FileName,choice);
                }
                catch(Exception ex){Ui.Error(this,ex,"Comparison stopped");}
                finally{UseWaitCursor=false;run.Enabled=true;}
            }
        }
    }
}
