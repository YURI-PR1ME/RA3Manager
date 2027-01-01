using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Reflection;
using CoronaPack;

class UiTests {
    static T Field<T>(Manager form,string name) {
        return (T)typeof(Manager).GetField(name,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(form);
    }
    static object Call(object target,string name,params object[] args) {
        return target.GetType().GetMethod(name,BindingFlags.NonPublic|BindingFlags.Instance).Invoke(target,args);
    }
    [STAThread] static int Main() {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        try {
            using(var form=new Manager()) {
                form.StartPosition=FormStartPosition.Manual;
                form.Location=new Point(-20000,-20000);
                form.ShowInTaskbar=false;
                form.Opacity=0;
                form.Show();
                Application.DoEvents();
                form.PerformLayout();
                var book=Field<Profiles>(form,"book");
                var tabs=Field<ChoiceBox>(form,"profiles");
                var list=Field<Panel>(form,"list");
                var details=Field<Panel>(form,"details");
                if(list.Controls.OfType<Panel>().Count()!=4 || tabs.Items.Count!=3) throw new Exception("Wrong plugin or profile count");
                tabs.SelectedIndex=2;
                if(book.Selected!="Custom")throw new Exception("Profile did not switch");
                var toggle=list.Controls.OfType<Panel>().First().Controls.OfType<Toggle>().Single();
                toggle.Checked=false;
                if(book.Current.Strings("enabled").Contains("adjutant"))throw new Exception("Toggle not applied");
                tabs.SelectedIndex=0;
                var variant=details.Controls.OfType<ChoiceBox>().Single();
                if((string)variant.SelectedItem!="Single")throw new Exception("Profile leaked changes");
                if(!details.Controls.OfType<Button>().Any(b=>b.Text=="监视器" && !b.Enabled))throw new Exception("Monitor was not gated");
                Application.DoEvents();
                using(var snapshot=new Bitmap(form.Width,form.Height)) {
                    form.DrawToBitmap(snapshot,new Rectangle(0,0,form.Width,form.Height));
                    snapshot.Save(Path.Combine(Engine.Home,"preview.png"));
                }
                if(form.FormBorderStyle!=FormBorderStyle.Sizable || !form.MaximizeBox) throw new Exception("Window is not resizable");
                form.ClientSize=new Size(form.ClientSize.Width+240,form.ClientSize.Height+120);
                Application.DoEvents();
                Call(form,"Render");
                if(Field<Panel>(form,"list").Width<=400 || Field<Panel>(form,"details").Right>form.ClientSize.Width)
                    throw new Exception("Layout did not follow the window size");
                var settings=Field<UiSettings>(form,"ui");
                settings.Theme="transparent"; settings.Opacity=88; settings.Accent="blue"; settings.Font=115; settings.Density=90;
                Call(form,"ApplyUi",true);
                Application.DoEvents();
                if(Math.Abs(form.Opacity-0.88)>0.01) throw new Exception("Transparent theme was not applied");
                if(Palette.Current.Accent!=Color.FromArgb(116,170,232)) throw new Exception("Accent color was not applied");
                if(Field<Panel>(form,"list").Controls.OfType<Panel>().Count()!=4) throw new Exception("Theme switch rebuilt the wrong rows");
                if(Field<Panel>(form,"details").Right>form.ClientSize.Width) throw new Exception("Layout broke after theme switch");
                var updateControls=Field<Panel>(form,"details");
                if(!updateControls.Controls.OfType<TextBox>().Any(t=>t.AccessibleName=="更新地址"))
                    throw new Exception("Update URL field missing");
                if(!updateControls.Controls.OfType<Button>().Any(b=>b.Text=="检查更新"))
                    throw new Exception("Check update button missing");
                if(updateControls.Controls.OfType<Button>().Any(b=>b.Text=="快捷更新" && b.Enabled))
                    throw new Exception("Quick update enabled without update memory");
                string memory=Path.Combine(Engine.Plugins,"adjutant","ra3-update");
                string marker=Path.Combine(Engine.Plugins,"adjutant","ra3-update.json");
                try {
                    Directory.CreateDirectory(memory);
                    File.WriteAllText(Path.Combine(memory,"update.cmd"),"@echo off\r\n");
                    File.WriteAllText(Path.Combine(memory,"update-plan.json"),"{}\r\n");
                    File.WriteAllText(Path.Combine(memory,"UpdateAdapter.exe"),"placeholder");
                    Call(form,"Reload");
                    Application.DoEvents();
                    var withMemory=Field<Panel>(form,"details");
                    if(!withMemory.Controls.OfType<Button>().Any(b=>b.Text=="快捷更新" && b.Enabled))
                        throw new Exception("Quick update not enabled with memory files");
                    var urlBox=withMemory.Controls.OfType<TextBox>().First(t=>t.AccessibleName=="更新地址");
                    urlBox.Text="https://example.invalid/plugin-update";
                    withMemory.Controls.OfType<Button>().First(b=>b.Text=="保存地址").PerformClick();
                    Application.DoEvents();
                    if(!File.Exists(marker) || Json.Read(marker).Text("url")!="https://example.invalid/plugin-update")
                        throw new Exception("Update URL was not saved in the plugin folder");
                } finally {
                    if(Directory.Exists(memory)) Directory.Delete(memory,true);
                    if(File.Exists(marker)) File.Delete(marker);
                }
            }
            Console.WriteLine("PASS UI: profile switch, dynamic rows, toggle, setting isolation, action gating, resize, transparent theme, accent, update memory and URL");
            return 0;
        } catch(Exception e) {Console.Error.WriteLine(e);return 1;}
    }
}
