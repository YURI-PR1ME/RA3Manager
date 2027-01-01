using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;

namespace ConnectorGenerator {
    // Reads PE data directories from bytes. Never loads an executable as a module,
    // invokes the installer, follows URLs, or interprets installation scripts.
    internal sealed class InstallerResources {
        internal sealed class Part {
            public int Id;
            public byte[] Bytes;
            public string Hash,Name;
        }
        public readonly string Hash;
        public readonly List<Part> Files=new List<Part>();
        public static bool LooksLikeInstaller(string path) {
            if(!String.Equals(Path.GetExtension(path),".exe",StringComparison.OrdinalIgnoreCase))return false;
            return Regex.IsMatch(Path.GetFileNameWithoutExtension(path),
                @"(?:installer|setup|(?:^|[ _.-])install(?:$|[ _.-])|安装|安裝)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        }
        static string Digest(byte[] data) {
            using(var stream=new MemoryStream(data,false))return Portable.Digest(stream);
        }
        public InstallerResources(string root,string source) {
            string file=Portable.Under(root,source);
            Portable.Require(Scope.Eq.Equals(Path.GetExtension(file),".exe"),"请先选安装器 EXE");
            byte[] data;
            using(var stream=File.OpenRead(file)) {
                Portable.Require(stream.Length<67108864,"安装器过大，当前只解析小于 64 MiB 的 PE 文件");
                data=new BinaryReader(stream).ReadBytes((int)stream.Length);
            }
            Hash=Digest(data);
            var image=new Image(data);
            foreach(var part in image.ReadResources()) {
                part.Hash=Digest(part.Bytes);
                part.Name=Identify(part.Bytes);
                Files.Add(part);
            }
        }
        public Part Resolve(Mapping row) {
            Portable.Require(row.InstallerHash==Hash,"安装器摘要已变化，请重新分析");
            var part=Files.SingleOrDefault(f=>f.Id==row.ResourceId);
            Portable.Require(part!=null&&part.Hash==row.Hash,"安装资源编号或摘要不匹配");
            return part;
        }
        static string Identify(byte[] bytes) {
            if(bytes.Length>=2&&bytes[0]=='M'&&bytes[1]=='Z') {
                try {return new Image(bytes).DllName();}
                catch(InvalidDataException){return null;}
            }
            if(bytes.Length>1048576||bytes.Contains((byte)0))return null;
            string text;
            try {text=Portable.Utf8.GetString(bytes).TrimStart('\uFEFF');}
            catch(DecoderFallbackException){return null;}
            var section=Regex.Match(text,@"(?m)^[ \t]*\[([A-Za-z0-9_-][A-Za-z0-9._-]{0,79})\][ \t]*\r?$");
            if(!section.Success||!Regex.IsMatch(text,@"(?m)^[ \t]*[A-Za-z0-9_.-]+[ \t]*="))return null;
            return section.Groups[1].Value+".ini";
        }

        // Only numeric, single-language RT_RCDATA entries are supported.
        // Bounds are checked against the actual file, not the PE's image size.
        sealed class Image {
            readonly byte[] data;
            readonly int pe,sections,count,directories,directoryCount;
            int resources,resourceSize;
            public Image(byte[] data) {
                this.data=data;
                Check(U16(0)==0x5a4d);
                pe=Number(60);
                Check(U32(pe)==0x4550);
                count=U16(pe+6);
                int opt=pe+24,length=U16(pe+20);
                int magic=U16(opt);
                Check((magic==0x10b||magic==0x20b)&&count>0&&count<=96);
                directories=opt+(magic==0x10b?96:112);
                sections=opt+length;
                Check(sections>=directories);
                directoryCount=Math.Min(Number(directories-4),(sections-directories)/8);
                Bounds(sections,count*40);
            }
            static void Check(bool ok) {
                Portable.Require(ok,"PE 资源表缺失、损坏或非支持格式");
            }
            void Bounds(int pos,int size) {Check(pos>=0&&size>=0&&pos<=data.Length-size);}
            int U16(int pos){Bounds(pos,2);return BitConverter.ToUInt16(data,pos);}
            uint U32(int pos){Bounds(pos,4);return BitConverter.ToUInt32(data,pos);}
            int Number(int pos){uint n=U32(pos);Check(n<=Int32.MaxValue);return (int)n;}
            int Offset(int rva,int size) {
                for(int i=0;i<count;i++) {
                    int s=sections+i*40;
                    long diff=(long)rva-Number(s+12);
                    if(diff<0||diff+size>Number(s+16))continue;
                    long pos=Number(s+20)+diff;
                    Check(pos+size<=data.Length);
                    return (int)pos;
                }
                throw new InvalidDataException("PE 数据位置无效");
            }
            public string DllName() {
                if((U16(pe+22)&0x2000)==0||directoryCount<1||Number(directories)==0)return null;
                int table=Offset(Number(directories),40);
                int start=Offset(Number(table+12),1);
                int end=Array.IndexOf(data,(byte)0,start,Math.Min(128,data.Length-start));
                if(end<=start)return null;
                string name=Encoding.ASCII.GetString(data,start,end-start);
                return Regex.IsMatch(name,@"\A[A-Za-z0-9_-][A-Za-z0-9_. -]*\.dll\z",RegexOptions.IgnoreCase)?name:null;
            }
            int Position(int rel,int size) {
                Check(rel>=0&&rel<=resourceSize-size);
                return resources+rel;
            }
            Dictionary<int,int> Entries(int rel,bool childDirectory) {
                int dir=Position(rel,16);
                int named=U16(dir+12),ids=U16(dir+14);
                Check(named+ids<=4096);
                int start=Position(rel+16,(named+ids)*8);
                var result=new Dictionary<int,int>();
                for(int i=named;i<named+ids;i++) {
                    int pos=start+i*8;
                    int id=Number(pos);
                    uint pointer=U32(pos+4);
                    Check((pointer>=0x80000000)==childDirectory&&!result.ContainsKey(id));
                    result[id]=(int)(pointer&0x7fffffff);
                }
                return result;
            }
            public IEnumerable<Part> ReadResources() {
                if(directoryCount<3||Number(directories+16)==0)yield break;
                resourceSize=Number(directories+20);
                resources=Offset(Number(directories+16),resourceSize);
                int dir;
                if(!Entries(0,true).TryGetValue(10,out dir))yield break;
                var entries=Entries(dir,true);
                Check(entries.Count<=512);
                long total=0;
                foreach(var entry in entries.OrderBy(p=>p.Key)) {
                    var languages=Entries(entry.Value,false);
                    if(languages.Count!=1||entry.Key<=0||entry.Key>65535)continue;
                    int descriptor=Position(languages.Single().Value,16);
                    int length=Number(descriptor+4);
                    if(length==0)continue;
                    total+=length;
                    Check(total<67108864);
                    int start=Offset(Number(descriptor),length);
                    var bytes=new byte[length];
                    Buffer.BlockCopy(data,start,bytes,0,length);
                    yield return new Part{Id=entry.Key,Bytes=bytes};
                }
            }
        }
    }
}
