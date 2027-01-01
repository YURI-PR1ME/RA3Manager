using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Diagnostics;
using System.Windows.Forms;
using System.ComponentModel;
using System.Reflection;
using System.Collections.Generic;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

[assembly: AssemblyVersion("3.0.0.0")]
[assembly: AssemblyInformationalVersion("3.0.0-preview.1")]
[assembly: AssemblyTitle("红警 3 综合插件管理器")]
namespace CoronaPack {
    internal sealed class Manager : Form {
        static readonly string[] ThemeIds={"dark","light","transparent"};
        static readonly string[] AccentIds={"gold","blue","green","rose"};
        readonly ToolTip tips=new ToolTip();
        readonly Timer timer=new Timer{Interval=3000};
        readonly Timer layoutTimer=new Timer{Interval=90};
        readonly List<Button> needsGame=new List<Button>();
        readonly Dictionary<string,string> downloads=new Dictionary<string,string>(StringComparer.Ordinal);
        readonly string location=Path.Combine(Engine.Config,"Game.v1.json");
        readonly string appearance=Path.Combine(Engine.Config,UiSettings.FileName);
        UiSettings ui;
        Palette skin;
        float dpi=1f,scale=1f,fontScale=1f;
        Profiles book;
        Deployment game;
        LocationStore locations;
        Catalog catalog;
        Map applied=new Map();
        string selected;
        bool busy,updating,splitDrag;
        Panel banner,strip,list,details,footer;
        SplitGrip splitter;
        Label gameLabel,profileLabel,path,status,summary,count,listTitle,detailsTitle;
        ChoiceBox profiles;
        Button lookButton,locationButton,pluginsButton,refreshButton,chooseButton,
            newButton,copyButton,renameButton,importButton,exportButton,resetButton,logButton,restore,apply;
        int listRowWidth=375,detailsContent=490;
        Map Current { get { return book.Current; } }
        int S(int n) {return (int)Math.Round(n*scale);}
        Font Face(int n,bool bold=false) {
            return new Font("Microsoft YaHei UI",n*fontScale,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
        }
        T Add<T>(Control parent,T c,int x,int y,int w,int h,int size=14,bool bold=false) where T:Control {
            c.Font=Face(size,bold);
            c.SetBounds(S(x),S(y),S(w),S(h));
            parent.Controls.Add(c);
            return c;
        }
        Label LabelAt(Control parent,string text,int x,int y,int w,int h,Color color,int size=14,bool bold=false) {
            return Add(parent,new Label{Text=text,UseMnemonic=false,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,
                ForeColor=color,BackColor=Color.Transparent},x,y,w,h,size,bold);
        }
        Button ButtonAt(Control parent,string text,int x,int y,int w,int h,Action handler,bool primary=false) {
            var b=Add(parent,new Button{Text=text,FlatStyle=FlatStyle.Flat,
                ForeColor=primary?skin.OnPrimary:skin.Ink,BackColor=primary?skin.Primary:skin.Raised,
                Cursor=Cursors.Hand,UseMnemonic=false,UseVisualStyleBackColor=false},x,y,w,h,14,primary);
            b.FlatAppearance.BorderColor=primary?skin.PrimaryBorder:skin.Edge;
            b.FlatAppearance.MouseOverBackColor=primary?skin.PrimaryHover:skin.SecondaryHover;
            b.Paint+=delegate(object sender,PaintEventArgs e) {
                if(b.Enabled) return;
                e.Graphics.Clear(skin.Raised);
                TextRenderer.DrawText(e.Graphics,b.Text,b.Font,b.ClientRectangle,skin.Muted,
                    TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
            };
            b.Click+=delegate {Try(handler);};
            return b;
        }
        void Try(Action task) {
            try {task();}
            catch(Exception ex) {Error(ex);}
        }
        void Error(Exception e) {
            Engine.Log(e.ToString());
            MessageBox.Show(this,e.Message,"操作未完成",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
        bool Confirm(string text) {
            return MessageBox.Show(this,text,Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
        }
        internal Manager() {
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.Manual;
            FormBorderStyle=FormBorderStyle.Sizable;
            MaximizeBox=true;
            MinimizeBox=true;
            Text="红警 3  ·  综合插件管理器";
            DoubleBuffered=true;
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            ui=UiSettings.Load(appearance);
            using(var g=CreateGraphics()) dpi=Math.Max(1f,g.DpiX/96f);
            FormClosing+=delegate(object o,FormClosingEventArgs a) {
                if(busy) {a.Cancel=true;return;}
                SaveWindow();
            };
            FormClosed+=delegate {timer.Dispose();layoutTimer.Dispose();tips.Dispose();};
            timer.Tick+=delegate {if(!busy&&needsGame.Count!=0) RefreshActions();};
            layoutTimer.Tick+=delegate {layoutTimer.Stop();if(!busy)Try(Render);};
            Resize+=delegate {
                if(list==null) return;
                LayoutUi();
                if(!updating&&!busy) ScheduleRender();
            };
            ApplyMetrics();
            BuildUi();
            RestoreWindow();
            Initialize();
            timer.Start();
        }
        void ApplyMetrics() {
            float text=ui.Font/100f,density=ui.Density/100f;
            fontScale=dpi*text;
            scale=dpi*text*density;
            skin=Palette.Resolve(ui);
            Palette.Current=skin;
            BackColor=skin.Bg;
            ForeColor=skin.Ink;
            Font=Face(14);
            float value=ui.Opacity/100f;
            Opacity=value<0.05f?0.5f:value>1f?1f:value;
        }
        void ApplyUi(bool rebuild) {
            string message=status==null?"":status.Text;
            ApplyMetrics();
            UpdateMinimumSize();
            if(rebuild) {
                BuildUi();
                if(game!=null) {path.Text=game.Tx.Game;tips.SetToolTip(path,path.Text);}
                if(status!=null) status.Text=message;
            } else LayoutUi();
            Render();
        }
        void BuildUi() {
            SuspendLayout();
            try {
                var old=new List<Control>();
                foreach(Control control in Controls) old.Add(control);
                Controls.Clear();
                foreach(Control control in old) control.Dispose();
                needsGame.Clear();
                tips.RemoveAll();
                banner=Add(this,new Panel{BackColor=skin.Card},0,0,10,10);
                banner.Paint+=Banner;
                lookButton=ButtonAt(banner,"外观",0,0,10,10,delegate {EditAppearance();});
                tips.SetToolTip(lookButton,"主题、配色、字号、密度、不透明度和窗口布局");
                locationButton=ButtonAt(banner,"外部目录",0,0,10,10,delegate {EditLocations();});
                pluginsButton=ButtonAt(banner,"插件目录",0,0,10,10,delegate {OpenFolder(Engine.Plugins);});
                refreshButton=ButtonAt(banner,"刷新插件",0,0,10,10,delegate {Reload();status.Text="已刷新插件目录，未执行任何脚本。";});
                gameLabel=LabelAt(this,"游戏目录",0,0,10,10,skin.Muted,14,true);
                path=LabelAt(this,"尚未选择游戏目录",0,0,10,10,skin.Ink);
                chooseButton=ButtonAt(this,"选择目录",0,0,10,10,Choose);
                strip=Add(this,new Panel{BackColor=skin.Card},0,0,10,10);
                profileLabel=LabelAt(strip,"当前档位",0,0,10,10,skin.Accent,14,true);
                profiles=Add(strip,new ChoiceBox{AccessibleName="当前档位"},0,0,10,10,15,true);
                profiles.SelectedIndexChanged+=delegate {
                    if(updating||profiles.SelectedIndex<0) return;
                    Try(delegate {
                        book.Selected=book.List[profiles.SelectedIndex].Text("id");
                        book.Save(); Render();
                        status.Text="已切换档位，点击“应用配置”后生效。";
                    });
                };
                newButton=ButtonAt(strip,"新建",0,0,10,10,delegate {EditName(0);});
                copyButton=ButtonAt(strip,"复制",0,0,10,10,delegate {EditName(1);});
                renameButton=ButtonAt(strip,"重命名",0,0,10,10,delegate {EditName(2);});
                importButton=ButtonAt(strip,"导入",0,0,10,10,Import);
                exportButton=ButtonAt(strip,"导出",0,0,10,10,Export);
                resetButton=ButtonAt(strip,"恢复默认",0,0,10,10,delegate {
                    if(Confirm("恢复此档位默认值？新建档位会清空启用项和设置。")) {book.Reset(); Render();}
                });
                listTitle=LabelAt(this,"插件列表",0,0,10,10,skin.Ink,17,true);
                count=LabelAt(this,"",0,0,10,10,skin.Muted,13);
                detailsTitle=LabelAt(this,"插件设置",0,0,10,10,skin.Ink,17,true);
                summary=LabelAt(this,"",0,0,10,10,skin.Muted,13);
                summary.TextAlign=ContentAlignment.MiddleRight;
                list=Add(this,new Panel{AutoScroll=true,BackColor=skin.Card},0,0,10,10);
                details=Add(this,new Panel{AutoScroll=true,BackColor=skin.Card},0,0,10,10);
                splitter=Add(this,new SplitGrip{BackColor=skin.Bg},0,0,10,10);
                tips.SetToolTip(splitter,"拖动调整插件列表与插件设置的宽度");
                splitter.MouseDown+=delegate(object sender,MouseEventArgs e) {
                    if(e.Button!=MouseButtons.Left) return;
                    splitDrag=true;splitter.Dragging=true;splitter.Capture=true;
                };
                splitter.MouseMove+=delegate(object sender,MouseEventArgs e) {
                    if(splitDrag) DragSplit(PointToClient(Cursor.Position).X);
                };
                splitter.MouseUp+=delegate(object sender,MouseEventArgs e) {
                    if(!splitDrag) return;
                    splitDrag=false;splitter.Dragging=false;splitter.Capture=false;
                    SaveUi(); Render();
                };
                footer=Add(this,new Panel{BackColor=skin.Card},0,0,10,10);
                status=LabelAt(footer,"",0,0,10,10,skin.Accent,13);
                logButton=ButtonAt(footer,"日志",0,0,10,10,delegate {OpenFolder(Path.Combine(Engine.Home,"Logs"));});
                restore=ButtonAt(footer,"还原初始备份",0,0,10,10,Restore);
                apply=ButtonAt(footer,"应用配置",0,0,10,10,Apply,true);
                LayoutUi();
            } finally { ResumeLayout(true); }
        }
        void LayoutUi() {
            if(list==null||banner==null) return;
            int w=ClientSize.Width,h=ClientSize.Height;
            if(w<=0||h<=0) return;
            int margin=S(26);
            banner.SetBounds(0,0,w,S(80));
            lookButton.SetBounds(w-S(518),S(22),S(106),S(36));
            locationButton.SetBounds(w-S(400),S(22),S(122),S(36));
            pluginsButton.SetBounds(w-S(266),S(22),S(106),S(36));
            refreshButton.SetBounds(w-S(148),S(22),S(122),S(36));
            gameLabel.SetBounds(margin,S(94),S(85),S(34));
            chooseButton.SetBounds(w-S(148),S(94),S(122),S(34));
            path.SetBounds(S(118),S(94),Math.Max(S(80),w-S(286)),S(34));
            strip.SetBounds(margin,S(142),Math.Max(S(300),w-S(52)),S(62));
            int sw=strip.Width;
            profileLabel.SetBounds(S(15),S(12),S(78),S(38));
            resetButton.SetBounds(sw-S(133),S(14),S(116),S(34));
            exportButton.SetBounds(sw-S(221),S(14),S(72),S(34));
            importButton.SetBounds(sw-S(300),S(14),S(72),S(34));
            renameButton.SetBounds(sw-S(412),S(14),S(84),S(34));
            copyButton.SetBounds(sw-S(491),S(14),S(72),S(34));
            newButton.SetBounds(sw-S(570),S(14),S(72),S(34));
            profiles.SetBounds(S(98),S(14),Math.Max(S(80),newButton.Left-S(98)-S(23)),S(34));
            int footerH=S(85),footerY=Math.Max(S(200),h-footerH);
            footer.SetBounds(0,footerY,w,footerH);
            int gap=S(16),contentW=w-2*margin,available=Math.Max(S(120),contentW-gap);
            int minList=S(280),minDetails=S(400);
            int listW=(int)Math.Round(available*ui.Split);
            if(available>=minList+minDetails) listW=Math.Max(minList,Math.Min(available-minDetails,listW));
            else listW=Math.Max(S(80),Math.Min(available-S(80),listW));
            int dX=margin+listW+gap,dW=Math.Max(S(80),w-margin-dX);
            int areaY=S(260),areaH=Math.Max(S(140),footerY-S(20)-areaY);
            listTitle.SetBounds(margin,S(214),S(120),S(38));
            count.SetBounds(S(139),S(215),Math.Max(S(60),listW-S(122)),S(36));
            detailsTitle.SetBounds(dX+S(1),S(214),S(155),S(38));
            summary.SetBounds(dX+S(153),S(215),Math.Max(S(60),dW-S(155)),S(36));
            list.SetBounds(margin,areaY,listW,areaH);
            splitter.SetBounds(margin+listW,areaY,gap,areaH);
            details.SetBounds(dX,areaY,dW,areaH);
            logButton.SetBounds(w-S(489),S(21),S(76),S(43));
            restore.SetBounds(w-S(401),S(21),S(151),S(43));
            apply.SetBounds(w-S(230),S(18),S(204),S(49));
            status.SetBounds(S(26),S(12),Math.Max(S(100),w-S(525)),S(61));
            int vscroll=SystemInformation.VerticalScrollBarWidth;
            listRowWidth=Math.Max(120,(int)Math.Round((listW-vscroll-S(8))/scale));
            detailsContent=Math.Max(160,(int)Math.Round((dW-vscroll-S(25))/scale));
        }
        void RestoreWindow() {
            ClientSize=new Size(S(1000),S(720));
            var frame=new Size(Width-ClientSize.Width,Height-ClientSize.Height);
            MinimumSize=new Size(S(900)+Math.Max(0,frame.Width),S(620)+Math.Max(0,frame.Height));
            var area=Screen.PrimaryScreen.WorkingArea;
            Rectangle saved=ui.Window;
            if(saved.Width>0&&saved.Height>0&&OnScreen(saved)) {
                var bounds=saved;
                if(bounds.Width<MinimumSize.Width) bounds.Width=MinimumSize.Width;
                if(bounds.Height<MinimumSize.Height) bounds.Height=MinimumSize.Height;
                Bounds=bounds;
                if(!OnScreen(Bounds)) CenterWindow(area,MinimumSize.Width,MinimumSize.Height);
            } else {
                int width=Math.Max(MinimumSize.Width,Math.Min(S(1000)+Math.Max(0,frame.Width),area.Width));
                int height=Math.Max(MinimumSize.Height,Math.Min(S(720)+Math.Max(0,frame.Height),area.Height));
                CenterWindow(area,width,height);
            }
            if(ui.Maximized) WindowState=FormWindowState.Maximized;
            LayoutUi();
        }
        void CenterWindow(Rectangle area,int width,int height) {
            Bounds=new Rectangle(area.Left+Math.Max(0,(area.Width-width)/2),
                area.Top+Math.Max(0,(area.Height-height)/2),width,height);
        }
        void UpdateMinimumSize() {
            if(ClientSize.Width<=0||ClientSize.Height<=0) return;
            var frame=new Size(Width-ClientSize.Width,Height-ClientSize.Height);
            MinimumSize=new Size(S(900)+Math.Max(0,frame.Width),S(620)+Math.Max(0,frame.Height));
            if(WindowState==FormWindowState.Normal) {
                if(Width<MinimumSize.Width) Width=MinimumSize.Width;
                if(Height<MinimumSize.Height) Height=MinimumSize.Height;
            }
        }
        static bool OnScreen(Rectangle bounds) {
            if(bounds.Width<=0||bounds.Height<=0) return false;
            foreach(Screen screen in Screen.AllScreens) {
                Rectangle visible=Rectangle.Intersect(bounds,screen.WorkingArea);
                if(visible.Width>=100&&visible.Height>=50) return true;
            }
            return false;
        }
        void ScheduleRender() {
            layoutTimer.Stop();
            layoutTimer.Start();
        }
        void DragSplit(int cursorX) {
            int margin=S(26),gap=S(16),minList=S(280),minDetails=S(400);
            int available=ClientSize.Width-2*margin-gap;
            if(available<=0) return;
            int value=cursorX-margin;
            if(available>=minList+minDetails) value=Math.Max(minList,Math.Min(available-minDetails,value));
            else value=Math.Max(S(80),Math.Min(available-S(80),value));
            double ratio=value/(double)available;
            ui.Split=Math.Max(UiSettings.MinSplit,Math.Min(UiSettings.MaxSplit,ratio));
            LayoutUi();
            ScheduleRender();
        }
        void SaveUi() {
            try {ui.Save(appearance);}
            catch(Exception e) {Engine.Log("外观设置保存失败 · "+e.Message);}
        }
        void SaveWindow() {
            Rectangle bounds=WindowState==FormWindowState.Normal?Bounds:RestoreBounds;
            if(bounds.Width>0&&bounds.Height>0) ui.Window=bounds;
            ui.Maximized=WindowState==FormWindowState.Maximized;
            SaveUi();
        }
        void Banner(object sender,PaintEventArgs e) {
            var g=e.Graphics;
            var bar=(Control)sender;
            int w=bar.Width,h=bar.Height;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var brush=new LinearGradientBrush(new Rectangle(0,0,Math.Max(1,w),Math.Max(1,h)),skin.BannerFrom,skin.BannerTo,0f))
                g.FillRectangle(brush,0,0,w,h);
            using(var pen=new Pen(Color.FromArgb(44,skin.BannerInk))) {
                int cx=w-S(409),cy=S(40);
                for(int n=1;n<=6;n++) g.DrawEllipse(pen,cx-S(23*n),cy-S(23*n),S(46*n),S(46*n));
                g.DrawLine(pen,w-S(560),cy,w-S(280),cy);
                g.DrawLine(pen,cx,0,cx,Math.Max(1,h));
            }
            var star=Enumerable.Range(0,10).Select(i=>{
                double a=i*Math.PI/5,r=i%2==0?22:10;
                return new PointF(S(49)+(float)(r*scale*Math.Sin(a)),S(40)-(float)(r*scale*Math.Cos(a)));
            }).ToArray();
            using(var ink=new SolidBrush(skin.BannerInk))
            using(var big=Face(23,true))
            using(var small=Face(12))
            using(var ring=new Pen(skin.BannerRing,Math.Max(1f,scale))) {
                g.FillPolygon(ink,star);
                g.DrawEllipse(ring,S(22),S(13),S(54),S(54));
                g.DrawString("红警 3  综合插件管理器",big,Brushes.White,S(88),S(10));
                g.DrawString("RA3  1.12      /      3.0  预览版",small,ink,S(90),S(48));
            }
        }
        Color CurrentAccent() {
            if(!String.IsNullOrEmpty(ui.Accent)&&ui.Accent.Length==7&&ui.Accent[0]=='#') {
                try {return ColorTranslator.FromHtml(ui.Accent);}
                catch(Exception) {}
            }
            return Palette.AccentColor(ui.Accent,ui.Theme=="light");
        }
        static int ThemeIndex(string value) {
            int index=Array.IndexOf(ThemeIds,value);
            return index<0?0:index;
        }
        static int AccentIndex(string value) {
            int index=Array.IndexOf(AccentIds,value);
            return index<0?AccentIds.Length:index;
        }
        void EditAppearance() {
            UiSettings before=ui.Clone();
            Rectangle previousBounds=Bounds;
            FormWindowState previousState=WindowState;
            using(var dialog=new Form{Text="外观",StartPosition=FormStartPosition.CenterParent,ShowInTaskbar=false,
                    MinimizeBox=false,MaximizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog,
                    AutoScaleMode=AutoScaleMode.None}) {
                bool building=false;
                Action build=null;
                Action restyle=delegate {
                    ApplyUi(true);
                    if(dialog.IsHandleCreated&&!dialog.Disposing)
                        dialog.BeginInvoke(new Action(delegate {if(!dialog.IsDisposed)build();}));
                };
                build=delegate {
                    if(dialog.IsDisposed) return;
                    building=true;
                    try {
                        var old=new List<Control>();
                        foreach(Control control in dialog.Controls) old.Add(control);
                        dialog.Controls.Clear();
                        foreach(Control control in old) control.Dispose();
                        dialog.ClientSize=new Size(S(540),S(420));
                        dialog.BackColor=skin.Bg;
                        dialog.ForeColor=skin.Ink;
                        dialog.Font=Face(14);
                        dialog.Opacity=Opacity;
                        LabelAt(dialog,"外观",22,12,300,32,skin.Ink,18,true);
                        LabelAt(dialog,"修改立即生效；保存在本机的 Config/Ui.v1.json，不写入导出的档位。",22,48,490,26,skin.Muted,13);
                        LabelAt(dialog,"主题",22,92,110,32,skin.Ink);
                        var themeBox=Add(dialog,new ChoiceBox{AccessibleName="主题"},150,92,220,32);
                        themeBox.Items.AddRange(new object[]{"深色","浅色","透明"});
                        themeBox.SelectedIndex=ThemeIndex(ui.Theme);
                        themeBox.SelectedIndexChanged+=delegate {
                            if(building||themeBox.SelectedIndex<0) return;
                            ui.Theme=ThemeIds[themeBox.SelectedIndex];
                            if(ui.Theme=="transparent"&&ui.Opacity>=100) ui.Opacity=88;
                            restyle();
                        };
                        LabelAt(dialog,"强调色",22,136,110,32,skin.Ink);
                        var accentBox=Add(dialog,new ChoiceBox{AccessibleName="强调色"},150,136,220,32);
                        accentBox.Items.AddRange(new object[]{"金色","蓝色","绿色","玫红","自定义…"});
                        accentBox.SelectedIndex=AccentIndex(ui.Accent);
                        Add(dialog,new Panel{BackColor=Palette.AccentColor(ui.Accent,ui.Theme=="light")},388,136,128,32);
                        accentBox.SelectedIndexChanged+=delegate {
                            if(building||accentBox.SelectedIndex<0) return;
                            if(accentBox.SelectedIndex<AccentIds.Length) {
                                ui.Accent=AccentIds[accentBox.SelectedIndex];
                                restyle();
                                return;
                            }
                            using(var picker=new ColorDialog{FullOpen=true,Color=CurrentAccent()}) {
                                if(picker.ShowDialog(dialog)!=DialogResult.OK) {
                                    building=true;
                                    accentBox.SelectedIndex=AccentIndex(ui.Accent);
                                    building=false;
                                    return;
                                }
                                ui.Accent=String.Format("#{0:X2}{1:X2}{2:X2}",picker.Color.R,picker.Color.G,picker.Color.B);
                            }
                            restyle();
                        };
                        LabelAt(dialog,"窗口不透明度",22,180,130,32,skin.Ink);
                        var opacityBox=Add(dialog,new NumericUpDown{AccessibleName="窗口不透明度",Minimum=60,Maximum=100,Increment=5,
                            Value=ui.Opacity,BackColor=skin.Field,ForeColor=skin.Ink,BorderStyle=BorderStyle.FixedSingle},162,181,110,31,15);
                        LabelAt(dialog,"%（透明主题默认约 90%）",282,180,240,32,skin.Muted,12);
                        opacityBox.ValueChanged+=delegate {
                            if(building) return;
                            ui.Opacity=(int)opacityBox.Value;
                            float value=ui.Opacity/100f;
                            Opacity=value<0.05f?0.5f:value>1f?1f:value;
                            dialog.Opacity=Opacity;
                        };
                        LabelAt(dialog,"字号",22,224,110,32,skin.Ink);
                        var fontBox=Add(dialog,new NumericUpDown{AccessibleName="字号",Minimum=85,Maximum=140,Increment=5,
                            Value=ui.Font,BackColor=skin.Field,ForeColor=skin.Ink,BorderStyle=BorderStyle.FixedSingle},162,225,110,31,15);
                        LabelAt(dialog,"%（同时缩放界面）",282,224,240,32,skin.Muted,12);
                        fontBox.ValueChanged+=delegate {
                            if(building) return;
                            ui.Font=(int)fontBox.Value;
                            ApplyUi(true);
                        };
                        LabelAt(dialog,"控件密度",22,268,110,32,skin.Ink);
                        var densityBox=Add(dialog,new ChoiceBox{AccessibleName="控件密度"},150,268,220,32);
                        densityBox.Items.AddRange(new object[]{"紧凑","标准","宽松"});
                        densityBox.SelectedIndex=ui.Density<=95?0:ui.Density>=105?2:1;
                        densityBox.SelectedIndexChanged+=delegate {
                            if(building||densityBox.SelectedIndex<0) return;
                            ui.Density=densityBox.SelectedIndex==0?90:densityBox.SelectedIndex==2?110:100;
                            ApplyUi(true);
                        };
                        LabelAt(dialog,"列表宽度",22,312,110,32,skin.Ink);
                        var splitBox=Add(dialog,new NumericUpDown{AccessibleName="列表宽度",Minimum=30,Maximum=55,Increment=1,
                            Value=(int)Math.Round(ui.Split*100),BackColor=skin.Field,ForeColor=skin.Ink,BorderStyle=BorderStyle.FixedSingle},
                            162,313,110,31,15);
                        LabelAt(dialog,"%（也可拖动列表右侧的竖向分隔条）",282,312,250,32,skin.Muted,12);
                        splitBox.ValueChanged+=delegate {
                            if(building) return;
                            ui.Split=(double)splitBox.Value/100.0;
                            LayoutUi(); Render();
                        };
                        ButtonAt(dialog,"恢复默认外观",22,366,150,36,delegate {
                            ui.Theme="dark"; ui.Accent="gold"; ui.Font=100; ui.Density=100;
                            ui.Opacity=100; ui.Split=UiSettings.DefaultSplit;
                            restyle();
                        });
                        var cancel=ButtonAt(dialog,"取消",318,366,92,36,delegate {});
                        cancel.DialogResult=DialogResult.Cancel;
                        var ok=ButtonAt(dialog,"确定",420,366,96,36,delegate {},true);
                        ok.DialogResult=DialogResult.OK;
                        dialog.AcceptButton=ok; dialog.CancelButton=cancel;
                    } finally { building=false; }
                };
                build();
                var result=dialog.ShowDialog(this);
                if(result==DialogResult.OK) SaveUi();
                else {
                    ui=before;
                    ApplyUi(true);
                    if(previousState==FormWindowState.Normal&&WindowState==FormWindowState.Normal)
                        Bounds=previousBounds;
                }
            }
        }
        void OpenFolder(string folder) {
            Directory.CreateDirectory(folder);
            Process.Start("explorer.exe",Paths.Quote(folder));
        }
        void Initialize() {
            string last="";
            if(File.Exists(location)) last=Json.Read(location).Text("data");
            else {
                string old=Path.Combine(Engine.Config,"Settings.ini");
                if(File.Exists(old)) last=File.ReadAllLines(old).Where(l=>l.StartsWith("Data=")).Select(l=>l.Substring(5)).FirstOrDefault();
            }
            if(!String.IsNullOrEmpty(last)) {
                try { Connect(last); } catch(Exception e) {Engine.Log(e.Message);game=null;}
            }
            bool steam=false;
            if(game!=null) {
                string key=Path.Combine(Engine.Config,Path.GetFileName(game.Tx.Legacy.root)+".edition");
                steam=File.Exists(key) && File.ReadAllText(key).Trim()=="2";
            }
            book=new Profiles(steam);
            Reload();
            status.Text=game==null?"选择含 Data 的游戏目录。切换档位不会修改游戏文件。":"配置保存在本机，应用后生效。";
        }
        void Connect(string dir) {
            var engine=new Engine(dir);
            engine.Confirm=message=>(bool)Invoke(new Func<bool>(()=>Confirm(message)));
            var next=new Deployment(engine);
            var nextLocations=new LocationStore(Path.GetFileName(engine.root));
            game=next; locations=nextLocations;
            path.Text=game.Tx.Game;
            tips.SetToolTip(path,path.Text);
        }
        List<LocationRequirement> Requirements() {
            var set=catalog.Closure(Current.Strings("enabled"),false);
            var enabled=new List<Plugin>();
            foreach(string id in set) {
                Plugin plugin;
                if(catalog.All.TryGetValue(id,out plugin)) enabled.Add(plugin);
            }
            return LocationRequirements.Collect(enabled);
        }
        void UpdateLocationButton() {
            if(locationButton==null) return;
            List<LocationRequirement> requirements=null;
            try { requirements=Requirements(); }
            catch(Exception) {
                locationButton.Text="外部目录 (!)";
                tips.SetToolTip(locationButton,"外部位置声明冲突，请刷新插件并检查清单");
                return;
            }
            int outstanding=0;
            foreach(var requirement in requirements) {
                string value=locations==null?"":locations.Get(requirement.Id);
                if(String.IsNullOrEmpty(value)) { outstanding++; continue; }
                try { requirement.ValidateBinding(value); }
                catch(Exception) { outstanding++; }
            }
            locationButton.Text=outstanding==0?"外部目录":"外部目录 ("+outstanding+")";
            tips.SetToolTip(locationButton,outstanding==0?"绑定插件声明的外部目录":"有 "+outstanding+" 个外部目录未绑定或校验失败");
        }
        void EditLocations() {
            if(game==null) throw new IOException("请先选择游戏目录。");
            var requirements=Requirements();
            if(requirements.Count==0) {
                MessageBox.Show(this,"当前档位没有插件声明外部目录。","外部目录",MessageBoxButtons.OK,MessageBoxIcon.Information);
                return;
            }
            double windowOpacity=Opacity;
            using(var dialog=new Form{Text="外部目录",BackColor=skin.Bg,ForeColor=skin.Ink,StartPosition=FormStartPosition.CenterParent,
                    ShowInTaskbar=false,MinimizeBox=false,MaximizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog,
                    AutoScaleMode=AutoScaleMode.None,ClientSize=new Size(S(720),S(520)),Opacity=windowOpacity}) {
                LabelAt(dialog,"外部目录",22,12,300,32,skin.Ink,18,true);
                LabelAt(dialog,"路径只对本机游戏目录生效，不写入导出档位。插件只拥有 claims 中声明的文件。",22,48,660,26,skin.Muted,13);
                var rows=Add(dialog,new Panel{AutoScroll=true,BackColor=skin.Card},18,84,684,356);
                var close=ButtonAt(dialog,"关闭",590,456,112,40,delegate {dialog.DialogResult=DialogResult.Cancel;});
                close.DialogResult=DialogResult.Cancel; dialog.CancelButton=close;
                Action render=null;
                render=delegate {
                    ResetPanel(rows);
                    int rowY=0;
                    foreach(var item in requirements) {
                        var requirement=item;
                        string current=locations.Get(requirement.Id);
                        string problem=null;
                        if(String.IsNullOrEmpty(current)) problem="未绑定";
                        else {
                            try { requirement.ValidateBinding(current); }
                            catch(Exception e) { problem=e.Message; }
                            if(problem==null) problem="已就绪";
                        }
                        var row=Add(rows,new Panel{BackColor=skin.Card},0,rowY,660,104);
                        var title=LabelAt(row,requirement.Label+"  ·  "+requirement.Id,16,10,400,28,skin.Ink,15,true);
                        string detail=(requirement.Target&&requirement.Reference?"target + reference":requirement.Target?"target":"reference")+
                            " / "+requirement.Kind+
                            (requirement.Markers.Count==0?"":"  ·  需包含 "+String.Join("、",requirement.Markers.ToArray()));
                        var summary=LabelAt(row,detail,16,38,400,22,skin.Muted,13);
                        var input=Add(row,new TextBox{Text=current,BackColor=skin.Field,ForeColor=skin.Ink,
                            BorderStyle=BorderStyle.FixedSingle,AccessibleName=requirement.Label},16,64,400,27,13);
                        LabelAt(row,problem,426,56,216,26,
                            problem=="未绑定"?skin.Muted:problem=="已就绪"?skin.Good:skin.Error,12,true);
                        tips.SetToolTip(title,requirement.Id+"  /  插件: "+String.Join("、",requirement.Plugins.ToArray()));
                        tips.SetToolTip(summary,detail);
                        tips.SetToolTip(input,"可直接粘贴带盘符的绝对路径，点击“保存”生效");
                        ButtonAt(row,"选择…",426,14,74,32,delegate {
                            string selectedPath=null;
                            if(requirement.Kind=="directory") {
                                using(var picker=new FolderBrowserDialog{Description=requirement.Label,ShowNewFolderButton=false,
                                        SelectedPath=Directory.Exists(current)?current:""}) {
                                    if(picker.ShowDialog(dialog)==DialogResult.OK) selectedPath=picker.SelectedPath;
                                }
                            } else {
                                using(var picker=new OpenFileDialog{Title=requirement.Label,CheckFileExists=true,Filter="所有文件|*.*",
                                        FileName=File.Exists(current)?current:""}) {
                                    if(picker.ShowDialog(dialog)==DialogResult.OK) selectedPath=picker.FileName;
                                }
                            }
                            if(selectedPath==null) return;
                            try { locations.Set(requirement.Id,selectedPath); }
                            catch(Exception e) { MessageBox.Show(dialog,e.Message,"外部目录",MessageBoxButtons.OK,MessageBoxIcon.Warning); return; }
                            render();
                        });
                        var save=ButtonAt(row,"保存",508,14,62,32,delegate {
                            string value=input.Text.Trim();
                            if(value==current) return;
                            try { locations.Set(requirement.Id,value); }
                            catch(Exception e) { MessageBox.Show(dialog,e.Message,"外部目录",MessageBoxButtons.OK,MessageBoxIcon.Warning); return; }
                            render();
                        });
                        input.KeyDown+=delegate(object sender,KeyEventArgs e) {
                            if(e.KeyCode!=Keys.Enter) return;
                            e.SuppressKeyPress=true;
                            save.PerformClick();
                        };
                        var clear=ButtonAt(row,"清除",578,14,64,32,delegate {
                            locations.Set(requirement.Id,"");
                            render();
                        });
                        clear.Enabled=!String.IsNullOrEmpty(current);
                        rowY+=110;
                    }
                };
                render();
                dialog.ShowDialog(this);
            }
            Render();
        }
        void Choose() {
            using(var dlg=new FolderBrowserDialog{Description="请选择游戏根目录或 Data 文件夹",ShowNewFolderButton=false,
                    SelectedPath=game==null?"":game.Tx.Game}) {
                if(dlg.ShowDialog(this)!=DialogResult.OK) return;
                Connect(dlg.SelectedPath);
                Json.Save(location,new Map{{"data",game.Tx.Legacy.data}});
                Render();
                status.Text="已连接。使用魔改 60 帧时，请核对插件设置中的游戏发行版。";
            }
        }
        void EditName(int operation) {
            double windowOpacity=Opacity;
            using(var dialog=new Form{Text=operation==0?"新建档位":operation==1?"复制档位":"重命名档位",
                BackColor=skin.Bg,ForeColor=skin.Ink,StartPosition=FormStartPosition.CenterParent,ShowInTaskbar=false,
                MinimizeBox=false,MaximizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog,
                AutoScaleMode=AutoScaleMode.None,ClientSize=new Size(S(390),S(155)),Opacity=windowOpacity}) {
                LabelAt(dialog,"档位名称",18,10,335,30,skin.Accent);
                var input=Add(dialog,new TextBox{MaxLength=64,Text=operation==0?"":Current.Text("name")+(operation==1?" 副本":""),
                    BackColor=skin.Field,ForeColor=skin.Ink,BorderStyle=BorderStyle.FixedSingle},18,45,350,34);
                var cancel=ButtonAt(dialog,"取消",163,99,92,36,delegate {});
                cancel.DialogResult=DialogResult.Cancel;
                var ok=ButtonAt(dialog,"保存",267,99,101,36,delegate {},true);
                ok.DialogResult=DialogResult.OK;dialog.AcceptButton=ok;dialog.CancelButton=cancel;
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                string name=input.Text.Trim();
                Json.Check(name!="" && !name.Any(Char.IsControl),"请输入有效名称");
                if(operation==2) {Current["name"]=name;book.Save();}
                else book.Add(operation==0?Profiles.Empty(name):Current,name);
                Render();
            }
        }
        void Import() {
            using(var dlg=new OpenFileDialog{Filter="档位文件|*.json"}) {
                if(dlg.ShowDialog(this)==DialogResult.OK) {book.Import(dlg.FileName);Render();}
            }
        }
        void Export() {
            using(var dlg=new SaveFileDialog{Filter="档位文件|*.json",FileName="profile.json"}) {
                if(dlg.ShowDialog(this)==DialogResult.OK) book.Export(dlg.FileName);
            }
        }
        void Reload() {
            catalog=new Catalog(Engine.Plugins);
            Render();
        }
        void ResetPanel(Panel pane) {
            pane.AutoScrollPosition=Point.Empty;
            while(pane.Controls.Count>0) pane.Controls[0].Dispose();
        }
        void Render() {
            updating=true;
            try {
                profiles.Items.Clear();
                foreach(var profile in book.List) profiles.Items.Add(profile.Text("name"));
                profiles.SelectedIndex=book.List.IndexOf(Current);
                applied=game==null?new Map():game.Tx.Applied;
                bool recovery=game!=null && game.Tx.Pending;
                apply.Enabled=game!=null && !recovery;
                restore.Text=recovery?"恢复上次现场":"还原初始备份";
                restore.Enabled=game!=null && (recovery||game.Tx.HasBackup);
                summary.Text=recovery?"上次切换中断，请先恢复":game==null?"未选择游戏目录":
                    "已应用  /  "+applied.Text("name",Directory.Exists(game.Tx.Legacy.first)?"旧版配置":"尚未部署");
                var enabled=catalog.Closure(Current.Strings("enabled"),false);
                var ids=catalog.All.Keys.Concat(enabled).Concat(applied.Strings("enabled")).Distinct().ToArray();
                if(selected==null||!ids.Contains(selected)) selected=ids.FirstOrDefault();
                count.Text=enabled.Count+" 项已选    /    "+catalog.All.Count+" 项可用"+
                    (catalog.Errors.Count>0?"    /    "+catalog.Errors.Count+" 项异常":"");
                UpdateLocationButton();
                list.SuspendLayout();
                int scroll=-list.AutoScrollPosition.Y;
                ResetPanel(list);
                int y=0,rowW=listRowWidth,toggleX=rowW-68,titleW=Math.Max(40,toggleX-67),noteW=Math.Max(40,toggleX-69);
                foreach(string id in ids) {
                    Plugin p;
                    catalog.All.TryGetValue(id,out p);
                    bool active=enabled.Contains(id),installed=applied.Strings("enabled").Contains(id);
                    var row=Add(list,new Panel{BackColor=id==selected?skin.Selected:skin.Card,Cursor=Cursors.Hand},
                        0,y,rowW,72);
                    if(id==selected) LabelAt(row,"",0,7,4,57,skin.Accent).BackColor=skin.Accent;
                    var icon=Add(row,new SettingIcon(p==null?0:p.Runtime!="none"?2:p.Buttons.Any()?4:p.Doc.ContainsKey("settings")?1:0),
                        14,17,38,38);
                    string title=p==null?id:p.Name;
                    var label=LabelAt(row,title,64,7,titleW,29,p==null?skin.Error:skin.Ink,15,true);
                    var note=LabelAt(row,(p==null?"不可用":p.Kind+"   ·   v"+p.Version)+"   /   "+
                        (installed?"已部署":active?"待应用":"未启用"),64,36,noteW,26,installed?skin.Good:skin.Muted,13);
                    tips.SetToolTip(label,title+"  /  "+id);
                    EventHandler pick=delegate {if(selected!=id){selected=id;Render();}};
                    row.Click+=pick;icon.Click+=pick;label.Click+=pick;note.Click+=pick;
                    var toggle=Add(row,new Toggle(title){Checked=active,Enabled=p!=null||active},toggleX,18,58,36);
                    toggle.CheckedChanged+=delegate {
                        if(updating)return;
                        bool on=toggle.Checked;
                        Try(delegate {TogglePlugin(id,on);});
                        Render();
                    };
                    LabelAt(list,"",0,y+72,rowW,1,skin.Edge).BackColor=skin.Edge;
                    y+=73;
                }
                foreach(string message in catalog.Errors) {
                    var problem=LabelAt(list,message,14,y,Math.Max(120,rowW-25),58,skin.Error,13);
                    tips.SetToolTip(problem,message);
                    y+=60;
                }
                list.ResumeLayout(true);
                list.AutoScrollPosition=new Point(0,scroll);
                RenderDetails();
            } finally {updating=false;}
        }
        void TogglePlugin(string id,bool on) {
            var set=catalog.Closure(Current.Strings("enabled"),false);
            if(on) {
                foreach(string value in catalog.Closure(new[]{id},true)) set.Add(value);
            } else {
                var children=set.Where(other=>other!=id && catalog.Closure(new[]{other},false).Contains(id)).ToArray();
                if(children.Length!=0 && !Confirm("以下插件依赖此项，是否一起停用？\n"+String.Join("、",children)))return;
                set.ExceptWith(children);
                set.Remove(id);
            }
            Current["enabled"]=set.OrderBy(x=>x,StringComparer.Ordinal).ToArray();
            book.Save();
            selected=id;
            status.Text="档位已保存，应用后生效。";
        }
        void RenderDetails() {
            needsGame.Clear();
            ResetPanel(details);
            int cw=detailsContent;
            if(selected==null) {
                LabelAt(details,"未发现插件",22,16,Math.Max(120,cw-38),40,skin.Ink,18,true);
                LabelAt(details,"将带有 plugin.json 的插件文件夹放入插件目录，再点击刷新。",22,68,Math.Max(120,cw-35),65,skin.Muted);
                return;
            }
            string id=selected;
            Plugin p;
            catalog.All.TryGetValue(id,out p);
            int y=12;
            LabelAt(details,p==null?id:p.Name,20,y,Math.Max(120,cw-24),32,skin.Accent,18,true);
            y+=36;
            string subtitle=p==null?"插件源文件缺失或清单无效，可关闭该项后重新应用":
                (p.Static?"应用配置时部署":"")+(p.Static&&p.Runtime!="none"?"  ·  ":"")+
                (p.Runtime=="early"?"游戏启动前执行":p.Runtime=="late"?"游戏启动后执行":"");
            LabelAt(details,subtitle,21,y,Math.Max(120,cw-24),24,skin.Muted,13);
            y+=34;
            var saved=Current.Child("settings");
            if(p!=null) {
                try {
                    var values=p.Settings(saved.Child(id));
                    int control=cw-224;
                    foreach(var field in p.Doc.Child("settings")) {
                        string key=field.Key;
                        Map spec=(Map)field.Value;
                        string title=spec.Text("label");
                        var name=LabelAt(details,title,21,y,Math.Max(80,control-26),34,skin.Ink);
                        tips.SetToolTip(name,title);
                        Action<object> put=value=>{
                            if(updating)return;
                            values[key]=value;
                            saved[id]=values;
                            Try(book.Save);
                            status.Text="设置已保存，应用后生效。";
                        };
                        if(spec.Text("type")=="boolean") {
                            var toggle=Add(details,new Toggle(title){Checked=(bool)values[key]},cw-56,y,56,34);
                            toggle.CheckedChanged+=delegate {put(toggle.Checked);};
                        } else if(spec.Text("type")=="enum") {
                            var box=Add(details,new ChoiceBox{AccessibleName=title},control,y+1,224,32);
                            box.Items.AddRange(spec.Items("options"));
                            box.SelectedItem=values[key];
                            box.SelectedIndexChanged+=delegate {if(box.SelectedItem!=null)put(box.SelectedItem);};
                        } else {
                            var number=Add(details,new NumericUpDown{AccessibleName=title,Minimum=spec.Number("min"),Maximum=spec.Number("max"),
                                Increment=spec.Number("step",1),Value=values.Number(key),BackColor=skin.Field,ForeColor=skin.Ink,
                                BorderStyle=BorderStyle.FixedSingle},control,y+2,224,31,15);
                            number.ValueChanged+=delegate {
                                int n=(int)number.Value,min=spec.Number("min"),step=spec.Number("step",1);
                                if(((long)n-min)%step==0) put(n);
                            };
                            number.Leave+=delegate {number.Value=values.Number(key);};
                        }
                        y+=43;
                    }
                    if(p.Dependencies.Any() || p.Doc.ContainsKey("conflicts")) {
                        var info=String.Join("    ",new[]{
                            p.Dependencies.Any()?"依赖  "+String.Join("、",p.Dependencies.Select(e=>e.Text("id"))):"",
                            p.Doc.ContainsKey("conflicts")?"互斥  "+String.Join("、",p.Doc.Strings("conflicts")):""}.Where(v=>v!=""));
                        tips.SetToolTip(LabelAt(details,info,21,y,Math.Max(120,cw-26),27,skin.Muted,13),info);
                        y+=32;
                    }
                } catch(Exception e) {
                    LabelAt(details,e.Message,21,y,Math.Max(120,cw-45),50,skin.Error);
                    ButtonAt(details,"重置此插件",21,y+52,131,34,delegate {saved.Remove(id);book.Save();Render();});
                    y+=99;
                }
            }
            if(p!=null && p.Locations.Count>0) {
                var parts=new List<string>();
                foreach(var locationSpec in p.Locations) {
                    string bound=locations==null?"":locations.Get(locationSpec.Id);
                    parts.Add(locationSpec.Label+" ("+locationSpec.Id+", "+(locationSpec.IsTarget?"target":"reference")+"/"+locationSpec.Kind+") · "+
                        (String.IsNullOrEmpty(bound)?"未绑定":"已绑定"));
                }
                string locationInfo=String.Join("；",parts.ToArray());
                var locationLabel=LabelAt(details,locationInfo,21,y,Math.Max(120,cw-26),27,skin.Muted,13);
                tips.SetToolTip(locationLabel,locationInfo);
                y+=32;
            }
            if(p!=null) {
                var updateInfo=PluginUpdate.Load(p.Dir);
                bool hasMemory=PluginUpdate.HasMemory(p.Dir);
                LabelAt(details,"更新",21,y,Math.Max(80,cw-26),30,skin.Ink,15,true);
                y+=30;
                LabelAt(details,"更新地址",21,y,80,30,skin.Muted,13);
                var urlBox=Add(details,new TextBox{Text=updateInfo.Url,AccessibleName="更新地址",
                    BackColor=skin.Field,ForeColor=skin.Ink,BorderStyle=BorderStyle.FixedSingle},
                    110,y+1,Math.Max(80,cw-204),30,13);
                tips.SetToolTip(urlBox,"填写原始插件、安装器或更新包的直接下载地址（http/https）。也可以留空，直接使用“快捷更新”选择已下载的更新包。");
                ButtonAt(details,"保存地址",cw-94,y,94,32,delegate {
                    string value=urlBox.Text.Trim();
                    if(value.Length!=0&&!WebUrl(value)) throw new IOException("更新地址需要是 http 或 https 链接。");
                    var next=PluginUpdate.Load(p.Dir);
                    if(next.Url!=value) next.SourceSha256="";
                    next.Url=value;
                    next.Save(p.Dir);
                    status.Text=value.Length==0?"已清除更新地址。":"更新地址已保存到插件文件夹。";
                });
                y+=38;
                ButtonAt(details,"检查更新",21,y,110,34,delegate {CheckUpdate(id,urlBox.Text.Trim(),p.Dir);});
                var quick=ButtonAt(details,"快捷更新",141,y,110,34,delegate {QuickUpdate(id,p);});
                quick.Enabled=hasMemory;
                y+=40;
                LabelAt(details,hasMemory?
                    "已包含记忆脚本 ra3-update，可免采样快捷更新。":
                    "没有记忆脚本；仍可检查更新并下载，但需要用生成器重新适配。",
                    21,y,Math.Max(120,cw-26),26,skin.Muted,12);
                y+=32;
            }
            var frozen=applied.Rows("retained").FirstOrDefault(row=>row.Text("id")==id);
            Plugin active=null;
            if(frozen!=null && game!=null) {
                try {active=game.Snapshot(applied,frozen);}
                catch(Exception e) {LabelAt(details,e.Message,21,y,Math.Max(120,cw-35),48,skin.Error);y+=52;}
            }
            var displayed=active??p;
            if(displayed==null)return;
            foreach(var button in displayed.Buttons) {
                string action=button.Text("action");
                var b=ButtonAt(details,button.Text("label"),21,y,147,35,delegate {Operate(id,action);});
                b.Enabled=active!=null && !game.Tx.Pending;
                if(b.Enabled && button.Flag("requiresGame")) needsGame.Add(b);
                LabelAt(details,active==null?"应用配置后可用":button.Flag("requiresGame")?"进入游戏主菜单后可用":"已应用版本 "+active.Version,
                    183,y,Math.Max(80,cw-188),35,skin.Muted,13);
                y+=43;
            }
            if(displayed.Life.Flag("status")) ButtonAt(details,"检查状态",21,y,147,35,delegate {Operate(id,null);}).Enabled=active!=null && !game.Tx.Pending;
            RefreshActions();
        }
        void RefreshActions() {
            if(needsGame.Count==0) return;
            bool running=game!=null && Deployment.GamePid(game.Tx.Game).HasValue;
            foreach(var button in needsGame) button.Enabled=running;
        }
        void Operate(string id,string action) {
            Work("正在调用已部署的插件…",()=>game.Operate(id,action));
        }
        void Apply() {
            if(locations==null) throw new IOException("请先选择游戏目录。");
            var plan=new Plan(catalog,Current,game.Tx.Game,locations.Values);
            if(plan.Values.ContainsKey("game60fps") && !Confirm("将使用 "+
                (plan.Values["game60fps"].Text("edition")=="Steam"?"Steam 版":"标准零售版")+
                " 60 帧文件。请确认游戏发行版匹配，或取消并在插件设置中修改。"))return;
            if(plan.UsesRuntime && !Confirm("此档位含启动任务。管理器将备份原 RA3.exe，并部署启动器和运行资源；含 B2 时还会登记并启动独立监听器。确定应用？"))return;
            book.Save();
            Work("正在校验文件并应用配置，请勿启动游戏…",delegate {
                RuntimeWatch.Stop(game.Tx.Game);
                try { game.Apply(plan); }
                finally {
                    if(game.Tx.Pending) RuntimeWatch.Stop(game.Tx.Game);
                    else RuntimeWatch.Refresh(game.Tx.Game);
                }
                return "已应用  /  "+plan.Name+"    ·    "+plan.Plugins.Count+" 项插件";
            });
        }
        void Restore() {
            bool pending=game.Tx.Pending;
            if(!Confirm(pending?"恢复上次中断前的状态？":"还原原始文件和启动器？已保存的档位不会删除。")) return;
            Work("正在检查和恢复备份…",delegate {
                RuntimeWatch.Stop(game.Tx.Game);
                try {
                    if(pending)game.Tx.Recover();else game.Apply(null);
                } finally {
                    if(game.Tx.Pending) RuntimeWatch.Stop(game.Tx.Game);
                    else RuntimeWatch.Refresh(game.Tx.Game);
                }
                return "恢复完成，已保留档位设置。";
            });
        }
        void Work(string text,Func<string> task,Action after=null) {
            busy=true; Enabled=false; UseWaitCursor=true; status.Text=text;
            var worker=new BackgroundWorker();
            worker.DoWork+=delegate(object sender,DoWorkEventArgs e){e.Result=task();};
            worker.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs e) {
                busy=false; Enabled=true; UseWaitCursor=false;
                worker.Dispose();
                if(e.Error==null&&after!=null) Try(after);
                Try(Render);
                if(e.Error is OperationCanceledException)status.Text="已取消操作。";
                else if(e.Error!=null) {status.Text="操作未完成，请查看日志。";Error(e.Error);}
                else {status.Text=(string)e.Result;tips.SetToolTip(status,status.Text);}
            };
            worker.RunWorkerAsync();
        }
        static bool WebUrl(string value) {
            Uri uri;
            return !String.IsNullOrWhiteSpace(value)&&Uri.TryCreate(value,UriKind.Absolute,out uri)&&
                (uri.Scheme==Uri.UriSchemeHttp||uri.Scheme==Uri.UriSchemeHttps);
        }
        static bool ValidVersion(string value) {
            return !String.IsNullOrEmpty(value)&&value.Length<=32&&
                Regex.IsMatch(value,@"\A(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}\z");
        }
        static string NextVersion(string value) {
            string[] parts=(value??"").Split('.');
            int major,minor,patch;
            if(parts.Length!=3||!Int32.TryParse(parts[0],out major)||!Int32.TryParse(parts[1],out minor)||
               !Int32.TryParse(parts[2],out patch)||patch==Int32.MaxValue) return value;
            return major+"."+minor+"."+(patch+1);
        }
        static string DigestFile(string file) {
            using(var stream=File.OpenRead(file))
            using(var sha=SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
        }
        static Map Failure(string message) {
            return new Map{{"success",false},{"message",message}};
        }
        static void TryDelete(string folder) {
            try {if(Directory.Exists(folder))Directory.Delete(folder,true);} catch(Exception) {}
        }
        static void KillTree(Process child) {
            try {
                var stop=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"taskkill.exe"),
                    "/PID "+child.Id+" /T /F"){UseShellExecute=false,CreateNoWindow=true};
                if(!child.HasExited) using(var proc=Process.Start(stop)) proc.WaitForExit(2000);
            } catch(Exception) {}
            try {if(!child.HasExited)child.Kill();} catch(Exception) {}
        }
        string NewTemp() {
            string folder=Path.Combine(Engine.Home,"Temp","PluginUpdates",Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }
        Map RunUpdater(string pluginDir,string operation,string source,string output,string version,string resultFile) {
            if(!PluginUpdate.HasMemory(pluginDir)) return Failure("插件目录缺少更新记忆脚本。");
            try {
                if(File.Exists(resultFile)) File.Delete(resultFile);
                var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"),
                    @"/d /q /v:off /c .\ra3-update\update.cmd") {
                    WorkingDirectory=pluginDir,UseShellExecute=false,CreateNoWindow=true
                };
                info.EnvironmentVariables["RA3_UPDATE_OPERATION"]=operation;
                info.EnvironmentVariables["RA3_UPDATE_SOURCE"]=Path.GetFullPath(source);
                info.EnvironmentVariables["RA3_UPDATE_RESULT"]=Path.GetFullPath(resultFile);
                info.EnvironmentVariables["RA3_UPDATE_OUTPUT"]=String.IsNullOrEmpty(output)?"":Path.GetFullPath(output);
                info.EnvironmentVariables["RA3_UPDATE_VERSION"]=version??"";
                using(var child=Process.Start(info)) {
                    if(child==null) return Failure("无法启动更新脚本。");
                    if(!child.WaitForExit(300000)) {
                        KillTree(child);
                        return Failure("更新脚本超时（5 分钟）。");
                    }
                    int exit=child.ExitCode;
                    if(!File.Exists(resultFile)) return Failure("更新脚本没有返回结果（退出码 "+exit+"）。");
                    Map result;
                    try {result=Json.Read(resultFile);}
                    catch(Exception e) {return Failure("更新脚本结果无效："+e.Message);}
                    if(result.Number("schemaVersion")!=1) return Failure("更新脚本结果版本不受支持。");
                    if(result.Flag("success")&&exit!=0) return Failure("更新脚本报告成功但退出码为 "+exit+"。");
                    return result;
                }
            } catch(Exception e) {
                return Failure("无法运行更新脚本："+e.Message);
            }
        }
        static string DownloadName(HttpWebResponse response,Uri uri) {
            string name=null;
            string disposition=response.Headers["Content-Disposition"];
            if(!String.IsNullOrEmpty(disposition)) {
                var match=Regex.Match(disposition,@"filename\s*=\s*""?([^""\r\n;]+)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
                if(match.Success) name=match.Groups[1].Value.Trim();
            }
            if(String.IsNullOrEmpty(name)) name=Path.GetFileName(Uri.UnescapeDataString(uri.AbsolutePath));
            name=(name??"").Replace('/','_').Replace('\\','_');
            foreach(char c in Path.GetInvalidFileNameChars()) name=name.Replace(c,'_');
            name=name.Trim().TrimEnd('.');
            if(name.Length>120) {
                string extension=Path.GetExtension(name);
                if(extension.Length>16) extension="";
                name=name.Substring(0,120).TrimEnd('.',' ');
                if(name.Length+extension.Length>120) name=name.Substring(0,Math.Max(1,120-extension.Length));
                name=name+extension;
            }
            if(name.Length==0) name="download";
            string stem=Path.GetFileNameWithoutExtension(name).ToUpperInvariant();
            if(stem=="CON"||stem=="PRN"||stem=="AUX"||stem=="NUL"||
               Regex.IsMatch(stem,@"\A(?:COM|LPT)[1-9]\z")) name="download-"+name;
            return name;
        }
        static string NormalizeDownloadFile(string part,string wanted) {
            byte[] head=new byte[4];
            int count;
            using(var input=File.OpenRead(part)) count=input.Read(head,0,head.Length);
            bool zip=count>=4&&head[0]==0x50&&head[1]==0x4B&&(head[2]==3||head[2]==5||head[2]==7);
            bool exe=count>=2&&head[0]==0x4D&&head[1]==0x5A;
            string extension=Path.GetExtension(wanted);
            string target=wanted;
            if(zip&&!String.Equals(extension,".zip",StringComparison.OrdinalIgnoreCase))
                target=Path.ChangeExtension(wanted,".zip");
            else if(exe&&!String.Equals(extension,".exe",StringComparison.OrdinalIgnoreCase))
                target=Path.ChangeExtension(wanted,".exe");
            if(File.Exists(target)) File.Delete(target);
            File.Move(part,target);
            return target;
        }
        string DownloadUpdate(string url,string id) {
            if(!WebUrl(url)) throw new IOException("更新地址需要是 http 或 https 链接。");
            Uri uri=new Uri(url);
            if(ServicePointManager.SecurityProtocol!=SecurityProtocolType.SystemDefault)
                ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
            string folder=Path.Combine(Engine.Home,"Updates",id);
            Directory.CreateDirectory(folder);
            var request=(HttpWebRequest)WebRequest.Create(uri);
            request.UserAgent="RA3Manager/3.0";
            request.Timeout=60000;
            request.ReadWriteTimeout=300000;
            request.AllowAutoRedirect=true;
            request.MaximumAutomaticRedirections=10;
            try {
                using(var response=(HttpWebResponse)request.GetResponse()) {
                    int status=(int)response.StatusCode;
                    if(status<200||status>=300) throw new IOException("更新地址返回 HTTP "+status+"。");
                    long limit=1073741824L;
                    if(response.ContentLength>limit) throw new IOException("更新文件超过 1 GiB 上限。");
                    string name=DownloadName(response,uri);
                    string part=Path.Combine(folder,name+".part");
                    using(var input=response.GetResponseStream())
                    using(var output=File.Create(part)) {
                        var buffer=new byte[81920];
                        long total=0;
                        int read;
                        while((read=input.Read(buffer,0,buffer.Length))>0) {
                            total+=read;
                            if(total>limit) throw new IOException("更新文件超过 1 GiB 上限。");
                            output.Write(buffer,0,read);
                        }
                    }
                    return NormalizeDownloadFile(part,Path.Combine(folder,name));
                }
            } catch(WebException e) {
                var response=e.Response as HttpWebResponse;
                string detail=response==null?e.Message:((int)response.StatusCode+" "+response.StatusDescription);
                throw new IOException("下载更新失败："+detail,e);
            } catch(IOException) { throw; }
            catch(Exception e) { throw new IOException("下载更新失败："+e.Message,e); }
        }
        void CheckUpdate(string id,string url,string pluginDir) {
            if(String.IsNullOrWhiteSpace(url))
                throw new IOException("请先填写更新地址。\n没有更新地址时，请直接使用“快捷更新”选择已下载的更新包。");
            if(!WebUrl(url)) throw new IOException("更新地址需要是 http 或 https 链接。");
            var saved=PluginUpdate.Load(pluginDir);
            if(saved.Url!=url) {saved.Url=url;saved.SourceSha256="";saved.Save(pluginDir);}
            Map outcome=null;
            Work("正在下载更新文件并核对内容，请稍候…",delegate {
                outcome=CheckDownload(id,url,pluginDir);
                Engine.Log("检查更新 "+id+" "+url+" => "+outcome.Text("message"));
                return outcome.Text("message");
            },delegate {
                if(outcome==null) return;
                string path=outcome.Text("downloaded","");
                if(path.Length!=0) downloads[id]=path;
                if(outcome.Flag("current")) {
                    try {
                        var now=PluginUpdate.Load(pluginDir);
                        now.SourceSha256=outcome.Text("sourceSha256","");
                        now.Save(pluginDir);
                    } catch(Exception e) {Engine.Log("更新设置保存失败 · "+e.Message);}
                }
            });
        }
        Map CheckDownload(string id,string url,string pluginDir) {
            string downloaded=DownloadUpdate(url,id);
            string hash=DigestFile(downloaded);
            bool current=false;
            string message;
            if(PluginUpdate.HasMemory(pluginDir)) {
                string temp=NewTemp();
                try {
                    var result=RunUpdater(pluginDir,"check",downloaded,null,null,Path.Combine(temp,"check.json"));
                    if(result.Flag("success")) {
                        if(result.Flag("updateAvailable"))
                            message="发现新的内容：已下载到 "+downloaded+"。可点击“快捷更新”并选择该文件。";
                        else {message="已是最新：下载文件与当前插件的记忆规则一致。";current=true;}
                    } else message="已下载到 "+downloaded+"，但记忆脚本无法核对："+result.Text("message","未知错误");
                } finally {TryDelete(temp);}
            } else {
                var now=PluginUpdate.Load(pluginDir);
                if(now.SourceSha256.Length!=0&&now.SourceSha256==hash) {
                    message="已是最新：下载文件与上次记录的来源一致。";
                    current=true;
                } else if(now.SourceSha256.Length!=0)
                    message="已下载到 "+downloaded+"。下载文件与上次记录的来源不同，但此插件没有记忆脚本，无法快捷更新。";
                else message="已下载到 "+downloaded+"。此插件没有记忆脚本，无法核对或快捷更新。";
            }
            return new Map{{"downloaded",downloaded},{"sourceSha256",hash},{"current",current},{"message",message}};
        }
        void QuickUpdate(string id,Plugin plugin) {
            if(!PluginUpdate.HasMemory(plugin.Dir))
                throw new IOException("此插件没有更新记忆脚本（ra3-update/update.cmd），请使用生成器重新适配。");
            string source=PickUpdateSource(id);
            if(source==null) return;
            string version=AskVersion(NextVersion(plugin.Version));
            if(version==null) return;
            if(!Confirm("将通过插件的更新记忆重建 connector：\n\n源包："+source+"\n新版本："+version+
                "\n\n脚本会以当前用户权限运行，并替换 Plugins\\"+id+
                "（旧版本备份到 Backup\\PluginUpdates）。\n是否继续？")) return;
            string pluginDir=plugin.Dir;
            Work("正在按记忆规则重建 connector，请稍候…",delegate {
                return ApplyUpdate(id,pluginDir,source,version);
            },delegate {Reload();});
        }
        string ApplyUpdate(string id,string pluginDir,string source,string version) {
            if(Engine.Running()) throw new IOException("请先退出红警 3 再更新插件。");
            if(game!=null&&game.Tx.Pending) throw new IOException("请先恢复上次中断的部署，再更新插件。");
            string staging=NewTemp();
            try {
                var result=RunUpdater(pluginDir,"update",source,staging,version,Path.Combine(staging,"update-result.json"));
                if(!result.Flag("success")) throw new IOException(result.Text("message","更新脚本未能完成"));
                string package=Path.GetFullPath(result.Text("package",""));
                if(!Paths.Contains(staging,package)||
                   Paths.Windows.Equals(package.TrimEnd('\\'),Path.GetFullPath(staging).TrimEnd('\\')))
                    throw new IOException("更新脚本返回了无效的插件目录。");
                if(!Directory.Exists(package)) throw new IOException("更新脚本没有生成插件目录。");
                var next=new Plugin(package);
                if(next.Id!=id) throw new IOException("更新包的插件 ID 与当前插件不一致。");
                if(next.Version!=version) throw new IOException("更新包版本与请求不一致："+next.Version);
                if(!PluginUpdate.HasMemory(package)) throw new IOException("更新包缺少记忆脚本，已停止替换。");
                var info=PluginUpdate.Load(pluginDir);
                info.SourceSha256=File.Exists(source)?DigestFile(source):"";
                info.Save(package);
                string pluginsRoot=Path.GetFullPath(Engine.Plugins).TrimEnd('\\');
                string oldDir=Path.GetFullPath(pluginDir).TrimEnd('\\');
                if(!Paths.Windows.Equals(Path.GetDirectoryName(oldDir),pluginsRoot))
                    throw new IOException("插件目录不在 Plugins 下，已停止替换。");
                string backupRoot=Path.Combine(Engine.Home,"Backup","PluginUpdates",id);
                Directory.CreateDirectory(backupRoot);
                string backup=Path.Combine(backupRoot,DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8));
                Directory.Move(oldDir,backup);
                try {Directory.Move(package,oldDir);}
                catch(Exception e) {
                    try {if(!Directory.Exists(oldDir))Directory.Move(backup,oldDir);} catch(Exception) {}
                    throw new IOException("无法写入插件目录（可能有文件正在使用），旧版本保留在 "+backup+"。"+e.Message,e);
                }
                Engine.Log("快捷更新插件 "+id+" -> "+version+"，旧版本备份 "+backup);
                return "已更新到版本 "+version+"；旧版本备份在 Backup\\PluginUpdates。请重新应用配置。";
            } finally {TryDelete(staging);}
        }
        string PickUpdateSource(string id) {
            string initial="";
            downloads.TryGetValue(id,out initial);
            if(initial==null) initial="";
            double windowOpacity=Opacity;
            using(var dialog=new Form{Text="快捷更新",BackColor=skin.Bg,ForeColor=skin.Ink,StartPosition=FormStartPosition.CenterParent,
                    ShowInTaskbar=false,MinimizeBox=false,MaximizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog,
                    AutoScaleMode=AutoScaleMode.None,ClientSize=new Size(S(640),S(250)),Opacity=windowOpacity}) {
                LabelAt(dialog,"选择已下载的更新包",20,14,560,32,skin.Ink,17,true);
                LabelAt(dialog,"选择下载的 zip、安装器、原始文件，或已解压的插件文件夹。记忆脚本只按旧规则读取文件，不会运行更新包。",20,48,600,26,skin.Muted,13);
                var input=Add(dialog,new TextBox{Text=initial,AccessibleName="更新包路径",BackColor=skin.Field,ForeColor=skin.Ink,
                    BorderStyle=BorderStyle.FixedSingle},20,84,600,34,14);
                tips.SetToolTip(input,"可以直接粘贴完整路径。");
                ButtonAt(dialog,"选择文件…",20,132,120,34,delegate {
                    using(var picker=new OpenFileDialog{Title="选择已下载的更新包",CheckFileExists=true,
                            Filter="更新包|*.zip;*.exe;*.bin|所有文件|*.*"}) {
                        string typed=input.Text.Trim().Trim('"');
                        if(File.Exists(typed)) picker.FileName=typed;
                        else if(Directory.Exists(typed)) picker.InitialDirectory=typed;
                        else if(File.Exists(initial)) picker.FileName=initial;
                        else if(Directory.Exists(initial)) picker.InitialDirectory=initial;
                        if(picker.ShowDialog(dialog)==DialogResult.OK) input.Text=picker.FileName;
                    }
                });
                ButtonAt(dialog,"选择文件夹…",148,132,126,34,delegate {
                    string typed=input.Text.Trim().Trim('"');
                    using(var picker=new FolderBrowserDialog{Description="选择已解压的插件文件夹",ShowNewFolderButton=false,
                            SelectedPath=Directory.Exists(typed)?typed:Directory.Exists(initial)?initial:""}) {
                        if(picker.ShowDialog(dialog)==DialogResult.OK) input.Text=picker.SelectedPath;
                    }
                });
                LabelAt(dialog,"支持 zip、安装器、单个文件或已解压目录；7z/rar 请先解压。",20,176,600,24,skin.Muted,12);
                var cancel=ButtonAt(dialog,"取消",394,204,100,36,delegate {});
                cancel.DialogResult=DialogResult.Cancel;
                var ok=ButtonAt(dialog,"继续",506,204,112,36,delegate {
                    string path=input.Text.Trim().Trim('"');
                    if(path.Length==0||(!File.Exists(path)&&!Directory.Exists(path)))
                        throw new IOException("找不到所选的更新包或文件夹："+path);
                    input.Text=Path.GetFullPath(path);
                    dialog.DialogResult=DialogResult.OK;
                },true);
                dialog.AcceptButton=ok; dialog.CancelButton=cancel;
                if(dialog.ShowDialog(this)!=DialogResult.OK) return null;
                return input.Text.Trim();
            }
        }
        string AskVersion(string suggested) {
            double windowOpacity=Opacity;
            using(var dialog=new Form{Text="快捷更新",BackColor=skin.Bg,ForeColor=skin.Ink,StartPosition=FormStartPosition.CenterParent,
                    ShowInTaskbar=false,MinimizeBox=false,MaximizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog,
                    AutoScaleMode=AutoScaleMode.None,ClientSize=new Size(S(420),S(190)),Opacity=windowOpacity}) {
                LabelAt(dialog,"更新后的 connector 版本",20,14,380,32,skin.Ink,16,true);
                LabelAt(dialog,"三段数字，例如 1.2.1。会写入新 connector 的清单和记忆规则。",20,48,380,26,skin.Muted,13);
                var input=Add(dialog,new TextBox{Text=suggested,MaxLength=32,AccessibleName="新版本号",
                    BackColor=skin.Field,ForeColor=skin.Ink,BorderStyle=BorderStyle.FixedSingle},20,84,380,34,15);
                var cancel=ButtonAt(dialog,"取消",216,138,92,36,delegate {});
                cancel.DialogResult=DialogResult.Cancel;
                var ok=ButtonAt(dialog,"继续",310,138,90,36,delegate {
                    string value=input.Text.Trim();
                    if(!ValidVersion(value)) {
                        MessageBox.Show(dialog,"版本号应为三段数字，例如 1.2.1。","快捷更新",MessageBoxButtons.OK,MessageBoxIcon.Information);
                        return;
                    }
                    input.Text=value;
                    dialog.DialogResult=DialogResult.OK;
                },true);
                dialog.AcceptButton=ok; dialog.CancelButton=cancel;
                if(dialog.ShowDialog(this)!=DialogResult.OK) return null;
                return input.Text.Trim();
            }
        }

        [STAThread] static void Main() {
            bool owns;
            using(var gate=new System.Threading.Mutex(true,@"Local\RA3LocalManagerV2",out owns)) {
                if(!owns){MessageBox.Show("管理器已打开。");return;}
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                try {Application.Run(new Manager());}
                catch(Exception e) {Engine.Log(e.ToString());MessageBox.Show(e.Message,"启动管理器失败");}
            }
        }
    }
}
