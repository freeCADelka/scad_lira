using System;
using System.IO;
using System.Drawing;
using System.Threading;
using System.Diagnostics;
using System.Windows.Forms;
using System.Globalization;
using System.Linq;

namespace ScadLira
{
    internal sealed class MainForm : Form
    {
        static readonly Color Ink=Color.FromArgb(22,42,64), Sea=Color.FromArgb(0,105,107),
            Mist=Color.FromArgb(239,244,248), Slate=Color.FromArgb(67,89,112), Rust=Color.FromArgb(158,55,26);
        readonly TextBox source=new TextBox(),target=new TextBox(),details=new TextBox();
        readonly ComboBox direction=new ComboBox(),mode=new ComboBox();
        readonly CheckBox native=new CheckBox();
        readonly DataGridView grid=new DataGridView();
        readonly Panel files=new Panel();
        Button run,results;
        Label state,summary,destination;
        bool busy;
        string report;

        static void Set(Control parent,Control c,int x,int y,int w,int h,string text)
        {
            c.SetBounds(x,y,w,h);c.Text=text;parent.Controls.Add(c);
        }
        static Label Title(Control parent,string text,int x,int y,int w,int h,float size,Color color,bool bold)
        {
            var c=new Label {ForeColor=color,Font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular),
                TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
            Set(parent,c,x,y,w,h,text);
            return c;
        }
        static Button ButtonAt(Control parent,string text,int x,int y,int w,int h,Color bg,Color fg,EventHandler click)
        {
            var b=new Button {BackColor=bg,ForeColor=fg,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,
                Font=new Font("Segoe UI",10,FontStyle.Bold),UseVisualStyleBackColor=false};
            b.FlatAppearance.BorderSize=0;
            b.Click+=click;Set(parent,b,x,y,w,h,text);return b;
        }
        static void Stretch(Control c,bool both)
        {
            c.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top|(both?AnchorStyles.Bottom:0);
        }
        static void RightEdge(Control c) { c.Anchor=AnchorStyles.Top|AnchorStyles.Right; }
        bool IsCompare { get {return mode.SelectedIndex==1;} }
        Dialect From { get {return direction.SelectedIndex==0?Dialect.Scad:Dialect.Lira;} }

        public MainForm()
        {
            SuspendLayout();
            Text="SCAD  /  LIRA   •   Model exchange";
            AutoScaleMode=AutoScaleMode.Font;Font=new Font("Segoe UI",10);
            StartPosition=FormStartPosition.CenterScreen;
            ClientSize=new Size(956,706);MinimumSize=new Size(885,720);
            BackColor=Mist;ForeColor=Ink;
            var top=new Panel {BackColor=Ink};
            Set(this,top,0,0,956,80,"");Stretch(top,false);
            Title(top,"SCAD   /   LIRA",24,9,335,37,18,Color.White,true);
            Title(top,"Structural model exchange     •     Static loads",26,44,570,23,10,Color.FromArgb(178,209,221),false);
            RightEdge(ButtonAt(top,"File guide",800,21,130,38,Color.FromArgb(43,69,92),Color.White,Guide));
            files.BackColor=Color.White;Set(this,files,23,97,910,248,"");Stretch(files,false);
            Title(files,"Direction",20,11,190,20,9,Slate,true);
            Title(files,"Operation",375,11,180,20,9,Slate,true);
            direction.DropDownStyle=mode.DropDownStyle=ComboBoxStyle.DropDownList;
            direction.AccessibleName="Direction";mode.AccessibleName="Operation";
            direction.Items.AddRange(new[] {"SCAD Office   →   LIRA-SAPR","LIRA-SAPR   →   SCAD Office"});
            mode.Items.AddRange(new[] {"Convert and verify","Compare two exports"});
            Set(files,direction,20,36,330,30,"");Set(files,mode,375,36,257,30,"");
            direction.SelectedIndex=mode.SelectedIndex=0;
            Title(files,"Source TXT",20,83,109,29,10,Ink,true);
            destination=Title(files,"Save TXT",20,130,109,29,10,Ink,true);
            Set(files,source,132,84,641,30,"");Set(files,target,132,131,641,30,"");
            Stretch(source,false);Stretch(target,false);
            source.AccessibleName="Source archive";target.AccessibleName="Target archive";
            foreach (var t in new[]{source,target})
            {
                t.AllowDrop=true;
                t.DragEnter+=delegate(object sender,DragEventArgs e) {
                    if(e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect=DragDropEffects.Copy;
                };
                t.DragDrop+=delegate(object sender,DragEventArgs e) {
                    var fn=(string[])e.Data.GetData(DataFormats.FileDrop);
                    if (fn.Length==1) ((TextBox)sender).Text=fn[0];
                };
            }
            RightEdge(ButtonAt(files,"Browse…",785,80,105,32,Mist,Ink,delegate {Browse(true);}));
            RightEdge(ButtonAt(files,"Browse…",785,127,105,32,Mist,Ink,delegate {Browse(false);}));
            Set(files,native,20,180,510,28,"Also save a .lir file with installed LIRA-SAPR 2024");
            Title(files,"Units     m    /    cm for bar sections    /    tf",21,209,525,24,9,Slate,false);
            run=ButtonAt(files,"Convert and verify",650,184,240,45,Sea,Color.White,Start);RightEdge(run);
            AcceptButton=run;
            state=Title(this,"Load verification",25,353,210,41,13,Ink,true);
            summary=Title(this,"Choose a text export or drop it in the source field.",238,354,512,40,9.7f,Slate,false);
            Stretch(summary,false);
            results=ButtonAt(this,"Show report",782,358,150,33,Color.White,Sea,Reveal);
            RightEdge(results);results.Enabled=false;
            grid.ReadOnly=true;grid.RowHeadersVisible=false;grid.AllowUserToAddRows=false;
            grid.AllowUserToDeleteRows=false;grid.AllowUserToResizeRows=false;grid.MultiSelect=false;
            grid.SelectionMode=DataGridViewSelectionMode.FullRowSelect;grid.EnableHeadersVisualStyles=false;
            grid.BackgroundColor=Color.White;grid.BorderStyle=BorderStyle.None;
            grid.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.ColumnHeadersHeight=34;grid.RowTemplate.Height=29;
            grid.ColumnHeadersDefaultCellStyle.BackColor=Ink;grid.ColumnHeadersDefaultCellStyle.ForeColor=Color.White;
            grid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(209,235,234);
            grid.DefaultCellStyle.SelectionForeColor=Ink;grid.GridColor=Mist;grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
            grid.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(248,250,251);
            grid.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;
            Set(this,grid,23,397,910,181,"");Stretch(grid,true);
            string[] headings={"Case","Loads in / out","Fx  (tf)","Fy  (tf)","Fz  (tf)","ΔFz  (tf)","Status"};
            for(int i=0;i<headings.Length;i++)
            {
                int n=grid.Columns.Add("C"+i,headings[i]);grid.Columns[n].FillWeight=i==0?160:i==1?112:91;
                grid.Columns[n].SortMode=DataGridViewColumnSortMode.NotSortable;
            }
            details.Multiline=true;details.ReadOnly=true;details.ScrollBars=ScrollBars.Vertical;
            details.BackColor=Color.White;details.ForeColor=Slate;details.BorderStyle=BorderStyle.FixedSingle;
            Set(this,details,23,589,910,79,"Reports compare both model files by load case, application point, axis and magnitude.\r\n"+
                "For a separate check, re-export the target model and select Compare two exports.");
            details.Anchor=AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right;
            var footer=Title(this,"Text archives only    •    Review solver settings and combinations before design use.",25,674,882,23,9,Slate,false);
            footer.Anchor=AnchorStyles.Bottom|AnchorStyles.Left;
            source.TextChanged+=delegate {Suggest();};
            target.TextChanged+=delegate {ResetStatus();};
            direction.SelectedIndexChanged+=delegate {Suggest();};
            mode.SelectedIndexChanged+=delegate {Suggest();};
            FormClosing+=delegate(object sender,FormClosingEventArgs e) {if (busy) e.Cancel=true;};
            ResumeLayout(true);
        }

        void ResetStatus()
        {
            if (busy) return;
            results.Enabled=false;grid.Rows.Clear();
            state.Text="Load verification";state.ForeColor=Ink;
            summary.Text=IsCompare?"Select exports from both applications.":"Files stay on this computer.";
            details.Text="The CSV includes global force and moment totals and the first 200 differences.";
        }

        void Suggest()
        {
            ResetStatus();
            destination.Text=IsCompare?"Second TXT":"Save TXT";
            native.Enabled=!IsCompare && From==Dialect.Scad;
            if (!native.Enabled) native.Checked=false;
            run.Text=IsCompare?"Compare loads":"Convert and verify";
            try
            {
                target.Text=IsCompare || source.Text.Length==0?"":Path.ChangeExtension(source.Text,From==Dialect.Scad?"lira.txt":"scad.txt");
            }
            catch(ArgumentException) { target.Clear(); }
        }

        void Browse(bool first)
        {
            using (FileDialog dlg=first||IsCompare?(FileDialog)new OpenFileDialog():new SaveFileDialog())
            {
                dlg.Filter="Text archives (*.txt)|*.txt";dlg.DefaultExt="txt";dlg.AddExtension=true;
                dlg.Title=first?"Open source export":IsCompare?"Open second export":"Save as a new text file";
                if (!first && !IsCompare) dlg.FileName=target.Text;
                if (dlg.ShowDialog(this)==DialogResult.OK) (first?source:target).Text=dlg.FileName;
            }
        }

        void Start(object sender,EventArgs e)
        {
            if (busy) return;
            string a=source.Text.Trim(),b=target.Text.Trim();
            if (a.Length==0 || b.Length==0)
            {
                state.Text="Choose files";state.ForeColor=Rust;
                details.Text="Select the source TXT and the destination or comparison TXT first.";
                return;
            }
            bool compare=IsCompare,saveNative=native.Checked;var from=From;
            string csv=b+(compare?".comparison.csv":".audit.csv");
            if (compare)
            {
                using (var d=new SaveFileDialog {Filter="CSV report|*.csv",FileName=csv,Title="Choose a new report file"})
                {
                    if (d.ShowDialog(this)!=DialogResult.OK)return;
                    csv=d.FileName;
                }
            }
            ResetStatus();busy=true;files.Enabled=false;state.Text="Checking…";summary.Text="Reading archive and verifying loads…";
            var worker=new Thread(delegate() {
                Audit audit=null;string error=null;
                try
                {
                    audit=Exchange.Run(compare,from,a,b,csv);
                    if (saveNative && audit.Passed) NativeLira.Import(b);
                }
                catch(Exception ex) {error=ex.Message;}
                BeginInvoke(new Action(delegate {
                    busy=false;files.Enabled=true;
                    if (audit==null)
                    {
                        state.Text="Stopped";state.ForeColor=Rust;
                        summary.Text="Conversion or verification could not complete.";
                        details.Text=error;return;
                    }
                    report=audit.ReportPath;results.Enabled=true;
                    state.Text=error!=null?"TXT only":audit.State;
                    state.ForeColor=error==null && audit.Passed && audit.Count>0 ? Sea:Rust;
                    summary.Text=audit.Nodes+" nodes   /   "+audit.Elements+" elements   /   "+audit.Count+" loads   /   "+audit.IssueCount+" differences";
                    foreach (var r in audit.Cases)
                    {
                        int n=grid.Rows.Add(r.Id+"   "+r.Name,r.Before+" / "+r.After,Num(r.Source[0]),Num(r.Source[1]),Num(r.Source[2]),
                            Num(r.Target[2]-r.Source[2]),!r.Match?"DIFF":r.Before==0?"EMPTY":r.Local>0?"LOCAL*":"MATCH");
                        if (!r.Match) grid.Rows[n].DefaultCellStyle.ForeColor=Rust;
                    }
                    grid.ClearSelection();
                    string label=!audit.Passed?"Review differences in the CSV.":compare?"Compared the supplied exports.":
                        saveNative && error==null?"Saved TXT and LIR. Match applies to TXT only.":"Saved and re-read the TXT archive.";
                    details.Text=string.Join("\r\n",new[]{error,label,"Report: "+report}.Where(s=>s!=null).Concat(audit.Issues).Concat(audit.Warnings));
                }));
            });
            worker.SetApartmentState(ApartmentState.STA);worker.Start();
        }
        static string Num(double n) {return n.ToString("G8",CultureInfo.InvariantCulture);}
        void Reveal(object sender,EventArgs e)
        {
            if (File.Exists(report)) Process.Start("explorer.exe","/select,\""+report+"\"");
        }
        void Guide(object sender,EventArgs e)
        {
            MessageBox.Show(this,"1. Export a text archive in SCAD Office, or the solver input TXT in LIRA-SAPR. Choose m, cm and tf.\r\n\r\n"+
                "2. Choose the source program and a new TXT filename. Only supported static sections are converted. "+
                "Binary SPR and LIR input requires a text export first.\r\n\r\n"+
                "3. Import the verified TXT in the destination program. The optional native save needs LIRA-SAPR 2024 with no open documents.\r\n\r\n"+
                "4. Export the imported model again and use Compare two exports. Check the CSV, local axes, self-weight and combinations before use.",
                "File guide",MessageBoxButtons.OK,MessageBoxIcon.Information);
        }
    }
}
