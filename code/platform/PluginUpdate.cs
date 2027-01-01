using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace CoronaPack {
    // Manager-owned update settings for one connector. The file lives next to
    // plugin.json so copying the plugin folder carries the update URL and the
    // last known source digest to another machine.
    internal sealed class PluginUpdate {
        internal const string FileName="ra3-update.json";
        internal const string MemoryFolder="ra3-update";
        internal const string ScriptName="update.cmd";
        internal const string PlanName="update-plan.json";
        internal const string AdapterName="UpdateAdapter.exe";
        internal string Url="",SourceSha256="";
        internal static string FilePath(string pluginDir) {
            return Paths.Under(pluginDir,FileName);
        }
        internal static string MemoryPath(string pluginDir) {
            return Paths.Under(pluginDir,MemoryFolder);
        }
        internal static bool HasMemory(string pluginDir) {
            try {
                string root=MemoryPath(pluginDir);
                return Directory.Exists(root)&&
                    File.Exists(Paths.Under(root,ScriptName))&&
                    File.Exists(Paths.Under(root,PlanName))&&
                    File.Exists(Paths.Under(root,AdapterName));
            } catch(Exception) {
                return false;
            }
        }
        internal static PluginUpdate Load(string pluginDir) {
            var result=new PluginUpdate();
            try {
                string file=FilePath(pluginDir);
                if(!File.Exists(file)) return result;
                Map doc=Json.Read(file);
                if(doc.Number("schemaVersion")!=1) return result;
                string url=doc.Text("url","");
                string sha=doc.Text("sourceSha256","");
                if(url.Length<=2048&&!url.Any(Char.IsControl)) result.Url=url.Trim();
                if(sha.Length==0||Regex.IsMatch(sha,@"\A[0-9a-fA-F]{64}\z")) result.SourceSha256=sha.ToLowerInvariant();
            } catch(Exception e) {
                Engine.Log("更新设置无法读取 "+pluginDir+" · "+e.Message);
            }
            return result;
        }
        internal void Save(string pluginDir) {
            Json.Save(FilePath(pluginDir),new Map{
                {"schemaVersion",1},{"url",Url},{"sourceSha256",SourceSha256}
            });
        }
    }
}
