using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using CoronaPack;

namespace ConnectorGenerator {
    internal sealed class Mapping {
        public string Source,Target,Hash,Kind,Area,Proof="",ResourceName="";
        public bool Selected=true,Risk;
        public int ResourceId;
        public string InstallerHash="";
        public bool Embedded {get{return ResourceId!=0;}}
        public string DisplaySource {get{return Embedded?"#"+ResourceId+" · "+Source:Source;}}
        public string Payload {get{return Portable.Relative(Embedded?"payload/rc-"+ResourceId+"/"+Path.GetFileName(Target):"payload/"+Source);}}
        public Mapping Retarget(string target,string area) {
            var next=(Mapping)MemberwiseClone();
            next.Target=Portable.Relative(target.Replace('\\','/'));next.Area=area;next.Proof="手工指定安装目标";
            return next;
        }
        public LogRule Log=new LogRule();
        public bool InPackage {get {return Kind=="connector"||Kind=="resource"||Kind=="launcher";}}
        public Map Document() {
            var doc=new Map{{"source",Source},{"target",Target},{"sha256",Hash},{"kind",Kind},{"area",Area},
                {"selected",Selected},{"risk",Risk},{"proof",Proof}};
            if(Embedded) {
                var embedded=new Map{{"resourceId",ResourceId},{"installerSha256",InstallerHash}};
                if(ResourceName.Length!=0)embedded["resourceName"]=ResourceName;
                doc["embedded"]=embedded;
            }
            if(Kind=="launcher")doc["log"]=new Map{{"file",Log.file},{"prefix",Log.prefix},{"match",Log.match}};
            return doc;
        }
        public string Location(ConnectorRecipe recipe) {
            string area=Area=="pending"?recipe.DefaultArea:Area;
            return area=="external"?recipe.ExternalId:area;
        }
        public static Mapping Manual(string root,string source,string target,string kind,string area) {
            var row=new Mapping {Source=Portable.Relative(source.Replace('\\','/')),Kind=kind,Area=area,
                Target=target.Replace('\\','/'),Risk=true,Proof="手工规则"};
            if(row.InPackage) {row.Target=row.Source;row.Area="package";}
            row.Hash=RecipeValidator.CheckFile(root,row,true);
            return row;
        }
    }

    // Authoring data only. Paths are relative to the separately selected original
    // package. Neither machine paths nor the user's confirmation are persisted.
    internal sealed class ConnectorRecipe {
        public string Id,Name,Version="1.0.0",Entry="",ManifestHash="",Runtime="none";
        public string DefaultArea="pending",ExternalId="",ExternalLabel="外部部署目录",Markers="";
        public readonly List<Mapping> Files=new List<Mapping>();
        public bool Declared {get {return ManifestHash.Length!=0;}}
        public string[] MarkerPaths() {
            return Markers.Split(new[]{';','；'},StringSplitOptions.RemoveEmptyEntries)
                .Select(m=>Portable.Relative(m.Trim().Replace('\\','/'))).Distinct(Scope.Eq).ToArray();
        }
        public void Save(string root,string path) {
            RecipeValidator.Validate(root,this,false);
            string name=Path.GetFileName(path);
            Portable.Require(Scope.Eq.Equals(name,"recipe.json")||name.EndsWith(".recipe.json",StringComparison.OrdinalIgnoreCase),
                "请使用 recipe.json 或 *.recipe.json 文件名");
            string full=Path.GetFullPath(path);
            Portable.Require(!Files.Any(r=>Scope.Eq.Equals(Portable.Under(root,r.Source),full)) &&
                (Entry.Length==0||!Scope.Eq.Equals(Path.Combine(root,Entry),full)),"不能覆盖原包资源或入口");
            if(File.Exists(full))Portable.Regular(full);
            WriteProject(full);
        }
        // Both callers validate before writing. Export also checks each copied resource.
        internal void WriteProject(string full) {
            var doc=new Map {
                {"recipeVersion",1},{"id",Id},{"name",Name},{"version",Version},{"entry",Entry},
                {"manifestSha256",ManifestHash},{"runtime",Runtime},{"defaultArea",DefaultArea},
                {"externalId",ExternalId},{"externalLabel",ExternalLabel},{"markers",Markers},
                {"files",Files.Select(f=>f.Document()).ToArray()}
            };
            Portable.Require(Portable.Utf8.GetByteCount(Json.Encode(doc))<=4194304,"规则文件超过 4 MiB");
            Json.Save(full,doc);
        }
        static void Fields(Map row,params string[] keys) {
            Portable.Require(row.Count==keys.Length&&keys.All(row.ContainsKey),"规则字段缺失或包含未知字段");
        }
        public static ConnectorRecipe Load(string root,string path) {
            var result=Read(path);
            RecipeValidator.Validate(root,result,false);
            return result;
        }
        // Parses the authoring data without checking it against a source tree.
        // Update replay reads a plan first, then adapts its hashes to a new source.
        internal static ConnectorRecipe Read(string path) {
            var doc=Json.Read(path);
            Portable.Require(doc.Get("recipeVersion") is long && (long)doc["recipeVersion"]==1,"不支持的规则文件版本");
            Fields(doc,"recipeVersion","id","name","version","entry","manifestSha256","runtime","defaultArea",
                "externalId","externalLabel","markers","files");
            var r=new ConnectorRecipe {Id=doc.Text("id"),Name=doc.Text("name"),Version=doc.Text("version"),
                Entry=doc.Text("entry"),ManifestHash=doc.Text("manifestSha256"),Runtime=doc.Text("runtime"),
                DefaultArea=doc.Text("defaultArea"),ExternalId=doc.Text("externalId"),
                ExternalLabel=doc.Text("externalLabel"),Markers=doc.Text("markers")};
            Portable.Require(doc.Items("files").Length<=512,"规则超过 512 项");
            foreach(var f in doc.Rows("files")) {
                int resourceId=0;
                string installerHash="",resourceName="";
                if(f.ContainsKey("embedded")) {
                    var spec=f.Child("embedded");
                    Portable.Require(spec.Count==2||spec.Count==3,"规则字段缺失或包含未知字段");
                    Portable.Require(spec.ContainsKey("resourceId")&&spec.ContainsKey("installerSha256")&&
                        (spec.Count==2||spec.ContainsKey("resourceName")),"规则字段缺失或包含未知字段");
                    resourceId=spec.Number("resourceId");
                    Portable.Require(spec["resourceId"] is long&&resourceId>0&&resourceId<=65535,"嵌入资源 ID 不合法");
                    installerHash=spec.Text("installerSha256");
                    if(spec.ContainsKey("resourceName")) {
                        Portable.Require(spec["resourceName"] is string,"嵌入资源名称不合法");
                        resourceName=spec.Text("resourceName");
                        Portable.Require(resourceName.Length<=128&&!resourceName.Any(Char.IsControl),"嵌入资源名称不合法");
                    }
                    f.Remove("embedded");
                }
                var log=new LogRule();
                if(f.Text("kind")=="launcher") {
                    var spec=f.Child("log");
                    Fields(spec,"file","prefix","match");
                    log=new LogRule{file=spec.Text("file"),prefix=spec.Text("prefix"),match=spec.Text("match")};
                    f.Remove("log");
                }
                Fields(f,"source","target","sha256","kind","area","selected","risk","proof");
                r.Files.Add(new Mapping{Log=log,ResourceId=resourceId,InstallerHash=installerHash,ResourceName=resourceName,Source=f.Text("source"),Target=f.Text("target"),Hash=f.Text("sha256"),
                    Kind=f.Text("kind"),Area=f.Text("area"),Selected=f.Flag("selected"),Risk=f.Flag("risk"),Proof=f.Text("proof")});
            }
            return r;
        }
    }
}
