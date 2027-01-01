using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using ConnectorGenerator;
using CoronaPack;

// Locally created fixture only. No third-party download or network access.
internal static class UpdateTests {
    internal static void Run(string home) {
        string root=Directory.CreateDirectory(Path.Combine(home,"更新原包 01")).FullName;
        File.WriteAllText(Path.Combine(root,"entry.cmd"),
            "@echo off\r\nif not \"%1 %2\"==\"enable late\" exit /b 1\r\n"+
            "echo {\"success\":true,\"code\":0,\"message\":\"fixture\"}>\"%RA3_RESULT%\"\r\nexit /b 0\r\n");
        File.WriteAllText(Path.Combine(root,"plugin.txt"),"version one");
        File.WriteAllText(Path.Combine(root,"optional.ini"),"optional=1");
        var recipe=new Builder(root,null).Recipe;
        recipe.Id="update-demo";recipe.Name="更新测试";recipe.Version="1.0.0";recipe.Runtime="late";
        recipe.Files.Add(Mapping.Manual(root,"entry.cmd","","connector","package"));
        recipe.Files.Add(Mapping.Manual(root,"plugin.txt","Data/plugin.txt","file","game"));
        var optional=Mapping.Manual(root,"optional.ini","Data/optional.ini","file","game");
        optional.Selected=false;
        recipe.Files.Add(optional);
        string dest=PackageCompiler.Export(root,recipe,Path.Combine(home,"Packages"),true);
        string pluginDir=Path.Combine(dest,"update-demo");
        string plan=Path.Combine(pluginDir,"ra3-update","update-plan.json");
        Recipes.Assert(File.Exists(plan)&&File.Exists(Path.Combine(pluginDir,"ra3-update","update.cmd"))&&
            File.Exists(Path.Combine(pluginDir,"ra3-update","UpdateAdapter.exe")),"update memory files are exported");
        var same=UpdateReplay.Check(plan,root);
        Recipes.Assert(!same.Flag("updateAvailable"),"update check accepts unchanged source");
        File.WriteAllText(Path.Combine(root,"plugin.txt"),"version two");
        File.Delete(Path.Combine(root,"optional.ini"));
        var changed=UpdateReplay.Check(plan,root);
        Recipes.Assert(changed.Flag("updateAvailable"),"update check detects selected source changes");
        Recipes.Reject(()=>UpdateReplay.Update(plan,root,Path.Combine(home,"Packages","updates"),"1.0"),
            "invalid update version");
        string output=Path.Combine(home,"Packages","updates");
        var result=UpdateReplay.Update(plan,root,output,"1.0.1");
        string updated=result.Text("package");
        Recipes.Assert(File.Exists(Path.Combine(updated,"plugin.json"))&&result.Text("version")=="1.0.1",
            "update replay produces a new package");
        var plugin=new Plugin(updated);
        Recipes.Assert(plugin.Id=="update-demo"&&plugin.Version=="1.0.1"&&!plugin.Package.Contains("ra3-update/update.cmd"),
            "updated package keeps id and hides update memory from plugin resources");
        Recipes.Assert(File.ReadAllText(Path.Combine(updated,"payload","plugin.txt"))=="version two",
            "updated payload uses the new source");
        Recipes.Assert(!File.Exists(Path.Combine(updated,"payload","optional.ini")),
            "removed unselected source is dropped");
        string plan2=Path.Combine(updated,"ra3-update","update-plan.json");
        RecipeValidator.Validate(root,ConnectorRecipe.Load(root,plan2),true);
        Recipes.Assert(!UpdateReplay.Check(plan2,root).Flag("updateAvailable"),"new memory matches the updated source");
        using(var zip=new ZipArchive(File.OpenRead(Path.Combine(Path.GetDirectoryName(updated),"update-demo.zip")),ZipArchiveMode.Read))
            Recipes.Assert(zip.GetEntry("update-demo/ra3-update/update.cmd")!=null&&
                zip.GetEntry("update-demo/ra3-update/update-plan.json")!=null&&
                zip.GetEntry("update-demo/ra3-update/UpdateAdapter.exe")!=null,"update memory is inside the installable ZIP");
        File.Delete(Path.Combine(root,"plugin.txt"));
        bool rejected=false;
        try {UpdateReplay.Check(plan2,root);}
        catch(IOException) {rejected=true;}
        Recipes.Assert(rejected,"update check rejects a missing selected file");
        string manifestRoot=Directory.CreateDirectory(Path.Combine(home,"更新清单 01")).FullName;
        File.WriteAllText(Path.Combine(manifestRoot,"data.bin"),"manifest one");
        File.WriteAllText(Path.Combine(manifestRoot,"manifest.json"),Portable.Encode(new {schema=1,packageId="manifest-demo",
            files=new[]{new {kind="file",payload="data.bin",target="Data/data.bin",
                sha256=Portable.Digest(Path.Combine(manifestRoot,"data.bin"))}}}));
        var declared=new Builder(manifestRoot,null).Recipe;
        declared.DefaultArea="game";
        Recipes.Assert(declared.Declared&&declared.Files.Count==1,"manifest recipe imported for update test");
        string manifestDest=PackageCompiler.Export(manifestRoot,declared,Path.Combine(home,"Packages"),true);
        string manifestPlan=Path.Combine(manifestDest,"manifest-demo","ra3-update","update-plan.json");
        Recipes.Assert(!UpdateReplay.Check(manifestPlan,manifestRoot).Flag("updateAvailable"),
            "manifest update check accepts unchanged source");
        File.WriteAllText(Path.Combine(manifestRoot,"data.bin"),"manifest two");
        File.WriteAllText(Path.Combine(manifestRoot,"manifest.json"),Portable.Encode(new {schema=1,packageId="manifest-demo",
            files=new[]{new {kind="file",payload="data.bin",target="Data/data.bin",
                sha256=Portable.Digest(Path.Combine(manifestRoot,"data.bin"))}}}));
        Recipes.Assert(UpdateReplay.Check(manifestPlan,manifestRoot).Flag("updateAvailable"),
            "manifest update check detects changed manifest and payload");
        var manifestResult=UpdateReplay.Update(manifestPlan,manifestRoot,Path.Combine(home,"Packages","manifest-updates"),"2.0.0");
        var manifestPlugin=new Plugin(manifestResult.Text("package"));
        Recipes.Assert(manifestPlugin.Version=="2.0.0"&&
            File.ReadAllText(Path.Combine(manifestResult.Text("package"),"payload","data.bin"))=="manifest two",
            "manifest update replay refreshed payload and version");
        File.WriteAllText(Path.Combine(manifestRoot,"manifest.json"),Portable.Encode(new {schema=1,packageId="manifest-demo",
            files=new[]{new {kind="file",payload="data.bin",target="Data/other.bin",
                sha256=Portable.Digest(Path.Combine(manifestRoot,"data.bin"))}}}));
        bool manifestRejected=false;
        try {UpdateReplay.Check(manifestPlan,manifestRoot);}
        catch(IOException) {manifestRejected=true;}
        Recipes.Assert(manifestRejected,"manifest structure change is rejected");
    }
}
