using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace ConnectorGenerator {
    // This describes a local application's own text log. No user expression is
    // interpreted as a command or a regular expression.
    public sealed class LogRule {
        public string file="",prefix="",match="";
        public bool Enabled() {return file.Length!=0;}
        public void Validate() {
            if(!Enabled()&&prefix==""&&match=="")return;
            Portable.Relative(file);
            Portable.Require(Path.GetExtension(file).Equals(".log",StringComparison.OrdinalIgnoreCase)||
                Path.GetExtension(file).Equals(".txt",StringComparison.OrdinalIgnoreCase),"请指定程序目录内的 .log 或 .txt 日志");
            Portable.Require(!String.IsNullOrWhiteSpace(prefix)&&prefix.Length<=80&&!prefix.Any(Char.IsControl)
                &&prefix==prefix.Trim(),"请指定状态行前缀，例如 status:");
            Portable.Require(match.Length<=512,"日志条件过长");
            var keys=new HashSet<string>(StringComparer.Ordinal);
            bool hasPid=false,hasState=false;
            foreach(string item in match.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries)) {
                var pair=item.Split('=');
                Portable.Require(pair.Length==2&&Regex.IsMatch(pair[0],@"\A[A-Za-z0-9_.-]+\z")&&keys.Add(pair[0]),
                    "日志条件应为不重复的 键=值，以空格分隔");
                if(pair[1]=="{gamePid}")hasPid=true;
                else {
                    Portable.Require(Regex.IsMatch(pair[1],@"\A[A-Za-z0-9_.+-]+\z"),"条件值仅支持简单标记或 {gamePid}");
                    hasState=true;
                }
            }
            Portable.Require(hasPid&&hasState,"请同时指定本局 PID 和就绪条件，例如 pid={gamePid} ready=1");
        }
        public bool Matches(string text,int pid) {
            int end=text.LastIndexOf('\n');
            if(end<0)return false;
            // Only the latest completed record can attest readiness.
            var line=text.Substring(0,end).Split('\n').LastOrDefault(l=>l.StartsWith(prefix,StringComparison.Ordinal));
            if(line==null)return false;
            var fields=line.Substring(prefix.Length).Split(new[]{' ','\t','\r'},StringSplitOptions.RemoveEmptyEntries);
            foreach(string item in match.Replace("{gamePid}",pid.ToString()).Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries)) {
                string key=item.Substring(0,item.IndexOf('=')+1);
                if(fields.Count(f=>f.StartsWith(key,StringComparison.Ordinal))!=1||!fields.Contains(item))return false;
            }
            return true;
        }
    }

    public sealed class LauncherPlan {
        public string id,version,source,sha256;
        public int schemaVersion;
        public LogRule log;
    }
}
