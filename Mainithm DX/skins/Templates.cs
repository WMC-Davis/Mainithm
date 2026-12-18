using System;
using System.Globalization;

namespace Mainithm
{
    // Page and layer IDs are part of the element-pack format. Keep them
    // stable when changing copy, colors, or the order in the editor.
    internal static class Templates
    {
        const string White="#FFFFFFFF", Ink="#FF242323", Blue="#FF2477AF",
            Mint="#FF00956F", Pink="#FFEF6D97", Gold="#FFFFD306",
            Red="#FFFF5151", Paper="#FFFEFDF5", Transparent="#00000000";

        internal static SkinBook Create()
        {
            var book=new SkinBook();
            for(int mode=1;mode<=13;mode++) book.Pages.Add(Chu(mode));
            for(int mode=0;mode<=7;mode++) book.Pages.Add(Mai(mode));
            // Append new pages to preserve legacy page indices.
            book.Pages.Add(Mai(8));
            book.Pages.Add(Chu(14));
            book.Pages.Add(Chu(15));
            return book;
        }

        static SkinLayer Add(SkinPage page,string id,string name,string kind,string color,
            int x,int y,int w,int h,int radius=0,int stroke=0,string edge=Transparent)
        {
            var layer=new SkinLayer {
                Id=id,Name=name,Kind=kind,Color=color,Border=edge,
                X=x,Y=y,W=w,H=h,Radius=radius,Stroke=stroke,Visible=true,
                Font=GameFonts.DefaultFor(page.Id)
            };
            page.Layers.Add(layer);
            return layer;
        }
        static SkinLayer Text(SkinPage p,string id,string name,string value,int size,string color,
            int x,int y,int w,int h,int shadow=0)
        {
            var l=Add(p,id,name,"text",color,x,y,w,h,0,shadow,shadow>0?"#66232E48":Transparent);
            l.Text=value;
            l.Align="center";
            l.Size=size;
            l.More["bold"]="0";
            return l;
        }
        static void Icon(SkinPage p,string id,string name,string type,string color,
            int x,int y,int w,int h)
        {
            var l=Add(p,id,name,"icon",color,x,y,w,h,0,0,type=="link"?Pink:Transparent);
            l.Text=type;
        }

        static SkinPage Mai(int mode)
        {
            string[] names={"侧边卡片","发起招募","等待中二","对方已加入","曲目未收录",
                "确认准备","已准备","曲目不符","音源不同"};
            string[] labels={"可发起招募","发起招募","等待对方准备","对方已加入，按 4 开始","曲目未收录",
                "确认准备","已准备，按 4 取消","曲目不符","音源不同，无法拼机"};
            var p=new SkinPage {
                Id="mai."+mode.ToString(CultureInfo.InvariantCulture), Name="舞萌  "+names[mode],
                ScreenW=1080,ScreenH=1080,X=mode==0?216:540,Y=mode==0?580:565,Width=350,Height=350,Scale=100
            };
            // Keep the concentric disks behind both the heading and the status
            // strip so they remain independently editable with standard tools.
            bool disabled=mode==4 || mode==7 || mode==8;
            Add(p,"shadow","卡片投影","rect",disabled?"#351C2634":"#35382277",6,5,342,344,12);
            Add(p,"frame","联机卡外框","rect",disabled?"#FFCDD2D8":"#FFBFA4FF",3,1,343,346,11,4,disabled?"#FF646F7A":"#FF5B40B0");
            Add(p,"field","卡片底色","gradient",disabled?"#FFDBDFE3":"#FFC6AFFF",8,6,333,336,7,0,disabled?"#FF939DA6":"#FF8163EF").Align="right";
            Add(p,"disk","圆形底色","ellipse",disabled?"#FF9DA7B1":"#FF8A60EB",9,9,331,331);
            Add(p,"ring","圆环","ellipse",Transparent,37,37,275,275,0,12,disabled?"#FFCDD3D9":"#FFB497FF");
            var title=Text(p,"title","联机标题","中二联机",55,disabled?"#FF525D68":"#FFEF547E",15,84,319,120,6);
            title.More["bold"]="1";
            title.Border=White;
            title.More["effect"]="outline";

            bool ready=mode==3 || mode==6;
            string top=disabled?"#FFD3DBE1":ready?"#FFAFF555":"#FF9DFFF2";
            string bottom=disabled?"#FF919FAB":ready?"#FF43C02E":"#FF14B5BB";
            string face=disabled?"#FFB5C2CB":ready?"#FF84DD44":"#FF52E7D7";
            string label=mode==8?"#FF84182F":disabled?"#FF354862":ready?"#FF115A0E":"#FF193B64";
            Add(p,"status.base","状态条外缘","gradient",top,19,233,311,69,14,0,bottom).Align="right";
            Add(p,"status.fill","状态底色","rect",face,22,239,305,55,9);
            Add(p,"status.gloss","状态条高光","gradient","#9CFFFFFF",26,235,297,10,5,0,Transparent).Align="right";
            var status=Text(p,"status","状态文字",labels[mode],28,label,25,236,299,62,1);
            if(mode==0) status.Font=GameFonts.Rodin;
            else status.More["bold"]="1";
            status.Border=disabled?"#FFEDF2F4":"#FFE2FFFA";
            status.More["effect"]="outline";
            return p;
        }

        static SkinPage Chu(int mode)
        {
            string[] names={"","招募入口","招募中","对方已准备","准备提示","已准备联机","无法招募",
                "正在开始","邀请备用面板","选曲成功","暂无招募","未找到乐曲","浏览邀请","邀请横幅","音源不同","退出联机"};
            bool card=mode<=3 || mode==6 || mode==7 || mode==14 || mode==15, modal=mode==5 || mode==8;
            int w=card?420:modal?1024:mode==13?820:mode==4?650:616;
            int h=card?570:modal?640:mode==13?108:mode==4?112:276;
            var p=new SkinPage {
                Id="chu."+mode.ToString(CultureInfo.InvariantCulture), Name="中二  "+names[mode],
                ScreenW=1920,ScreenH=1080,Width=w,Height=h,Scale=100,
                X=mode>=9 && mode<=12?1510:960, Y=card?641:modal?509:mode==13?100:mode==4?270:520
            };
            if(modal) {Modal(p,mode==5);return p;}
            if(mode==13) {Header(p,false);return p;}
            if(card) {Card(p,mode);return p;}
            Notice(p,w,h);
            if(mode==4)
            {
                Icon(p,"symbol","联机标志","players",Gold,31,31,111,46);
                Text(p,"title","准备说明","舞萌联机　按决定键准备",32,Ink,146,12,w-175,46);
                Text(p,"leave.hint","退出说明","单人游玩请向左选「退出联机」",23,"#FF485871",146,58,w-175,38);
            }
            else
            {
                string title=mode==9?"已选中招募曲目":mode==10?"舞萌联机":mode==11?"本机未找到这首歌":"舞萌正在招募";
                string key=mode==9?"按决定键选难度":mode==10?"等待舞萌招募":mode==11?"按左键返回选曲":"按分类切换键查看邀请";
                string accent=mode==9?Mint:mode==11?"#FFCD3F59":Blue;
                Icon(p,"symbol","指示图标",mode==9?"check":"players",accent,35,mode==9?32:42,mode==9?48:90,mode==9?48:35);
                Text(p,"title","提示标题",title,37,accent,mode==9?89:130,14,mode==9?434:364,85);
                Text(p,"song",mode==10?"招募状态":"乐曲名称",mode==10?"暂无招募":"{song}",36,Ink,22,89,w-48,83);
                Add(p,"action.fill","提示条底色","rect",mode==10?"#FFE9ECF0":Gold,10,184,w-25,76);
                Text(p,"action","操作说明",key,29,Ink,22,183,w-49,77);
            }
            return p;
        }

        static void Card(SkinPage p,int mode)
        {
            // Measured against the neighbouring USER MATCHING tile. The
            // painted face occupies the whole native slot except its shadow.
            const string Aqua="#FF68E3CF", Teal="#FF007C79";
            int w=p.Width-4,h=p.Height-4;
            Add(p,"shadow","投影","rect","#70000000",4,4,w,h);
            Add(p,"rim","白色外缘","rect",White,0,0,w,h);
            Add(p,"frame","外框与底色","rect",White,2,2,w-4,h-4,0,4,"#FF23B7AA");
            var brand=Text(p,"brand","游戏名","maimai DX",35,Teal,15,7,205,46);
            var badge=Text(p,"badge","联机分类","店内匹配",38,Teal,14,37,226,54);
            brand.Align=badge.Align="left";
            brand.More["bold"]=badge.More["bold"]="1";
            if(mode==2) Add(p,"symbol.fill","联机图标底色","rect",White,237,9,166,74);
            Icon(p,"symbol","联机图标","players","#FF23B7AA",242,12,154,68);

            Text(p,"title","联机标题","舞萌联机",54,Teal,30,144,w-60,75);
            Add(p,"rule","标题底线","line",Teal,28,215,w-56,4,0,4);
            string accent=mode==15?"#FFD53F60":mode==2 || mode==14?Red:mode==3 || mode==7?Mint:mode==6?"#FF85888D":"#FF5144A5";
            Add(p,"status.fill","状态条","rect",accent,6,231,w-12,73);
            if(mode==2) Add(p,"status.stripe","状态条斜纹","stripe","#0EFFFFFF",6,231,w-12,73,0,6);
            string status=mode==15?"退出联机":mode==14?"音源不同":mode==2?"招募中！":mode==3?"对方已准备":mode==6?"无法招募":mode==7?"正在开始":"店内招募";
            Text(p,"status","招募状态",status,49,White,14,230,w-28,79).More["bold"]="1";
            Add(p,"action.fill","说明区底色","rect",Aqua,5,325,w-10,h-330);
            Text(p,"song","乐曲名称","{song}",29,"#FF132E49",22,394,w-44,56);
            string key=mode==15?"退出后可单人游玩":mode==14?"请换一首歌":mode==2?"按决定键取消":mode==3?"按决定键开始":mode==6?"无法发起招募":mode==7?"请稍候":"按决定键招募";
            Text(p,"action","操作说明",key,26,"#FF132E49",22,441,w-44,51);
        }

        static void Notice(SkinPage p,int w,int h)
        {
            // CHUNITHM's native notices are ivory with a thin pink keyline
            // inside a white and grey square frame.
            Add(p,"shadow","投影","rect","#49000000",5,5,w-5,h-5);
            Add(p,"rim","白色外缘","rect",White,0,0,w-5,h-5,0,2,"#FFB5B6B7");
            Add(p,"frame","外框与底色","rect",Paper,7,7,w-19,h-19,0,3,Pink);
        }

        static void Header(SkinPage p,bool ready)
        {
            int w=p.Width;
            Add(p,"header.fill","标题渐变","gradient",ready?"#FF008F7E":"#FF0875BE",0,0,w,108,
                0,0,ready?"#FF006E67":"#FF223F97").Align="left";
            Add(p,"header.stripe","标题斜纹","stripe","#0DFFFFFF",0,0,w,108,0,7);
            Add(p,"header.rim","标题边框","rect",Transparent,0,0,w,108,0,5,White);
            Add(p,"header.rule","标题底线","line",Gold,5,97,w-10,4,0,4);
            Icon(p,"header.left","左侧箭纹","right",Gold,26,28,63,48);
            Icon(p,"header.right","右侧箭纹","left",Gold,w-89,28,63,48);
            Text(p,"header.title","标题",ready?"已准备联机":"舞萌发来联机邀请",47,White,98,2,w-196,98,3);
        }
        static void Button(SkinPage p,int x,int w,string label,bool cancel)
        {
            string id=cancel?"cancel":"accept";
            Add(p,id+".fill",label+"底色","gradient",cancel?"#FF19ADF2":"#FFF94E54",x,560,w,80,
                0,0,cancel?"#FF0353CA":"#FFDC102D").Align="right";
            Add(p,id+".stripe",label+"斜纹","stripe","#18FFFFFF",x,560,w,80,0,4);
            Add(p,id+".rim",label+"边缘","rect",Transparent,x,560,w,80,0,2,"#76FFFFFF");
            Text(p,id+".label",label+"文字",label,38,White,x+12,560,w-24,76,3);
        }
        static void Modal(SkinPage p,bool ready)
        {
            string accent=ready?Mint:Blue;
            Notice(p,1024,560);
            Add(p,"fill","面板底色","rect",White,12,111,995,345);
            Add(p,"stripe","面板斜纹","stripe","#09283B6A",12,111,995,345,0,4);
            Add(p,"sheet","乐曲信息底色","rect",White,26,125,967,317);
            Add(p,"cover.shadow","曲绘投影","rect","#42000000",49,136,308,308);
            Add(p,"cover.rim","曲绘外框","rect",White,44,131,308,308,0,2,"#FFBBC0CA");
            Add(p,"cover","动态曲绘","jacket",accent,48,135,300,300).Text="maimai DX";
            Add(p,"badge","游戏名底色","rect","#FF2E3E77",386,147,579,53);
            Text(p,"brand","游戏名","maimai DX",27,White,394,147,563,53);
            Text(p,"song","乐曲名称","{song}",43,Ink,381,207,589,111);
            Add(p,"rule","信息分隔线","line",accent,386,312,579,3,0,3);
            Text(p,"artist","艺术家","{artist}",30,Ink,392,321,567,84);
            if(ready) Icon(p,"status","准备图标","check",White,913,156,34,34);
            Text(p,"message","等待或邀请说明",ready?"等待舞萌房主开始":"要和舞萌玩家一起挑战这首歌吗？",
                34,Ink,34,461,951,79);
            Header(p,ready);
            if(ready) Button(p,0,1024,"取消准备",true);
            else {Button(p,0,512,"确认",false);Button(p,512,512,"取消",true);}
        }
    }
}

