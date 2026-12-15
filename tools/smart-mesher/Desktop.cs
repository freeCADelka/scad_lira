using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("Smart Mesher")]
[assembly: AssemblyProduct("SCAD LIRA Structural Engineering Toolbox")]
[assembly: AssemblyVersion("0.8.0.0")]
[assembly: AssemblyFileVersion("0.8.0.0")]

namespace SmartMesher
{
    internal sealed class Viewport : Panel
    {
        public Grid Mesh;
        public bool AssemblyMode;
        public int Level;
        Grid Floor {get{return Mesh.Floors[Level];}}
        public Action<string> Status;
        Rectangle view;
        Cell focus;
        public Viewport()
        {
            DoubleBuffered=true;BackColor=Color.White;
            Resize+=delegate{Fit();};
            MouseDoubleClick+=delegate{Fit();};
            MouseMove+=HoverCell;
            MouseWheel+=Zoom;
            MouseEnter+=delegate{Focus();};
        }
        public void Fit()
        {
            view=ClientRectangle;view.Inflate(-24,-24);focus=null;Invalidate();
        }
        void Zoom(object sender,MouseEventArgs e)
        {
            if(Mesh==null)return;
            double f=e.Delta>0?1.3:1/1.3;
            if(view.Width*f>Width*24)return;
            if(view.Width*f<=Width-48){Fit();return;}
            view=new Rectangle((int)(e.X+(view.X-e.X)*f),(int)(e.Y+(view.Y-e.Y)*f),
                (int)(view.Width*f),(int)(view.Height*f));
            Invalidate();
        }
        static int Slot(double[] a,double x)
        {
            int k=Array.BinarySearch(a,x);
            return k<0?~k-1:k;
        }
        void HoverCell(object sender,MouseEventArgs e)
        {
            if(Mesh==null || AssemblyMode || view.Width<=0 || view.Height<=0)return;
            var p=Output.Local(Floor,view,e.Location);
            int i=Slot(Floor.Us,p.X),j=Slot(Floor.Vs,p.Y);
            Cell cell=null;
            if(i>=0 && i<Floor.Nx)
            {
                if(Floor.LocalMode)
                {
                    for(int col=Math.Max(0,i-1);col<=Math.Min(Floor.Nx-1,i+1) && cell==null;col++)
                        for(int row=0;row<Floor.Ny;row++)
                        {
                            var test=Floor.Map[col,row];
                            if(test!=null && test.Contains(p.X,p.Y)){cell=test;break;}
                        }
                }
                else if(Floor.Input.Outline==null){if(j>=0 && j<Floor.Ny)cell=Floor.Map[i,j];}
                else for(int row=0;row<Floor.Ny;row++)
                {
                    var c=Floor.Map[i,row];
                    if(c!=null && c.Contains(p.X,p.Y)){cell=c;break;}
                }
            }
            if(cell==focus)return;
            focus=cell;
            Status(cell==null?Ui.T("Wheel to zoom   /   Double-click to fit"):
                Ui.F("FE {0}   /   {1}   /   {2:0.####} m²   /   min {3:0.#}°   /   ratio {4:0.00}   /   J {5:0.000}",
                cell.Id,Ui.T(cell.Zone),cell.Area,cell.MinAngle,cell.Ratio,cell.Scaled));
            Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if(Mesh!=null && view.Width>0 && view.Height>0)
            {
                if(AssemblyMode)AssemblyView.Draw(e.Graphics,Mesh,view);
                else Output.Draw(e.Graphics,Floor,view,focus);
            }
            else TextRenderer.DrawText(e.Graphics,Ui.T("Build the mesh to preview the current input"),Font,ClientRectangle,
                Color.SlateGray,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
        }
    }

    internal sealed class Desk : Form
    {
        readonly TextBox plan=new TextBox(),step=new TextBox();
        readonly Viewport canvas=new Viewport();
        readonly Label summary=new Label(),status=new Label(),hint=new Label(),source=new Label();
        readonly Button export=new Button(),series=new Button(),language=new Button();
        readonly System.Collections.Generic.Dictionary<Control,string> captions=new System.Collections.Generic.Dictionary<Control,string>();
        bool updating,invalid;
        string planLabel;
        readonly Button toggle=new Button();
        readonly ComboBox levels=new ComboBox();
        readonly CheckBox refine=new CheckBox(),local=new CheckBox();
        string mode="plan",file;
        static readonly string Example=ReadExample();

        static string ReadExample()
        {
            using(var r=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("local.mesh")))
                return r.ReadToEnd().Replace("\r","").Replace("\n",Environment.NewLine);
        }
        Label Caption(Control host,string name,int x,int y,int w,int h)
        {
            var c=new Label{Text=Ui.T(name),TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
            captions.Add(c,name);c.SetBounds(x,y,w,h);host.Controls.Add(c);return c;
        }
        void ButtonAt(Panel host,Button b,string name,int x,int y,int w,EventHandler action,bool active)
        {
            b.SetBounds(x,y,w,37); captions.Add(b,name);b.Text=Ui.T(name);b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderSize=0;
            b.BackColor=active?Output.Teal:Color.FromArgb(218,230,240);b.ForeColor=active?Color.White:Output.Ink;
            b.Cursor=Cursors.Hand;b.Click+=action;host.Controls.Add(b);
        }
        public Desk()
        {
            AutoScaleMode=AutoScaleMode.None;
            Font=new Font("Segoe UI",10);ForeColor=Output.Ink;BackColor=Color.White;
            Text="Smart Mesher 0.8.0   |   SCAD LIRA Toolbox";StartPosition=FormStartPosition.CenterScreen;
            ClientSize=new Size(1140,710); MinimumSize=new Size(1070,665);
            var top=new Panel{Dock=DockStyle.Top,Height=66,BackColor=Output.Ink,ForeColor=Color.White};
            var brand=Caption(top,"Smart Mesher",20,0,254,64);
            brand.Font=new Font(Font.FontFamily,18,FontStyle.Bold);
            var tag=Caption(top,"SCAD LIRA    /    PREVIEW  0.8.0",255,0,230,64);
            tag.ForeColor=Color.FromArgb(175,213,233);
            top.Width=ClientSize.Width;
            ButtonAt(top,language,"EN → RU",top.Width-502,15,99,ChangeLanguage,false);
            language.Name="Language";language.AccessibleName="Русский / English";
            language.Anchor=AnchorStyles.Top|AnchorStyles.Right;
            ButtonAt(top,series,"Mesh series…",top.Width-392,15,154,delegate{
                using(var dialog=new SeriesForm(Current))dialog.ShowDialog(this);
            },false);
            series.Anchor=language.Anchor;
            var compare=new Button();
            ButtonAt(top,compare,"Compare LIRA results…",top.Width-227,15,206,delegate{
                using(var dlg=new CompareForm())dlg.ShowDialog(this);
            },true);
            compare.Anchor=AnchorStyles.Top|AnchorStyles.Right;
            var left=new Panel{Dock=DockStyle.Left,Width=340,BackColor=Color.FromArgb(242,246,250)};
            var right=new Panel{Dock=DockStyle.Fill};
            Controls.Add(right);Controls.Add(left);Controls.Add(top);
            left.Height=right.Height=ClientSize.Height-top.Height;
            right.Width=ClientSize.Width-left.Width;
            ButtonAt(left,new Button(),"Open file…",18,16,94,Open,false);
            ButtonAt(left,new Button(),"Plan",119,16,71,delegate{local.Checked=true;UsePlan(Example,"Local grading  /  U–V");},false);
            ButtonAt(left,new Button(),"Three levels",197,16,123,delegate{UseLevels();},false);
            source.SetBounds(18,58,306,30);source.TextAlign=ContentAlignment.MiddleLeft;source.AutoEllipsis=true;
            source.ForeColor=Output.Teal;left.Controls.Add(source);
            plan.SetBounds(18,92,302,left.Height-392);plan.Multiline=true;plan.WordWrap=true;
            plan.ScrollBars=ScrollBars.Vertical;plan.Font=new Font("Consolas",9.75f);
            plan.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Bottom;
            plan.MaxLength=2000000;left.Controls.Add(plan);
            hint.SetBounds(18,left.Height-294,304,70);hint.Anchor=AnchorStyles.Left|AnchorStyles.Bottom;
            hint.Font=new Font(Font.FontFamily,9.25f);left.Controls.Add(hint);
            refine.SetBounds(18,left.Height-226,304,31);
            refine.Text=Ui.T("Extra refinement at supports");
            refine.Anchor=AnchorStyles.Left|AnchorStyles.Bottom;
            refine.CheckedChanged+=InvalidateModel;
            left.Controls.Add(refine);
            local.SetBounds(18,left.Height-195,304,30);
            local.Text=Ui.T("Local grading at supports and joints");
            local.Anchor=refine.Anchor;
            local.CheckedChanged+=delegate
            {
                if(local.Checked)refine.Checked=true;
                refine.Enabled=!local.Checked && mode!="demo";
                InvalidateModel(null,null);
            };
            left.Controls.Add(local);
            var target=Caption(left,"Target spacing (m)",18,left.Height-155,175,29);
            target.Anchor=AnchorStyles.Left|AnchorStyles.Bottom;
            step.SetBounds(202,left.Height-153,118,30);step.Text=Ui.F("{0:0.00}",0.6);step.Anchor=target.Anchor;left.Controls.Add(step);
            var build=new Button();
            ButtonAt(left,build,"Build mesh",18,left.Height-111,302,Build,true);
            ButtonAt(left,export,"Export checked files…",18,left.Height-62,302,Save,false);
            build.Anchor=export.Anchor=target.Anchor;
            summary.SetBounds(21,8,right.Width-42,43);summary.Font=new Font(Font.FontFamily,11,FontStyle.Bold);
            summary.TextAlign=ContentAlignment.MiddleLeft;summary.AutoEllipsis=true;
            summary.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            right.Controls.Add(summary);
            string[] labels={"Perimeter","Support","Span","Review"};
            var palette=new[]{Output.Edge,Output.Supported,Output.Interior,Output.Alert};
            for(int i=0;i<4;i++)
            {
                var square=new Panel{BackColor=palette[i]};square.SetBounds(22+i*101,65,14,14);
                right.Controls.Add(square);Caption(right,labels[i],41+i*101,56,83,31);
            }
            levels.DropDownStyle=ComboBoxStyle.DropDownList;
            levels.SetBounds(right.Width-297,59,162,28);
            levels.Anchor=AnchorStyles.Right|AnchorStyles.Top;
            levels.SelectedIndexChanged+=delegate
            {
                if(updating || canvas.Mesh==null || levels.SelectedIndex<0)return;
                if(levels.SelectedIndex==0)
                {
                    if(!canvas.AssemblyMode)ToggleView(null,null);
                    return;
                }
                canvas.Level=levels.SelectedIndex-1;
                if(canvas.AssemblyMode)ToggleView(null,null);
                ShowFloor();
            };
            right.Controls.Add(levels);
            canvas.SetBounds(0,90,right.Width,right.Height-143);
            canvas.Anchor=summary.Anchor|AnchorStyles.Bottom;
            right.Controls.Add(canvas);
            ButtonAt(right,toggle,"3D joints",right.Width-122,51,106,ToggleView,false);
            toggle.Anchor=AnchorStyles.Right|AnchorStyles.Top;
            status.SetBounds(20,right.Height-50,right.Width-40,41);status.TextAlign=ContentAlignment.MiddleLeft;
            status.Anchor=AnchorStyles.Left|AnchorStyles.Bottom|AnchorStyles.Right;
            status.ForeColor=Output.Teal;right.Controls.Add(status);canvas.Status=s=>status.Text=s;
            step.TextChanged+=InvalidateModel;plan.TextChanged+=InvalidateModel;
            UseLevels();
        }
        void ChangeLanguage(object sender,EventArgs e)
        {
            Ui.Russian=!Ui.Russian;
            if(step.Text=="0.60" || step.Text=="0,60")
            {
                updating=true;
                try{step.Text=Ui.F("{0:0.00}",0.6);}
                finally{updating=false;}
            }
            foreach(var pair in captions)pair.Key.Text=Ui.T(pair.Value);
            local.Text=Ui.T("Local grading at supports and joints");
            if(mode=="demo")source.Text=Ui.T("Three levels  /  LIRA TXT example");
            else if(mode=="plan")source.Text=Ui.T(planLabel);
            ShowHint();
            if(Current!=null)
            {
                UpdateDescription(Current);
                UpdateStatus();
            }
            else
            {
                summary.Text=Ui.T(invalid?"Check input":"Input changed");
                status.Text=Ui.T("Rebuild before exporting.");
                refine.Text=Ui.T("Extra refinement at supports");
            }
            canvas.Invalidate();
            try{Ui.Save();}
            catch(Exception ex){Ui.Error(this,ex,"Language changed for this session only");}
        }
        void ShowHint()
        {
            hint.Text=Ui.T(mode=="plan"?
                "Edit the plan in metres. Walls and columns guide the mesh only. Add physical supports and loads in your solver.":
                "Select an elevation for a plan. Green lines mark wall joints. Brown lines show beams. Check loads after export.");
        }
        internal void UseLevels()
        {
            mode="demo";file=null;local.Checked=false;source.Text=Ui.T("Three levels  /  LIRA TXT example");
            plan.ReadOnly=true;
            Build(null,null);
        }
        internal void ShowFloor()
        {
            UpdateStatus();
            canvas.Fit();
        }
        void UpdateStatus()
        {
            toggle.Text=Ui.T(canvas.AssemblyMode?"Plan view":"3D joints");
            if(canvas.AssemblyMode)
            {
                status.Text=Ui.F("{0} level(s)   /   Green walls   •   Dark column axes   /   Wheel to zoom",Current.Floors.Count);
                return;
            }
            var f=Current.Floors[canvas.Level];
            status.Text=Ui.F("Z = {0:0.###} m   /   {1} quads   /   {2:0.###} m²   /   {3} support cells   /   {4} review flags",
                f.Input.Z,f.Cells.Count,f.Area,f.Cells.Count(c=>c.Support),f.Cells.Count(c=>c.Review));
            if(Current.Split>0)status.Text=Ui.F("Nested subdivision   /   {0} divisions per source edge   /   Check contacts.csv",Current.Split);
            if(Current.JunctionStudy!=null)status.Text=Ui.F("Local patches {0}/{1}   /   Joints improved {2}   /   FE change {3}   /   See junctions.csv",
                Current.Floors.Sum(a=>a.Applied),Current.Floors.Sum(a=>a.Patches.Count),Current.JunctionStudy.Gains,Current.JunctionStudy.ElementDelta);
        }
        void ToggleView(object sender,EventArgs e)
        {
            canvas.AssemblyMode=!canvas.AssemblyMode;
            UpdateStatus();
            canvas.Fit();
            if(canvas.AssemblyMode)
            {
                levels.SelectedIndex=0;

            }
            else
            {
                levels.SelectedIndex=canvas.Level+1;
                ShowFloor();
            }
        }
        void InvalidateModel(object sender,EventArgs e)
        {
            if(updating)return;
            invalid=false;series.Enabled=false;
            toggle.Visible=false;canvas.AssemblyMode=false;toggle.Text=Ui.T("3D joints");
            canvas.Mesh=null;canvas.Fit();export.Enabled=false;canvas.Level=0;
            levels.Visible=false;levels.Items.Clear();
            summary.Text=Ui.T("Input changed");status.Text=Ui.T("Rebuild before exporting.");
        }
        void UsePlan(string text,string label)
        {
            refine.Enabled=!local.Checked;local.Enabled=true;mode="plan";file=null;plan.ReadOnly=false;planLabel=label;source.Text=Ui.T(label);plan.Text=text;
            ShowHint();
            Build(null,null);
        }
        void Open(object sender,EventArgs e)
        {
            using(var dlg=new OpenFileDialog{Title=Ui.T("Choose the plan or use the file type list to select SCAD or LIRA TXT"),Filter=Ui.T("Local plan (*.mesh)|*.mesh|SCAD archive (*.txt)|*.txt|LIRA archive (*.txt)|*.txt")})
            {
                if(dlg.ShowDialog()!=DialogResult.OK)return;
                try
                {
                    if(dlg.FilterIndex==1)
                    {
                        Plan.Check(new FileInfo(dlg.FileName).Length<=2000000,"The editor accepts up to 2 MB.");
                        UsePlan(File.ReadAllText(dlg.FileName),Path.GetFileName(dlg.FileName));return;
                    }
                    local.Checked=false;mode=dlg.FilterIndex==2?"scad":"lira";file=dlg.FileName;
                    source.Text=mode.ToUpperInvariant()+"  /  "+Path.GetFileName(file);
                    plan.ReadOnly=true;plan.Text=file;
                    hint.Text=Ui.T("Read slab levels and attached walls and bars from the selected TXT archive.");
                    Build(null,null);
                }
                catch(Exception ex){Error(ex);}
            }
        }
        void Error(Exception ex){Ui.Error(this,ex,"Smart Mesher");}
        internal Grid Current {get{return canvas.Mesh;}}
        void Build(object sender,EventArgs e)
        {
            InvalidateModel(null,null);
            try
            {
                UseWaitCursor=true;
                Plan p;
                if(mode=="demo")
                {
                    using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("beams.lira.txt"))
                    using(var reader=new BinaryReader(stream))
                        p=Plan.Import(ScadLira.Reader.ReadBytes(reader.ReadBytes((int)stream.Length),ScadLira.Dialect.Lira));
                }
                else p=mode=="plan"?Plan.Parse(plan.Text):Plan.Load(file,mode);
                local.Enabled=!p.Members.Stacked;
                if(!local.Enabled)local.Checked=false;
                refine.Enabled=p.Floors.Count==1 && !p.Members.Stacked && !local.Checked;
                refine.Text=Ui.T(p.Members.Stacked?"Nested subdivision of existing rows":"Extra refinement at supports");
                if(!refine.Enabled)refine.Checked=true;
                var g=Grid.Build(p,ScadLira.Numbers.D(step.Text.Trim()),refine.Checked,local.Checked);
                UpdateDescription(g);
                series.Enabled=true;
                canvas.Mesh=g;canvas.Fit();export.Enabled=true;
                toggle.Visible=p.Members.Contacts.Count>0;
                levels.Visible=g.Floors.Count>1;
                levels.SelectedIndex=g.Floors.Count>1?0:1;
                UpdateStatus();
            }
            catch(Exception ex){invalid=true;summary.Text=Ui.T("Check input");Error(ex);}
            finally{UseWaitCursor=false;}
        }
        void UpdateDescription(Grid g)
        {
            var p=g.Input;
            updating=true;
            try
            {
                ShowHint();
                refine.Text=Ui.T(p.Members.Stacked?"Nested subdivision of existing rows":"Extra refinement at supports");
                if(mode!="plan")
                {
                    plan.Text=(file==null?"beams.lira.txt":Path.GetFileName(file))+"\r\n\r\n"+
                        Ui.F("{0} slab levels   /   {1} plates\r\n{2} columns   /   {3} wall panels\r\n{6} beams\r\n{4} cases   /   {5} loads\r\n\r\n",
                        g.Floors.Count,p.Floors.Sum(f=>f.Tiles.Count),p.Members.Columns,p.Members.Walls,g.Result.Cases.Count,g.Result.Loads.Count,p.Members.Beams)+
                        Ui.T("    Z (m)    Quads     Area (m²)")+"\r\n"+
                        string.Join("\r\n",g.Floors.Select(f=>Ui.F("{0,9:0.###}{1,9}{2,12:0.###}",f.Input.Z,f.Cells.Count,f.Area)))+
                        "\r\n\r\n"+string.Join("\r\n",p.Original.Notes.Select(Ui.Diagnostic));
                }
                summary.Text=Ui.F("{0} slab quads   |   {1} nodes   |   {2:0.###} m²   |   max ratio {3:0.00}",
                    g.AllCells.Count(),g.Result.Nodes.Count,g.Floors.Sum(f=>f.Area),g.AllCells.Max(c=>c.Ratio));
                int selected=levels.SelectedIndex;
                levels.Items.Clear();
                levels.Items.Add(Ui.T("All levels   /   3D"));
                foreach(var f in g.Floors)levels.Items.Add(Ui.F("Z = {0} m",f.Input.Z));
                levels.SelectedIndex=selected;
            }
            finally{updating=false;}
        }
        void Save(object sender,EventArgs e)
        {
            using(var dlg=new SaveFileDialog{Title=Ui.T("Name a new folder for the mesh and reports"),FileName="Mesh-export",AddExtension=false,OverwritePrompt=false})
            {
                if(dlg.ShowDialog()!=DialogResult.OK)return;
                try
                {
                    UseWaitCursor=true;Output.Export(Current,dlg.FileName);
                    MessageBox.Show(this,Ui.F("Saved mesh.lira.txt, mesh.scad.txt and checks in\r\n{0}\r\n\r\nRead report.md before use.",dlg.FileName),Ui.T("Export complete"));
                }
                catch(Exception ex){Error(ex);}
                finally{UseWaitCursor=false;}
            }
        }
        [STAThread]
        public static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Ui.Load();
            Application.Run(new Desk());
        }
    }
}
