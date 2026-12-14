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
        readonly TextBox[] paths=new TextBox[4];
        readonly Label summary=new Label();
        readonly DataGridView table=new DataGridView();
        readonly Button run=new Button();

        public CompareForm()
        {
            Text="Smart Mesher   /   Compare LIRA results";
            Font=new Font("Segoe UI",10);ForeColor=Output.Ink;BackColor=Color.White;
            AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.CenterParent;
            ClientSize=new Size(956,658);MinimumSize=new Size(900,600);
            var banner=new Panel{Height=54,Width=ClientSize.Width,Dock=DockStyle.Top,BackColor=Output.Ink};
            Controls.Add(banner);
            var head=new Label{Text="   Compare two solved meshes",BackColor=Output.Ink,ForeColor=Color.White,
                Dock=DockStyle.Left,Width=560,TextAlign=ContentAlignment.MiddleLeft,Font=new Font(Font.FontFamily,15,FontStyle.Bold)};
            banner.Controls.Add(head);
            var example=new Button{Text="Show solved example",FlatStyle=FlatStyle.Flat,BackColor=Output.Teal,ForeColor=Color.White};
            example.SetBounds(ClientSize.Width-220,10,200,34);example.Anchor=AnchorStyles.Top|AnchorStyles.Right;
            example.FlatAppearance.BorderSize=0;example.Click+=delegate{ShowExample();};
            banner.Controls.Add(example);
            var intro=new Label{Text="Use two exports from one original model. For each run, select refinement.txt and the matching solver TXT in LIRA's Data folder."};
            intro.SetBounds(18,65,913,41);Controls.Add(intro);
            string[] names={"Coarse export","Coarse solver TXT","Fine export","Fine solver TXT"};
            for(int i=0;i<names.Length;i++)
            {
                int k=i,y=107+i*37;
                var label=new Label{Text=names[i]};label.SetBounds(18,y+4,147,25);Controls.Add(label);
                var path=paths[i]=new TextBox();
                path.SetBounds(166,y,666,25);path.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top;Controls.Add(path);
                path.TextChanged+=delegate{table.Rows.Clear();summary.Text="";run.Enabled=paths.All(t=>t!=null && t.Text.Trim().Length!=0);};
                var browse=new Button{Text="Browse…",FlatStyle=FlatStyle.Flat,BackColor=Output.Interior};
                browse.FlatAppearance.BorderSize=0;browse.SetBounds(844,y-1,93,28);browse.Anchor=AnchorStyles.Top|AnchorStyles.Right;
                browse.Click+=delegate{Browse(k);};Controls.Add(browse);
            }
            run.Text="Compare and save…";run.SetBounds(18,262,192,35);
            run.Enabled=false;run.FlatStyle=FlatStyle.Flat;run.BackColor=Output.Teal;run.ForeColor=Color.White;run.FlatAppearance.BorderSize=0;
            run.EnabledChanged+=delegate{run.BackColor=run.Enabled?Output.Teal:Output.Interior;};
            run.BackColor=Output.Interior;
            run.Click+=Compare;Controls.Add(run);
            summary.AutoEllipsis=true;summary.SetBounds(223,266,714,32);
            summary.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;summary.ForeColor=Output.Teal;Controls.Add(summary);
            table.SetBounds(18,311,919,268);table.Anchor=summary.Anchor|AnchorStyles.Bottom;
            table.ReadOnly=true;table.AllowUserToAddRows=table.AllowUserToDeleteRows=table.RowHeadersVisible=false;
            table.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;
            table.BackgroundColor=Output.Interior;table.BorderStyle=BorderStyle.None;
            table.GridColor=Color.White;table.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(239,245,249);
            table.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            table.ColumnHeadersHeight=34;table.EnableHeadersVisualStyles=false;
            table.ColumnHeadersDefaultCellStyle.BackColor=Output.Ink;table.ColumnHeadersDefaultCellStyle.ForeColor=Color.White;
            table.SelectionMode=DataGridViewSelectionMode.FullRowSelect;
            foreach(string header in new[]{"Case","Kind","Value","Unit","Max |Δ|","Fine peak","Δ / peak %","Source ID","Node"})
                table.Columns.Add("C"+table.Columns.Count,header);
            for(int i=4;i<=6;i++)
            {
                table.Columns[i].ValueType=typeof(double);
                table.Columns[i].DefaultCellStyle.Format=i==6?"0.##":"G6";
                table.Columns[i].FillWeight=130;
            }
            Controls.Add(table);
            var foot=new Label{Text="Each row shows the largest absolute difference and its location. Percentages use the peak absolute value in the fine group. Check samples.csv for signed values. Two meshes alone cannot establish convergence."};
            foot.SetBounds(18,594,920,57);foot.Anchor=AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right;Controls.Add(foot);
        }
        void Browse(int i)
        {
            bool solver=i%2==1;
            using(var dlg=new OpenFileDialog{Title=solver?"Select the original solver TXT":"Select refinement.txt in the export",
                Filter=solver?"LIRA solver (*.txt)|*.txt":"Export settings|refinement.txt"})
            {
                if(solver)dlg.InitialDirectory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments),"LIRA SAPR","LIRA SAPR 2024","Data");
                if(dlg.ShowDialog(this)==DialogResult.OK)paths[i].Text=solver?dlg.FileName:Path.GetDirectoryName(dlg.FileName);
            }
        }
        internal int ShowExample()
        {
            foreach(var field in paths)field.Clear();
            using(var file=GetType().Assembly.GetManifestResourceStream("beams-summary.csv"))
            using(var reader=new StreamReader(file))
            {
                int count=Fill(reader.ReadToEnd().Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries));
                summary.Text="Example   /   beams.lira.txt   /   0.60 and 0.40 m   /   744 paired values";
                return count;
            }
        }
        internal int LoadSummary(string dir)
        {
            return Fill(File.ReadLines(Path.Combine(dir,"summary.csv")));
        }
        int Fill(System.Collections.Generic.IEnumerable<string> lines)
        {
            table.Rows.Clear();
            foreach(var line in lines.Skip(1))
            {
                var a=line.Split(',');
                table.Rows.Add(a[0],a[1],a[2],a[3].Replace("tf_m","tf·m"),double.Parse(a[5],CultureInfo.InvariantCulture),
                    double.Parse(a[6],CultureInfo.InvariantCulture),a[7]==""?null:(object)double.Parse(a[7],CultureInfo.InvariantCulture),a[8],a[9]);
            }
            table.ClearSelection();
            return table.Rows.Count;
        }
        void Compare(object sender,EventArgs e)
        {
            using(var save=new SaveFileDialog{Title="Name a new comparison folder",FileName="Mesh-comparison",AddExtension=false,OverwritePrompt=false})
            {
                if(save.ShowDialog(this)!=DialogResult.OK)return;
                try
                {
                    table.Rows.Clear();summary.Text="";UseWaitCursor=true;run.Enabled=false;
                    var p=paths.Select(t=>t.Text.Trim().Trim('"')).ToArray();
                    string message=Comparison.Run(p[0],p[1],p[2],p[3],save.FileName);
                    LoadSummary(save.FileName);summary.Text=message+"   "+save.FileName;
                }
                catch(Exception ex){MessageBox.Show(this,ex.Message,"Comparison stopped",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
                finally{UseWaitCursor=false;run.Enabled=true;}
            }
        }
    }
}
