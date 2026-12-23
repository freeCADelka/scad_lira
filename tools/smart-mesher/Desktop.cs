using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("Smart Mesher")]
[assembly: AssemblyProduct("SCAD LIRA Structural Engineering Toolbox")]
[assembly: AssemblyVersion("0.31.0.0")]
[assembly: AssemblyFileVersion("0.31.0.0")]

namespace SmartMesher
{
    internal sealed class Viewport : Panel
    {
        public Grid Mesh;
        public bool AssemblyMode;
        public bool ShowField;
        public int Level;
        Grid Floor {get{return Mesh.Floors[Level];}}
        public Action<string> Status;
        Rectangle view;
        Cell focus;
        public EdgeRun Run;
        public Action<Cell> PickEdge;
        public void ZoomToEdge()
        {
            if(Run==null || AssemblyMode || Mesh==null)return;
            var pts=Run.Highlighted.Points();
            double cx=pts.Average(p=>p[0]),cy=pts.Average(p=>p[1]);
            double span=Math.Max(pts.Max(p=>p[0])-pts.Min(p=>p[0]),pts.Max(p=>p[1])-pts.Min(p=>p[1]));
            double w=Floor.Us.Last()-Floor.Us[0],h=Floor.ViewTop-Floor.ViewBottom;
            int width=Width-48,height=Height-48;
            if(width<=0 || height<=0)return;
            double scale=Math.Min(width/w,height/h);
            double f=Math.Min(24,Math.Max(1,Math.Min(width,height)/(7*span*scale)));
            width=(int)(width*f);height=(int)(height*f);
            scale=Math.Min(width/w,height/h);
            view=new Rectangle((int)((Width-width)*.5-(cx-Floor.Us[0]-w*.5)*scale),
                (int)((Height-height)*.5+(cy-Floor.ViewBottom-h*.5)*scale),width,height);
            focus=null;Invalidate();
        }
        public Viewport()
        {
            DoubleBuffered=true;BackColor=Color.White;
            Resize+=delegate{Fit();};
            MouseDoubleClick+=delegate{Fit();};
            MouseMove+=HoverCell;
            MouseClick+=delegate(object sender,MouseEventArgs e)
            {
                if(e.Button==MouseButtons.Left && Run!=null && PickEdge!=null && !AssemblyMode)
                {
                    HoverCell(sender,e);PickEdge(focus);
                }
            };
            MouseWheel+=Zoom;
            MouseEnter+=delegate{Focus();};
            MouseLeave+=delegate
            {
                if(focus==null)return;
                focus=null;Invalidate();
                if(Status!=null)Status(null);
            };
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
            if(Floor.Input.Paved!=null || Floor.CornerBlocks)cell=Floor.Cells.FirstOrDefault(c=>c.Shape.Contains(p.X,p.Y) && c.Contains(p.X,p.Y));
            else if(i>=0 && i<Floor.Nx)
            {
                if(Floor.LocalMode || Floor.Repair!=null)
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
            Status(cell==null?null:
                ShowField && Floor.Field!=null?Floor.Field.Describe(cell.Id-1):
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
                else Output.Draw(e.Graphics,Floor,view,focus,Run,ShowField);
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
        readonly CheckBox refine=new CheckBox(),local=new CheckBox(),repair=new CheckBox();
        readonly CheckBox direction=new CheckBox{Name="AutoDirection",Checked=true};
        readonly CheckBox cross=new CheckBox{Name="CrossField"};
        readonly CheckBox showField=new CheckBox{Name="ShowField"};
        const string CrossLine=@"(?im)^[ \t]*cross-field[ \t]*(?=#|\r?$)";
        void SyncField()
        {
            bool fitted=mode=="plan" && System.Text.RegularExpressions.Regex.IsMatch(plan.Text,
                @"(?im)^[ \t]*(contour|wall-face|pier-face|column-face)[ \t]");
            cross.Visible=fitted;
            direction.Visible=mode=="plan" && !fitted;
            cross.Checked=fitted && System.Text.RegularExpressions.Regex.IsMatch(plan.Text,CrossLine);
        }
        bool impliedRepair,manualRepair;
        void SyncDirection()
        {
            SyncField();
            bool active=mode=="plan" && direction.Checked;
            if(active && !impliedRepair){manualRepair=repair.Checked;repair.Checked=true;}
            if(!active && impliedRepair)repair.Checked=manualRepair;
            impliedRepair=active;
            repair.Enabled=!active;
        }
        string mode="plan",file;
        static readonly string Example=ReadExample();

        static string ReadExample(string name="local.mesh")
        {
            using(var r=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name)))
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
        readonly Button inspect=new Button(),zoomEdge=new Button();
        readonly Panel edgeBar=new Panel();
        readonly Label edgeTitle=new Label(),edgeDetail=new Label();
        EdgeRun[] edges;
        readonly Button nextFlag=new Button{Name="NextWarning"};
        EdgeRun.Warning[] warnings;
        int edgeIndex,warningIndex=-1;
        internal void StepWarning(int direction)
        {
            if(warnings==null || warnings.Length==0)return;
            int n=warningIndex<0?(direction>0?0:warnings.Length-1):
                (warningIndex+direction+warnings.Length)%warnings.Length;
            SelectEdge(warnings[n].Edge,n);
            canvas.ZoomToEdge();
        }
        void MakeInspector(Panel right)
        {
            inspect.Name="InspectEdges";
            ButtonAt(right,inspect,"Inspect edges",right.Width-174,10,158,delegate
            {
                if(canvas.AssemblyMode)ToggleView(null,null);
                if(edges==null)OpenEdges();else CloseEdges();
            },false);
            inspect.Anchor=AnchorStyles.Top|AnchorStyles.Right;
            edgeBar.SetBounds(14,right.Height-145,right.Width-28,92);
            edgeBar.Anchor=status.Anchor;edgeBar.BackColor=Color.FromArgb(242,246,250);
            edgeBar.Visible=false;right.Controls.Add(edgeBar);
            edgeTitle.SetBounds(11,14,edgeBar.Width-243,27);
            edgeDetail.SetBounds(11,43,edgeBar.Width-243,31);
            foreach(var label in new[]{edgeTitle,edgeDetail})
            {
                label.Anchor=summary.Anchor;label.AutoEllipsis=true;
                label.TextAlign=ContentAlignment.MiddleLeft;edgeBar.Controls.Add(label);
            }
            edgeTitle.Font=new Font(Font.FontFamily,10,FontStyle.Bold);
            var previous=new Button{Name="PreviousEdge"};var next=new Button{Name="NextEdge"};
            ButtonAt(edgeBar,previous,"←",edgeBar.Width-224,7,42,delegate{SelectEdge(edgeIndex-1);},false);
            ButtonAt(edgeBar,next,"→",edgeBar.Width-177,7,42,delegate{SelectEdge(edgeIndex+1);},false);
            zoomEdge.Name="ZoomEdge";
            ButtonAt(edgeBar,zoomEdge,"Zoom to FE",edgeBar.Width-129,7,118,delegate{canvas.ZoomToEdge();},true);
            ButtonAt(edgeBar,nextFlag,"Next flagged FE   F8",edgeBar.Width-224,48,213,delegate{StepWarning(1);},false);
            previous.Anchor=next.Anchor=zoomEdge.Anchor=nextFlag.Anchor=inspect.Anchor;
            KeyPreview=true;
            KeyDown+=delegate(object sender,KeyEventArgs e)
            {
                if(e.KeyCode!=Keys.F8 || e.Control || e.Alt || edges==null)return;
                StepWarning(e.Shift?-1:1);
                e.SuppressKeyPress=true;
            };
            canvas.PickEdge=cell=>
            {
                if(edges==null || cell==null || !cell.Border)return;
                // Click again on a corner to cycle between its two exposed sides.
                for(int d=1;d<=edges.Length;d++)
                {
                    int i=(edgeIndex+d)%edges.Length;
                    if(edges[i].Cells.Contains(cell)){if(i!=edgeIndex || warningIndex>=0)SelectEdge(i);break;}
                }
            };
        }
        void OpenEdges()
        {
            edges=EdgeRun.Ranked(Current.Floors[canvas.Level]);
            warnings=EdgeRun.Warnings(edges).ToArray();
            nextFlag.Enabled=warnings.Length!=0;
            canvas.Height=edgeBar.Top-canvas.Top-5;
            edgeBar.Visible=true;
            SelectEdge(0);
        }
        void CloseEdges()
        {
            edges=null;warnings=null;warningIndex=-1;canvas.Run=null;
            edgeBar.Visible=false;
            canvas.Height=status.Top-canvas.Top-3;
            inspect.Text=Ui.T("Inspect edges");
            if(Current!=null)UpdateStatus();
            canvas.Fit();
        }
        void SelectEdge(int index,int flag=-1)
        {
            if(canvas.Run!=null)canvas.Run.Selected=null;
            warningIndex=flag;
            edgeIndex=(index+edges.Length)%edges.Length;
            canvas.Run=edges[edgeIndex];
            if(flag>=0)canvas.Run.Selected=warnings[flag].Cell;
            DescribeEdge();
            canvas.Fit();
        }
        void DescribeEdge()
        {
            var run=canvas.Run;
            if(run==null)return;
            inspect.Text=Ui.T("Close inspection");
            edgeTitle.ForeColor=run.Quality.Flags==0?Color.FromArgb(100,50,175):Color.FromArgb(188,49,26);
            if(warningIndex>=0)
            {
                var cell=run.Selected;
                string reason=cell.AngleFlag?(cell.RatioFlag?"Angles and ratio":"Cell angles"):"Edge length ratio";
                edgeTitle.Text=Ui.F("Warning {0}/{1}    •    FE {2}    •    {3}",warningIndex+1,warnings.Length,cell.Id,Ui.T(reason));
                edgeDetail.Text=Ui.F("Edge {0} {1}    /    {2:0.##}° to {3:0.##}°    /    Ratio {4:0.000}",
                    edgeIndex+1,run.Face,cell.MinAngle,cell.MaxAngle,cell.Ratio);
                status.Text=Ui.T("Shift+F8 for previous    /    Arrows for edge runs    /    See edge-warnings.csv");
                return;
            }
            edgeTitle.Text=Ui.F("Edge {0}/{1}    {2}    •    {5:0.###} m    •    FE {3}    •    {4} flagged",edgeIndex+1,edges.Length,
                run.Face,run.WorstId,run.Quality.Flags,run.Length);
            edgeDetail.Text=Ui.F("{0} cells    /    Max ratio {1:0.000}    /    Max angle error {2:0.##}°",
                run.Quality.Count,run.Quality.Ratio,run.Quality.Angle);
            status.Text=Ui.T("Click a boundary cell to select its edge. Double-click to fit the plan.");
            var repairInfo=Current.Floors[canvas.Level].Repair;
            if(repairInfo!=null)
            {
                var old=repairInfo.Previous(run);
                status.Text=repairInfo.RolledBack?Ui.T("Verification failed. The original mesh was restored."):
                    Ui.F("Flags {0} → {1}    /    Ratio {2:0.000} → {3:0.000}    /    Angle error {4:0.##}° → {5:0.##}°",
                    old.Flags,run.Quality.Flags,old.Ratio,run.Quality.Ratio,old.Angle,run.Quality.Angle);
            }
        }
        public Desk()
        {
            AutoScaleMode=AutoScaleMode.None;
            Font=new Font("Segoe UI",10);ForeColor=Output.Ink;BackColor=Color.White;
            Text="Smart Mesher 0.31.0   |   SCAD LIRA Toolbox";StartPosition=FormStartPosition.CenterScreen;
            ClientSize=new Size(1140,710); MinimumSize=new Size(1070,665);
            var top=new Panel{Dock=DockStyle.Top,Height=66,BackColor=Output.Ink,ForeColor=Color.White};
            var brand=Caption(top,"Smart Mesher",20,0,254,64);
            brand.Font=new Font(Font.FontFamily,18,FontStyle.Bold);
            var tag=Caption(top,"0.31.0",254,0,64,64);
            var adaptive=new Button{Name="AdaptiveRefinement"};
            ButtonAt(top,adaptive,"Adaptive mesh…",323,15,211,delegate{
                using(var dlg=new AdaptiveForm())dlg.ShowDialog(this);
            },false);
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
            ButtonAt(left,new Button{Name="FaceExample"},"Footprints",197,56,123,delegate{
                step.Text=Ui.F("{0:0.00}",.20);
                UsePlan(ReadExample("faces.mesh"),"Support footprints");
            },false);
            source.SetBounds(18,58,178,30);source.TextAlign=ContentAlignment.MiddleLeft;source.AutoEllipsis=true;
            source.ForeColor=Output.Teal;left.Controls.Add(source);
            plan.SetBounds(18,98,302,left.Height-458);plan.Multiline=true;plan.WordWrap=true;
            plan.ScrollBars=ScrollBars.Vertical;plan.Font=new Font("Consolas",9.75f);
            plan.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Bottom;
            plan.MaxLength=2000000;left.Controls.Add(plan);
            hint.SetBounds(18,left.Height-354,304,70);hint.Anchor=AnchorStyles.Left|AnchorStyles.Bottom;
            hint.Font=new Font(Font.FontFamily,9.25f);left.Controls.Add(hint);
            direction.SetBounds(18,left.Height-286,310,30);
            direction.Anchor=AnchorStyles.Left|AnchorStyles.Bottom;
            captions.Add(direction,"Auto direction and corners");
            direction.Text=Ui.T(captions[direction]);
            direction.CheckedChanged+=delegate{SyncDirection();InvalidateModel(null,null);};
            left.Controls.Add(direction);
            cross.SetBounds(18,left.Height-286,310,30);cross.Anchor=direction.Anchor;
            captions.Add(cross,"Cross field alignment");cross.Text=Ui.T(captions[cross]);
            cross.Click+=delegate{
                if(cross.Checked)plan.AppendText(Environment.NewLine+"cross-field"+Environment.NewLine);
                else plan.Text=System.Text.RegularExpressions.Regex.Replace(plan.Text,CrossLine,"");
            };
            left.Controls.Add(cross);
            refine.SetBounds(18,left.Height-256,304,31);
            refine.Text=Ui.T("Extra refinement at supports");
            refine.Anchor=AnchorStyles.Left|AnchorStyles.Bottom;
            refine.CheckedChanged+=InvalidateModel;
            left.Controls.Add(refine);
            local.SetBounds(18,left.Height-225,304,30);
            local.Text=Ui.T("Local grading at supports and joints");
            local.Anchor=refine.Anchor;
            local.CheckedChanged+=delegate
            {
                if(local.Checked)refine.Checked=true;
                refine.Enabled=!local.Checked && mode!="demo";
                InvalidateModel(null,null);
            };
            left.Controls.Add(local);
            repair.Name="RepairEdges";repair.SetBounds(18,left.Height-195,310,30);
            repair.Anchor=refine.Anchor;repair.CheckedChanged+=InvalidateModel;
            captions.Add(repair,"Improve mesh along edges and openings");
            repair.Text=Ui.T(captions[repair]);left.Controls.Add(repair);
            var target=Caption(left,"Target spacing (m)",18,left.Height-155,175,29);
            target.Anchor=AnchorStyles.Left|AnchorStyles.Bottom;
            step.SetBounds(202,left.Height-153,118,30);step.Text=Ui.F("{0:0.00}",0.6);step.Anchor=target.Anchor;left.Controls.Add(step);
            var build=new Button();
            ButtonAt(left,build,"Build mesh",18,left.Height-111,302,Build,true);
            ButtonAt(left,export,"Export checked files…",18,left.Height-62,302,Save,false);
            build.Anchor=export.Anchor=target.Anchor;
            summary.SetBounds(21,8,right.Width-204,43);summary.Font=new Font(Font.FontFamily,11,FontStyle.Bold);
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
            showField.SetBounds(right.Width-155,52,145,35);showField.Anchor=toggle.Anchor;
            captions.Add(showField,"Show field");showField.Text=Ui.T(captions[showField]);
            showField.CheckedChanged+=delegate{canvas.ShowField=showField.Checked;canvas.Invalidate();};
            right.Controls.Add(showField);
            status.SetBounds(20,right.Height-50,right.Width-40,41);status.TextAlign=ContentAlignment.MiddleLeft;
            status.Anchor=AnchorStyles.Left|AnchorStyles.Bottom|AnchorStyles.Right;
            status.ForeColor=Output.Teal;right.Controls.Add(status);
            canvas.Status=s=>
            {
                if(s!=null)status.Text=s;
                else if(canvas.Run!=null)DescribeEdge();
                else if(Current!=null && Current.Repair!=null)RepairStatus();
                else status.Text=Ui.T("Wheel to zoom   /   Double-click to fit");
            };
            MakeInspector(right);
            step.TextChanged+=InvalidateModel;plan.TextChanged+=InvalidateModel;
            plan.TextChanged+=delegate{SyncField();};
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
                DescribeEdge();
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
            if(edges!=null)OpenEdges();
            canvas.Fit();
        }
        void RepairStatus()
        {
            if(Current.Repair==null)return;
            if(Current.Input.Direction!=null && !Current.Repair.RolledBack)
            {
                var r=Current.Repair;
                status.Text=Ui.F("U {0:0.##}°    /    Boundary flags {1} → {2} → {3}    /    See corners.csv",
                    Current.Input.Angle,r.Before,r.FirstPass,r.After);
                return;
            }
            var floors=canvas.AssemblyMode?Current.Floors.AsEnumerable():Current.Floors.Skip(canvas.Level).Take(1);
            status.Text=Current.Repair.RolledBack?Ui.T("Verification failed. The original mesh was restored."):
                Ui.F("Boundary runs improved {0}   /   Flagged cells {1} → {2}   /   See edge-repair.csv",
                    floors.Sum(f=>f.Repair.Changed),floors.Sum(f=>f.Repair.Before),floors.Sum(f=>f.Repair.After));
        }
        void UpdateStatus()
        {
            toggle.Text=Ui.T(canvas.AssemblyMode?"Plan view":"3D joints");
            if(canvas.AssemblyMode)
            {
                status.Text=Ui.F("{0} level(s)   /   Green walls   •   Dark column axes   /   Wheel to zoom",Current.Floors.Count);
                RepairStatus();
                return;
            }
            var f=Current.Floors[canvas.Level];
            status.Text=Ui.F("Z = {0:0.###} m   /   {1} quads   /   {2:0.###} m²   /   {3} support cells   /   {4} review flags",
                f.Input.Z,f.Cells.Count,f.Area,f.Cells.Count(c=>c.Support),f.Cells.Count(c=>c.Review));
            if(Current.Split>0)status.Text=Ui.F("Nested subdivision   /   {0} divisions per source edge   /   Check contacts.csv",Current.Split);
            if(Current.JunctionStudy!=null)status.Text=Ui.F("Local patches {0}/{1}   /   Joints improved {2}   /   FE change {3}   /   See junctions.csv",
                Current.Floors.Sum(a=>a.Applied),Current.Floors.Sum(a=>a.Patches.Count),Current.JunctionStudy.Gains,Current.JunctionStudy.ElementDelta);
            RepairStatus();
        }
        void ToggleView(object sender,EventArgs e)
        {
            if(edges!=null)CloseEdges();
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
            if(edges!=null)CloseEdges();
            inspect.Enabled=false;
            invalid=false;series.Enabled=false;
            if(mode=="plan" && planLabel!=null)source.Text=Ui.T(planLabel);
            toggle.Visible=false;canvas.AssemblyMode=false;toggle.Text=Ui.T("3D joints");
            showField.Visible=false;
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
                SyncDirection();
                Plan p;
                if(mode=="demo")
                {
                    using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("beams.lira.txt"))
                    using(var reader=new BinaryReader(stream))
                        p=Plan.Import(ScadLira.Reader.ReadBytes(reader.ReadBytes((int)stream.Length),ScadLira.Dialect.Lira));
                }
                else p=mode=="plan"?Plan.Parse(plan.Text,direction.Checked):Plan.Load(file,mode);
                local.Enabled=p.Paved==null && !p.Members.Stacked;
                repair.Enabled=local.Enabled && !impliedRepair;
                if(p.Members.Stacked)repair.Checked=false;
                if(!local.Enabled)local.Checked=false;
                refine.Enabled=p.Paved==null && p.Floors.Count==1 && !p.Members.Stacked && !local.Checked;
                refine.Text=Ui.T(p.Paved!=null?"Automatic corner grading":p.Members.Stacked?"Nested subdivision of existing rows":"Extra refinement at supports");
                if(!refine.Enabled)refine.Checked=true;
                var g=Grid.Build(p,ScadLira.Numbers.D(step.Text.Trim()),refine.Checked,local.Checked,repair:repair.Checked);
                UpdateDescription(g);
                series.Enabled=true;
                canvas.Mesh=g;canvas.Fit();export.Enabled=inspect.Enabled=true;
                toggle.Visible=p.Members.Contacts.Count>0;
                showField.Visible=g.Field!=null;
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
                refine.Text=Ui.T(p.Paved!=null?"Automatic corner grading":p.Members.Stacked?"Nested subdivision of existing rows":"Extra refinement at supports");
                if(mode=="plan" && p.Direction!=null)
                    source.Text=Ui.F("Automatic U axis   /   {0:0.###}° from X",p.Angle);
                else if(mode=="plan" && p.Paved!=null && p.Paved.HasFaces)
                {
                    source.Text=Ui.T("Support footprints");
                    hint.Text=Ui.T("Blue outlines are fitted faces. Edit sizes in metres and angles in degrees. Add restraints and loads separately.");
                }
                else if(mode=="plan" && p.Paved!=null)source.Text=Ui.T("Fitted contour and bearing bands");
                else if(mode=="plan")source.Text=Ui.T(planLabel);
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
