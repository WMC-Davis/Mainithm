using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;

namespace Mainithm
{
    internal static class SkinBookChecks
    {
        static void Check(bool valid,string label)
        {
            if(!valid) throw new Exception(label);
            Console.WriteLine("PASS "+label);
        }

        static void Reject(Action read,string label)
        {
            try{ read(); }
            catch(InvalidDataException){Check(true,label);return;}
            catch(XmlException){Check(true,label);return;}
            throw new Exception("Accepted "+label);
        }

        static void Write(ZipArchive zip,string name,string text)
        {
            using(var w=new StreamWriter(zip.CreateEntry(name).Open(),new UTF8Encoding(false)))
                w.Write(text);
        }

        static void Fixture(string path,string xml,string extra=null)
        {
            using(var output=File.Create(path))
            using(var zip=new ZipArchive(output,ZipArchiveMode.Create))
            {
                Write(zip,"skin.xml",xml);
                if(extra!=null) Write(zip,extra,"x");
            }
        }

        static string Contents(string path)
        {
            using(var f=File.OpenRead(path))
            using(var zip=new ZipArchive(f,ZipArchiveMode.Read))
            using(var r=new StreamReader(zip.GetEntry("skin.xml").Open()))return r.ReadToEnd();
        }

        static void Test(string path,string png)
        {
            SkinBook book=Templates.Create();
            SkinIO.Save(path,book);
            Check(!SkinIO.Load(path).Pages.Any(p=>p.Custom),"defaults use current app templates");
            foreach(var page in book.Pages)page.Custom=true;
            SkinIO.Save(path,book);
            string complete=Contents(path);
            var restored=SkinIO.Load(path);
            Check(restored.Pages.Count==book.Pages.Count && restored.Pages.All(p=>p.Custom),
                "all editable template ids load");
            SkinIO.Save(path,restored);
            Check(complete==Contents(path),"full template field and layer order round trip");

            using(var bitmap=new Bitmap(20,30))
            {
                bitmap.SetPixel(1,3,Color.LightSeaGreen);
                bitmap.Save(png,ImageFormat.Png);
            }
            string key=SkinIO.AddImage(book,png);
            Check(SkinIO.AddImage(book,png)==key && book.Images.Count==1,"PNG import deduplication");
            var page1=book.Find("mai.1");
            string message="状态<{song}> \"1\"\r\n次行\t&";
            page1.Layers.Add(new SkinLayer{Id="my-label",Text=message,Kind="text",Visible=false,Locked=true});
            page1.Layers.Add(new SkinLayer{Id="my-photo",Kind="image",Image=key,Color="#448822",X=-17,Y=-46});
            page1.Scale=82;
            book.Images.Add("unused.png",new byte[1]);
            var snap=book.Copy();
            page1.Layers.Clear();
            book.Images.Clear();
            SkinIO.Save(path,snap);
            restored=SkinIO.Load(path);
            var page2=restored.Find("mai.1");
            var layer=page2.Layers.Find(l=>l.Id=="my-label");
            Check(layer.Text==message && layer.Locked && !layer.Visible && page2.Scale==82,"Unicode, newlines, locking, scale and undo copy");
            Check(restored.Images.Count==1 && restored.Images[key].SequenceEqual(snap.Images[key]) &&
                page2.Layers.Last().Image==key && page2.Layers.Last().X==-17,"only referenced PNGs exported");
            var backup=File.ReadAllBytes(path);
            snap.Images.Remove(key);
            Reject(()=>SkinIO.Save(path,snap),"missing PNG rejected");
            Check(File.ReadAllBytes(path).SequenceEqual(backup),"failed save keeps existing ZIP");

            const string start="<MainithmSkin format='1' release='0.1.0' additional='ok'>",end="</MainithmSkin>";
            Fixture(path,start+"<page id='mai.1' width='700' height='400' screenW='2160' screenH='2160' x='1080' y='1080'>"+
                "<layer id='title' kind='text' text='old' x='200' y='120' w='240' h='100' size='64' other='1'/>"+
                "<layer id='opaque' kind='future' /></page><page id='next.page' width='120' height='80'/></MainithmSkin>");
            var old=SkinIO.Load(path);
            page2=old.Find("mai.1");
            Check(page2.X==540 && page2.Y==565 && page2.Width==350 && page2.Height==350 && page2.Layers.Count==2 &&
                  page2.Layers[0].X==100 && page2.Layers[0].Y==135 && page2.Layers[0].H==50 && page2.Layers[0].Size==32,
                  "previous screen and page sizes migrated");
            Check(old.Find("chu.2")!=null && !old.Find("chu.2").Custom && old.Find("next.page")==null,
                  "new stock pages preserved and unknown pages inactive");
            SkinIO.Save(path,old);
            string current=Contents(path);
            Check(current.Contains("next.page") && current.Contains("additional=\"ok\"") && current.Contains("other=\"1\"") &&
                  current.Contains("kind=\"future\"") && current.Contains(BuildVersion.Number),"extension fields survive re-export");

            Fixture(path,"<MainithmSkin format='1' release='0.7.0'><page id='mai.0' width='350' height='200' x='555' y='530'>"+
                "<layer id='title' x='5' y='10' w='250' h='60' size='31' font='Test' /></page>"+end);
            var side=SkinIO.Load(path).Find("mai.0");
            Check(side.X==231 && side.Y==570 && side.Layers[0].Y==85 && side.Layers[0].H==60 &&
                  side.Layers[0].Size==31 && side.Layers[0].Font=="Test","0.7 side anchor, aspect and type");
            var now=new Version(BuildVersion.Number);
            foreach(string future in new[]{new Version(now.Major,now.Minor,now.Build+1).ToString(),
                new Version(now.Major,now.Minor+10,0).ToString(),new Version(now.Major+1,0,0).ToString()})
            {
                Fixture(path,"<MainithmSkin format='1' release='"+future+"'/>");
                try{SkinIO.Load(path);throw new Exception("newer pack allowed");}
                catch(InvalidDataException ex){Check(ex.Message.Contains(future) && ex.Message.Contains(BuildVersion.Number),"version mismatch shows both versions");}
            }
            foreach(string invalid in new[]{"","bad","0.1","0.1.1.1","0.8.1-beta"})
            {
                Fixture(path,"<MainithmSkin format='1' release='"+invalid+"'/>");
                Reject(()=>SkinIO.Load(path),"invalid package version");
            }
            Console.WriteLine("PASS release checks, same-format newer packs and legacy 0.7 anchor migration");
            Fixture(path,start+end,"../outside.png");
            Reject(()=>SkinIO.Load(path),"parent path");
            Fixture(path,start+end,"skin.xml");
            Reject(()=>SkinIO.Load(path),"duplicate ZIP member");
            Fixture(path,"<!DOCTYPE x [<!ENTITY value 'a'>]>"+start+end);
            Reject(()=>SkinIO.Load(path),"DTD");
            Fixture(path,"<MainithmSkin format='2'/>");
            Reject(()=>SkinIO.Load(path),"unsupported future schema");
            Fixture(path,start+"<page id='mai.1' scale='251'/>"+end);
            Reject(()=>SkinIO.Load(path),"invalid page scale");
            Fixture(path,start+"<page id='mai.1'><layer id='a' w='90000'/></page>"+end);
            Reject(()=>SkinIO.Load(path),"oversized layer");
            Fixture(path,start+"<page id='mai.1'/><page id='mai.1'/>"+end);
            Reject(()=>SkinIO.Load(path),"duplicate page");
            Fixture(path,start+"<page id='mai.1'><layer id='a'/><layer id='a'/></page>"+end);
            Reject(()=>SkinIO.Load(path),"duplicate layer");
            Fixture(path,start+"<page id='mai.1'><layer id='i' image='a.png'/></page>"+end,"images/a.png");
            Reject(()=>SkinIO.Load(path),"invalid PNG");
            Fixture(path,start+new string(' ',2100000)+end);
            Reject(()=>SkinIO.Load(path),"oversized compressed manifest");
        }

        public static void Run()
        {
            string name=Path.Combine(Path.GetTempPath(),"Mainithm-"+Guid.NewGuid().ToString("N"));
            try{Test(name+".zip",name+".png");}
            finally{File.Delete(name+".zip");File.Delete(name+".png");}
        }
        static void Main(){Run();}
    }
}
