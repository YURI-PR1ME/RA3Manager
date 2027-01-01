using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Collections.Generic;
using CoronaPack;

namespace ConnectorGenerator {
    internal static class PackageCompiler {
        static readonly string[] MemoryFiles={
            "ra3-update/UpdateAdapter.exe","ra3-update/update.cmd","ra3-update/update-plan.json"
        };
        static void Write(string path,string text) {
            using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write))
            using(var writer=new StreamWriter(stream,Portable.Utf8))writer.Write(text);
        }
        static void Copy(string root,string folder,string relative,Mapping row) {
            string path=Portable.Under(folder,relative,true);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.Copy(Portable.Under(root,row.Source),path,false);
            Portable.Require(Portable.Digest(path)==row.Hash,"复制过程中资源发生变化 · "+row.Source);
        }
        static bool InUpdateArea(string relative) {
            string path=(relative??"").Replace('\\','/');
            return Scope.Eq.Equals(path,"ra3-update")||
                path.StartsWith("ra3-update/",StringComparison.OrdinalIgnoreCase)||
                Scope.Eq.Equals(path,"ra3-update.json");
        }
        static byte[] UpdateAdapterBytes() {
            using(var stream=typeof(PackageCompiler).Assembly.GetManifestResourceStream("update/UpdateAdapter.exe")) {
                if(stream!=null) {
                    using(var buffer=new MemoryStream()) {
                        stream.CopyTo(buffer);
                        return buffer.ToArray();
                    }
                }
            }
            // When PackageCompiler runs inside UpdateAdapter.exe itself, the
            // running helper is written into the new package. This keeps the
            // package self-contained without embedding a second copy in the
            // update helper.
            string exe=Process.GetCurrentProcess().MainModule.FileName;
            if(String.Equals(Path.GetFileNameWithoutExtension(exe),"UpdateAdapter",StringComparison.OrdinalIgnoreCase))
                return File.ReadAllBytes(exe);
            throw new InvalidDataException("缺少更新器组件 update/UpdateAdapter.exe");
        }
        static void WriteMemory(string folder,ConnectorRecipe r) {
            string update=Path.Combine(folder,"ra3-update");
            Directory.CreateDirectory(update);
            byte[] helper=UpdateAdapterBytes();
            using(var output=new FileStream(Path.Combine(update,"UpdateAdapter.exe"),FileMode.CreateNew,FileAccess.Write))
                output.Write(helper,0,helper.Length);
            Write(Path.Combine(update,"update.cmd"),
                "@echo off\r\n\"%~dp0UpdateAdapter.exe\" --plan \"%~dp0update-plan.json\" --env\r\nexit /b %errorlevel%\r\n");
            r.WriteProject(Path.Combine(update,"update-plan.json"));
        }
        public static string Export(string root,ConnectorRecipe r,string output,bool confirmed) {
            Portable.Require(confirmed,"请先核实来源、版本、目标和运行入口");
            var installer=RecipeValidator.Validate(root,r,true);
            if(installer!=null) {
                foreach(var row in r.Files.Where(f=>f.Embedded&&String.IsNullOrEmpty(f.ResourceName))) {
                    var part=installer.Files.FirstOrDefault(f=>f.Id==row.ResourceId);
                    if(part!=null) row.ResourceName=part.Name??"";
                }
            }
            var selected=r.Files.Where(f=>f.Selected).ToArray();
            var targets=selected.Where(f=>!f.InPackage).ToArray();
            bool generated=targets.Any(f=>f.Kind=="config-merge");
            bool outside=targets.Any(f=>f.Location(r)!="game");
            int version=outside?2:1;
            var manifest=new Dictionary<string,object> {
                {"schemaVersion",version},{"id",r.Id},{"name",r.Name},{"version",r.Version},
                {"lifecycle",new {@static=targets.Length!=0,runtime=r.Runtime}}
            };
            if(outside) {
                var loc=new Dictionary<string,object>{{"id",r.ExternalId},{"role","target"},{"kind","directory"},{"label",r.ExternalLabel}};
                var markers=r.MarkerPaths();
                if(markers.Length!=0)loc.Add("markers",markers);
                manifest.Add("locations",new[]{loc});
            }
            var operations=new List<OperationRow>();
            var claims=new List<Dictionary<string,string>>();
            var payload=new Dictionary<string,Mapping>(Scope.Eq);
            var runtime=selected.Where(f=>f.InPackage).ToArray();
            var launcher=runtime.SingleOrDefault(f=>f.Kind=="launcher");
            foreach(var row in runtime)
                Portable.Require(!InUpdateArea(row.Source),"运行资源占用了更新记忆路径 · "+row.Source);
            foreach(var row in targets)
                Portable.Require(!InUpdateArea(row.Payload),"部署资源占用了更新记忆路径 · "+row.Payload);
            foreach(var row in targets) {
                string relative=row.Payload;
                Mapping previous;
                if(payload.TryGetValue(relative,out previous))Portable.Require(previous.Hash==row.Hash,"包内资源冲突 · "+relative);
                payload[relative]=row;
                string where=row.Location(r);
                var claim=new Dictionary<string,string>{{"target",row.Target}};
                if(outside)claim["location"]=where;
                if(!generated)claim["source"]=relative;
                claims.Add(claim);
                operations.Add(new OperationRow{source=relative,target=row.Target,location=where,kind=row.Kind,sha256=row.Hash});
            }
            if(claims.Count!=0)manifest["claims"]=claims;

            string parent=Path.GetFullPath(output);
            Portable.Require(!new Root("",parent).Contains(root),"原插件不能放在输出目录中");
            Directory.CreateDirectory(parent);
            Portable.Regular(parent);
            string dest=Path.Combine(parent,DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8));
            string temp=dest+".partial";
            Portable.Require(!Directory.Exists(temp)&&!Directory.Exists(dest),"输出目录已存在");
            string folder=Directory.CreateDirectory(Path.Combine(temp,r.Id)).FullName;
            foreach(var file in payload) {
                var row=file.Value;
                if(!row.Embedded){Copy(root,folder,file.Key,row);continue;}
                var part=installer.Resolve(row);
                string path=Portable.Under(folder,file.Key,true);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write))
                    stream.Write(part.Bytes,0,part.Bytes.Length);
                Portable.Require(Portable.Digest(path)==row.Hash,"写出安装资源失败 · "+row.Target);
            }
            foreach(var row in runtime)Copy(root,folder,(launcher==null?"":"app/")+row.Source,row);
            WriteMemory(folder,r);
            if(generated) {
                manifest["connector"]=new {command=new[]{"connector.cmd"},timeoutMs=60000};
                manifest["resources"]=new[]{"StaticAdapter.exe","static-plan.json"}.Concat(payload.Keys).ToArray();
                Write(Path.Combine(folder,"static-plan.json"),Portable.Encode(new StaticPlan{
                    id=r.Id,version=r.Version,schemaVersion=version,files=operations.ToArray()}));
                Write(Path.Combine(folder,"connector.cmd"),"@echo off\r\n.\\StaticAdapter.exe\r\nexit /b %errorlevel%\r\n");
                using(var input=typeof(PackageCompiler).Assembly.GetManifestResourceStream("adapter/StaticAdapter.exe"))
                using(var bin=new FileStream(Path.Combine(folder,"StaticAdapter.exe"),FileMode.CreateNew,FileAccess.Write))input.CopyTo(bin);
            } else if(launcher!=null) {
                manifest["connector"]=new {command=new[]{"connector.cmd"},timeoutMs=90000};
                manifest["resources"]=new[]{"LauncherAdapter.exe","launcher-plan.json"}.Concat(runtime.Select(f=>"app/"+f.Source)).ToArray();
                manifest["ui"]=new {buttons=new[]{new {label="检查本局",action="check",requiresGame=true}}};
                Write(Path.Combine(folder,"launcher-plan.json"),Portable.Encode(new LauncherPlan{
                    id=r.Id,version=r.Version,schemaVersion=version,source=launcher.Source,sha256=launcher.Hash,log=launcher.Log}));
                Write(Path.Combine(folder,"connector.cmd"),"@echo off\r\n.\\LauncherAdapter.exe\r\nexit /b %errorlevel%\r\n");
                using(var input=typeof(PackageCompiler).Assembly.GetManifestResourceStream("adapter/LauncherAdapter.exe"))
                using(var bin=new FileStream(Path.Combine(folder,"LauncherAdapter.exe"),FileMode.CreateNew,FileAccess.Write))input.CopyTo(bin);
            } else if(runtime.Length>0) {
                string cmd=runtime.Single(f=>f.Kind=="connector").Source;
                manifest["connector"]=new {command=new[]{cmd},timeoutMs=30000};
                var resources=runtime.Where(f=>f.Kind=="resource").Select(f=>f.Source).ToArray();
                if(resources.Length>0)manifest["resources"]=resources;
            }
            Write(Path.Combine(folder,"plugin.json"),Portable.Encode(manifest));
            // Use the exact Manager reader to check the manifest and materialized files.
            var plugin=new Plugin(folder);
            r.WriteProject(Path.Combine(temp,Scope.Eq.Equals(r.Id,"recipe.json")?"project.recipe.json":"recipe.json"));
            Write(Path.Combine(temp,"生成说明.txt"),r.Name+"  "+r.Version+"  ·  Connector v"+version+"  ·  "+plugin.Kind+
                "\r\n解压 ZIP 到 Manager 的 Plugins，刷新插件。"+(outside?"在外部目录绑定 "+r.ExternalId+"。":"")+
                "\r\n已校验清单和资源。未运行原插件或验证游戏功能。"+(launcher!=null?
                    "每局游戏创建后打开独立程序。请按程序提示手动操作。"+(launcher.Log.Enabled()?
                        "等待本局日志最多 60 秒，可点“检查本局”复核。":"仅确认程序已运行，未验证本局功能。"):
                    runtime.Length>0?"请先审查自带脚本并验证调用。":installer!=null?"仅使用安装器内置副本，未下载在线版本。":"")+
                "\r\n已附带更新记忆 ra3-update，Manager 可用旧规则处理新版原包。"+
                "\r\n"+String.Join("\r\n",selected.Select(f=>f.Kind+" · "+f.Location(r)+"/"+f.Target+" ← "+f.DisplaySource)));
            using(var file=File.Open(Path.Combine(temp,r.Id+".zip"),FileMode.CreateNew))
            using(var zip=new ZipArchive(file,ZipArchiveMode.Create,false,Encoding.UTF8)) {
                string[] entries=plugin.Package.Concat(MemoryFiles).ToArray();
                Portable.Require(entries.Distinct(Scope.Eq).Count()==entries.Length,"包内文件与更新记忆文件重名");
                foreach(string rel in entries) {
                    using(var input=File.OpenRead(Portable.Under(folder,rel)))
                    using(var entry=zip.CreateEntry(r.Id+"/"+rel,CompressionLevel.Optimal).Open())input.CopyTo(entry);
                }
            }
            Directory.Move(temp,dest);
            return dest;
        }
    }
}
