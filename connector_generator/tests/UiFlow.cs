using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Threading;
using System.Diagnostics;
using System.Reflection;

// Load the distributed EXE alone, without access to any files from the source kit.
class UiFlow {
    static Form form;
    static T Field<T>(string key) {
        return (T)form.GetType().GetField(key,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(form);
    }
    static void Wait(Func<bool> predicate,string message) {
        var elapsed=Stopwatch.StartNew();
        while(!predicate() && elapsed.ElapsedMilliseconds<12000) {
            Application.DoEvents();
            Thread.Sleep(15);
        }
        if(!predicate())throw new Exception("Timed out: "+message);
        Console.WriteLine("PASS "+message);
    }
    static void TryDialog(string field,string home) {
        using(var timer=new System.Windows.Forms.Timer {Interval=150}) {
            int attempts=0; bool clicked=false,passed=false;
            timer.Tick+=delegate {
                if(++attempts>60){Console.Error.WriteLine("dialog timeout "+field);Environment.Exit(3);}
                var w=Application.OpenForms.Cast<Form>().FirstOrDefault(x=>x!=form);
                if(w==null)return;
                w.Opacity=0;w.Location=new Point(-18000,-18000);
                var list=w.Controls.OfType<ListView>().Single();
                if(list.Items.Count<1)return;
                if(field=="processView"){passed=true;w.Close();return;}
                var save=w.Controls.OfType<Button>().SingleOrDefault(x=>x.Text=="生成适配包");
                if(!clicked&&save!=null&&save.Enabled) {
                    list.Items[0].Checked=true;
                    var confirm=w.Controls.OfType<CheckBox>().Single();
                    confirm.Checked=true;
                    using(var img=new Bitmap(w.Width,w.Height)) {
                        w.DrawToBitmap(img,new Rectangle(Point.Empty,img.Size));img.Save(Path.Combine(home,"generate.png"));
                    }
                    clicked=true;save.PerformClick();
                } else if(clicked&&w.Controls.OfType<Button>().Any(x=>x.Text=="打开输出目录")) {
                    passed=true;w.Close();
                }
            };
            timer.Start();Field<Button>(field).PerformClick();timer.Stop();
            if(!passed)throw new Exception("Dialog failed: "+field);
            Console.WriteLine("PASS "+field+" dialog");
        }
    }
    static Button ButtonNamed(Form w,string text) {
        return w.Controls.OfType<Button>().Single(x=>x.Text==text);
    }
    static void FillRow(Form editor,string action,string target,string home) {
        using(var t=new System.Windows.Forms.Timer{Interval=90}) {
            t.Tick+=delegate {
                var row=Application.OpenForms.Cast<Form>().FirstOrDefault(w=>w!=form&&w!=editor);
                if(row==null)return;
                t.Stop();row.Opacity=0;row.Location=new Point(-18000,-18000);
                var fields=row.Controls.OfType<Panel>().SelectMany(p=>p.Controls.OfType<TextBox>()).ToArray();
                if(target==null) {
                    var log=fields.Single(x=>x.AccessibleName=="日志文件");
                    if(!log.Visible)throw new Exception("log settings hidden");
                    log.Text="panel.log";
                    fields.Single(x=>x.AccessibleName=="状态行前缀").Text="state:";
                    fields.Single(x=>x.AccessibleName=="日志条件").Text="pid={gamePid} ready=1";
                } else {
                    if(fields.Single(x=>x.AccessibleName=="来源").Text!="Rules.ini")throw new Exception("entry missing");
                    fields.Single(x=>x.AccessibleName=="目标").Text=target;
                }
                using(var img=new Bitmap(row.Width,row.Height)) {
                    row.DrawToBitmap(img,new Rectangle(Point.Empty,img.Size));img.Save(Path.Combine(home,target==null?"launcher.png":"rule.png"));
                }
                ButtonNamed(row,"应用规则").PerformClick();
                if(row.DialogResult!=DialogResult.OK)throw new Exception("Could not apply rule: "+
                    String.Join(" / ",row.Controls.OfType<Label>().Select(x=>x.Text)));
            };
            t.Start();
            ButtonNamed(editor,action).PerformClick();
        }
    }
    static void ManualEditor(string home) {
        using(var t=new System.Windows.Forms.Timer{Interval=120}) {
            int count=0,step=0;
            t.Tick+=delegate {
                if(++count>80)throw new Exception("Manual editor timeout");
                var w=Application.OpenForms.Cast<Form>().FirstOrDefault(x=>x!=form);
                if(w==null)return;
                w.Opacity=0;w.Location=new Point(-18000,-18000);
                if(!ButtonNamed(w,"添加规则").Enabled)return;
                var list=w.Controls.OfType<ListView>().Single();
                if(step==0) {
                    t.Stop();
                    if(list.Items.Count!=0||!ButtonNamed(w,"保存规则").Enabled||!ButtonNamed(w,"载入规则").Enabled)
                        throw new Exception("No empty project");
                    FillRow(w,"添加规则","Data/First.ini",home);
                    FillRow(w,"编辑","Data/Second.ini",home);
                    if(list.Items[0].SubItems[3].Text!="Data/Second.ini")throw new Exception("edit");
                    ButtonNamed(w,"移除").PerformClick();
                    if(list.Items.Count!=0)throw new Exception("remove");
                    FillRow(w,"添加规则","Data/Manual.ini",home);
                    ButtonNamed(w,"校验规则").PerformClick();step=1;t.Start();
                } else if(step==1) {
                    if(!w.Controls.OfType<Label>().Any(x=>x.Text.StartsWith("规则校验通过")))
                        throw new Exception("validation");
                    w.Controls.OfType<CheckBox>().Single().Checked=true;
                    ButtonNamed(w,"生成适配包").PerformClick();step=2;
                } else if(w.Controls.OfType<Button>().Any(x=>x.Text=="打开输出目录")) {
                    t.Stop();step=3;w.Close();
                }
            };
            t.Start();Field<Button>("generate").PerformClick();
            if(step!=3)throw new Exception("manual editor did not complete");
            var projects=Directory.GetFiles(Path.Combine(home,"Connectors"),"recipe.json",SearchOption.AllDirectories);
            if(projects.Length!=2||!projects.Any(f=>File.ReadAllText(f).Contains("Data/Manual.ini")))
                throw new Exception("manual project missing");
            Console.WriteLine("PASS UI empty project, add, edit, remove, validate and export with recipe");
        }
    }
    static void LauncherEditor(string home) {
        using(var t=new System.Windows.Forms.Timer{Interval=120}) {
            int count=0,step=0;
            t.Tick+=delegate {
                if(++count>80)throw new Exception("Launcher editor timeout");
                var w=Application.OpenForms.Cast<Form>().FirstOrDefault(x=>x!=form);
                if(w==null)return;
                w.Opacity=0;w.Location=new Point(-18000,-18000);
                if(!ButtonNamed(w,"添加规则").Enabled)return;
                if(step==0) {
                    t.Stop();
                    var list=w.Controls.OfType<ListView>().Single();
                    if(list.Items.Count!=1||list.Items[0].Checked||list.Items[0].SubItems[1].Text!="独立 EXE")
                        throw new Exception("Missing optional EXE candidate");
                    list.Items[0].Selected=true;
                    FillRow(w,"编辑",null,home);
                    list.Items[0].Checked=true;
                    w.Controls.OfType<CheckBox>().Single().Checked=true;
                    ButtonNamed(w,"生成适配包").PerformClick();
                    step=1;t.Start();
                } else if(w.Controls.OfType<Button>().Any(x=>x.Text=="打开输出目录")) {
                    t.Stop();step=2;w.Close();
                }
            };
            Field<TextBox>("plugin").Text=Path.Combine(home,"LauncherFixture.exe");
            t.Start();Field<Button>("generate").PerformClick();
            string plan=Directory.GetFiles(Path.Combine(home,"Connectors"),"launcher-plan.json",SearchOption.AllDirectories).Single();
            if(step!=2||!File.ReadAllText(plan).Contains("pid={gamePid} ready=1"))throw new Exception("Missing launcher rule");
            Console.WriteLine("PASS UI independent EXE, log settings and export");
        }
    }
    static void InstallerEditor(string home) {
        using(var t=new System.Windows.Forms.Timer{Interval=120}) {
            int count=0,step=0;
            t.Tick+=delegate {
                if(++count>80)throw new Exception("Installer editor timeout");
                var w=Application.OpenForms.Cast<Form>().FirstOrDefault(x=>x!=form);
                if(w==null)return;
                w.Opacity=0;w.Location=new Point(-18000,-18000);
                if(!ButtonNamed(w,"添加规则").Enabled)return;
                var list=w.Controls.OfType<ListView>().Single();
                if(step==0) {
                    if(list.Items.Count!=1||list.Items[0].SubItems[1].Text!="独立 EXE")
                        throw new Exception("Unexpected default for neutral EXE name");
                    step=1;ButtonNamed(w,"按安装器分析").PerformClick();
                } else if(step==1) {
                    if(list.Items.Count!=1||list.Items[0].Checked||list.Items[0].SubItems[1].Text!="安装资源"
                        ||list.Items[0].SubItems[3].Text!="Data/Demo.ini")
                        throw new Exception("Expected one optional installer resource");
                    list.Items[0].Checked=true;
                    w.Controls.OfType<CheckBox>().Single().Checked=true;
                    using(var img=new Bitmap(w.Width,w.Height)) {
                        w.DrawToBitmap(img,new Rectangle(Point.Empty,img.Size));img.Save(Path.Combine(home,"installer.png"));
                    }
                    step=2;ButtonNamed(w,"生成适配包").PerformClick();
                } else if(w.Controls.OfType<Button>().Any(x=>x.Text=="打开输出目录")) {
                    t.Stop();step=3;w.Close();
                }
            };
            string input=Path.Combine(home,"Utility.exe");
            File.Copy(Path.Combine(home,"Demo_v2.0.5_Installer.exe"),input);
            Field<TextBox>("plugin").Text=input;
            t.Start();Field<Button>("generate").PerformClick();
            var doc=Directory.GetFiles(Path.Combine(home,"Connectors"),"plugin.json",SearchOption.AllDirectories)
                .Select(path=>File.ReadAllText(path)).Single(x=>x.Contains("Data/Demo.ini"));
            if(step!=3||doc.Contains("\"connector\"")||doc.Contains("Utility.exe"))
                throw new Exception("Expected a pure static installer package");
            Console.WriteLine("PASS UI manual installer analysis, unchecked resource and pure A export");
        }
    }
    [STAThread] static int Main() {
        Application.ThreadException+=(sender,ev)=>{Console.Error.WriteLine(ev.Exception);Environment.Exit(2);};
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        string home=AppDomain.CurrentDomain.BaseDirectory;
        string root=Path.Combine(home,"模拟 01");
        string game=Path.Combine(root,"Game"),p=Path.Combine(root,"Plugin");
        try {
            var app=Assembly.LoadFrom(Path.Combine(home,"connector_generator.exe"));
            using(form=(Form)Activator.CreateInstance(app.GetType("ConnectorGenerator.MainForm",true),true)) {
                form.StartPosition=FormStartPosition.Manual;form.Location=new Point(-20000,-20000);
                form.ShowInTaskbar=false;form.Opacity=0;form.Show();Application.DoEvents();
                var plugin=Field<TextBox>("plugin");
                var gameInput=Field<TextBox>("game");
                var main=Field<Button>("main");
                var share=Field<Button>("share");
                plugin.Text=@"D:\Tools\DemoPlugin\DemoPlugin.exe";
                gameInput.Text=@"D:\Games\Red Alert 3";
                using(var img=new Bitmap(form.Width,form.Height)) {
                    form.DrawToBitmap(img,new Rectangle(Point.Empty,img.Size));img.Save(Path.Combine(home,"preview.png"));
                }
                Wait(()=>main.Enabled && !share.Enabled,"UI initial state");
                plugin.Text=Path.Combine(p,"DemoPlugin.exe");
                gameInput.Text=game;
                main.PerformClick();
                Wait(()=>main.Enabled && Field<Button>("point").Enabled,"EXE started recording");
                Field<TextBox>("remark").Text="测试标记";
                Field<Button>("mark").PerformClick();
                string example=Path.Combine(game,"临时 示例.ini");
                File.WriteAllText(example,"[Test]\r\nCheck=1\r\n");
                Field<ComboBox>("kinds").SelectedIndex=1;
                Field<Button>("point").PerformClick();
                Wait(()=>main.Enabled && Field<ListView>("timeline").Items.Count>=4,"UI mark and snapshot");
                File.Delete(example);
                File.Copy(Path.Combine(p,"payload","Rules.ini"),Path.Combine(game,"Data","Export.ini"));
                main.PerformClick();
                Wait(()=>main.Enabled && share.Enabled && Field<Button>("open").Enabled,"EXE exported a report");
                var last=Field<string>("last");
                string report=File.ReadAllText(Path.Combine(last,"report.md"));
                Wait(()=>File.Exists(last+".zip") && report.Contains("临时 示例.ini") && report.Contains("测试标记")
                    && report.Contains("RA3_RESULT") && report.Contains("Connector v1 固定规范"),"standalone kit and recorded evidence");
                TryDialog("processView",home);
                TryDialog("generate",home);
                var packages=Directory.GetFiles(Path.Combine(home,"Connectors"),"plugin.json",SearchOption.AllDirectories);
                Wait(()=>packages.Length==1 && File.ReadAllText(packages[0]).Contains("Data/Export.ini"),"UI exported usable static package");
                plugin.Text=Path.Combine(p,"payload","Rules.ini");
                ManualEditor(home);
                LauncherEditor(home);
                InstallerEditor(home);
                for(int i=0;i<10;++i){Application.DoEvents();Thread.Sleep(25);} form.Close();
            }
            return 0;
        } catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
