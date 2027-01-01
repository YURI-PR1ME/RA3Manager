using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ConnectorGenerator {
    internal sealed partial class MainForm {
        static readonly string[] Areas={"pending","game","external","package"};
        static readonly string[] AreaLabels={"待选","游戏","附加","包内"};
        static readonly string[] Operations={"file","config-merge","connector","resource","launcher"};
        static readonly string[] OpLabels={"整文件复制","合并 add-big","自带 CMD","运行资源","独立 EXE"};
        static readonly string[] Phases={"none","early","late"};

        Mapping EditMapping(Form owner,string root,Mapping row,string entry,bool locked) {
            using(var w=Dialog(row==null?"添加规则":"编辑规则",666,389)) {
                L(w,"原包中的文件",22,15,590,30,Gold,15,true);
                var source=Input(w,22,52,510,"来源");
                bool embedded=row!=null&&row.Embedded;
                source.Text=row==null?entry:row.DisplaySource;
                var browse=B(w,"选文件",544,52,100,36,delegate {
                    using(var d=new OpenFileDialog{InitialDirectory=root,Title="选择原包目录内的文件"}) {
                        if(d.ShowDialog(w)!=DialogResult.OK)return;
                        Portable.Require(d.FileName.StartsWith(root+"\\",StringComparison.OrdinalIgnoreCase),"只能选择原包目录内的文件");
                        source.Text=d.FileName.Substring(root.Length+1).Replace('\\','/');
                    }
                });
                L(w,"操作",22,103,292,24,Gray);
                L(w,"目标位置",340,103,298,24,Gray);
                var op=Choices(w,OpLabels,22,133,300);
                var area=Choices(w,AreaLabels.Take(3).ToArray(),340,133,304);
                L(w,"相对目标路径",22,171,600,25,Gray);
                var target=Input(w,22,202,622,"目标");
                var hint=L(w,"",22,247,622,66,Gray,13);
                op.SelectedIndex=row==null?0:Array.IndexOf(Operations,row.Kind);
                area.SelectedIndex=row==null||row.InPackage?1:Array.IndexOf(Areas,row.Area);
                target.Text=row==null?"":row.Target;
                source.Enabled=browse.Enabled=op.Enabled=!locked&&!embedded;
                var logLabel=L(w,"可选日志（相对程序目录）",22,304,370,27,Gold,13);
                var prefixLabel=L(w,"状态行前缀",403,304,235,27,Gold,13);
                var log=Input(w,22,334,365,"日志文件");
                var prefix=Input(w,403,334,241,"状态行前缀");
                var matchLabel=L(w,"同一行必须包含的条件，例如 pid={gamePid} ready=1",22,381,620,27,Gold,13);
                var match=Input(w,22,411,622,"日志条件");
                if(row!=null){log.Text=row.Log.file;prefix.Text=row.Log.prefix;match.Text=row.Log.match;}
                Button cancel=null,apply=null;
                Action update=delegate {
                    int ix=op.SelectedIndex;
                    bool launcher=ix==4;
                    foreach(var c in new Control[]{logLabel,prefixLabel,matchLabel,log.Parent,prefix.Parent,match.Parent})c.Visible=launcher;
                    w.ClientSize=new Size(S(666),S(launcher?520:389));
                    apply.Top=cancel.Top=S(launcher?456:325);
                    if(w.Visible)w.Top=Math.Min(w.Top,Screen.FromControl(w).WorkingArea.Bottom-w.Height);
                    area.Enabled=ix<2;
                    target.Enabled=ix<2&&!locked;
                    hint.ForeColor=Gray;
                    hint.Text=embedded?"这是从安装器读取的内置资源。请核对目标位置和相对路径。原始安装器不会进入 ZIP。":
                        locked?"原包清单已声明此项，只能调整目标位置。":
                        ix==0?"目标相对游戏目录或附加目录，例如 Data/Rules.ini。整文件复制会替换已有内容。":
                        ix==1?"原文件应只包含一行 add-big 文件名.big。目标必须为 CustomConfig.txt。":
                        ix==2?"仅支持原包根目录内已实现 Manager 协议的 .cmd。请在主窗口选择 B1 或 B2，并逐项添加依赖。":
                        ix==4?"B2 每局打开该程序，不传参数。日志三项均留空时只核对程序已运行；填写后按最新完整状态行核对本局。":
                        "运行资源会保留原包目录结构，不参与静态部署。只添加需要的文件，勿包含存档或私人配置。";
                    if(ix>=2)target.Text=source.Text;
                    else if(!locked&&ix==1)target.Text="CustomConfig.txt";
                };
                op.SelectedIndexChanged+=delegate {update();};
                source.TextChanged+=delegate {if(op.SelectedIndex>=2)target.Text=source.Text;};
                Mapping result=null;
                cancel=B(w,"取消",394,325,110,42,w.Close);
                apply=B(w,"应用规则",514,325,130,42,delegate {
                    try {
                        var next=embedded?row.Retarget(target.Text.Trim(),Areas[area.SelectedIndex]):
                            Mapping.Manual(root,source.Text.Trim(),target.Text.Trim(),Operations[op.SelectedIndex],Areas[area.SelectedIndex]);
                        if(next.Kind=="launcher") {
                            next.Log=new LogRule{file=log.Text.Trim().Replace('\\','/'),prefix=prefix.Text.Trim(),match=match.Text.Trim()};
                            next.Log.Validate();
                            next.Proof=next.Log.Enabled()?"按日志检查本局":"仅检查进程";
                        }
                        if(locked) {
                            Portable.Require(next.Hash==row.Hash,"资源已变化，请重新载入原包");
                            next.Proof=row.Proof;next.Risk=row.Risk;
                        }
                        result=next;
                        w.DialogResult=DialogResult.OK;
                    } catch(Exception ex){hint.ForeColor=Coral;hint.Text=ex.GetBaseException().Message;}
                });
                update();
                w.ShowDialog(owner);
                return result;
            }
        }

        void ShowGenerator() {
            if(String.IsNullOrWhiteSpace(plugin.Text)){Entry();if(String.IsNullOrWhiteSpace(plugin.Text))return;}
            string input=plugin.Text;
            using(var w=Dialog("生成 Connector  ·  规则项目",1024,676)) {
                var summary=L(w,"正在读取原包…",22,10,430,44,Gold,17,true);
                var sub=L(w,"",22,56,972,28,Gray,13);
                var files=Grid(w,22,92,980,198,new[]{"来源文件","操作","位置","目标路径","依据"},new[]{278,122,75,281,201});
                files.CheckBoxes=true;
                var notes=Put(w,new TextBox{ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,
                    BackColor=Bg,ForeColor=Gold,BorderStyle=BorderStyle.None},22,351,980,42,13);
                L(w,"插件 ID",22,397,252,25,Gray);
                L(w,"显示名称",287,397,305,25,Gray);
                L(w,"包版本",606,397,152,25,Gray);
                L(w,"每局运行阶段",774,397,228,25,Gray);
                var id=Input(w,22,425,252,"插件 ID");
                var name=Input(w,287,425,305,"显示名称");
                var version=Input(w,606,425,152,"包版本");
                var runtime=Choices(w,new[]{"无","B1 · 游戏创建前","B2 · 游戏创建后"},774,428,228);
                L(w,"待选项统一使用",22,467,147,25,Gray);
                L(w,"附加位置 ID",181,467,185,25,Gray);
                L(w,"附加位置名称",379,467,206,25,Gray);
                L(w,"目录标记（选填，用分号分隔）",599,467,402,25,Gray);
                var area=Choices(w,new[]{"待选","游戏","附加"},22,498,147);
                var ext=Input(w,181,495,185,"位置 ID");
                var label=Input(w,379,495,206,"位置名称");
                var markers=Input(w,599,495,403,"标记文件");
                var accept=Put(w,new CheckBox{Text="我已核对勾选的文件、版本和目录，了解整文件覆盖风险，并信任所选程序和脚本。",ForeColor=White},22,539,972,34);
                var info=L(w,"",22,576,581,80,Gray,13);
                ConnectorRecipe recipe=null;
                string root=null,result=null;
                Evidence currentEvidence=null;
                bool manualInstaller=false;
                bool busy=false,dirty=false,refreshing=false;
                Button export=null,load=null,report=null,reset=null,close=null;
                Func<bool> discard=()=>!dirty||MessageBox.Show(w,"有未保存的规则修改。放弃这些修改？","规则项目",
                    MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
                Action<bool> working=on=>{
                    busy=on;
                    foreach(Control c in w.Controls)if(!(c is Label))c.Enabled=!on&&recipe!=null;
                    close.Enabled=load.Enabled=report.Enabled=reset.Enabled=!on;
                    notes.Enabled=!on;
                };
                Action changed=delegate {
                    if(refreshing||busy||recipe==null)return;
                    dirty=true;accept.Checked=false;
                    result=null;export.Text="生成适配包";
                    info.Text="规则已修改，请保存项目或校验后生成。";
                };
                Action collect=delegate {
                    recipe.Id=id.Text.Trim();recipe.Name=name.Text.Trim();recipe.Version=version.Text.Trim();
                    recipe.Runtime=Phases[runtime.SelectedIndex];recipe.DefaultArea=Areas[area.SelectedIndex];
                    recipe.ExternalId=ext.Text.Trim();recipe.ExternalLabel=label.Text.Trim();recipe.Markers=markers.Text.Trim();
                };
                Action draw=delegate {
                    refreshing=true;files.BeginUpdate();
                    try {
                        files.Items.Clear();
                        foreach(var row in recipe.Files) {
                            var item=new ListViewItem(new[]{row.DisplaySource,row.Embedded?"安装资源":OpLabels[Array.IndexOf(Operations,row.Kind)],
                                AreaLabels[Array.IndexOf(Areas,row.Area)],row.Target,row.Proof}){
                                Tag=row,Checked=row.Selected,ToolTipText=row.DisplaySource+" → "+row.Target+"\r\n"+row.Hash};
                            if(row.Risk||row.Kind=="connector"||row.Kind=="launcher")item.ForeColor=Coral;
                            files.Items.Add(item);
                        }
                        summary.Text=(recipe.Files.Any(f=>f.Embedded)?"A 类 · 安装资源":recipe.Declared?"原包清单":"适配规则")+"    /    "+recipe.Files.Count+" 项";
                    } finally {files.EndUpdate();refreshing=false;}
                };
                files.ItemCheck+=(sender,e)=>{
                    if(refreshing)return;
                    var row=(Mapping)files.Items[e.Index].Tag;
                    if(recipe.Declared&&!row.InPackage){e.NewValue=CheckState.Checked;return;}
                    row.Selected=e.NewValue==CheckState.Checked;changed();
                };
                foreach(var t in new[]{id,name,version,ext,label,markers})t.TextChanged+=delegate{changed();};
                runtime.SelectedIndexChanged+=delegate{changed();};
                area.SelectedIndexChanged+=delegate{changed();};
                Action<string,string,Evidence,bool> rebuild=async (project,recording,lastData,asInstaller)=>{
                    if(busy||!discard())return;
                    working(true);info.Text="正在核对原包…";
                    try {
                        var evidence=recording==null?lastData:await Task.Run(()=>Builder.ReadReport(recording));
                        Builder importer=await Task.Run(()=>new Builder(input,evidence,asInstaller));
                        var next=project==null?importer.Recipe:await Task.Run(()=>ConnectorRecipe.Load(importer.Root,project));
                        currentEvidence=evidence;
                        manualInstaller=asInstaller||next.Files.Any(f=>f.Embedded);
                        recipe=next;root=importer.Root;dirty=false;result=null;export.Text="生成适配包";
                        sub.Text=project!=null?"项目 · "+project:recording!=null?"报告 · "+recording:
                            lastData!=null?"使用刚完成的录制，风险项默认不选。":"原包 · "+root;
                        id.Text=recipe.Id;name.Text=recipe.Name;version.Text=recipe.Version;
                        runtime.SelectedIndex=Array.IndexOf(Phases,recipe.Runtime);
                        area.SelectedIndex=Array.IndexOf(Areas,recipe.DefaultArea);
                        ext.Text=recipe.ExternalId;label.Text=recipe.ExternalLabel;markers.Text=recipe.Markers;
                        accept.Checked=false;
                        notes.Text=project==null?String.Join(Environment.NewLine,importer.Notes):
                            "已对照原包核实规则摘要。独立 EXE 可双击查看就绪条件。加载项目不运行任何程序。";
                        draw();
                        info.Text="可先保存草稿。生成时只打包选中项，不安装或运行插件。";
                    } catch(Exception e) {
                        if(recipe==null)summary.Text="无法读取项目";
                        info.Text=e.GetBaseException().Message;
                    } finally {working(false);}
                };
                reset=B(w,"仅用原包",458,14,122,38,()=>rebuild(null,null,null,false));
                report=B(w,"载入报告",590,14,128,38,delegate {
                    using(var d=new OpenFileDialog{Title="载入观察报告",Filter="观察证据|evidence.json|JSON|*.json"})
                        if(d.ShowDialog(w)==DialogResult.OK)rebuild(null,d.FileName,null,manualInstaller);
                });
                load=B(w,"载入规则",728,14,132,38,delegate {
                    using(var d=new OpenFileDialog{Title="载入规则项目",Filter="规则项目|*.recipe.json;recipe.json|JSON|*.json"})
                        if(d.ShowDialog(w)==DialogResult.OK)rebuild(d.FileName,null,null,false);
                });
                B(w,"保存规则",870,14,132,38,async ()=>{
                    using(var d=new SaveFileDialog{Title="保存规则项目",Filter="规则项目|*.recipe.json",FileName=(Builder.ValidId(id.Text.Trim())?id.Text.Trim():"project")+".recipe.json",
                        DefaultExt="recipe.json",OverwritePrompt=true}) {
                        if(d.ShowDialog(w)!=DialogResult.OK)return;
                        string file=d.FileName;
                        collect();working(true);
                        try {
                            await Task.Run(()=>recipe.Save(root,file));
                            dirty=false;info.Text="已保存规则 · "+file;
                        } catch(Exception e){info.Text=e.GetBaseException().Message;}
                        finally {working(false);}
                    }
                });
                Action<bool> changeRow=isNew=>{
                    if(!isNew&&files.SelectedItems.Count==0){info.Text="请先选中一行。";return;}
                    if(isNew&&recipe.Files.Count>=512){info.Text="最多添加 512 项规则。";return;}
                    Mapping old=isNew?null:(Mapping)files.SelectedItems[0].Tag;
                    var next=EditMapping(w,root,old,recipe.Files.Count==0?recipe.Entry:"",recipe.Declared&&old!=null&&!old.InPackage);
                    if(next==null)return;
                    if(recipe.Declared&&!next.InPackage&&(old==null||old.InPackage)){
                        info.Text="原包清单的部署项固定，只能增加运行入口和资源。";return;
                    }
                    if(old!=null)next.Selected=old.Selected;
                    if(next.Kind=="launcher")runtime.SelectedIndex=2;
                    if(isNew)recipe.Files.Add(next);
                    else recipe.Files[recipe.Files.IndexOf(old)]=next;
                    changed();draw();
                    int index=recipe.Files.IndexOf(next);
                    files.Items[index].Selected=true;files.EnsureVisible(index);
                };
                files.DoubleClick+=delegate{changeRow(false);};
                B(w,"添加规则",22,300,125,39,()=>changeRow(true));
                B(w,"编辑",157,300,90,39,()=>changeRow(false));
                B(w,"移除",257,300,90,39,delegate {
                    if(files.SelectedItems.Count==0){info.Text="请先选中一行。";return;}
                    var row=(Mapping)files.SelectedItems[0].Tag;
                    if(recipe.Declared&&!row.InPackage){info.Text="原包清单的部署项不能移除。";return;}
                    recipe.Files.Remove(row);changed();draw();
                });
                B(w,"按安装器分析",357,300,140,39,()=>rebuild(null,null,currentEvidence,true));
                L(w,"双击编辑目标。核对后勾选需要打包的文件。",510,299,350,40,Gray,13);
                B(w,"校验规则",870,300,132,39,async ()=>{
                    collect();working(true);info.Text="正在校验…";
                    try {
                        await Task.Run(()=>RecipeValidator.Validate(root,recipe,true));
                        info.Text="规则校验通过，已选 "+recipe.Files.Count(f=>f.Selected)+" 项。导出时还会检查生成的清单。";
                    } catch(Exception e){info.Text=e.GetBaseException().Message;}
                    finally {working(false);}
                });
                close=B(w,"关闭",624,593,133,46,w.Close);
                export=B(w,"生成适配包",773,593,229,46,async ()=>{
                    if(result!=null){try{Open(result);}catch(Exception e){info.Text=e.Message;}return;}
                    if(!accept.Checked){info.Text="请先核对文件、目录与脚本，勾选确认。";return;}
                    collect();working(true);info.Text="正在核对摘要、清单和资源…";
                    try {
                        string outputDir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Connectors");
                        result=await Task.Run(()=>PackageCompiler.Export(root,recipe,outputDir,true));
                        dirty=false;export.Text="打开输出目录";info.Text="已生成 · "+result;
                        message.Text="适配包和规则已保存至 Connectors，请在独立副本中验证。";
                    } catch(Exception e){info.Text=e.GetBaseException().Message;}
                    finally {working(false);}
                });
                export.ForeColor=Gold;export.FlatAppearance.BorderColor=Gold;
                w.FormClosing+=(s,e)=>{e.Cancel=busy||!discard();};
                w.Shown+=delegate {rebuild(null,null,Scope.Eq.Equals(plugin.Text,lastPlugin)?lastEvidence:null,false);};
                w.ShowDialog(this);
            }
        }
    }
}
