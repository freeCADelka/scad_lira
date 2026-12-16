using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using System.Globalization;
using ScadLira;

namespace SmartMesher
{
    internal sealed class ImpactForm : Form
    {
        readonly DataGridView table=new DataGridView();
        readonly ComboBox cases=new ComboBox();
        readonly string[][] data;
        readonly string[] caseNumbers;
        readonly Label detail=new Label();
        internal ImpactForm(Series pair=null)
        {
            string[] lines;
            if(pair==null)
            {
                using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("repair-values.csv"))
                using(var reader=new StreamReader(stream))
                    lines=reader.ReadToEnd().Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
            }
            else lines=pair.ImpactRows;
            data=lines.Skip(1).Select(a=>a.Split(',')).ToArray();
            Text="Smart Mesher   /   "+Ui.T("Perimeter repair impact");
            StartPosition=FormStartPosition.CenterParent;AutoScaleMode=AutoScaleMode.None;
            ClientSize=new Size(1044,624);MinimumSize=new Size(1018,540);
            Font=new Font("Segoe UI",10);ForeColor=Output.Ink;BackColor=Color.White;
            var header=new Label{Dock=DockStyle.Top,Height=54,BackColor=Output.Ink,ForeColor=Color.White,
                TextAlign=ContentAlignment.MiddleLeft,Font=new Font(Font.FontFamily,15,FontStyle.Bold),
                Text="   "+Ui.T("Perimeter repair impact")};
            Controls.Add(header);
            var source=new Label{ForeColor=Output.Teal,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
            source.SetBounds(18,62,808,35);source.Anchor=AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Right;
            source.Text=pair==null?Ui.T("Solved example   /   repair-test.lira.txt   /   0.60 m   /   87 moved nodes   /   279 paired values"):
                Ui.F("Step {0} m   /   {1} moved nodes   /   {2} paired values",pair.Items[0].Step,pair.Moved,data.Sum(r=>int.Parse(r[4])));
            Controls.Add(source);
            cases.DropDownStyle=ComboBoxStyle.DropDownList;cases.Name="CaseFilter";
            cases.SetBounds(840,66,184,30);cases.Anchor=AnchorStyles.Top|AnchorStyles.Right;
            cases.Items.Add(Ui.T("All load cases"));
            caseNumbers=data.Select(row=>row[0]).Distinct().ToArray();
            foreach(var k in caseNumbers)cases.Items.Add(Ui.F("Load case {0}",k));
            Controls.Add(cases);
            table.SetBounds(18,106,1008,391);
            table.Anchor=source.Anchor|AnchorStyles.Bottom;
            table.AllowUserToAddRows=table.AllowUserToDeleteRows=table.RowHeadersVisible=false;
            table.ReadOnly=true;table.MultiSelect=false;table.SelectionMode=DataGridViewSelectionMode.FullRowSelect;
            table.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;
            table.EnableHeadersVisualStyles=false;table.GridColor=Color.White;
            table.BorderStyle=BorderStyle.None;table.BackgroundColor=Output.Interior;
            table.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(239,245,249);
            table.ColumnHeadersDefaultCellStyle.BackColor=Output.Ink;
            table.ColumnHeadersDefaultCellStyle.ForeColor=Color.White;
            table.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            table.ColumnHeadersHeight=39;table.RowTemplate.Height=27;
            table.DefaultCellStyle.FormatProvider=Ui.Russian?CultureInfo.GetCultureInfo("ru-RU"):CultureInfo.InvariantCulture;
            int[] widths={51,80,85,58,119,119,112,110,102,53,53};
            foreach(string heading in new[]{"Case","Kind","Value","Unit","Before","After","Max |Δ|","Prior peak","Δ / peak %","ID","Node"})
            {
                int i=table.Columns.Add("C"+table.Columns.Count,Ui.T(heading));
                var col=table.Columns[i];col.SortMode=DataGridViewColumnSortMode.NotSortable;
                col.FillWeight=widths[i];
                if(i>=4 && i<=8)
                {
                    col.ValueType=typeof(double);
                    col.DefaultCellStyle.Format=i==8?"G5":"G6";
                    col.DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleRight;
                }
            }
            Controls.Add(table);
            detail.Name="SignedChange";detail.SetBounds(18,501,1008,38);detail.ForeColor=Output.Teal;
            detail.TextAlign=ContentAlignment.MiddleLeft;detail.AutoEllipsis=true;
            detail.Anchor=AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right;Controls.Add(detail);
            var foot=new Label{BackColor=Color.FromArgb(242,246,250),TextAlign=ContentAlignment.MiddleLeft,Padding=new Padding(9),
                Text=Ui.T("Before and after show the same location at the largest absolute change in each group. Percentages use the peak before repair. This is a fixed-spacing comparison of source node translations and member ends.")};
            foot.SetBounds(18,540,1008,70);foot.Anchor=detail.Anchor;Controls.Add(foot);
            cases.SelectedIndexChanged+=delegate{RefreshRows();};
            table.CurrentCellChanged+=delegate{ShowDelta();};
            cases.SelectedIndex=0;
        }
        void RefreshRows()
        {
            table.Rows.Clear();
            foreach(var r in data)
            {
                if(cases.SelectedIndex>0 && r[0]!=caseNumbers[cases.SelectedIndex-1])continue;
                int index=table.Rows.Add(r[0],Ui.T(r[1]),r[2],Ui.T(r[3].Replace("tf_m","tf·m")),
                    Numbers.D(r[10]),Numbers.D(r[11]),Numbers.D(r[5]),Numbers.D(r[6]),r[7]==""?null:(object)Numbers.D(r[7]),r[8],r[9]);
                table.Rows[index].Tag=r;
            }
            ShowDelta();
        }
        void ShowDelta()
        {
            var row=table.CurrentRow;
            if(row==null || row.Tag==null){detail.Text="";return;}
            var r=(string[])row.Tag;
            detail.Text=Ui.F("After − before   {0:G7} {1}    /    {2} matched values    /    Source ID {3}, node {4}",
                Numbers.D(r[11])-Numbers.D(r[10]),Ui.T(r[3].Replace("tf_m","tf·m")),r[4],r[8],r[9]);
        }
    }
}
