using System;
using System.IO;
using System.Linq;
using System.IO.Compression;
using ConnectorGenerator;
using CoronaPack;

internal static class InstallerTests {
    internal static void Run(string home) {
        string root=Directory.CreateDirectory(Path.Combine(home,"安装来源 01")).FullName;
        string name="Demo_v2.0.5_Installer.exe";
        string exe=Path.Combine(root,name);
        File.Copy(Path.Combine(home,name),exe);
        var recipe=new Builder(exe,null).Recipe;
        var row=recipe.Files.Single();
        Recipes.Assert(row.ResourceId==51&&row.Target=="Data/Demo.ini"&&!row.Selected&&
            recipe.Runtime=="none"&&recipe.Version=="2.0.5","installer proposes only recognized offline data; opt-in");
        Recipes.Assert(new Builder(root,null).Recipe.Files.Single().Embedded,"sole installer in a directory");
        Recipes.Reject(()=>RecipeValidator.Validate(root,recipe,true),"unchecked installer");
        row.Selected=true;
        recipe.Runtime="late";
        Recipes.Reject(()=>RecipeValidator.Validate(root,recipe,true),"installer cannot become a launch task");
        recipe.Runtime="none";
        var project=Path.Combine(home,"installer.recipe.json");
        recipe.Save(root,project);
        var restored=ConnectorRecipe.Load(root,project);
        var dest=PackageCompiler.Export(root,restored,Path.Combine(home,"Packages"),true);
        var p=new Plugin(Path.Combine(dest,recipe.Id));
        var claim=p.Claims.Single();
        Recipes.Assert(p.Kind=="A"&&!p.Doc.ContainsKey("connector")&&claim.Text("target")=="Data/Demo.ini"&&
            File.ReadAllText(Paths.Under(p.Dir,claim.Text("source")))=="[Demo]\nenabled=1","pure A installer payload preserves bytes");
        using(var file=File.OpenRead(Path.Combine(dest,p.Id+".zip")))
        using(var zip=new ZipArchive(file,ZipArchiveMode.Read))Recipes.Assert(zip.Entries.Count==5&&
            !zip.Entries.Any(e=>e.FullName.EndsWith("Demo_v2.0.5_Installer.exe"))&&
            zip.GetEntry(p.Id+"/ra3-update/UpdateAdapter.exe")!=null,"original installer excluded and update memory included");
        var data=new Evidence{Final=new Checkpoint()};
        data.Final.Changes.Add(new Change{Kind="新增",Path="附加/tools/Real.ini",After=new FileInfoAtTime{Sha256=row.Hash}});
        var recorded=new Builder(exe,data).Recipe.Files.Single();
        Recipes.Assert(recorded.Embedded&&recorded.Target=="tools/Real.ini"&&recorded.Area=="external","recorded digest overrides proposed root and name");
        restored.Files[0]=row.Retarget("Data/Alternate.ini","game");
        RecipeValidator.Validate(root,restored,true);
        restored.Files[0].ResourceId=98;
        Recipes.Reject(()=>RecipeValidator.Validate(root,restored,true),"different resource id with unmodified hash");
        File.AppendAllText(exe,"changed");
        Recipes.Reject(()=>ConnectorRecipe.Load(root,project),"changed installer even when payload unchanged");
        string unknown=Path.Combine(root,"Setup.exe");
        File.WriteAllText(unknown,"invalid data");
        var empty=new Builder(unknown,null).Recipe;
        Recipes.Assert(empty.Runtime=="none"&&empty.Files.Count==0,"unsupported installer not suggested as a launcher");
        string neutral=Path.Combine(root,"utility.exe");
        File.Copy(Path.Combine(home,name),neutral);
        Recipes.Assert(new Builder(neutral,null,true).Recipe.Files.Single().Embedded,"manual installer analysis");
    }
}
