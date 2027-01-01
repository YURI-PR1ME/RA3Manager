using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using ConnectorGenerator;
using CoronaPack;

internal static class LauncherTests {
    public static void Run(string home) {
        string root=Directory.CreateDirectory(Path.Combine(home,"应用 原包")).FullName;
        string fixture=Path.Combine(home,"LauncherFixture.exe");
        string name="App"+Guid.NewGuid().ToString("N").Substring(0,8)+".exe";
        string source=Path.Combine(root,name);
        File.Copy(fixture,source);
        File.WriteAllText(Path.Combine(root,"history.log"),"not for export");
        var recipe=new Builder(source,null).Recipe;
        var row=recipe.Files.Single();
        Recipes.Assert(!row.Selected&&row.Kind=="launcher"&&recipe.Runtime=="late","EXE requires opt-in");
        Recipes.Reject(()=>RecipeValidator.Validate(root,recipe,true),"unconfirmed EXE");
        row.Selected=true;
        recipe.Runtime="early";
        Recipes.Reject(()=>RecipeValidator.Validate(root,recipe,true),"EXE before game");
        recipe.Runtime="late";
        RecipeValidator.Validate(root,recipe,true);
        var rule=new LogRule{file="current.log",prefix="state:",match="ready=yes"};
        row.Log=rule;
        Recipes.Reject(()=>RecipeValidator.Validate(root,recipe,true),"probe without session key");
        rule.match="game={gamePid} ready=yes";
        rule.file="../outside.log";
        Recipes.Reject(()=>rule.Validate(),"escaped log");
        rule.file="current.log";
        rule.Validate();
        Recipes.Assert(!rule.Matches("state: game=19 ready=yes\nstate: game=20 ready=yes\n",19)&&
            !rule.Matches("state: game=19 ready=yes\nstate: game=19 ready=no\n",19)&&
            !rule.Matches("state: game=19 ready=yes ready=no\n",19)&&
            !rule.Matches("state: game=19 ready=yes",19)&&
            !rule.Matches("state: game=19 ready=yesterday\n",19)&&
            rule.Matches("state: ready=yes game=19\r\n",19),"latest complete status, exact PID and unique fields");
        recipe.Id="launcher-test";
        string dest=PackageCompiler.Export(root,recipe,Path.Combine(home,"Packages"),true);
        var restored=ConnectorRecipe.Load(root,Path.Combine(dest,"recipe.json"));
        Recipes.Assert(restored.Files.Single().Log.match==rule.match,"launcher rule roundtrip");
        var plugin=new Plugin(Path.Combine(dest,recipe.Id));
        string app=Path.Combine(plugin.Dir,"app");
        Recipes.Assert(plugin.Kind=="B2"&&!plugin.Claims.Any()&&plugin.Package.Contains("app/"+name)&&
            !plugin.Package.Any(f=>f.EndsWith(".log"))&&plugin.Buttons.Single().Text("action")=="check",
            "no static output or historic logs, generated check button");
        string game=Directory.CreateDirectory(Path.Combine(home,"Fixture game")).FullName;
        string data=Directory.CreateDirectory(Path.Combine(game,"Data")).FullName;
        string image=Path.Combine(data,"ra3_fixture.game");
        File.Copy(fixture,image);
        using(var gameProcess=Process.Start(new ProcessStartInfo(image,"game"){UseShellExecute=false,CreateNoWindow=true})) {
            try {
                int pid=gameProcess.Id;
                File.WriteAllText(Path.Combine(app,"pid"),pid.ToString());
                Action<bool,bool> call=(enable,ok)=>{
                    var c=plugin.Context("test",new Map(),game,enable?"enable":"action");
                    c["gamePid"]=pid;
                    if(enable){
                        c["stage"]="late";c["sessionId"]="test-log";
                        c["launch"]=new Map{{"gameFile",image},{"arguments",""}};
                    } else c["actionId"]="check";
                    var status=Recipes.RunContext(home,c,enable?"launch app":"check only",ok);
                    Recipes.Assert(ok?status.Number("code")==0:status.Number("code")>=1000,"application result");
                };
                call(false,false);
                Recipes.Assert(!File.Exists(Path.Combine(app,"count")),"check never starts application");
                call(true,true);
                call(true,true);
                call(false,true);
                Recipes.Assert(File.ReadAllText(Path.Combine(app,"count"))=="1","two enables start one application");
                string log=Path.Combine(app,"current.log");
                File.SetLastWriteTimeUtc(log,DateTime.UtcNow.AddDays(-1));
                call(false,false);
                File.AppendAllText(log,"state: game=0 ready=yes\n");
                call(false,false);
                File.AppendAllText(log,"state: game="+pid+" ready=no\n");
                call(false,false);
            } finally {
                File.WriteAllText(Path.Combine(app,"finish"),"");
                File.WriteAllText(Path.Combine(data,"finish"),"");
                gameProcess.WaitForExit(2500);
            }
        }
    }
}
