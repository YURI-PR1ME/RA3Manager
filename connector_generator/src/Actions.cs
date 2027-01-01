using System;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace ConnectorGenerator {
    internal sealed partial class MainForm {
        Form Dialog(string title,int width,int height) {
            return new Form {Text=title,BackColor=Card,ForeColor=White,StartPosition=FormStartPosition.CenterParent,
                FormBorderStyle=FormBorderStyle.FixedDialog,ShowInTaskbar=false,MinimizeBox=false,MaximizeBox=false,
                AutoScaleMode=AutoScaleMode.None,ClientSize=new Size(S(width),S(height))};
        }
        ComboBox Choices(Control parent,string[] options,int x,int y,int width) {
            var box=Put(parent,new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,BackColor=Bg,ForeColor=White,
                FlatStyle=FlatStyle.Flat},x,y,width,34);
            box.Items.AddRange(options);box.SelectedIndex=0;
            return box;
        }
        ListView Grid(Control parent,int x,int y,int w,int h,string[] headers,int[] widths) {
            var list=Put(parent,new ListView{BackColor=Bg,ForeColor=White,View=View.Details,FullRowSelect=true,
                HeaderStyle=ColumnHeaderStyle.Nonclickable,ShowItemToolTips=true,HideSelection=false,MultiSelect=false,
                BorderStyle=BorderStyle.None},x,y,w,h,13);
            for(int i=0;i<headers.Length;i++)list.Columns.Add(headers[i],S(widths[i]));
            return list;
        }
        void ShowProcesses() {
            var tree=recorder==null?lastTree:recorder.Tree;
            if(tree==null)return;
            using(var w=Dialog("进程视图 · 当前 Windows 会话",964,597))
            using(var tick=new Timer{Interval=850}) {
                var filter=Choices(w,new[]{"本轮新增","已关联","当前运行","全部记录"},24,27,148);
                filter.SelectedIndex=3;
                var text=Input(w,184,22,218,"按程序名或 PID 搜索");
                L(w,"按程序名或 PID 搜索",412,22,159,36,Gray,13);
                var stats=L(w,"",574,11,368,56,Gold,13);
                var list=Grid(w,24,74,916,393,new[]{"首次发现","程序","PID","父 PID","状态","关联","来源"},
                    new[]{102,268,74,74,115,120,137});
                L(w,"会话列表只保存在本机内存。报告仅收录观察目录内的进程、手动关联项及其新子进程。父 PID 只能说明进程关系。",24,469,912,47,Gray,13);
                var hint=L(w,recorder==null?"本轮录制已结束，关联项已写入报告。":"脚本可能由 cmd 或 PowerShell 执行。选择对应的进程，点“关联 / 取消”。",24,520,548,54,White,13);
                Action refresh=delegate {
                    if(w.IsDisposed)return;
                    var selected=list.SelectedItems.Count>0?(ProcessInfo)list.SelectedItems[0].Tag:null;
                    int top=list.TopItem==null?0:list.TopItem.Index;
                    var all=tree.Rows(false);
                    var rows=all.Where(x=>filter.SelectedIndex==0?!x.Baseline:filter.SelectedIndex==1?x.Relation!="仅本机":
                            filter.SelectedIndex==2?!x.EndMs.HasValue:true)
                        .Where(x=>text.Text.Length==0||x.Name.IndexOf(text.Text,StringComparison.OrdinalIgnoreCase)>=0||
                            x.Pid.ToString().Contains(text.Text)||x.ParentPid.ToString().Contains(text.Text)).Reverse().ToList();
                    stats.Text=tree.Mode+"  ·  "+rows.Count+" / "+all.Count;
                    list.BeginUpdate();
                    try {
                        list.Items.Clear();
                        foreach(var p in rows) {
                            var row=new ListViewItem(new[]{p.Baseline?"已在运行":Report.Time(p.StartMs),p.Name,p.Pid.ToString(),
                                p.ParentPid.ToString(),p.EndMs.HasValue?Report.Time(p.EndMs.Value)+" 退出":"可见",p.Relation,p.Source});
                            row.Tag=p;row.ToolTipText=p.Name;
                            if(p.Relation!="仅本机")row.ForeColor=Mint;
                            list.Items.Add(row);
                            if(selected!=null&&selected.Sequence==p.Sequence)row.Selected=true;
                        }
                    } finally {list.EndUpdate();}
                    if(top>0&&top<list.Items.Count)list.TopItem=list.Items[top];
                };
                var select=B(w,"关联 / 取消",593,526,178,44,delegate {
                    if(list.SelectedItems.Count==0){hint.Text="请先选择一行。";return;}
                    var p=(ProcessInfo)list.SelectedItems[0].Tag;
                    if(p.Scoped){hint.Text="此项已由程序路径确认。";return;}
                    tree.Select(p.Sequence,!p.Selected);
                    hint.Text=(p.Selected?"已取消手动关联 · ":"已关联 · ")+p.Name;
                    refresh();
                });
                select.Enabled=recorder!=null;
                B(w,"返回",787,526,153,44,w.Close);
                filter.SelectedIndexChanged+=delegate{refresh();};text.TextChanged+=delegate{refresh();};
                tick.Tick+=delegate{if(Control.MouseButtons==MouseButtons.None)refresh();};
                w.Shown+=delegate{refresh();tick.Start();};
                w.ShowDialog(this);
            }
        }
    }
}
