using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace ConnectorGenerator {
    internal sealed class Options {
        public string Plugin, Game, Extra, Output;
        public bool Ini=true, Modules=true, Registry;
    }

    internal sealed class Root {
        public string Label, Directory;
        public Root(string label,string path) {Label=label;Directory=path;}
        public bool Contains(string file) {
            return Scope.Eq.Equals(Directory,file)||file.StartsWith(Directory+"\\",StringComparison.OrdinalIgnoreCase);
        }
    }

    internal sealed class Scope {
        public static readonly StringComparer Eq=StringComparer.OrdinalIgnoreCase;
        public readonly List<Root> Roots=new List<Root>();
        public readonly Options Options;
        public readonly string SelectedFile,Title,Output;
        public IEnumerable<Root> Top {
            get {return Roots.Where(r=>!Roots.Any(other=>other!=r&&other.Contains(r.Directory)));}
        }
        public static string Normalize(string value) {
            string path=Path.GetFullPath(value.Trim().Trim('"')).TrimEnd('\\');
            if(path.Length<=2 || path.StartsWith(@"\\") || !Directory.Exists(path))
                throw new IOException("请选择本机存在的具体目录，不能选择整盘或网络路径。");
            foreach(var id in new[]{Environment.SpecialFolder.UserProfile,Environment.SpecialFolder.DesktopDirectory,
                Environment.SpecialFolder.MyDocuments,Environment.SpecialFolder.Windows,Environment.SpecialFolder.ProgramFiles,
                Environment.SpecialFolder.ApplicationData,Environment.SpecialFolder.LocalApplicationData,Environment.SpecialFolder.ProgramFilesX86})
                if(Eq.Equals(path,Environment.GetFolderPath(id)))throw new IOException("请选择专用子目录，避免记录无关文件。");
            if(Eq.Equals(path,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads")) ||
               Eq.Equals(path,Path.GetTempPath().TrimEnd('\\')))throw new IOException("请先将插件单独放在一个子目录里。");
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("记录根目录不能是链接。");
            return path;
        }
        public Scope(Options options) {
            Options=options;
            if(String.IsNullOrWhiteSpace(options.Plugin)||String.IsNullOrWhiteSpace(options.Game))
                throw new IOException("请选择插件和游戏根目录。");
            string p=options.Plugin.Trim().Trim('"');
            if(File.Exists(p)) {
                SelectedFile=Path.GetFullPath(p);
                p=Path.GetDirectoryName(SelectedFile);
            }
            p=Normalize(p);
            string game=Normalize(options.Game);
            if(Eq.Equals(Path.GetFileName(game),"Data")&&File.Exists(Path.Combine(Path.GetDirectoryName(game),"RA3.exe")))
                game=Normalize(Path.GetDirectoryName(game));
            Title=Path.GetFileName(SelectedFile??p);
            Roots.Add(new Root("游戏",game));
            // Files already installed directly into Data belong to the game.
            if(!Eq.Equals(game,p) && !Eq.Equals(Path.Combine(game,"Data"),p)) Roots.Add(new Root("插件",p));
            if(!String.IsNullOrWhiteSpace(options.Extra)) {
                string x=Normalize(options.Extra);
                if(Roots.Any(r=>r.Contains(x)||new Root("",x).Contains(r.Directory)))
                    throw new IOException("附加目录不能与前两个目录重叠。");
                Roots.Add(new Root("附加",x));
            }
            Output=Path.GetFullPath(options.Output).TrimEnd('\\');
            if(Roots.Any(r=>new Root("",Output).Contains(r.Directory)))throw new IOException("观察目录不能放在报告目录里。");
        }
        public string Relative(string path) {
            if(String.IsNullOrEmpty(path)||path.StartsWith(Output+"\\",StringComparison.OrdinalIgnoreCase)||Eq.Equals(path,Output)) return null;
            Root chosen=null;
            foreach(var r in Roots) if(r.Contains(path) && (chosen==null || r.Directory.Length>chosen.Directory.Length)) chosen=r;
            if(chosen==null||chosen.Directory.Length==path.Length) return null;
            return chosen.Label+"/"+path.Substring(chosen.Directory.Length+1).Replace('\\','/');
        }

    }

    public sealed class Event {
        public long Ms;
        public string Kind, Subject, Detail;
        public int? Pid;
        public long Order;
    }
    public sealed class FileInfoAtTime {
        public long Bytes;
        public string WriteUtc,Sha256;
        [ScriptIgnore] public Dictionary<string,string> Keys;
    }
    public sealed class Change {
        public string Path,Kind;
        public FileInfoAtTime Before,After;
        public string[] Sources,IniKeys;
    }
    public sealed class Checkpoint {
        public long Ms;
        public string Name;
        public List<Change> Changes=new List<Change>();
        public List<string> RegistryChanges=new List<string>();
    }
    public sealed class Evidence {
        public int Format=1;
        public string GeneratorVersion="0.3.2";
        public string ProcessMode;
        public List<string> ExecutorChecks=new List<string>();
        public List<ProcessInfo> RelatedProcesses=new List<ProcessInfo>();
        public string Contract="RA3Manager Connector v1";
        public Dictionary<string,FileInfoAtTime> PluginFiles=new Dictionary<string,FileInfoAtTime>(StringComparer.OrdinalIgnoreCase);
        public string Plugin,StartLocal,Entry;
        public string[] Areas;
        public bool IniEnabled,ModuleProbe,RegistryProbe;
        public long DurationMs;
        public int InitialFiles,FinalFiles,HashSkipped,LostEvents;
        public List<Event> Events=new List<Event>();
        public List<Checkpoint> Points=new List<Checkpoint>();
        public Checkpoint Final;
        public List<string> Warnings=new List<string>();
        public List<string> Suggestions=new List<string>();
        public List<string> Temporary=new List<string>();
    }
}
