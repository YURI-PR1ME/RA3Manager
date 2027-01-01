using System;
using System.IO;
using System.Text;
using System.Net;
using System.Linq;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace ConnectorGenerator {
    internal sealed class Report {
        readonly StringBuilder html=new StringBuilder(),md=new StringBuilder();
        static readonly Encoding Utf8=new UTF8Encoding(false);
        static string H(string s){return WebUtility.HtmlEncode(s??"");}
        static string M(string s){
            return (s??"").Replace("\\","\\\\").Replace("|","\\|").Replace("<","&lt;").Replace(">","&gt;")
                .Replace("[","\\[").Replace("]","\\]").Replace("*","\\*").Replace("~","\\~").Replace("¶"," ")
                .Replace(Convert.ToChar(96).ToString(), "&#96;").Replace("\r"," ").Replace("\n"," ");
        }
        public static string Time(long ms) {
            var t=TimeSpan.FromMilliseconds(ms);
            return String.Format("{0:00}:{1:00}.{2:000}",(int)t.TotalMinutes,t.Seconds,t.Milliseconds);
        }
        static bool Reserved(string key) {
            return key.Equals("游戏/RA3.exe",StringComparison.OrdinalIgnoreCase)||
                key.Equals("游戏/RA3Runtime",StringComparison.OrdinalIgnoreCase)||
                key.StartsWith("游戏/RA3Runtime/",StringComparison.OrdinalIgnoreCase);
        }
        static string RootOf(string path) {
            int slash=path.IndexOf('/');
            return slash<0?path:path.Substring(0,slash);
        }
        static string LeafOf(string path) {
            string root=RootOf(path);
            return path.Length>root.Length?path.Substring(root.Length+1):"";
        }
        static bool OutsideGame(Change c) {
            return !RootOf(c.Path).Equals("游戏",StringComparison.Ordinal);
        }
        static bool Candidate(Change c) {
            if(RootOf(c.Path)=="插件" || Reserved(c.Path) || c.After==null || c.Kind=="未核实")return false;
            string ext=Path.GetExtension(c.Path).ToLowerInvariant();
            return !new[]{".tmp",".log",".bak",".dmp",".ra3replay",".sav",".ra3skirmish"}.Contains(ext);
        }
        static string Examples(IEnumerable<string> choices) {
            var sample=choices.Distinct(Scope.Eq).Take(4).ToArray();
            return String.Join("、",sample.Take(3))+(sample.Length>3?" 等":"");
        }
        static void Infer(Evidence d) {
            var notes=d.Suggestions;
            bool installer=d.Entry!=null&&InstallerResources.LooksLikeInstaller(d.Entry);
            if(installer)notes.Add("A 类安装器候选。先核对安装产物，可在生成窗口按安装器分析内置离线资源。不要把一次安装设为每局运行。");
            var changes=d.Final.Changes;
            var mapped=changes.Where(c=>Candidate(c)&&c.Sources.Length>0).ToList();
            var other=changes.Where(c=>Candidate(c)&&c.Sources.Length==0).ToList();
            var gameMapped=mapped.Where(c=>!OutsideGame(c)).ToList();
            var externalMapped=mapped.Where(OutsideGame).ToList();
            var gameOther=other.Where(c=>!OutsideGame(c)).ToList();
            var externalOther=other.Where(OutsideGame).ToList();
            var externalChanges=changes.Where(c=>OutsideGame(c)&&RootOf(c.Path)!="插件").ToList();
            var game=d.Events.FirstOrDefault(e=>e.Kind=="发现游戏"||e.Kind=="游戏已在运行");
            var started=d.Events.Where(e=>e.Kind=="进程已在运行"&&(e.Subject.StartsWith("插件/")||Scope.Eq.Equals(e.Subject,d.Entry))).ToList();
            int games=d.Events.Count(e=>e.Kind=="发现游戏"||e.Kind=="游戏已在运行");
            if(started.Count>0)notes.Add("录制前已有程序 · "+Examples(started.Select(e=>e.Subject))+"。本轮看到 "+games+" 次游戏进程。常驻程序可能在每次游戏创建后执行操作，启动器的打开时间不能确定加载阶段。");
            var found=d.Events.Where(e=>e.Kind=="发现进程" && (e.Subject.StartsWith("插件/")||Scope.Eq.Equals(e.Subject,d.Entry))).ToList();
            if(gameMapped.Count>0)notes.Add("A · 直接复制候选。"+Examples(gameMapped.Select(c=>c.Path))+
                " 与插件目录基线中的文件内容一致。确认离线复制即可生效后，把来源和目标写入 claims。若有多个同内容来源，先确认版本。");
            if(externalMapped.Count>0)notes.Add("外部目标根候选。检测到游戏目录之外的同内容变化："+Examples(externalMapped.Select(c=>c.Path))+
                "。v1 的 claims 只能相对 gameDir，不能用它部署这些文件；若确认是插件部署目标，需要 Connector v2 的 target location，并由用户在本机 Manager 中绑定该目录。若只是启动器或只读依赖，声明为 reference location。目录角色必须由用户确认。");
            if(gameOther.Count>0)notes.Add("A · 检查生成逻辑。"+Examples(gameOther.Select(c=>c.Path))+
                " 在结束时仍有差异，未找到相同内容的插件源文件。核实是否由插件生成，并排除游戏自身写入。需要生成时由 enable static 写入暂存目录，返回 files 和 SHA-256。");
            if(externalOther.Count>0)notes.Add("外部根变化。"+Examples(externalOther.Select(c=>c.Path))+
                " 有差异但未找到同内容的插件基线文件。先确认是插件生成/合并、用户已有文件，还是启动器自身写入；若确认为部署目标，需要 v2 target location 和用户绑定，不能直接写成 v1 的 gameDir 目标。");
            if(externalChanges.Count>0)notes.Add("协议要求。本报告检测到游戏目录之外的变化；若这些变化属于插件部署，必须使用 Connector v2 的 locations、claims.location、上下文 locations 和运行清单 locations；v1 不能表达外部 target 根。Manager 需要用户为 target 位置选择目录，Manager 负责 claims 文件的备份、冲突和还原。");
            if(changes.Any(c=>Reserved(c.Path)))notes.Add("存在启动器保留路径的变化。RA3.exe 和 RA3Runtime 由 Manager 管理，不应作为插件的独占目标。");
            if(changes.Any(c=>!OutsideGame(c)&&c.Kind=="删除"))notes.Add("有游戏文件被删除。先核实它是原有资源还是本次产生的临时文件。v1 的复制声明不能表达任意删除。");
            if(d.Points.Any(cp=>cp.Changes.Any(c=>!changes.Any(last=>Scope.Eq.Equals(c.Path,last.Path)))))
                notes.Add("阶段快照中有结束时已恢复的变化。检查是否属于每局准备和退出清理，避免直接当作永久部署。");
            if(d.Entry!=null && new[]{".bat",".cmd",".ps1",".vbs",".js"}.Contains(Path.GetExtension(d.Entry).ToLowerInvariant()))
                notes.Add("所选入口是脚本。可在进程视图手动关联目录外的解释器。仅凭进程名无法判断运行了哪个脚本。");
            if(installer)notes.Add("在线安装可能使用与内置资源不同的版本，请分别核对摘要。");
            else if(game==null)notes.Add("运行阶段未判定。本轮没有观察到游戏目录内的 .game 进程。如需区分 B1 和 B2，请从游戏启动前开始记录，覆盖主菜单、实际功能和游戏退出。");
            else {
                var early=found.Where(e=>e.Ms<game.Ms).ToList();
                var late=found.Where(e=>e.Ms>=game.Ms).ToList();
                if(early.Count>0)notes.Add("B1 · 验证是否必须提前运行。"+Examples(early.Select(e=>e.Subject))+
                    " 先于游戏被观察到。只在每局都要主动完成准备、且不需要游戏 PID 时使用 enable early。一次性配置优先验证 A。");
                if(late.Count>0)notes.Add("B2 或手动操作 · "+Examples(late.Select(e=>e.Subject))+
                    " 在游戏可见后被观察到。若每局都要等 PID 或主菜单，考虑 enable late。若只在点击时需要，考虑 action。");
                if(started.Count!=0 && d.Events.Any(e=>e.Ms>=game.Ms&&e.Subject.StartsWith("插件/")&&e.Kind.EndsWith("通知")))
                    notes.Add("B2 候选 · 游戏创建后插件目录出现活动。请验证该常驻程序怎样识别本局 PID 和就绪条件。不能仅据日志写入判断已成功加载。");
                if(started.Count==0&&early.Count==0&&late.Count==0)notes.Add("本轮没有确认插件进程。检查脚本解释器和启动前已打开的程序。证据不足以排除运行时任务。");
            }
            if(d.Events.Any(e=>e.Kind=="标记" && e.Subject.StartsWith("触发功能")))
                notes.Add("手动操作 · 对照“触发功能”标记与其后窗口、进程和文件的变化，确认可单独复现后绑定 ui.buttons 和 action。需要游戏时声明 requiresGame。");
            if(d.Events.Any(e=>e.Kind=="加载可见" && e.Detail.EndsWith(".game",StringComparison.OrdinalIgnoreCase)))
                notes.Add("游戏进程中观察到了目录内的 DLL。模块可见只说明取样时已加载，不能据此确定加载方式或就绪条件。");
            if(d.Events.Any(e=>e.Kind=="游戏退出") && d.Events.Any(e=>e.Kind=="结束时仍在运行"&&e.Subject.StartsWith("插件/")))
                notes.Add("退出清理 · 游戏退出后仍有插件程序运行。先确认它是否应常驻。仅清理本局创建的资源，按需实现 onExit，并兼容 startup_aborted。");
            if(!mapped.Any()&&!other.Any())notes.Add("未找到可直接建议的持久部署目标。不要把缓存、日志或仅有一次目录通知的路径直接写进 claims。");
            notes.Add("复核办法 · 另录一次只运行游戏的对照组，再仅改变一个插件设置。检查哪些差异稳定重现，并为成功、未就绪和失败分别确定 Status。");
        }
        void Heading(string title) {
            html.Append("<h2>"+H(title)+"</h2>");
            md.AppendLine().AppendLine("## "+M(title)).AppendLine();
        }
        void Paragraph(string content) {
            html.Append("<p>"+H(content)+"</p>");
            md.AppendLine(M(content)).AppendLine();
        }
        void Table(string[] titles,IEnumerable<string[]> rows,int max=500) {
            html.Append("<div class='scroll'><table><thead><tr>");
            foreach(var title in titles)html.Append("<th>"+H(title)+"</th>");
            html.Append("</tr></thead><tbody>");
            md.AppendLine("| "+String.Join(" | ",titles.Select(M))+" |").AppendLine("|"+String.Join("|",titles.Select(k=>"---"))+"|");
            int count=0;
            foreach(var row in rows) {
                count++;
                if(count>max)continue;
                html.Append("<tr>");
                foreach(string cell in row)html.Append("<td>"+H(cell)+"</td>");
                html.Append("</tr>");
                md.AppendLine("| "+String.Join(" | ",row.Select(M))+" |");
            }
            html.Append("</tbody></table></div>");
            md.AppendLine();
            if(count>max)Paragraph("展示前 "+max+" 项，共 "+count+" 项。其余见 evidence.json。");
        }
        static string Meta(FileInfoAtTime value) {
            if(value==null)return "—";
            return value.Bytes+" B · "+(value.Sha256==null?"未计算":value.Sha256.Substring(0,12));
        }
        void Diff(Checkpoint cp) {
            if(cp.Changes.Count>0)Table(new[]{"类型","文件","基线大小及摘要","取样大小及摘要","INI 键变化"},
                cp.Changes.Select(c=>new[]{c.Kind,c.Path,Meta(c.Before),Meta(c.After),String.Join("，",c.IniKeys.Take(20))+
                    (c.IniKeys.Length>20?" 等 "+c.IniKeys.Length+" 项":"")}));
            if(cp.RegistryChanges.Count>0)Paragraph("RA3 注册表值名变化　"+String.Join("，",cp.RegistryChanges));
            if(cp.RegistryChanges.Count==0 && cp.Changes.Count==0)Paragraph("与录制开始相比未发现可确认的差异。");
        }
        void Build(Evidence d) {
            string title=d.Plugin+" · Connector 观察报告";
            html.Append(@"<!doctype html><html lang='zh-CN'><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'>
<meta http-equiv='Content-Security-Policy' content=""default-src 'none';style-src 'unsafe-inline'"">
<title>"+H(title)+@"</title><style>
*{box-sizing:border-box}body{margin:0;background:#f1f2f4;color:#212d39;font:15px/1.75 'Microsoft YaHei UI',sans-serif}
main{max-width:1160px;margin:auto;padding:34px 4% 64px}header{padding:28px 32px;background:#202b38;color:white;border-top:5px solid #c34739}
small{color:#e9c396;font-weight:bold;letter-spacing:2px}h1{font-size:28px;line-height:1.4;margin:10px 0;overflow-wrap:anywhere}
h2{font-size:20px;margin:32px 0 12px;padding-left:12px;border-left:4px solid #b13f36}
p{overflow-wrap:anywhere;margin:9px 0}.note{background:#fff;padding:14px 20px;margin:8px 0;border:1px solid #dce1e5}
.cards{display:flex;flex-wrap:wrap;gap:2px}.cards div{padding:17px 20px;flex:1 1 150px;background:white;color:#5b6874}
b{display:block;color:#26374a;font:700 25px/1.5 Consolas,monospace}.scroll{overflow:auto;max-height:620px}
table{border-collapse:collapse;width:100%;background:white;font-size:13px}th,td{text-align:left;vertical-align:top;padding:10px 13px;border-bottom:1px solid #e3e7eb;overflow-wrap:anywhere}
th{color:#354758;background:#e2e7ed;position:sticky;top:0;white-space:nowrap}td:first-child{white-space:nowrap;color:#943931}
tr:hover{background:#fff7ed}details{margin:10px 0}summary{cursor:pointer;font-weight:bold}header p{color:#cbd4dd}
@media print{body{background:white}main{padding:0}.scroll{max-height:none;overflow:visible}tr{break-inside:avoid}header,small,header p{color:black}}
</style><main><header><small>RA3MANAGER　 /　 CONNECTOR GENERATOR</small><h1>"+H(title)+"</h1>");
            md.AppendLine("# "+M(title)).AppendLine();
            Paragraph(d.StartLocal+"　·　"+String.Join("、",d.Areas)+"　·　"+(d.Entry??"按目录观察"));
            html.Append("</header><div class='cards'>");
            var stats=new Dictionary<string,string>{{"观察时长",Time(d.DurationMs)},{"最终文件差异",d.Final.Changes.Count.ToString()},
                {"阶段快照",d.Points.Count.ToString()},{"时间线事件",d.Events.Count.ToString()},{"读取提示",d.Warnings.Count.ToString()}};
            foreach(var p in stats)html.Append("<div>"+H(p.Key)+"<b>"+H(p.Value)+"</b></div>");
            html.Append("</div>");
            md.AppendLine(String.Join(" · ",stats.Select(p=>p.Key+" "+p.Value))).AppendLine();
            Paragraph("交给 Agent 前先核对文件名、配置键名和手动备注。发送本轮同名 ZIP。包内 README_FIRST.md 提供任务说明，含固定规范、v1/v2 各四份 Schema、调用示例与离线校验工具，不含原插件文件或管理器源码。");
            Paragraph("生成适配包时，在 Generator 中选择原插件目录，点击“生成 Connector”。可载入本轮 evidence.json。报告 ZIP 不含原资源。运行时任务需要单独确认。");
            Heading("编写 Connector 时先验证什么");
            Paragraph("以下为时序和文件内容推断。单次观察不能证明哪个进程写入了文件，也不能证明某个启动阶段必需。");
            foreach(string s in d.Suggestions) {
                html.Append("<div class='note'>"+H(s)+"</div>");
                md.AppendLine("- "+M(s));
            }
            Heading("候选部署目标");
            var targets=d.Final.Changes.Where(Candidate).ToList();
            if(targets.Count==0)Paragraph("本次未列出候选目标。");
            else Table(new[]{"根","根内路径","插件基线中的同内容文件","判断依据"},targets.Select(c=>new[]{
                RootOf(c.Path),LeafOf(c.Path),c.Sources.Length==0?"待查":String.Join("，",c.Sources),
                c.Sources.Length>0?"完整 SHA-256 一致":c.Kind+"，来源未确认"}));
            var external=d.Final.Changes.Where(c=>OutsideGame(c)&&RootOf(c.Path)!="插件").ToList();
            if(external.Count>0) {
                Heading("外部根目录与 Connector v2");
                Paragraph("报告观察到游戏目录之外的变化："+String.Join("、",external.Select(c=>RootOf(c.Path)).Distinct().ToArray())+
                    "。v1 的 claims 只能相对 gameDir，不能用它部署这些文件。");
                Paragraph("如果某个外部根是插件部署目标，必须使用 Connector v2 的 target location：插件声明位置 ID、角色和标记，用户在 Manager 中选择并绑定该目录，Manager 负责 claims 文件的备份、冲突和还原。若该目录只是启动器或只读工具依赖，应声明 reference location。报告无法判断目录角色，需用户确认。");
                Paragraph("v2 插件清单使用 schemaVersion 2、claims.location、locations；上下文和 runtime.json 带 locations；生成的 Status files 带 location。");
            }
            if(d.ExecutorChecks.Count>0) {
                Heading("B2 调用核对");
                foreach(var detail in d.ExecutorChecks)Paragraph(detail);
            }
            Heading("关联进程");
            Paragraph("采集方式 · "+d.ProcessMode+"。父 PID 来自系统记录，关联关系只说明进程链。窗口或进程出现不能证明功能已生效。");
            if(d.RelatedProcesses.Count==0)Paragraph("本轮没有确认关联进程。可在录制中打开进程视图，手动关联脚本解释器。");
            else Table(new[]{"首次发现","最后状态","PID","父 PID","程序","依据","来源"},d.RelatedProcesses.Select(p=>new[]{
                p.Baseline?"录制前已在运行":Time(p.StartMs),p.EndMs.HasValue?Time(p.EndMs.Value)+" 不再可见":"结束时可见",
                p.Pid.ToString(),p.ParentPid.ToString(),p.Name,p.Relation,p.Source}),1000);
            Heading("关键时序");
            var key=d.Events.Where(e=>!e.Kind.EndsWith("通知") && e.Kind!="重命名").ToList();
            Timeline(key);
            Heading("最终差异");
            Paragraph("记录开始与结束的对比。摘要列展示 SHA-256 前 12 位。INI 与注册表只列键名，+ 为新增，~ 为改变，- 为删除。");
            Diff(d.Final);
            foreach(var point in d.Points) {
                Heading("阶段快照　"+Time(point.Ms)+"　"+point.Name);
                Diff(point);
                var matches=point.Changes.Where(c=>Candidate(c)&&c.Sources.Length>0).ToList();
                if(matches.Count!=0)Table(new[]{"根","本阶段根内路径","与插件基线内容一致的文件"},
                    matches.Select(c=>new[]{RootOf(c.Path),LeafOf(c.Path),String.Join("，",c.Sources)}));
            }
            if(d.Temporary.Count!=0) {
                Heading("有目录通知但无最终差异");
                Paragraph("可能是临时文件、目录操作、内容已还原或只更新时间。");
                Table(new[]{"路径"},d.Temporary.Select(p=>new[]{p}),100);
            }
            Heading("插件基线资源清单");
            if(d.PluginFiles.Count==0)Paragraph("没有可分离的插件基线文件。");
            else Table(new[]{"包内候选文件","大小与 SHA-256 前缀"},d.PluginFiles.Select(p=>new[]{p.Key,Meta(p.Value)}),150);
            Heading("RA3Manager Connector v1 固定规范");
            string standard=Bundle.Read("CONNECTOR_V1.md");
            foreach(var line in standard.Split('\n').Select(l=>l.Trim()).Where(l=>l.Length>0&&!l.StartsWith("#"))) {
                html.Append("<p>"+H(line)+"</p>");
                md.AppendLine(line).AppendLine();
            }
            var outside=d.Areas.Contains("附加");
            if(outside) {
                Heading("RA3Manager Connector v2 · 外部位置");
                string extended=Bundle.Read("CONNECTOR_V2.md");
                foreach(var line in extended.Split('\n').Select(l=>l.Trim()).Where(l=>l.Length>0&&!l.StartsWith("#"))) {
                    html.Append("<p>"+H(line)+"</p>");
                    md.AppendLine(line).AppendLine();
                }
            }
            Heading("范围与限制");
            Paragraph("文件基线 "+d.InitialFiles+" 项，结束 "+d.FinalFiles+" 项。未计算摘要 "+d.HashSkipped+
                " 次。单文件上限 32 MiB，每次快照总计最多读取 512 MiB。大文件只比较长度和修改时间。");
            Paragraph("INI 键比较"+(d.IniEnabled?"已开":"已关")+"，目录内模块"+(d.ModuleProbe?"已开":"已关")+
                "，当前用户的 RA3 注册表项"+(d.RegistryProbe?"已开":"已关")+"。进程快照与模块约每 150 毫秒取样一次，系统允许时另收启动事件，可能错过短命进程、模块或无窗口程序的就绪时间。未观察到 DLL 不能排除它被加载过。窗口出现不代表已到主菜单。");
            Paragraph("进程表只导出观察目录内的程序、手动关联的程序及其录制期间的新子进程。其余会话记录仅在本机查看。附加目录只用于找线索；它可能是 v2 外部 target/reference 位置，需要用户确认角色，不能直接当作 gameDir 目标。");
            Paragraph("文件通知按收到时间排序，同一路径的密集写入会合并。没有采集文件读取、网络内容、进程内存、窗口标题或命令行。工具不还原插件自身的修改。");
            foreach(string warning in d.Warnings)Paragraph("提示　"+warning);
            Heading("完整事件索引");
            Paragraph("记录时间为相对起点的分、秒和毫秒。JSON 保存全部已收集事件及完整摘要。受限丢弃事件 "+d.LostEvents+" 条。");
            Timeline(d.Events);
            html.Append("</main></html>");
        }
        void Timeline(IEnumerable<Event> events) {
            Table(new[]{"时间","观察","路径或标记","PID","说明"},events.Select(e=>new[]{
                Time(e.Ms),e.Kind,e.Subject,e.Pid.HasValue?e.Pid.Value.ToString():"",e.Detail}),1000);
        }
        public static string Write(string output,Evidence d) {
            Infer(d);
            var dir=Path.Combine(output,DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,6));
            Directory.CreateDirectory(dir);
            var kit=Bundle.Export(dir);
            var serializer=new JavaScriptSerializer{MaxJsonLength=Int32.MaxValue,RecursionLimit=64};
            File.WriteAllText(Path.Combine(dir,"evidence.json"),serializer.Serialize(d),Utf8);
            var report=new Report();
            report.Build(d);
            File.WriteAllText(Path.Combine(dir,"report.md"),report.md.ToString(),Utf8);
            File.WriteAllText(Path.Combine(dir,"report.html"),report.html.ToString(),Utf8);
            Bundle.Zip(dir,kit);
            return dir;
        }
    }
}
