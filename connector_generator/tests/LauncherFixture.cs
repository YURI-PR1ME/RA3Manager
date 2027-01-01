using System;
using System.IO;
using System.Threading;

// Same fixture acts as the mock game or a stand-alone desktop program.
class LauncherFixture {
    static void Main(string[] args) {
        string dir=AppDomain.CurrentDomain.BaseDirectory;
        if(args.Length==0) {
            File.AppendAllText(Path.Combine(dir,"count"),"1");
            string pid=File.ReadAllText(Path.Combine(dir,"pid"));
            string log=Path.Combine(dir,"current.log");
            File.WriteAllText(log,"state: game=0 ready=yes\nstate: game="+pid+" ready=no\n");
            Thread.Sleep(650);
            File.AppendAllText(log,"state: game="+pid+" ready=yes\n");
        }
        for(int i=0;i<300&&!File.Exists(Path.Combine(dir,"finish"));i++)Thread.Sleep(100);
    }
}
