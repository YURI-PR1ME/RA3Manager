using System;
using System.IO;
using System.IO.Compression;
using System.Diagnostics;
using System.Linq;
using ConnectorGenerator;
using CoronaPack;

// Only uses locally created fixtures. No original game / third-party package is needed.
internal static class Recipes {
    internal static void Assert(bool ok,string what) {
        if(!ok)throw new Exception(what);
        Console.WriteLine("PASS "+what);
    }
    internal static void Reject(Action call,string what) {
        try {call();}
        catch(InvalidDataException) {Console.WriteLine("PASS rejected "+what);return;}
        throw new Exception("Should reject "+what);
    }
    static Map Execute(string home,Plugin plugin,string phase,string client,string stage) {
        var ctx=plugin.Context("test",new Map(),Path.Combine(home,"模拟 01","Game"),"enable",new Map{{"extra",client}});
        ctx["stage"]=phase;
        if(phase=="static")ctx["stagingDir"]=stage;
        else {
            ctx["sessionId"]="test-session";
            ctx["launch"]=new Map{{"gameFile",Path.Combine(home,"模拟 01","Game","Data","ra3_1.12.game")},{"arguments",""}};
            if(phase=="late")ctx["gamePid"]=1234;
        }
        return RunContext(home,ctx,phase,true);
    }
    internal static Map RunContext(string home,Map ctx,string phase,bool ok) {
        string dir=Directory.CreateDirectory(Path.Combine(home,ctx.Text("callId"))).FullName;
        string input=Path.Combine(dir,"request.json"),output=Path.Combine(dir,"result.json");
        Json.Save(input,ctx);
        var start=new ProcessStartInfo(Path.Combine(home,"ConnectorRunner.exe"),
            "--request "+Paths.Quote(input)+" --result "+Paths.Quote(output)){UseShellExecute=false,CreateNoWindow=true};
        using(var p=Process.Start(start)) {
            if(!p.WaitForExit(15000))throw new Exception("Runner timeout");
            Map status=Json.Read(output);
            Assert(p.ExitCode==(ok?0:1)&&status.Flag("success")==ok,phase+" through Manager Runner: "+status.Text("message"));
            return status;
        }
    }
    public static void Run(string home) {
        var output=Path.Combine(home,"Packages");
        string root=Directory.CreateDirectory(Path.Combine(home,"测试原包 01")).FullName;
        var rules=Path.Combine(home,"manual.recipe.json");
        string config=Path.Combine(root,"Config.txt");
        File.WriteAllText(config,"add-big hello.big");
        string data=Path.Combine(root,"sub","data.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(data));
        File.WriteAllText(data,"test");
        File.WriteAllText(Path.Combine(root,"manifest.json"),"{\"generator\":\"other\"}");
        var r=new Builder(config,null).Recipe;
        Assert(r.Entry=="Config.txt"&&!r.Declared&&r.Files.Count==0,"unknown manifest permits manual project");
        r.Id="manual";r.Name="编辑项目";r.Version="2.3.4";
        r.Runtime="early";r.Save(root,rules);
        r=ConnectorRecipe.Load(root,rules);
        Assert(r.Runtime=="early"&&r.Files.Count==0,"save and reopen zero-file B1 draft");
        Reject(()=>PackageCompiler.Export(root,r,output,true),"B1 missing connector");
        r.Runtime="none";
        Reject(()=>PackageCompiler.Export(root,r,output,true),"empty static package");
        r.Files.Add(Mapping.Manual(root,"sub/data.bin","Data/test.bin","file","game"));
        r.Files.Add(Mapping.Manual(root,"Config.txt","CustomConfig.txt","config-merge","pending"));
        Reject(()=>RecipeValidator.Validate(root,r,true),"unresolved target");
        r.DefaultArea="external";r.ExternalId="extra";r.Markers="test.cfg;tools/check";
        r.Files.Add(Mapping.Manual(root,"Config.txt","Data/ignored.txt","file","game"));
        r.Files.Last().Selected=false;
        r.Save(root,rules);
        string json=File.ReadAllText(rules);
        Assert(!json.Contains("Users")&&!json.Contains("AppData"),"portable project has no machine paths");
        string other=Directory.CreateDirectory(Path.Combine(home,"原包副本")).FullName;
        Directory.CreateDirectory(Path.Combine(other,"sub"));
        File.Copy(config,Path.Combine(other,"Config.txt"));
        File.Copy(data,Path.Combine(other,"sub","data.bin"));
        r=ConnectorRecipe.Load(other,rules);
        Assert(r.Files.Count==3&&!r.Files.Last().Selected&&r.Name=="编辑项目"&&r.Version=="2.3.4"&&
            r.Files[1].Kind=="config-merge"&&r.MarkerPaths().Length==2,"round trip after moving original files");
        var dest=PackageCompiler.Export(other,r,output,true);
        var plugin=new Plugin(Path.Combine(dest,"manual"));
        Assert(plugin.Generated&&plugin.ProtocolVersion==2&&plugin.Claims.Count()==2&&
            plugin.Claims.All(c=>!c.ContainsKey("source")),"all generated claims with mixed file and merge");
        using(var stream=File.OpenRead(Path.Combine(dest,"manual.zip")))
        using(var zip=new ZipArchive(stream,ZipArchiveMode.Read)) {
            Assert(zip.Entries.Count==plugin.Package.Count+3&&zip.GetEntry("manual/payload/sub/data.bin")!=null&&
                zip.GetEntry("manual/ra3-update/update.cmd")!=null&&
                zip.GetEntry("manual/ra3-update/update-plan.json")!=null&&
                zip.GetEntry("manual/ra3-update/UpdateAdapter.exe")!=null&&
                zip.Entries.All(e=>!e.FullName.EndsWith("recipe.json")),"ZIP includes declared files and update memory");
        }
        Assert(!plugin.Package.Contains("ra3-update/update.cmd"),"update memory is not deployed as a plugin resource");
        var client=Directory.CreateDirectory(Path.Combine(home,"模拟外部目录")).FullName;
        var stage=Directory.CreateDirectory(Path.Combine(home,"静态暂存")).FullName;
        var original=Path.Combine(client,"CustomConfig.txt");
        File.WriteAllText(original,"first\n");
        var result=Execute(home,plugin,"static",client,stage);
        foreach(var row in result.Rows("files")) {
            string path=Paths.Under(stage,row.Text("source"));
            Assert(Portable.Digest(path)==row.Text("sha256")&&File.ReadAllText(path)==
                (row.Text("location")=="game"?"test":"first\nadd-big hello.big\n"),"staged content and hash "+row.Text("location"));
        }
        Assert(File.ReadAllText(original)=="first\n","static adapter did not touch original");
        r.Files.Last().Selected=true;
        r.Files.Last().Target="data/test.bin/child.txt";
        Reject(()=>RecipeValidator.Validate(other,r,true),"case-insensitive parent conflict");
        r.Files.Last().Target="RA3Runtime/file";
        Reject(()=>RecipeValidator.Validate(other,r,true),"reserved target");
        Reject(()=>Mapping.Manual(root,"../data","Data/item","file","game"),"escaping source");
        Reject(()=>Mapping.Manual(root,"sub/data.bin","CustomConfig.txt","config-merge","game"),"invalid merge input");
        Reject(()=>Mapping.Manual(root,"sub/data.bin","","connector","package"),"non-cmd runtime entry");
        var bad=Path.Combine(home,"bad.recipe.json");
        File.WriteAllText(bad,json.Replace("\"recipeVersion\":1","\"recipeVersion\":2"));
        Reject(()=>ConnectorRecipe.Load(root,bad),"unknown recipe version");
        File.WriteAllText(bad,json.Replace("\"selected\":true","\"selected\":true,\"selected\":true"));
        Reject(()=>ConnectorRecipe.Load(root,bad),"duplicate JSON key");
        File.WriteAllText(bad,json.Replace("\"sub/data.bin\"","\"../outside.bin\""));
        Reject(()=>ConnectorRecipe.Load(root,bad),"untrusted recipe path");
        File.WriteAllText(Path.Combine(other,"sub","data.bin"),"changed");
        Reject(()=>ConnectorRecipe.Load(other,rules),"stale project source");
        var early=new Builder(root,null).Recipe;
        early.Id="preflight";early.Runtime="early";
        File.WriteAllText(Path.Combine(root,"before.cmd"),"@echo off\r\nif not \"%1 %2\"==\"enable early\" exit /b 1\r\n"+
            "echo {\"success\":true,\"code\":0,\"message\":\"preflight\"}>\"%RA3_RESULT%\"\r\nexit /b 0\r\n");
        early.Files.Add(Mapping.Manual(root,"before.cmd","","connector","package"));
        var check=new Plugin(Path.Combine(PackageCompiler.Export(root,early,output,true),"preflight"));
        Execute(home,check,"early",client,stage);
        var late=new Builder(root,null).Recipe;
        late.Id="session";late.Runtime="late";
        File.WriteAllText(Path.Combine(root,"run.cmd"),"@echo off\r\nif not \"%1 %2\"==\"enable late\" exit /b 1\r\n"+
            "echo {\"success\":true,\"code\":0,\"message\":\"fixture\"}>\"%RA3_RESULT%\"\r\nexit /b 0\r\n");
        late.Files.Add(Mapping.Manual(root,"run.cmd","","connector","package"));
        late.Files.Add(Mapping.Manual(root,"sub/data.bin","","resource","package"));
        late.Save(root,rules);
        var exported=PackageCompiler.Export(root,ConnectorRecipe.Load(root,rules),output,true);
        var session=new Plugin(Path.Combine(exported,"session"));
        Assert(session.Kind=="B2"&&!session.Claims.Any()&&session.Package.Contains("sub/data.bin"),"B2 package without fake static claims");
        Execute(home,session,"late",client,stage);
        late.Files.Add(Mapping.Manual(root,"Config.txt","Data/demo.txt","file","game"));
        var mixed=new Plugin(Path.Combine(PackageCompiler.Export(root,late,output,true),"session"));
        Assert(mixed.Kind=="A+B2"&&!mixed.Generated,"direct A plus existing B2 connector");
        Directory.CreateDirectory(Path.Combine(root,"payload"));
        File.Copy(config,Path.Combine(root,"payload","Config.txt"));
        late.Files.Add(Mapping.Manual(root,"payload/Config.txt","","resource","package"));
        Reject(()=>RecipeValidator.Validate(root,late,true),"overlap between runtime and payload");
        late.Files.RemoveAt(late.Files.Count-1);
        late.Files.Add(Mapping.Manual(root,"Config.txt","CustomConfig.txt","config-merge","game"));
        Reject(()=>RecipeValidator.Validate(root,late,true),"competing static and runtime entries");
        File.WriteAllText(Path.Combine(root,"manifest.json"),Portable.Encode(new {schema=1,packageId="declared",
            files=new[]{new {kind="file",payload="sub/data.bin",target="Data/data.bin",sha256=Portable.Digest(data)}}}));
        var declared=new Builder(root,null).Recipe;declared.DefaultArea="game";
        Assert(declared.Declared,"recognized original manifest");
        declared.Save(root,rules);
        var copied=new Plugin(Path.Combine(PackageCompiler.Export(root,declared,output,true),"declared"));
        Assert(copied.Kind=="A"&&!copied.Generated&&!copied.Doc.ContainsKey("connector"),"v1 direct copy");
        declared.Files[0].Selected=false;
        Reject(()=>RecipeValidator.Validate(root,declared,true),"partial manifest export");
        File.WriteAllText(data,"tampered");
        Reject(()=>new Builder(root,null),"declared hash mismatch");
        Reject(()=>ConnectorRecipe.Load(root,rules),"stale manifest reload");
        Assert(typeof(Builder).Assembly.GetManifestResourceNames().Where(n=>n.StartsWith("adapter/")).OrderBy(n=>n)
            .SequenceEqual(new[]{"adapter/LauncherAdapter.exe","adapter/StaticAdapter.exe"}),"only generic adapters embedded");
        UpdateTests.Run(home);
        InstallerTests.Run(home);
        LauncherTests.Run(home);
    }
}
