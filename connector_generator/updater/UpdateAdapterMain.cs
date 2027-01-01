using System;
using System.IO;
using CoronaPack;

namespace ConnectorGenerator {
    // Standalone update helper embedded in each generated connector package.
    // The memory script (ra3-update/update.cmd) runs it either with explicit
    // arguments or with RA3_UPDATE_* environment variables. It never executes
    // the downloaded plugin; it only reads declared relative paths.
    internal static class UpdateAdapter {
        static string Env(string name) {
            return Environment.GetEnvironmentVariable(name)??"";
        }
        static void WriteResult(string path,Map result) {
            string full=Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            Json.Save(full,result);
        }
        static int Main(string[] args) {
            string plan=null,operation=null,source=null,output=null,version=null,resultFile=null;
            try {
                bool useEnvironment=false;
                for(int i=0;i<args.Length;i++) {
                    string arg=args[i];
                    if(arg=="--plan"&&i+1<args.Length) {plan=args[++i];continue;}
                    if(arg=="--env") {useEnvironment=true;continue;}
                    if(operation==null) {operation=arg;continue;}
                    if(source==null) {source=arg;continue;}
                    if(operation=="update"&&output==null) {output=arg;continue;}
                    if(operation=="update"&&version==null) {version=arg;continue;}
                    if(resultFile==null) {resultFile=arg;continue;}
                    throw new InvalidDataException("无法识别的参数："+arg);
                }
                if(useEnvironment) {
                    operation=Env("RA3_UPDATE_OPERATION");
                    source=Env("RA3_UPDATE_SOURCE");
                    output=Env("RA3_UPDATE_OUTPUT");
                    version=Env("RA3_UPDATE_VERSION");
                    resultFile=Env("RA3_UPDATE_RESULT");
                    if(String.IsNullOrEmpty(plan)) plan=Env("RA3_UPDATE_PLAN");
                }
                operation=(operation??"").ToLowerInvariant();
                if(String.IsNullOrEmpty(plan)) plan=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"update-plan.json");
                if(operation!="check"&&operation!="update")
                    throw new InvalidDataException("用法：UpdateAdapter --plan <update-plan.json> check <source> <result.json>；"+
                        "或 update <source> <output> <version> <result.json>");
                if(String.IsNullOrEmpty(source)||String.IsNullOrEmpty(resultFile))
                    throw new InvalidDataException("缺少更新源或结果文件参数");
                if(operation=="update"&&(String.IsNullOrEmpty(output)||String.IsNullOrEmpty(version)))
                    throw new InvalidDataException("更新需要输出目录和版本号");
                var payload=operation=="check"?UpdateReplay.Check(plan,source):
                    UpdateReplay.Update(plan,source,output,version);
                var result=new Map{{"schemaVersion",1},{"operation",operation},{"success",true}};
                foreach(var pair in payload) result[pair.Key]=pair.Value;
                WriteResult(resultFile,result);
                return 0;
            } catch(Exception e) {
                string message=e.GetBaseException().Message;
                if(!String.IsNullOrEmpty(resultFile)) {
                    try {
                        WriteResult(resultFile,new Map{{"schemaVersion",1},{"operation",operation??""},
                            {"success",false},{"message",message}});
                    } catch {}
                }
                try {Console.Error.WriteLine(message);} catch {}
                return 1;
            }
        }
    }
}
