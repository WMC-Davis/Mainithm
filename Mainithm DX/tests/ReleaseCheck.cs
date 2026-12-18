using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Collections;

// Validate the exact shipping ZIP and both assemblies, independently of
// Checks.exe. Optionally supply the path to the previous editor.
class ReleaseCheck
{
    const BindingFlags Flags=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    static MethodInfo Get(Assembly app,string type,string name) {
        return app.GetType("Mainithm."+type,true).GetMethod(name,Flags);
    }
    static object Field(object obj,string name) {
        return obj.GetType().GetField(name).GetValue(obj);
    }
    static void Require(bool value,string label) {
        if(!value)throw new Exception(label);
        Console.WriteLine("PASS "+label);
    }
    static byte[] Resource(Assembly app,string key) {
        using(var stream=app.GetManifestResourceStream(key))
        using(var mem=new MemoryStream()){
            stream.CopyTo(mem);
            return mem.ToArray();
        }
    }
    static void Main(string[] args)
    {
        string path=args[0],ver=File.ReadAllText("VERSION").Trim();
        string fixture=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".zip");
        try{
            if(args.Length>1){
                var old=Assembly.Load(File.ReadAllBytes(args[1]));
                var b=Get(old,"Templates","Create").Invoke(null,null);
                foreach(var page in (IEnumerable)Field(b,"Pages"))
                    page.GetType().GetField("Custom").SetValue(page,true);
                Get(old,"SkinIO","Save").Invoke(null,new object[]{fixture,b});
            }
            using(var f=File.OpenRead(path))
            using(var zip=new ZipArchive(f,ZipArchiveMode.Read))
            {
                Require(zip.Entries.Count==3 && zip.GetEntry("README.md")!=null,"ZIP has two EXEs and README");
                foreach(var entry in zip.Entries){
                    using(var stream=entry.Open())
                    using(var mem=new MemoryStream()){
                        stream.CopyTo(mem);
                        byte[] bytes=mem.ToArray();
                        Require(bytes.SequenceEqual(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(path),entry.FullName))),
                            "archive member "+entry.FullName);
                        if(!entry.Name.EndsWith(".exe")) continue;
                        var app=Assembly.Load(bytes);
                        Require(app.GetName().Version.ToString(3)==ver,"version "+ver);
                        Require(app.GetManifestResourceNames().Count(s=>s.EndsWith(".ttf"))==5,"five TTF resources");
                        foreach(var key in app.GetManifestResourceNames().Where(s=>s.EndsWith(".ttf")))
                            Require(Resource(app,key).SequenceEqual(File.ReadAllBytes(Path.Combine("fonts",key.Substring("Mainithm.".Length)))),key+" matches standalone TTF");
                        if(app.GetManifestResourceNames().Contains("Mainithm.Mai.dll")){
                            Require(Resource(app,"Mainithm.Phone.html").SequenceEqual(File.ReadAllBytes("web/index.html")),"embedded phone page");
                            Require(Resource(app,"Mainithm.Admin.html").SequenceEqual(File.ReadAllBytes("web/admin.html")),"embedded manager page");
                            var mai=Assembly.Load(Resource(app,"Mainithm.Mai.dll"));
                            Require(Resource(mai,"Mainithm.TrackPolicy.tsv").SequenceEqual(Resource(app,"audio.tsv")),"maimai preflight == LAN policy");
                            Require(Resource(mai,"Mainithm.MaiMaru.SC.ttf").SequenceEqual(Resource(app,"Mainithm.Mainithm-MaiMaru-SC.ttf")) &&
                                Resource(mai,"Mainithm.MaiRodin.SC.ttf").SequenceEqual(Resource(app,"Mainithm.Mainithm-MaiNewRodin-SC.ttf")),"both TMP fallback fonts");
                            Require(Resource(app,"audio.tsv").SequenceEqual(File.ReadAllBytes("audio.tsv")),"embedded compatibility table");
                            Require(Resource(app,"Mainithm.Round.woff2").SequenceEqual(File.ReadAllBytes("fonts/Mainithm-Round.woff2")),"web UI font");
                            Require(Resource(app,"Mainithm.Round-Bold.woff2").SequenceEqual(File.ReadAllBytes("fonts/Mainithm-Round-Bold.woff2")),"web UI bold font");
                            Require(Resource(app,"Mainithm.OFL-Round.txt").SequenceEqual(File.ReadAllBytes("fonts/OFL-Round.txt")),"UI font license");
                            Require(Resource(app,"Mainithm.Aliases.tsv").SequenceEqual(File.ReadAllBytes("aliases.builtin.tsv")),"embedded aliases");
                Require(Resource(app,"songs.tsv").SequenceEqual(File.ReadAllBytes("songs.tsv")),"embedded song table");
                        }
                        if(args.Length>1){
                            var migrated=Get(app,"SkinIO","Load").Invoke(null,new object[]{fixture});
                            var list=(IList)Field(migrated,"Pages");
                            string oldName=Path.GetFileName(args[1]);
                            int oldCount=oldName.Contains("-0.11.0.") || oldName.Contains("-0.12.0.") || oldName.Contains("-0.12.1.") || oldName.Contains("-0.13.0.") || oldName.Contains("-0.14.0.") || oldName.Contains("-0.14.1.") || oldName.Contains("-0.14.2.") || oldName.Contains("-0.15.0.") || oldName.Contains("-0.16.0.") || oldName.Contains("-0.16.1.") ? 24 : oldName.Contains("-0.10.0.") ? 23 : 21;
                            Require(list.Count==24 && list.Cast<object>().Take(oldCount).All(p=>(bool)Field(p,"Custom")) &&
                                (string)Field(list[23],"Id")=="chu.15" && (bool)Field(list[23],"Custom")== (oldCount==24) &&
                                (int)Field(list[13],"Height")==350 && (int)Field(list[13],"X")==216,
                                "migrated "+Path.GetFileName(args[1]));
                        }
                    }
                }
            }
        }finally{if(File.Exists(fixture)) File.Delete(fixture);}
    }
}
