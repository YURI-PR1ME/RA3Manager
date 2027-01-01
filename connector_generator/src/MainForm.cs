using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Diagnostics;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Reflection;

[assembly: AssemblyTitle("RA3 · Connector Generator")]
[assembly: AssemblyVersion("0.3.2.0")]

namespace ConnectorGenerator {
    internal sealed partial class MainForm : Form {
        static readonly Color Bg=Color.FromArgb(24,27,33),Card=Color.FromArgb(35,39,47),Raised=Color.FromArgb(49,55,66),
            Edge=Color.FromArgb(69,77,90), White=Color.FromArgb(241,244,248), Gray=Color.FromArgb(174,184,199),
            Gold=Color.FromArgb(245,194,116),Coral=Color.FromArgb(248,133,111),Mint=Color.FromArgb(131,217,183);
        readonly float scale;
        readonly Timer timer=new Timer{Interval=240};
        readonly ToolTip tips=new ToolTip();
        readonly Panel fields;
        readonly TextBox plugin,game,extra,remark;
        readonly Label state,elapsed,events,files,warnings,message;
        readonly Button main,mark,point,open,history,share,generate,processView;
        readonly CheckBox ini,modules,registry;
        readonly ComboBox kinds;
        readonly ListView timeline;
        readonly string output=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Reports");
        Recorder recorder;
        bool working;
        int shown;
        string last,lastPlugin;
        Evidence lastEvidence;
        ProcessTree lastTree;
        int S(int size) {return (int)Math.Round(size*scale);}
        T Put<T>(Control parent,T c,int x,int y,int w,int h,int fs=14,bool bold=false) where T:Control {
            c.Font=new Font("Microsoft YaHei UI",S(fs),bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
            c.SetBounds(S(x),S(y),S(w),S(h));
            parent.Controls.Add(c);return c;
        }
        Panel Box(int x,int y,int w,int h) {return Put(this,new Panel{BackColor=Card},x,y,w,h);}
        Label L(Control parent,string t,int x,int y,int w,int h,Color ink,int fs=14,bool bold=false) {
            return Put(parent,new Label{Text=t,UseMnemonic=false,BackColor=Color.Transparent,AutoEllipsis=true,
                ForeColor=ink,TextAlign=ContentAlignment.MiddleLeft},x,y,w,h,fs,bold);
        }
        Button B(Control parent,string text,int x,int y,int w,int h,Action click) {
            var b=Put(parent,new Button{Text=text,BackColor=Raised,ForeColor=White,FlatStyle=FlatStyle.Flat,
                Cursor=Cursors.Hand,UseVisualStyleBackColor=false},x,y,w,h,14,true);
            b.FlatAppearance.BorderColor=Edge;b.FlatAppearance.MouseOverBackColor=Color.FromArgb(80,65,63);
            b.Paint+=(o,e)=>{
                if(!b.Enabled) {
                    e.Graphics.Clear(Raised);
                    TextRenderer.DrawText(e.Graphics,b.Text,b.Font,b.ClientRectangle,Gray,
                        TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                }
            };
            b.Click+=delegate {try {click();}catch(Exception ex){Error(ex);}};
            return b;
        }
        TextBox Input(Control p,int x,int y,int w,string name) {
            var back=Put(p,new Panel{BackColor=Bg},x,y,w,36);
            var t=Put(back,new TextBox{BackColor=Bg,ForeColor=White,BorderStyle=BorderStyle.None,
                AccessibleName=name,AllowDrop=true},9,7,w-18,24);
            t.DragEnter+=(o,e)=>{if(e.Data.GetDataPresent(DataFormats.FileDrop))e.Effect=DragDropEffects.Copy;};
            t.DragDrop+=(o,e)=>{var paths=(string[])e.Data.GetData(DataFormats.FileDrop);if(paths.Length>0)t.Text=paths[0];};
            t.TextChanged+=delegate {tips.SetToolTip(t,t.Text);if(!t.Focused){t.SelectionStart=t.Text.Length;t.ScrollToCaret();}};
            return t;
        }
        CheckBox Check(string title,int y,bool on) {
            return Put(fields,new CheckBox{Text=title,Checked=on,ForeColor=White,Cursor=Cursors.Hand},20,y,328,28);
        }
        void Folder(TextBox field) {
            using(var dialog=new FolderBrowserDialog{Description="请选择专用文件夹，或将目录拖入路径框",ShowNewFolderButton=false}) {
                if(Directory.Exists(field.Text))dialog.SelectedPath=field.Text;
                if(dialog.ShowDialog(this)==DialogResult.OK)field.Text=dialog.SelectedPath;
            }
        }
        void Entry() {
            using(var dialog=new OpenFileDialog{Filter="程序或脚本|*.exe;*.cmd;*.bat;*.dll;*.ps1|所有文件|*.*",Title="选择插件入口，仅记录所在目录"}) {
                if(dialog.ShowDialog(this)==DialogResult.OK)plugin.Text=dialog.FileName;
            }
        }
        void Open(string path) {
            if(Directory.Exists(path)||File.Exists(path)) Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
            else throw new IOException("找不到报告文件");
        }
        Label Metric(Panel p,int x,int width,string label) {
            L(p,label,x,11,width,23,Gray,13);
            var value=L(p,"0",x,34,width,34,White,22,true);
            value.Font=new Font("Consolas",S(24),FontStyle.Bold,GraphicsUnit.Pixel);
            return value;
        }
        public MainForm() {
            Text="Connector Generator  ·  红警 3 插件观察工具";
            BackColor=Bg;ForeColor=White;
            StartPosition=FormStartPosition.CenterScreen;
            FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
            AutoScaleMode=AutoScaleMode.None;DoubleBuffered=true;
            var screen=Screen.PrimaryScreen.WorkingArea;
            using(var g=CreateGraphics())scale=Math.Min(g.DpiX/96f,Math.Min((screen.Width-24)/1090f,(screen.Height-48)/722f));
            ClientSize=new Size(S(1090),S(722));
            var top=Box(0,0,1090,84);
            top.Paint+=(o,e)=>{
                var g=e.Graphics;g.ScaleTransform(scale,scale);g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var fill=new LinearGradientBrush(new Rectangle(0,0,1090,84),Color.FromArgb(124,34,43),Color.FromArgb(37,39,49),0f))
                    g.FillRectangle(fill,0,0,1090,84);
                using(var pen=new Pen(Gold,2.5f)) {
                    g.DrawEllipse(pen,26,18,48,48);
                    g.DrawLines(pen,new[]{new Point(31,43),new Point(40,43),new Point(46,31),new Point(52,54),
                        new Point(59,39),new Point(63,43),new Point(70,43)});
                }
            };
            L(top,"Connector Generator",91,10,400,39,White,25,true);
            L(top,"RA3  /  插件观察与生成      ·      0.3.2",93,48,410,24,Gold,13);
            state=L(top,"●  待记录",660,23,226,38,Gold,16,true);state.TextAlign=ContentAlignment.MiddleRight;
            processView=B(top,"进程视图",505,23,143,38,ShowProcesses);
            history=B(top,"历史报告",916,23,147,38,delegate {Directory.CreateDirectory(output);Open(output);});
            fields=Box(26,105,362,518);
            L(fields,"观察范围",20,12,315,32,White,18,true);
            L(fields,"插件文件或目录",20,56,183,28,Gold,14,true);
            B(fields,"文件",214,54,60,32,Entry);
            B(fields,"目录",281,54,61,32,delegate {Folder(plugin);});
            plugin=Input(fields,20,94,322,"插件文件或目录");
            L(fields,"选择文件会观察所在目录，需自行启动插件。",20,134,325,25,Gray,13);
            L(fields,"游戏根目录",20,173,208,28,Gold,14,true);
            B(fields,"选择",267,168,75,32,delegate {Folder(game);});
            game=Input(fields,20,209,322,"游戏根目录");
            L(fields,"附加目录（可选）",20,260,233,28,Gold,14,true);
            B(fields,"选择",267,257,75,32,delegate {Folder(extra);});
            extra=Input(fields,20,298,322,"附加目录");
            L(fields,"",20,355,322,1,Gray).BackColor=Edge;
            L(fields,"探针",20,366,70,30,White,16,true);
            L(fields,"文件与进程时序始终开启",94,367,245,28,Gray,13);
            ini=Check("比较 INI 键名变化",403,true);
            modules=Check("观察目录内可见的 DLL 模块",436,true);
            registry=Check("比较当前用户 RA3 注册表项",469,false);
            tips.SetToolTip(registry,@"HKCU\Software\Electronic Arts\Electronic Arts\Red Alert 3，仅列出发生变化的值名，不导出数据。");
            var numbers=Box(406,105,658,80);
            elapsed=Metric(numbers,20,170,"录制时长");elapsed.Text="00:00.000";elapsed.ForeColor=Gold;
            events=Metric(numbers,211,110,"观察事件");files=Metric(numbers,369,117,"触及路径");warnings=Metric(numbers,526,110,"读取提示");
            var right=Box(406,201,658,422);
            L(right,"事件时间线",18,12,148,30,White,17,true);
            L(right,"显示最近 200 条，详细记录见报告",255,13,383,29,Gray,13).TextAlign=ContentAlignment.MiddleRight;
            timeline=Put(right,new ListView{BackColor=Bg,ForeColor=White,HeaderStyle=ColumnHeaderStyle.Nonclickable,
                View=View.Details,FullRowSelect=true,HideSelection=false,BorderStyle=BorderStyle.None,
                ShowItemToolTips=true,MultiSelect=false},18,53,622,237,13);
            timeline.Columns.Add("相对时间",S(101)); timeline.Columns.Add("事件",S(117));timeline.Columns.Add("文件或操作",S(375));
            kinds=Put(right,new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,
                BackColor=Raised,ForeColor=White,AccessibleName="标记类型"},18,313,160,32);
            kinds.Items.AddRange(new string[]{"启动插件","插件已生效","进入主菜单","触发功能","停用插件","游戏已退出","备注"});
            kinds.SelectedIndex=0;
            remark=Input(right,188,309,223,"补充说明");remark.MaxLength=100;
            mark=B(right,"打点",421,309,83,36,()=>Mark(false));
            point=B(right,"阶段快照",513,309,127,36,()=>Mark(true));
            L(right,"选择操作，可在中间补充说明。打点记录时间，快照还会对比当前文件。",18,357,617,44,Gray,13);
            var footer=Box(0,644,1090,78);
            message=L(footer,"先选择原插件包。可手工编辑规则，也可载入录制报告或规则项目。",26,10,343,56,Gray,14);
            share=B(footer,"定位 Agent 包",376,17,131,44,delegate {
                string zip=last+".zip";
                if(!File.Exists(zip))throw new IOException("找不到报告压缩包");
                Process.Start("explorer.exe","/select,\""+zip+"\"");
            });
            open=B(footer,"查看报告",516,17,112,44,delegate {Open(Path.Combine(last,"report.html"));});
            generate=B(footer,"生成 Connector",637,14,187,50,ShowGenerator);
            generate.ForeColor=Gold;generate.FlatAppearance.BorderColor=Gold;
            main=B(footer,"开始记录",833,14,230,50,()=>Toggle());
            main.BackColor=Color.FromArgb(168,48,52); main.FlatAppearance.BorderColor=Coral;
            main.FlatAppearance.MouseOverBackColor=Color.FromArgb(192,54,57);
            foreach(string arg in Environment.GetCommandLineArgs().Skip(1).Take(1))plugin.Text=arg;
            timer.Tick+=delegate {RefreshFeed();};timer.Start();
            FormClosing+=delegate(object sender,FormClosingEventArgs args) {
                if(working) {args.Cancel=true; return;}
                if(recorder!=null) {
                    args.Cancel=true;
                    if(MessageBox.Show(this,"结束记录并保存报告？","录制尚未结束",MessageBoxButtons.YesNo)==DialogResult.Yes)Toggle();
                }
            };
            FormClosed+=delegate {timer.Dispose();tips.Dispose();};
            UpdateButtons();
        }
        void UpdateButtons() {
            bool on=recorder!=null;
            fields.Enabled=generate.Enabled=!working&&!on;
            processView.Enabled=!working&&(on||lastTree!=null);
            kinds.Enabled=remark.Enabled=mark.Enabled=point.Enabled=on&&!working;
            main.Enabled=!working;share.Enabled=open.Enabled=last!=null&&!working;
            main.Text=on?"结束并生成报告":"开始记录";
            if(!working) {
                state.Text=on?"●  录制中":last!=null?"●  报告已保存":"●  待记录";
                state.ForeColor=on?Coral:last==null?Gold:Mint;
            }
        }
        void RefreshFeed() {
            if(recorder==null)return;
            elapsed.Text=Report.Time(recorder.Ms);
            events.Text=recorder.Total.ToString();files.Text=recorder.FileCount.ToString();
            warnings.Text=recorder.Warnings.ToString();
            var items=recorder.Since(shown);shown+=items.Length;
            if(items.Length==0)return;
            timeline.BeginUpdate();
            try {
                foreach(var e in items.Skip(Math.Max(0,items.Length-200))) {
                    string text=e.Subject+(e.Pid.HasValue?"  ·  PID "+e.Pid:"");
                    var row=new ListViewItem(new[]{Report.Time(e.Ms),e.Kind,text}){ToolTipText=text+"  "+e.Detail};
                    if(e.Kind=="标记"||e.Kind=="快照")row.ForeColor=Gold;
                    if(e.Pid.HasValue)row.ForeColor=Mint;
                    timeline.Items.Add(row);
                }
                while(timeline.Items.Count>200) timeline.Items.RemoveAt(0);
                timeline.EnsureVisible(timeline.Items.Count-1);
            } finally {timeline.EndUpdate();}
        }
        void Error(Exception e) {
            message.Text="操作未完成，详见提示。";
            MessageBox.Show(this,e.GetBaseException().Message,"Connector Generator",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
        async void Toggle() {
            if(working)return;
            working=true; UpdateButtons();
            try {
                if(recorder==null) {
                    var opt=new Options{Plugin=plugin.Text,Game=game.Text,Extra=extra.Text,Modules=modules.Checked,
                        Ini=ini.Checked,Registry=registry.Checked,Output=output};
                    var r=new Recorder(opt);
                    Directory.CreateDirectory(output);
                    state.Text="建立基线…";
                    message.Text="正在检查所选目录，请暂时不要操作插件。";
                    timeline.Items.Clear();shown=0;
                    try {await Task.Run(()=>r.Start());}catch {r.Dispose();throw;}
                    recorder=r;last=null;lastTree=null;lastEvidence=null;kinds.SelectedIndex=0;
                    message.Text="正在记录。可用进程视图关联解释器，生效后建议取阶段快照。";
                } else {
                    var r=recorder;
                    state.Text="正在核对…";
                    message.Text="正在生成报告并打包固定规范和校验工具。";
                    try {
                        last=await Task.Run(()=>r.Finish());
                        lastTree=r.Tree;lastEvidence=r.Data;lastPlugin=plugin.Text;
                        RefreshFeed();
                        message.Text="报告已保存。点击“生成 Connector”复核本轮候选项，或定位 Agent 包。";
                        tips.SetToolTip(message,last);
                    } finally {recorder=null;r.Dispose();}
                }
            } catch(Exception e) {Error(e);}
            finally {working=false; UpdateButtons();}
        }
        async void Mark(bool snapshot) {
            if(working||recorder==null)return;
            string text=kinds.Text+(remark.Text.Trim()==""?"":" · "+remark.Text.Trim());
            working=true; UpdateButtons();
            try {
                if(snapshot) {
                    state.Text="读取阶段快照…";
                    var r=recorder;
                    await Task.Run(()=>r.CapturePoint(text));
                } else recorder.Mark(text);
                remark.Clear();
                message.Text=(snapshot?"已保存阶段快照　":"已记录时间点　")+text;
                RefreshFeed();
            } catch(Exception e){Error(e);}
            finally {working=false;UpdateButtons();}
        }

        [STAThread] static void Main() {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
