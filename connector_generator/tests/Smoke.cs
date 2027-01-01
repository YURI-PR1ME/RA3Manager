using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;
using System.IO.Compression;
using ConnectorGenerator;

class Smoke {
    static void Assert(bool condition,string message) {
        if(!condition)throw new Exception(message);
        Console.WriteLine("PASS "+message);
    }
    static Process Launch(string file,string arg) {
        return Process.Start(new ProcessStartInfo(file,"\""+arg+"\"") {WorkingDirectory=Path.GetDirectoryName(file),UseShellExecute=false,CreateNoWindow=true});
    }
    [STAThread] static int Main() {
        Console.OutputEncoding=Encoding.UTF8;
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        string home=AppDomain.CurrentDomain.BaseDirectory;
        string root=Path.Combine(home,"模拟 01");
        string game=Path.Combine(root,"Game"),data=Path.Combine(game,"Data"),p=Path.Combine(root,"Plugin");
        string extra=Path.Combine(root,"Extra");
        string output=Path.Combine(home,"Reports");
        string exe=Path.Combine(p,"DemoPlugin.exe");
        try {
            Directory.CreateDirectory(data);
            Directory.CreateDirectory(Path.Combine(p,"payload"));
            Directory.CreateDirectory(extra);
            File.Copy(Path.Combine(home,"Mock.exe"),exe);
            File.Copy(Path.Combine(home,"Mock.exe"),Path.Combine(data,"ra3_1.12.game"));
            foreach(string dest in new[]{p,data})File.Copy(Path.Combine(home,"DemoLibrary.dll"),Path.Combine(dest,"DemoLibrary.dll"));
            if(File.Exists(Path.Combine(home,"NativeDemo.dll")))File.Copy(Path.Combine(home,"NativeDemo.dll"),Path.Combine(data,"NativeDemo.dll"));
            File.WriteAllText(Path.Combine(p,"payload","Rules.ini"),"[Rules]\r\nDifficulty=2\r\n");
            string ini=Path.Combine(data,"Options.ini");
            File.WriteAllText(ini,"[Example]\r\nenabled=0\r\nsecret=OLD_PRIVATE_VALUE\r\n");
            var opt=new Options{Game=game,Plugin=exe,Extra=extra,Output=output};
            using(var rec=new Recorder(opt)) {
                rec.Start();
                rec.Mark("启动插件");
                using(var app=Launch(exe,root)) {
                    Thread.Sleep(850);
                    app.WaitForExit(2200);
                    Assert(app.HasExited && app.ExitCode==0,"controlled plugin ran");
                }
                rec.CapturePoint("插件已生效");
                using(var child=Launch(Path.Combine(data,"ra3_1.12.game"),"game")) {
                    Thread.Sleep(1100);
                    rec.Mark("进入主菜单");
                    rec.Mark("触发功能 · 测试 <示例> & 设置");
                    File.Delete(Path.Combine(data,"ready.log"));
                    File.WriteAllText(ini,"[Example]\r\nenabled=0\r\nsecret=OLD_PRIVATE_VALUE\r\n");
                    child.WaitForExit(4000);
                    Assert(child.HasExited && child.ExitCode==0,"mock game ran");
                }
                Thread.Sleep(450);
                string dir=rec.Finish();
                var d=rec.Data;
                Assert(d.Final.Changes.Count==2 &&
                    d.Final.Changes.Any(c=>c.Path=="游戏/Data/Rules.ini") &&
                    d.Final.Changes.Any(c=>c.Path=="附加/Target.ini"),"net file diff");
                Assert(d.Final.Changes.Single(c=>c.Path=="游戏/Data/Rules.ini").Sources.Single()=="插件/payload/Rules.ini" &&
                    d.Final.Changes.Single(c=>c.Path=="附加/Target.ini").Sources.Single()=="插件/payload/Rules.ini",
                    "SHA-256 source mapping in game and external roots");
                Assert(d.Points[0].Changes.Single(c=>c.Path.EndsWith("Options.ini")).IniKeys.Length==2,"temporary INI changes");
                Assert(d.Temporary.Any(k=>k.EndsWith("ready.log")),"transient file");
                Assert(d.Events.Any(e=>e.Kind=="重命名"),"rename");
                Assert(d.Events.Any(e=>e.Kind=="发现进程" && e.Subject.EndsWith("DemoPlugin.exe")),"plugin path");
                Assert(d.Events.Any(e=>e.Kind=="发现游戏")&&d.Events.Any(e=>e.Kind=="游戏退出"),"game timing");
                if(File.Exists(Path.Combine(data,"NativeDemo.dll")))
                    Assert(d.Events.Any(e=>e.Kind=="加载可见" && e.Subject.EndsWith("NativeDemo.dll")),"scoped native module");
                string json=File.ReadAllText(Path.Combine(dir,"evidence.json"));
                string html=File.ReadAllText(Path.Combine(dir,"report.html"));
                Assert(!json.Contains("NEVER_EXPORT")&&!json.Contains("OLD_PRIVATE")&&!json.Contains("Users")&&!json.Contains("\"Keys\":"),"no values or machine paths");
                Assert(!html.Contains("<script>") && html.Contains("&lt;示例&gt; &amp; 设置"),"HTML encoding");
                Assert(html.Contains("外部目标根候选") && html.Contains("外部根目录与 Connector v2"),
                    "external root appears in report");
                using(var stream=File.OpenRead(dir+".zip"))
                using(var zip=new ZipArchive(stream,ZipArchiveMode.Read)) {
                    Assert(zip.GetEntry("README_FIRST.md")!=null && zip.GetEntry("verify.py")!=null &&
                        zip.GetEntry("contracts/v1/plugin.schema.json")!=null &&
                        zip.GetEntry("CONNECTOR_V2.md")!=null &&
                        zip.GetEntry("contracts/v2/plugin.schema.json")!=null &&
                        zip.GetEntry("contracts/v2/Test-Contracts.ps1")!=null &&
                        zip.GetEntry("contracts/v2/examples/corona/plugin.json")!=null,"self-contained v1/v2 ZIP");
                    Assert(!zip.Entries.Any(e=>e.FullName.EndsWith(".exe")||e.FullName.EndsWith(".dll")||e.FullName.EndsWith(".ini")),"no plugin payloads");
                }
                Assert(d.RelatedProcesses.Any(x=>x.Name=="Mock.exe" && x.Relation=="关联子进程"&&x.ParentPid>0),
                    "child process outside selected paths");
                Assert(!d.RelatedProcesses.Any(x=>x.Relation=="仅本机"),"session data minimized");
                Console.WriteLine(d.ProcessMode);
                var generator=new Builder(p,Builder.ReadReport(Path.Combine(dir,"evidence.json")));
                var project=generator.Recipe;
                project.Id="demo";project.ExternalId="extra";
                Assert(project.Files.Count==2&&project.Files.All(f=>!f.Selected),"INI replacements unchecked by default");
                foreach(var row in project.Files)row.Selected=true;
                var dest=PackageCompiler.Export(generator.Root,project,Path.Combine(home,"Generated"),true);
                string outputJson=File.ReadAllText(Path.Combine(dest,"demo","plugin.json"));
                Assert(outputJson.Contains("\"schemaVersion\":2")&&outputJson.Contains("\"location\":\"extra\"")
                    && outputJson.Contains("\"location\":\"game\"")&& !outputJson.Contains("connector.cmd"),"direct v2");
                Assert(File.Exists(Path.Combine(dest,"demo.zip")),"installable ZIP");
                bool risk=false;
                try {PackageCompiler.Export(generator.Root,project,home,false);}
                catch(InvalidDataException){risk=true;}
                Assert(risk,"whole configuration copy requires confirmation");
                Assert(Portable.AppendDirective(Encoding.UTF8.GetBytes("mine=1\n"),Encoding.UTF8.GetBytes("add-big abc.big\r\n"))
                    .SequenceEqual(Encoding.UTF8.GetBytes("mine=1\nadd-big abc.big\n")),"configuration line endings");
                bool escaped=false;
                try {Portable.Relative("../escape");}catch(InvalidDataException){escaped=true;}
                Assert(escaped,"path traversal refused");
                Console.WriteLine("REPORT "+dir);
            }
            Recipes.Run(home);
            var shared=new Scope(new Options {Plugin=Path.Combine(data,"ra3_1.12.game"), Game=game, Output=output});
            Assert(shared.Relative(Path.Combine(data,"ra3_1.12.game"))=="游戏/Data/ra3_1.12.game","shared game Data");
            string log=Path.Combine(game,"RA3Runtime","Logs","case");
            Directory.CreateDirectory(log);
            File.WriteAllText(Path.Combine(game,"RA3Runtime","runtime.json"),"{\"late\":[{\"id\":\"sample\"}]}");
            File.WriteAllText(Path.Combine(log,"session.log"),"begin case\ncreated 123\nlate failed sample private-reason\n");
            var probe=new Evidence{Final=new Checkpoint()};
            probe.Events.Add(new Event{Kind="发现游戏",Pid=123});
            probe.Events.Add(new Event{Kind="发现游戏",Pid=124});
            probe.Final.Changes.Add(new Change {Path="游戏/RA3Runtime/Logs/case/session.log",After=new FileInfoAtTime()});
            ExecutorProbe.Inspect(game,probe,s=>{throw new Exception(s);});
            Assert(probe.ExecutorChecks.Any(s=>s.Contains("123")&&s.Contains("失败")) &&
                probe.ExecutorChecks.Any(s=>s.Contains("124")&&s.Contains("未发现")) &&
                !probe.ExecutorChecks.Any(s=>s.Contains("private-reason")),"B2 invocation vs missing session, no raw log text");
            return 0;
        } catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
