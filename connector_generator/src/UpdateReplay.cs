using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using CoronaPack;

namespace ConnectorGenerator {
    // Re-applies an exported recipe to a newly downloaded copy of the original
    // plugin. It never runs the download. Only the recipe's declared relative
    // paths are read and their hashes are recalculated.
    internal static class UpdateReplay {
        const string VersionPattern=@"\A(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}\z";
        sealed class RowState {
            public Mapping Row;
            public string Source,Hash,InstallerHash;
            public int ResourceId;
        }
        static bool Exists(string root,string relative) {
            try {return File.Exists(Portable.Under(root,relative));}
            catch(InvalidDataException) {return false;}
            catch(IOException) {return false;}
        }
        static bool RequiredSources(string root,ConnectorRecipe recipe) {
            foreach(var row in recipe.Files)
                if(row.Selected&&!row.Embedded&&!Exists(root,row.Source)) return false;
            return true;
        }
        static string FirstMissing(string root,ConnectorRecipe recipe) {
            foreach(var row in recipe.Files)
                if(row.Selected&&!row.Embedded&&!Exists(root,row.Source)) return row.Source;
            return "所需文件";
        }
        static string FindInstaller(string root,ConnectorRecipe recipe) {
            if(!String.IsNullOrEmpty(recipe.Entry)&&
                Path.GetExtension(recipe.Entry).Equals(".exe",StringComparison.OrdinalIgnoreCase)&&
                Exists(root,recipe.Entry)) return recipe.Entry;
            var files=Directory.GetFiles(root,"*.exe",SearchOption.TopDirectoryOnly)
                .Where(p=>Path.GetExtension(p).Equals(".exe",StringComparison.OrdinalIgnoreCase)).ToArray();
            if(files.Length==0) return null;
            var installers=files.Where(InstallerResources.LooksLikeInstaller).ToArray();
            if(installers.Length==1) return Path.GetFileName(installers[0]);
            if(installers.Length>1) return null;
            return files.Length==1?Path.GetFileName(files[0]):null;
        }
        static string Locate(string baseDir,ConnectorRecipe recipe,out string entry) {
            entry=null;
            baseDir=Path.GetFullPath(baseDir).TrimEnd('\\');
            bool embedded=recipe.Files.Any(f=>f.Embedded);
            var candidates=new List<string>{baseDir};
            var frontier=new List<string>{baseDir};
            for(int depth=0;depth<2&&candidates.Count<2048;depth++) {
                var next=new List<string>();
                foreach(var dir in frontier) {
                    string[] children;
                    try {children=Directory.GetDirectories(dir);}
                    catch(IOException) {continue;}
                    catch(UnauthorizedAccessException) {continue;}
                    foreach(var child in children) {
                        if(candidates.Count+next.Count>=2048) break;
                        try {
                            if((File.GetAttributes(child)&FileAttributes.ReparsePoint)!=0) continue;
                        } catch(IOException) {continue;}
                        next.Add(child);
                    }
                    if(candidates.Count+next.Count>=2048) break;
                }
                next.Sort(StringComparer.OrdinalIgnoreCase);
                candidates.AddRange(next);
                frontier=next;
                if(frontier.Count==0) break;
            }
            string missing=null;
            foreach(var candidate in candidates) {
                if(!RequiredSources(candidate,recipe)) {
                    if(missing==null) missing=FirstMissing(candidate,recipe);
                    continue;
                }
                if(embedded) {
                    string installer=FindInstaller(candidate,recipe);
                    if(installer==null) {if(missing==null)missing="安装器程序";continue;}
                    entry=installer;
                    return candidate;
                }
                return candidate;
            }
            throw new IOException("新版更新包中找不到记忆规则需要的文件"+(missing==null?"":"："+missing)+
                "。请解压后选择包含这些文件的目录，或用生成器重新适配。");
        }
        static string Extract(string zipPath) {
            string dir=Path.Combine(Path.GetTempPath(),"ra3-update-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            long total=0;
            int count=0;
            try {
                using(var file=File.OpenRead(zipPath))
                using(var archive=new ZipArchive(file,ZipArchiveMode.Read)) {
                    foreach(var item in archive.Entries) {
                        if(++count>20000) throw new InvalidDataException("更新包中的文件数量过多");
                        string name=item.FullName.Replace('\\','/');
                        if(name.EndsWith("/",StringComparison.Ordinal)) continue;
                        try {Portable.Relative(name);}
                        catch(InvalidDataException) {throw new InvalidDataException("更新包包含无效或越界的路径："+name);}
                        string dest=Portable.Under(dir,name,true);
                        Directory.CreateDirectory(Path.GetDirectoryName(dest));
                        using(var input=item.Open())
                        using(var output=new FileStream(dest,FileMode.CreateNew,FileAccess.Write)) {
                            var buffer=new byte[65536];
                            int read;
                            while((read=input.Read(buffer,0,buffer.Length))>0) {
                                total+=read;
                                if(total>2147483648L) throw new InvalidDataException("更新包解压后超过 2 GiB");
                                output.Write(buffer,0,read);
                            }
                        }
                    }
                }
                return dir;
            } catch {
                try {Directory.Delete(dir,true);} catch {}
                throw;
            }
        }
        static InstallerResources.Part Match(InstallerResources installer,Mapping row) {
            var part=installer.Files.FirstOrDefault(f=>f.Id==row.ResourceId);
            if(part!=null) return part;
            if(!String.IsNullOrEmpty(row.ResourceName)) {
                var named=installer.Files.Where(f=>f.Name!=null&&Scope.Eq.Equals(f.Name,row.ResourceName)).ToArray();
                if(named.Length==1) return named[0];
            }
            string file=Path.GetFileName(row.Target);
            var byTarget=installer.Files.Where(f=>f.Name!=null&&Scope.Eq.Equals(f.Name,file)).ToArray();
            return byTarget.Length==1?byTarget[0]:null;
        }
        internal static Map Check(string planFile,string source) {
            return Run(planFile,source,null,null,true);
        }
        internal static Map Update(string planFile,string source,string output,string version) {
            Portable.Require(!String.IsNullOrWhiteSpace(output),"缺少输出目录");
            Portable.Require(version!=null&&version.Length<=32&&Regex.IsMatch(version,VersionPattern),
                "版本号应为三段数字，例如 1.2.1");
            return Run(planFile,source,output,version,false);
        }
        static Map Run(string planFile,string source,string output,string version,bool check) {
            string temp=null;
            try {
                if(String.IsNullOrWhiteSpace(planFile)||!File.Exists(planFile))
                    throw new IOException("找不到更新记忆文件 update-plan.json");
                planFile=Path.GetFullPath(planFile);
                ConnectorRecipe recipe=ConnectorRecipe.Read(planFile);
                if(String.IsNullOrWhiteSpace(source)) throw new IOException("请选择下载的更新包或解压后的目录");
                source=Path.GetFullPath(source.Trim().Trim('"'));
                if(!File.Exists(source)&&!Directory.Exists(source)) throw new IOException("找不到所选的更新包："+source);
                if((File.GetAttributes(source)&FileAttributes.ReparsePoint)!=0)
                    throw new IOException("更新包不能是链接文件或目录");
                bool embedded=recipe.Files.Any(f=>f.Embedded);
                string sourceHash=File.Exists(source)?Portable.Digest(source):"";
                var states=recipe.Files.Select(row=>new RowState{Row=row,Source=row.Source,Hash=row.Hash,
                    InstallerHash=row.InstallerHash,ResourceId=row.ResourceId}).ToList();
                string oldEntry=recipe.Entry,oldManifest=recipe.ManifestHash;
                string entry=null,root;
                if(File.Exists(source)) {
                    string extension=Path.GetExtension(source);
                    if(extension.Equals(".7z",StringComparison.OrdinalIgnoreCase)||
                       extension.Equals(".rar",StringComparison.OrdinalIgnoreCase))
                        throw new IOException("目前支持 zip、安装器或已解压的文件夹，不支持 "+extension+" 压缩包");
                    if(extension.Equals(".zip",StringComparison.OrdinalIgnoreCase)) {
                        temp=Extract(source);
                        root=Locate(temp,recipe,out entry);
                    } else {
                        string dir=Path.GetDirectoryName(source);
                        if(String.IsNullOrEmpty(dir)||dir.TrimEnd('\\').Length<=2)
                            throw new IOException("请选择具体的插件文件或文件夹");
                        if(embedded) {
                            if(!RequiredSources(dir,recipe))
                                throw new IOException("使用安装器更新时，同目录缺少记忆规则需要的文件："+FirstMissing(dir,recipe));
                            entry=Path.GetFileName(source);
                            root=dir;
                        } else root=Locate(dir,recipe,out entry);
                    }
                } else root=Locate(source,recipe,out entry);
                var remove=new List<Mapping>();
                InstallerResources installer=null;
                if(embedded) {
                    if(String.IsNullOrEmpty(entry)) throw new IOException("新版更新包中找不到安装器程序");
                    try {installer=new InstallerResources(root,entry);}
                    catch(InvalidDataException e) {throw new IOException("新安装器无法解析："+e.Message);}
                    recipe.Entry=entry;
                    foreach(var row in recipe.Files.Where(f=>f.Embedded).ToArray()) {
                        var part=Match(installer,row);
                        if(part==null) {
                            if(!row.Selected) {remove.Add(row);continue;}
                            throw new IOException("新版安装器中找不到原来映射的安装资源 #"+row.ResourceId+
                                (String.IsNullOrEmpty(row.ResourceName)?"":"（"+row.ResourceName+"）")+"："+row.Target+
                                "。请重新用生成器适配。");
                        }
                        row.Source=entry;
                        row.ResourceId=part.Id;
                        row.Hash=part.Hash;
                        row.InstallerHash=installer.Hash;
                        row.ResourceName=part.Name??"";
                    }
                }
                foreach(var row in recipe.Files.Where(f=>!f.Embedded).ToArray()) {
                    string file=null;
                    try {file=Portable.Under(root,row.Source);}
                    catch(InvalidDataException) {}
                    catch(IOException) {}
                    catch(UnauthorizedAccessException) {}
                    if(file==null||!File.Exists(file)) {
                        if(!row.Selected) {remove.Add(row);continue;}
                        throw new IOException("新版更新包缺少记忆规则需要的文件："+row.Source);
                    }
                    row.Hash=Portable.Digest(file);
                }
                foreach(var row in remove) recipe.Files.Remove(row);
                bool oldDeclared=oldManifest.Length!=0;
                bool newManifest=File.Exists(Path.Combine(root,"manifest.json"));
                if(oldDeclared||newManifest) {
                    if(oldDeclared&&!newManifest) throw new IOException("新版原包缺少 manifest.json，无法沿用旧规则");
                    if(!oldDeclared&&newManifest)
                        throw new IOException("新版原包带有 manifest.json，而旧记忆规则不是基于清单生成的，请重新用生成器适配");
                    var imported=new Builder(root,null).Recipe;
                    var declared=recipe.Files.Where(f=>!f.InPackage).ToArray();
                    if(declared.Length!=imported.Files.Count)
                        throw new IOException("新版原包 manifest.json 的部署项数量与旧规则不同，请重新用生成器适配");
                    for(int i=0;i<declared.Length;i++) {
                        var row=declared[i];
                        var item=imported.Files[i];
                        if(!Scope.Eq.Equals(row.Source,item.Source)||!Scope.Eq.Equals(row.Target,item.Target)||
                           row.Kind!=item.Kind)
                            throw new IOException("新版原包 manifest.json 的部署项与旧规则不同，请重新用生成器适配："+item.Target);
                        row.Hash=item.Hash;
                        row.Selected=true;
                    }
                    recipe.ManifestHash=imported.ManifestHash;
                }
                bool changed=!String.Equals(oldEntry,recipe.Entry,StringComparison.Ordinal)||
                    !String.Equals(oldManifest,recipe.ManifestHash,StringComparison.Ordinal);
                if(!changed) {
                    foreach(var state in states) {
                        if(!recipe.Files.Contains(state.Row)) continue;
                        var row=state.Row;
                        if(!row.Selected) continue;
                        if(state.Hash!=row.Hash||state.Source!=row.Source||
                           state.ResourceId!=row.ResourceId||state.InstallerHash!=row.InstallerHash) {changed=true;break;}
                    }
                }
                if(!check) recipe.Version=version;
                var verified=RecipeValidator.Validate(root,recipe,true);
                if(check) {
                    var result=new Map{{"updateAvailable",changed},{"id",recipe.Id},{"version",recipe.Version},
                        {"message",changed?"按记忆规则核对：新版更新包内容与当前 connector 不同，可以快捷更新。":
                            "按记忆规则核对：新版更新包与当前 connector 内容一致。"}};
                    if(sourceHash.Length!=0) result["sourceSha256"]=sourceHash;
                    return result;
                }
                if(verified!=null) {
                    foreach(var row in recipe.Files.Where(f=>f.Embedded&&String.IsNullOrEmpty(f.ResourceName))) {
                        var part=verified.Files.FirstOrDefault(f=>f.Id==row.ResourceId);
                        if(part!=null) row.ResourceName=part.Name??"";
                    }
                }
                string parent=Path.GetFullPath(output);
                Directory.CreateDirectory(parent);
                string destination=PackageCompiler.Export(root,recipe,parent,true);
                string package=Path.Combine(destination,recipe.Id);
                if(!Directory.Exists(package)) throw new IOException("未能生成新的 connector 目录");
                var updateResult=new Map{{"id",recipe.Id},{"version",recipe.Version},{"package",package},
                    {"message","已按记忆规则生成新的 connector，请重新应用配置。"}};
                if(sourceHash.Length!=0) updateResult["sourceSha256"]=sourceHash;
                return updateResult;
            } finally {
                if(temp!=null) {
                    try {Directory.Delete(temp,true);} catch {}
                }
            }
        }
    }
}
