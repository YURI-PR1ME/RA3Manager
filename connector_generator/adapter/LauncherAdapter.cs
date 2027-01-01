using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using ConnectorGenerator;
using Microsoft.Win32.SafeHandles;

// Launch a user-selected desktop application normally and, optionally, observe
// its own status log. No game files or process memory are modified here.
internal static class LauncherAdapter {
    public sealed class Request {
        public string pluginDir {get;set;}
        public string pluginId {get;set;}
        public string pluginVersion {get;set;}
        public string operation {get;set;}
        public string stage {get;set;}
        public string actionId {get;set;}
        public string gameDir {get;set;}
        public int schemaVersion {get;set;}
        public int gamePid {get;set;}
        public Launch launch {get;set;}
    }
    public sealed class Launch {public string gameFile {get;set;}}
    static readonly StringComparer Eq=StringComparer.OrdinalIgnoreCase;
    static object Result(int code,string message){return new {success=code==0,code=code,message=message};}

    // An application may have requested UAC. Only query its executable path.
    [DllImport("kernel32.dll")] static extern SafeProcessHandle OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(SafeProcessHandle process,uint flags,StringBuilder image,ref int size);
    static bool Running(string exe,int session) {
        bool found=false,other=false;
        foreach(var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))using(p) {
            try {
                if(p.SessionId!=session)continue;
                using(var h=OpenProcess(0x1000,false,p.Id)) {
                    var name=new StringBuilder(32768);
                    int size=name.Capacity;
                    if(!h.IsInvalid&&QueryFullProcessImageName(h,0,name,ref size)&&Eq.Equals(name.ToString(),exe))found=true;
                    else other=true;
                }
            } catch(InvalidOperationException) {}
        }
        Portable.Require(found||!other,"有其他目录或无法核对路径的同名程序，请先关闭后重试");
        return found;
    }
    static bool Ready(string folder,LogRule rule,DateTime start,int pid) {
        try {
            string log=Portable.Under(folder,rule.file,true);
            if(!File.Exists(log)||File.GetLastWriteTimeUtc(log)<start)return false;
            using(var file=new FileStream(log,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
                const int limit=65536;
                bool truncated=file.Length>limit;
                if(truncated)file.Position=file.Length-limit;
                string text=Encoding.UTF8.GetString(new BinaryReader(file).ReadBytes(limit));
                if(truncated)text=text.Substring(text.IndexOf('\n')+1);
                return rule.Matches(text.TrimStart('\uFEFF'),pid);
            }
        } catch(IOException){return false;}
    }
    static object Run(Request c) {
        string root=AppDomain.CurrentDomain.BaseDirectory;
        bool enable=c.operation=="enable"&&c.stage=="late";
        bool check=c.operation=="action"&&c.actionId=="check";
        Portable.Require((enable||check)&&c.gamePid>0&&Eq.Equals(root.TrimEnd('\\'),Path.GetFullPath(c.pluginDir).TrimEnd('\\')),
            "需要本局 enable late 或 action check 上下文");
        var plan=Portable.Read<LauncherPlan>(Portable.Under(root,"launcher-plan.json"));
        Portable.Require(plan.id==c.pluginId&&plan.version==c.pluginVersion&&plan.schemaVersion==c.schemaVersion,
            "调用与启动规则不匹配");
        plan.log.Validate();
        string exe=Portable.Under(root,"app/"+plan.source);
        Portable.Require(Eq.Equals(Path.GetExtension(exe),".exe")&&Portable.Digest(exe)==plan.sha256,"程序摘要变化，请重新核对原包");
        string folder=Path.GetDirectoryName(exe);
        using(var game=Process.GetProcessById(c.gamePid))
        using(var self=Process.GetCurrentProcess()) {
            string image=game.MainModule.FileName;
            Portable.Require(!game.HasExited&&game.SessionId==self.SessionId&&
                Regex.IsMatch(Path.GetFileName(image),@"\Ara3_[^\\/]+\.game\z",RegexOptions.IgnoreCase)&&
                Eq.Equals(image,Portable.Under(c.gameDir,"Data/"+Path.GetFileName(image)))&&
                (!enable||c.launch!=null&&Eq.Equals(image,Path.GetFullPath(c.launch.gameFile))),"游戏路径或本局进程不匹配");
            DateTime since=game.StartTime.ToUniversalTime();
            if(enable) {
                bool created;
                using(var gate=new Mutex(false,@"Local\RA3Connector-"+plan.sha256,out created)) {
                    if(!created)return Result(1002,"另一启动请求正在处理，请稍后检查");
                    if(!Running(exe,self.SessionId)) {
                        since=DateTime.UtcNow;
                        if(game.HasExited)return Result(1003,"本局已退出");
                        using(var app=Process.Start(new ProcessStartInfo(exe){UseShellExecute=true,WorkingDirectory=folder}))
                            if(app==null)return Result(1004,"未能打开程序");
                    }
                }
            }
            var timer=Stopwatch.StartNew();
            do {
                if(game.HasExited)return Result(1003,"本局已退出");
                if(Running(exe,self.SessionId)) {
                    if(!plan.log.Enabled())return Result(0,"程序已运行，仅核对进程，未确认游戏内功能");
                    if(Ready(folder,plan.log,since,c.gamePid)&&!game.HasExited)
                        return Result(0,"PID "+c.gamePid+" · 本局日志符合就绪条件");
                } else if(check||timer.ElapsedMilliseconds>=2500)return Result(1005,"对应程序未运行或已退出");
                if(check)break;
                Thread.Sleep(350);
            } while(timer.ElapsedMilliseconds<60000);
            return Result(1006,"尚未确认本局状态，请完成程序中的手动操作后点“检查本局”");
        }
    }
    static int Main() {
        object status;
        try {status=Run(Portable.Read<Request>(Environment.GetEnvironmentVariable("RA3_CONTEXT")));}
        catch(Exception e){status=Result(1099,e.GetBaseException().Message);}
        try {
            using(var file=new FileStream(Environment.GetEnvironmentVariable("RA3_RESULT"),FileMode.CreateNew,FileAccess.Write))
            using(var writer=new StreamWriter(file,Portable.Utf8))writer.Write(Portable.Encode(status));
            return 0;
        } catch{return 2;}
    }
}
