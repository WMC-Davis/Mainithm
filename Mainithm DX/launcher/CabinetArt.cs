using System;
using System.Drawing;
using System.Linq;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Mainithm
{
    // Sprite pixels are sent only when the message or song changes. The
    // in-game renderer handles placement, animation and frame expiry.
    internal sealed class CabinetArt
    {
        readonly Bridge bus;
        int oldMode,oldId,oldOptions;
        static readonly SkinBook defaults=Templates.Create();
        SkinBook skin=defaults;
        internal void ApplySkin(SkinBook book)
        {
            skin=book??defaults;oldMode=0;first=0;
        }
        string oldPath;
        readonly Action<string> log;
        int lastReport,first;
        bool reported;
        internal CabinetArt(Bridge bridge,Action<string> logger) {bus=bridge;log=logger;}
        internal void Refresh(int now,string gamePath="",bool phoneOnly=false,Catalog library=null)
        {
            int mode=bus[Bridge.Mode],id=bus[Bridge.SongId];
            bool phone=mode==16 || mode==17;
            if(phone!=phoneOnly || mode<=0 || (mode>13 && mode!=15 && !phone) || (uint)(now-bus[Bridge.ViewTick])>380U)
            {
                oldMode=0;first=0;return;
            }
            int room=bus[Bridge.Room];
            bool manual=room!=0 && bus[Bridge.ManualRoom]==room && (mode==8 || mode==13);
            int flags=bus[Bridge.DetailFlags]&3,options=flags+(manual?4:0);
            if(oldMode!=mode || oldId!=id || oldPath!=gamePath || oldOptions!=options)
            {
                var song=Song.FromChu(id);
                bool cut=(mode==1 || mode==6) && song!=null && song.Blocked;
                var page=phone?defaults.Find("chu.13").Copy():skin.Find(cut?"chu.14":"chu."+mode);
                if(phone)page.Layers.First(x=>x.Id=="header.title").Text=mode==16?"手机选曲确认":"排队曲目确认";
                if(!phone && (mode==13 || mode==8 || mode==5)){
                    page=page.Copy();
                    var header=page.Layers.FirstOrDefault(x=>x.Id=="header.title");
                    if(manual && header!=null)header.Text="手动招募";
                    if((flags&1)!=0){
                        foreach(var l in page.Layers){
                            if(l.Id=="artist" || l.Id=="cover" || l.Id.StartsWith("cover."))l.Visible=false;
                            if(l.Id=="song" || l.Id=="badge" || l.Id=="brand" || l.Id=="rule"){l.X=48;l.W=928;}
                        }
                    }else if(mode==13 && header!=null && library!=null && !page.Custom){
                        var meta=library.Tracks.FirstOrDefault(x=>x.Id==id);
                        if(meta!=null){
                            string mas=meta.Constants.Split('/').ElementAtOrDefault(3);
                            string extra=String.Join("   /   ",new[]{meta.Artist,
                                String.IsNullOrEmpty(mas)||mas=="-"?"":"MASTER "+mas}.Where(t=>!String.IsNullOrWhiteSpace(t)));
                            if(extra!=""){
                                header.Y=1;header.H=58;header.Size=38;
                                var sub=header.Copy();sub.Id="header.meta";sub.Text=extra;sub.Y=57;sub.H=34;sub.Size=24;
                                page.Layers.Add(sub);
                            }
                        }
                    }
                }
                var orig=defaults.Find(page.Id);
                string title=song==null?"":song.Title;
                bool details=page.Layers.Any(l=>l.Visible && (l.Kind=="jacket" || (l.Kind=="text" && l.Text.Contains("{artist}"))));
                using(var jacket=details?LoadJacket(gamePath,id):null)
                using(var image=SkinPaint.Render(skin,page,jacket!=null && jacket.Title!=""?jacket.Title:title,
                               jacket==null?"":jacket.Artist,jacket==null?null:jacket.Cover))
                {
                    var rect=new Rectangle(0,0,image.Width,image.Height);
                    var data=image.LockBits(rect,ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                    try
                    {
                        var pixels=new byte[image.Width*image.Height*4];
                        Marshal.Copy(data.Scan0,pixels,0,pixels.Length);
                        bus.Publish(pixels,image.Width,image.Height,mode,id,
                            page.X-orig.X,page.Y-orig.Y,page.Scale);
                    }
                    finally {image.UnlockBits(data);}
                }
                oldMode=mode;oldId=id;oldPath=gamePath;oldOptions=options;first=now;reported=false;
            }
            if(reported || (uint)(now-first)<180) return;
            int result=bus[Bridge.RenderStatus];
            if(result==4 && (uint)(now-bus[Bridge.DrawTime])<250)
            {
                log("中二画面已提交  "+mode+"  曲目 "+id);
                reported=true;
            }
            else if((uint)(now-first)>850 && (uint)(now-lastReport)>3000)
            {
                lastReport=now;
                log("中二画面未提交  "+mode+"  "+((uint)(now-bus[Bridge.Frame])>500?"未收到帧回调":"绘制状态 "+result));
            }
        }
        Jacket LoadJacket(string path,int id)
        {
            if(string.IsNullOrWhiteSpace(path)) return null;
            string root;
            try {root=Package.Folder(path,false);}
            catch(Exception e) {log("无法定位中二曲库  "+e.Message);return null;}
            var j=Jacket.Load(root,id);
            if(j.Cover==null) log("未读到本地曲绘  "+id+"  保留曲目信息");
            return j;
        }
        internal static Bitmap Render(int mode,string song)
        {
            return SkinPaint.Render(defaults,defaults.Find("chu."+mode),song,"",null);
        }
    }
}
