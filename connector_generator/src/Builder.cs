using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;

namespace ConnectorGenerator {
    public sealed class InputFile {
        public string payload {get;set;}
        public string target {get;set;}
        public string kind {get;set;}
        public string sha256 {get;set;}
    }
    public sealed class InputManifest {
        public int schema {get;set;}
        public string packageId {get;set;}
        public InputFile[] files {get;set;}
    }
    // Import evidence into an editable project. No file is executed or installed here.
    internal sealed class Builder {
        public readonly ConnectorRecipe Recipe=new ConnectorRecipe();
        public readonly List<string> Notes=new List<string>();
        public readonly string Root;
        public static bool ValidId(string value) {
            return value!=null&&value.Length<=64 && Regex.IsMatch(value,@"\A[a-z][a-z0-9]*(?:[.-][a-z0-9]+)*\z") &&
                !Regex.IsMatch(value,@"\A(?:aux|con|nul|prn|com[0-9]|lpt[0-9])(?:\.|\z)");
        }
        static string IdOf(string name) {
            string result=Regex.Replace(name.ToLowerInvariant(),"[^a-z0-9]+","-").Trim('-');
            if(ValidId(result))return result;
            using(var stream=new MemoryStream(Portable.Utf8.GetBytes(name)))return "plugin-"+Portable.Digest(stream).Substring(0,10);
        }
        public static bool Eligible(string target) {
            string first=target.Split('/')[0].ToLowerInvariant();
            if(first=="ra3.exe"||first=="ra3runtime"||first=="plugins"||first=="backup")return false;
            if(target.Split('/').Any(t=>t.StartsWith(".")||Regex.IsMatch(t,@"\A(?:logs?|cache|temp|saves?|backups?|reports|transactions)\z",RegexOptions.IgnoreCase)))return false;
            return !Regex.IsMatch(target,@"\.(?:log|tmp|bak|sav|dmp|ra3replay|ra3skirmish|old|lnk|url|pdb|zip|7z|rar)\z",RegexOptions.IgnoreCase);
        }
        public static Evidence ReadReport(string filename) {
            var data=Portable.Read<Evidence>(filename,33554432);
            Portable.Require(data!=null && data.Format==1 && data.Events!=null && data.Points!=null &&
                data.Final!=null && data.Final.Changes!=null && data.PluginFiles!=null &&
                data.Events.All(e=>e!=null&&e.Subject!=null)&&data.Final.Changes.All(c=>c!=null&&c.Path!=null),
                "需要本工具导出的 evidence.json");
            return data;
        }
        public Builder(string entry,Evidence data,bool installer=false) {
            string path=entry.Trim().Trim('"');
            Portable.Require(!String.IsNullOrWhiteSpace(path),"请先选择原插件包目录或入口文件");
            if(File.Exists(path)) {
                Recipe.Entry=Portable.Relative(Path.GetFileName(path));
                path=Path.GetDirectoryName(Path.GetFullPath(path));
            }
            Root=Scope.Normalize(path);
            Recipe.Name=Path.GetFileName(Root);
            Recipe.Id=IdOf(Recipe.Name);
            Recipe.ExternalId="extra-"+Recipe.Id.Substring(0,Math.Min(54,Recipe.Id.Length)).TrimEnd('-','.');
            var rows=Recipe.Files;
            string manifest=Path.Combine(Root,"manifest.json");
            if(File.Exists(manifest)) {
                var doc=ReadManifest(Root);
                if(doc!=null) {
                    Recipe.ManifestHash=Portable.Digest(manifest);
                    Recipe.Id=doc.packageId;
                    Portable.Require(doc.files.Length<=512,"清单超过 512 个目标");
                    bool corona=doc.files.Any(f=>f!=null&&f.target!=null && f.target.Replace('\\','/').StartsWith("CoronaData/Corona/",StringComparison.OrdinalIgnoreCase));
                    foreach(var f in doc.files) {
                        Portable.Require(f!=null,"原清单有空文件项");
                        string source=Portable.Relative((f.payload??"").Replace('\\','/'));
                        string target=Portable.Relative((f.target??"").Replace('\\','/'));
                        Portable.Require(Eligible(target),"不支持该清单目标 · "+target);
                        Portable.Require(f.kind=="file"||f.kind=="config-merge","不支持的清单操作 · "+f.kind);
                        string src=Portable.Under(Root,source);
                        string hash=Portable.Digest(src);
                        Portable.Require(Scope.Eq.Equals(f.sha256,hash),"清单摘要与原资源不符 · "+source);
                        string proof="清单与原资源一致";
                        if(f.kind=="config-merge") {
                            Portable.Require(Scope.Eq.Equals(Path.GetFileName(target),"CustomConfig.txt")&&new FileInfo(src).Length<=1024,
                                "暂仅支持 CustomConfig.txt 的 add-big 合并");
                            proof="合并 · "+Portable.Directive(File.ReadAllBytes(src));
                        }
                        var row=new Mapping {Source=source,Hash=hash,Kind=f.kind,Target=target,Area="pending",Proof=proof};
                        if(data!=null) {
                            FileInfoAtTime prior;
                            if(data.PluginFiles.TryGetValue("插件/"+source,out prior) && prior!=null && prior.Sha256!=null)
                                Portable.Require(hash==prior.Sha256,"当前资源与录制的插件版本不一致 · "+source);
                            var seen=data.Final.Changes.Where(c=>Scope.Eq.Equals(c.Path,"游戏/"+target)||Scope.Eq.Equals(c.Path,"附加/"+target)).ToList();
                            if(seen.Count==1) {
                                var sample=seen[0];
                                row.Area=sample.Path.StartsWith("游戏/")?"game":"external";
                                if(sample.After==null||sample.Kind=="未核实"||sample.After.Sha256==null) {
                                    row.Proof+=" · 结束状态未确认";row.Risk=true;
                                } else if(sample.After.Sha256!=hash && f.kind=="file") {
                                    row.Proof="版本不同 · 将使用原包";row.Risk=true;
                                    Notes.Add(target+" 的最终摘要不同，原包 "+hash.Substring(0,12)+"，报告 "+sample.After.Sha256.Substring(0,Math.Min(12,sample.After.Sha256.Length)));
                                } else if(f.kind=="file")row.Proof="清单、录制与原包一致";
                            } else if(seen.Count==0) {row.Proof+=" · 未观察到";row.Risk=true;}
                            else throw new InvalidDataException("同一目标同时出现在游戏和附加目录，请单独核对 · "+target);
                        }
                        rows.Add(row);
                    }
                    var roots=rows.Where(r=>r.Area!="pending").Select(r=>r.Area).Distinct().ToArray();
                    if(roots.Length==1)foreach(var row in rows.Where(r=>r.Area=="pending"))row.Area=roots[0];
                    if(corona) {
                        Recipe.ExternalId="corona";Recipe.ExternalLabel="日冕客户端根目录";
                        Recipe.Markers="CoronaLauncher.exe;tools;CoronaData/Corona";
                        if(rows.All(r=>r.Area=="pending"))foreach(var row in rows)row.Area="external";
                    }
                    Notes.Add("已读取 manifest.json。仅处理 files 声明，未执行安装脚本，不包含额外启动逻辑。");
                    return;
                }
                Notes.Add("未识别此 manifest.json 的格式。请从原包手工添加文件，或载入录制报告。");
            }
            if(Recipe.Entry.Length==0) {
                var candidates=Directory.EnumerateFiles(Root,"*.exe").Where(InstallerResources.LooksLikeInstaller).Take(2).ToArray();
                if(candidates.Length==1)Recipe.Entry=Portable.Relative(Path.GetFileName(candidates[0]));
            }
            if(installer||InstallerResources.LooksLikeInstaller(Recipe.Entry)) {
                Portable.Require(Scope.Eq.Equals(Path.GetExtension(Recipe.Entry),".exe"),"请先在主窗口选择具体安装器 EXE");
                ImportInstaller(data);
                return;
            }
            if(data==null) {
                if(!SuggestLauncher())Notes.Add("可手工添加部署文件、独立 EXE 或已实现 Manager 协议的 .cmd 入口。");
                return;
            }
            var sources=data.PluginFiles.Where(p=>p.Key.StartsWith("插件/")&&p.Value!=null&&p.Value.Bytes>0&&p.Value.Sha256!=null)
                .ToLookup(p=>p.Value.Sha256,p=>p.Key.Substring(3));
            foreach(var c in data.Final.Changes) {
                if(!(c.Path.StartsWith("游戏/")||c.Path.StartsWith("附加/"))||c.After==null||c.Kind=="未核实")continue;
                string target=Portable.Relative(c.Path.Substring(3));
                if(!Eligible(target))continue;
                var matches=sources[c.After.Sha256].Distinct(Scope.Eq).ToArray();
                if(matches.Length!=1) {
                    Notes.Add("跳过 · "+target+(matches.Length==0?" 没有同内容原资源":" 有多个同内容来源"));
                    continue;
                }
                string rel=Portable.Relative(matches[0]);
                Portable.Require(Portable.Digest(Portable.Under(Root,rel))==c.After.Sha256,"原资源已变化 · "+rel);
                bool risk=c.Before!=null||Regex.IsMatch(target,@"\.(?:ini|json|cfg|txt|xml|config|bat|cmd|ps1|exe|dll|game|vbs|js)\z",RegexOptions.IgnoreCase);
                rows.Add(new Mapping {Source=rel,Target=target,Hash=c.After.Sha256,Area=c.Path.StartsWith("游戏/")?"game":"external",Kind="file",Selected=!risk,
                    Proof=risk?"整文件替换 · 需确认":"唯一 SHA-256 匹配",Risk=risk});
            }
            Notes.Add("仅列出最终差异中可唯一匹配的文件。配置、已有文件和程序默认不选。整文件复制不能保留原配置。");
            if(data.Events.Any(e=>e.Subject.StartsWith("插件/") && (e.Kind=="进程已在运行"||e.Kind=="发现进程")))Notes.Insert(0,"本轮还有插件进程。此适配包只覆盖已选文件，不能自动复现每局操作。");
            if(data.Points.Count>0)Notes.Add("阶段快照仅作参考。结束前已还原的文件不自动部署。");
            if(rows.Count==0&&!SuggestLauncher())Notes.Insert(0,"未找到可靠映射。请手工添加规则或重新录制。");
        }
        void ImportInstaller(Evidence data) {
            string stem=Path.GetFileNameWithoutExtension(Recipe.Entry);
            string title=Regex.Replace(stem,@"(?i)[ _.-]*(?:installer|install|setup|安装器|安裝器|安装包)$","").TrimEnd(' ','_','-','.');
            var version=Regex.Match(title,@"(?i)(?:^|[_ -])v?((?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*))$");
            if(version.Success) {
                Recipe.Version=version.Groups[1].Value;
                title=title.Substring(0,version.Index);
            }
            Recipe.Name=(title.Length>0?title:stem)+" · 离线资源";
            Recipe.Id=IdOf((title.Length>0?title:stem)+"-offline");
            Notes.Add("A 类安装器 · 仅分析内置离线资源。部署路径为候选，请核对版本和目标并勾选。不会运行安装器或下载文件。");
            InstallerResources installer;
            try {installer=new InstallerResources(Root,Recipe.Entry);}
            catch(InvalidDataException e){Notes.Add(e.Message);installer=null;}
            if(installer!=null) {
                FileInfoAtTime prior;
                if(data!=null&&data.PluginFiles.TryGetValue("插件/"+Recipe.Entry,out prior)&&prior!=null&&prior.Sha256!=null)
                    Portable.Require(installer.Hash==prior.Sha256,"安装器与录制版本不一致");
                foreach(var part in installer.Files) {
                    string target=null,area="game",proof=null;
                    if(data!=null) {
                        var exact=data.Final.Changes.Where(c=>c.After!=null&&c.After.Sha256==part.Hash&&c.Kind!="未核实"&&
                            (c.Path.StartsWith("游戏/")||c.Path.StartsWith("附加/"))&&Eligible(c.Path.Substring(3))).ToArray();
                        if(exact.Length==1) {
                            target=Portable.Relative(exact[0].Path.Substring(3));
                            area=exact[0].Path.StartsWith("游戏/")?"game":"external";
                            proof="内置资源与录制摘要一致";
                        } else if(exact.Length>1) {
                            Notes.Add("资源 #"+part.Id+" 与多个输出相同，请单独核实。");continue;
                        }
                    }
                    if(target==null) {
                        if(part.Name==null)continue;
                        target="Data/"+part.Name;
                        try {Portable.Relative(target);}catch(InvalidDataException){continue;}
                        proof=part.Name.EndsWith(".ini",StringComparison.OrdinalIgnoreCase)?"INI 节名推测 · 待核对":"DLL 名称 · 目录待核对";
                        if(data!=null&&data.Final.Changes.Any(c=>Scope.Eq.Equals(c.Path,"游戏/"+target))) {
                            Notes.Add(target+" 与安装记录不符，可能是在线版或安装时生成的配置。");
                            proof="与录制不同 · 内置版";
                        }
                    }
                    Recipe.Files.Add(new Mapping{Kind="file",Source=Recipe.Entry,ResourceId=part.Id,InstallerHash=installer.Hash,ResourceName=part.Name??"",
                        Target=target,Hash=part.Hash,Area=area,Proof=proof,Selected=false,Risk=true});
                }
                int missing=installer.Files.Count-Recipe.Files.Count;
                if(missing>0)Notes.Add("还有 "+missing+" 个内置资源未能确定目标，可载入安装报告按摘要匹配。");
            }
            if(Recipe.Files.Count==0)Notes.Insert(0,"未识别出可部署的离线资源。可载入安装报告或选择解包后的目录，勿将安装器用作运行入口。");
        }
        bool SuggestLauncher() {
            if(!Scope.Eq.Equals(Path.GetExtension(Recipe.Entry),".exe"))return false;
            var row=Mapping.Manual(Root,Recipe.Entry,"","launcher","package");
            row.Selected=false;row.Proof="独立程序候选 · 需确认";
            Recipe.Files.Add(row);
            Recipe.Id=IdOf(Path.GetFileNameWithoutExtension(Recipe.Entry));
            Recipe.Name=Path.GetFileNameWithoutExtension(Recipe.Entry);
            Recipe.Runtime="late";
            Notes.Insert(0,"若这是每局都要打开的程序，请勾选该行。双击可填写本局日志条件。安装程序请勿勾选。");
            return true;
        }
        // Unrelated third-party manifests are common. Once the supported format
        // is identified, never downgrade malformed or stale declarations to guesses.
        static InputManifest ReadManifest(string root) {
            string path=Portable.Under(root,"manifest.json");
            var raw=Portable.Read<Dictionary<string,object>>(path);
            object schema;
            if(raw==null||!raw.TryGetValue("schema",out schema)||!Object.Equals(schema,1)
               ||!raw.ContainsKey("packageId")||!raw.ContainsKey("files"))return null;
            var doc=Portable.Read<InputManifest>(path);
            Portable.Require(doc.files!=null && doc.files.Length>0 && ValidId(doc.packageId),"原包清单中的 ID 或文件列表无效");
            return doc;
        }
    }
}
