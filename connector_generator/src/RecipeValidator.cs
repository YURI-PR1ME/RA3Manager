using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Collections.Generic;

namespace ConnectorGenerator {
    internal static class RecipeValidator {
        static bool Label(string s) {
            return !String.IsNullOrWhiteSpace(s)&&s.Length<=128&&!s.Any(Char.IsControl);
        }
        static bool Overlaps(string first,string second) {
            return Scope.Eq.Equals(first,second)||first.StartsWith(second+"/",StringComparison.OrdinalIgnoreCase)
                ||second.StartsWith(first+"/",StringComparison.OrdinalIgnoreCase);
        }
        static bool Area(string s) {return s=="pending"||s=="game"||s=="external";}
        public static string CheckFile(string root,Mapping row,bool newSource=false) {
            string path=Portable.Under(root,row.Source);
            Portable.Require(File.Exists(path),"缺少原包文件 · "+row.Source);
            long length=new FileInfo(path).Length;
            Portable.Require(length<67108864,"Manager 要求单个文件小于 64 MiB · "+row.Source);
            string hash=Portable.Digest(path);
            Portable.Require(newSource||row.Hash==hash,"原包摘要不匹配，请核对版本 · "+row.Source);
            Portable.Relative(row.Target);
            if(row.InPackage) {
                Portable.Require(row.Area=="package"&&row.Source==row.Target,"运行资源需保持包内相对路径");
                if(row.Kind=="launcher") {
                    Portable.Require(Scope.Eq.Equals(Path.GetExtension(row.Source),".exe"),"独立程序请选择 .exe 文件");
                    row.Log.Validate();
                }
                if(row.Kind=="connector")Portable.Require(Regex.IsMatch(row.Source,@"\A[A-Za-z0-9_-]+\.cmd\z"),
                    "入口必须是原包根目录的简单 .cmd 文件名");
                Portable.Require(!Scope.Eq.Equals(row.Source.Split('/')[0],"plugin.json"),"运行资源与清单冲突");
                return hash;
            }
            Portable.Require(Area(row.Area)&&Builder.Eligible(row.Target),"部署位置无效或目标为保留路径 · "+row.Target);
            Portable.Require(row.Kind=="file"||row.Kind=="config-merge","未知文件操作 · "+row.Kind);
            if(row.Kind=="config-merge") {
                Portable.Require(Scope.Eq.Equals(Path.GetFileName(row.Target),"CustomConfig.txt")&&length<=1024,
                    "仅支持向 CustomConfig.txt 合并单条 add-big");
                Portable.Directive(File.ReadAllBytes(path));
            }
            return hash;
        }
        static void CheckManifest(string root,ConnectorRecipe r) {
            if(!r.Declared&&!File.Exists(Path.Combine(root,"manifest.json")))return;
            var actual=new Builder(root,null).Recipe;
            Portable.Require(r.ManifestHash==actual.ManifestHash,"原包清单已变化，请从原包重新生成规则");
            if(!actual.Declared)return;
            var rows=r.Files.Where(f=>!f.InPackage).ToArray();
            Portable.Require(rows.Length==actual.Files.Count,"原包清单必须完整导出");
            for(int i=0;i<rows.Length;i++) {
                var f=rows[i];var original=actual.Files[i];
                Portable.Require(f.Selected&&f.Source==original.Source&&f.Target==original.Target&&
                    f.Kind==original.Kind&&f.Hash==original.Hash,"不能删改原包清单的部署项 · "+original.Target);
            }
        }
        public static InstallerResources Validate(string root,ConnectorRecipe r,bool exporting) {
            Portable.Require(Builder.ValidId(r.Id),"ID 使用小写英文字母开头，可包含数字、短横线和点，最多 64 位");
            Portable.Require(Label(r.Name),"请填写插件名称，最多 128 个字符");
            Portable.Require(r.Version.Length<=32&&Regex.IsMatch(r.Version,@"\A(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}\z"),
                "版本号应为三段数字");
            Portable.Require(r.Runtime=="none"||r.Runtime=="early"||r.Runtime=="late","未知的运行阶段");
            Portable.Require(Area(r.DefaultArea),"未识别的默认位置");
            if(r.Entry.Length>0)Portable.Relative(r.Entry);
            Portable.Require(r.Files.Count<=512,"规则超过 512 项");
            CheckManifest(root,r);
            InstallerResources installer=null;
            foreach(var row in r.Files) {
                if(!row.Embedded){CheckFile(root,row);continue;}
                Portable.Require(!r.Declared&&row.Source==r.Entry&&row.Kind=="file"&&Area(row.Area)
                    &&Builder.Eligible(Portable.Relative(row.Target)),"安装资源只能映射为静态部署文件");
                if(installer==null)installer=new InstallerResources(root,r.Entry);
                installer.Resolve(row);
            }
            var chosen=r.Files.Where(f=>f.Selected).ToList();
            var files=chosen.Where(f=>!f.InPackage).ToArray();
            bool external=files.Any(f=>f.Area=="external"||f.Area=="pending"&&r.DefaultArea=="external");
            if(external||r.ExternalId.Length>0) {
                Portable.Require(Builder.ValidId(r.ExternalId)&&r.ExternalId!="game"&&Label(r.ExternalLabel),
                    "附加位置需要有效 ID 和名称，game 为保留值");
            }
            r.MarkerPaths();
            if(!exporting)return installer; // Empty and unfinished projects are valid drafts.
            if(installer!=null)Portable.Require(r.Runtime=="none"&&files.Length==chosen.Count,"安装器资源只用于 A 类部署");
            Portable.Require(files.Length>0||r.Runtime!="none","请选部署项，或指定 B 类运行阶段和入口");
            Portable.Require(!files.Any(f=>f.Area=="pending"&&r.DefaultArea=="pending"),"请明确每个部署项的根目录");
            if(r.Runtime=="none")Portable.Require(chosen.Count==files.Length,"请为运行入口或资源指定 B1 或 B2");
            else {
                Portable.Require(chosen.Count(f=>f.Kind=="connector"||f.Kind=="launcher")==1,
                    "请勾选一个独立 EXE 或自带 .cmd 入口");
                var launcher=chosen.FirstOrDefault(f=>f.Kind=="launcher");
                if(launcher!=null) {
                    Portable.Require(r.Runtime=="late","独立 EXE 仅支持游戏创建后启动，请选择 B2");
                    foreach(var f in chosen.Where(x=>x.InPackage)) {
                        Portable.Relative("app/"+f.Source);
                        Portable.Require(!Scope.Eq.Equals(Path.GetExtension(f.Source),".log"),"运行日志不能作为启动资源");
                    }
                    if(launcher.Log.Enabled()) {
                        string log=launcher.Source.Substring(0,launcher.Source.LastIndexOf('/')+1)+launcher.Log.file;
                        Portable.Require(!chosen.Any(x=>x.InPackage&&Overlaps(x.Source,log)),"日志位置与打包资源重叠");
                    }
                }
                Portable.Require(files.All(f=>f.Kind=="file"),"配置合并和自带运行入口需要两个脚本，0.3 暂不支持此组合");
            }
            var runtime=chosen.Any(x=>x.Kind=="launcher")?new Mapping[0]:chosen.Where(f=>f.InPackage).ToArray();
            foreach(var row in files) {
                string relative=row.Payload;
                Portable.Require(!runtime.Any(f=>Overlaps(f.Source,relative)),"运行资源与静态资源重叠 · "+relative);
            }
            var occupied=new List<string>();
            foreach(var row in chosen) {
                // Deployment targets and package resources are separate namespaces.
                string key=row.InPackage?"pkg/"+row.Source:"target/"+row.Location(r)+"/"+row.Target;
                Portable.Require(!occupied.Any(old=>Overlaps(old,key)),"目标重复或互相包含 · "+row.Target);
                occupied.Add(key);
            }
            return installer;
        }
    }
}
