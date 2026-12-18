using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Windows.Forms;

namespace Mainithm
{
    internal sealed partial class MainWindow
    {
        Button homeLocal,homePhone,pairTransfer;
        Catalog counted;
        CatalogMatch countedMatch;
        string localCount,localDetail,linkedCount,linkedDetail;
        bool countedTrial,shortHome;
        long pairingNoteUntil;
        int shownWaiting=-1;

        Button PageButton(string name,string text,string tag,int tab){
            var b=new Button{Name=name,Text=text,Tag=tag,TabIndex=tab,FlatStyle=FlatStyle.Flat,
                Font=review.Font,Anchor=AnchorStyles.Left|AnchorStyles.Top};
            b.FlatAppearance.BorderSize=0;
            return b;
        }
        void PrepareHome(){
            homeLocal=PageButton("homeLocal","本地曲库","overview",1);
            homePhone=PageButton("homePhone","手机点歌","overview",3);
            review.Tag="overview";review.TabIndex=2;review.Text="联机曲库";
            pageHome.Controls.AddRange(new Control[]{homeLocal,homePhone});
            homeLocal.Click+=delegate{
                localGame.SelectedIndex=Mai?0:1;
                Go(4);
            };
            homePhone.Click+=delegate{Go(2);};
            pairTransfer=PageButton("pairTransfer","复制地址和配对码","link",10);
            pairTransfer.SetBounds(620,133,188,36);
            pairTransfer.Anchor=AnchorStyles.Right|AnchorStyles.Top;
            pairHelp.Width=580;
            network.Controls.Add(pairTransfer);
            Bind(pairTransfer,TransferPairing);
            modeBox.MouseDown+=delegate(object sender,MouseEventArgs e){
                if(e.Button==MouseButtons.Left)PickMode(e.X,modeBox.Width);
            };
            mode.SelectedIndexChanged+=delegate{
                Animate(mode,mode.SelectedIndex==1,7);
                Animate(modeBox,mode.SelectedIndex==1,7);
                pairingNoteUntil=0;
            };
            AttachDrop(game);AttachDrop(script);
        }
        void LayoutHome(Control c,ref int x,ref int y,ref int w,ref int h){
            if(c==network || c==launcher){y+=Px(shortHome?85:132);return;}
            if(c!=homeLocal && c!=review && c!=homePhone)return;
            int slot=c==homeLocal?0:c==review?1:2;
            int gap=Px(14),space=pageHome.Width-2*Px(32)+gap;
            x=Px(32)+slot*space/3;
            y=Px(100);
            w=(slot+1)*space/3-slot*space/3-gap;
            h=Px(shortHome?70:116);
        }

        void RefreshHome(){
            if(local!=counted || localCount==null){
                counted=local;
                bool valid=local!=null && local.Valid;
                localCount=valid?local.AllTracks.Select(t=>t.GroupId).Distinct().Count().ToString("N0")+" 首":"未读取";
                localDetail=valid?local.AllTracks.Length.ToString("N0")+" 组谱面":"选择游戏目录后扫描";
            }
            if(match!=countedMatch || countedTrial!=newEnabled || linkedCount==null){
                countedMatch=match;countedTrial=newEnabled;
                int trial=match==null?0:match.NewSongs.Length;
                linkedCount=match==null?Song.BuiltIn.Length+" 组":match.Shared.Count(s=>!s.Blocked)+(newEnabled?trial:0)+" 首";
                linkedDetail=match==null?"内置共有曲":trial>0?trial+(newEnabled?" 首临时开放":" 首待复核"):"可招募";
            }
            bool waitingScan=scanning || scanDirty;
            UpdateOverview(homeLocal,waitingScan?"扫描中":localCount,waitingScan?"正在读取曲库":localDetail);
            UpdateOverview(review,linkedCount,linkedDetail);
            int waitingNow=phone==null?-1:phone.Waiting;
            if(shownWaiting!=waitingNow || homePhone.AccessibleDescription==null){
                shownWaiting=waitingNow;
                UpdateOverview(homePhone,waitingNow<0?"未开启":waitingNow+" 人",
                    waitingNow<0?"手机助手":"排队等候");
            }
            bool canCopy=Listen && CanManage && pin.Text.Trim().Length>=8 && pin.Text.Length<=32 && IsPairAddress(ip.Text);
            bool canPaste=!Listen && CanManage && link==null;
            pairTransfer.Enabled=canCopy || canPaste;
            pairTransfer.Visible=CanManage && (Listen || link==null);
            if(motionTime.ElapsedMilliseconds>=pairingNoteUntil)
                pairTransfer.Text=Listen?"复制地址和配对码":"粘贴地址和配对码";
        }
        void UpdateOverview(Button control,string value,string detail){
            if(control.Tag is Overview && ((Overview)control.Tag).Value==value &&
               ((Overview)control.Tag).Detail==detail)return;
            control.AccessibleDescription=value+"  "+detail;
            control.Tag=new Overview{Value=value,Detail=detail};
            tip.SetToolTip(control,control.Text+"  "+value+"  "+detail);
            control.Invalidate();
        }
        sealed class Overview{
            internal string Value,Detail;
        }

        void PaintOverview(ButtonBase button,Graphics g,float hot,float press){
            var p=palette;
            bool isLocal=button==homeLocal,shared=button==review,night=p==midnight;
            Color tone=isLocal?p.Lemon:shared?(night?Color.FromArgb(174,160,255):Color.FromArgb(98,74,195)):
                (night?Color.FromArgb(108,191,255):Color.FromArgb(22,101,175));
            int w=button.Width,h=button.Height,inset=1+(int)Math.Round(press*Px(2));
            if(w<=inset*2 || h<=inset*2)return;
            Rectangle box=new Rectangle(inset,inset,w-2*inset-1,h-2*inset-1);
            float warmth=hot*.08f+press*.05f;
            using(var path=Round(box,Px(16)))
            using(var brush=new LinearGradientBrush(box,Mix(p.Card,tone,.018f+warmth),
                    Mix(p.Card,tone,.145f+warmth),18f))
            using(var outline=new Pen(button.Focused && ShowFocusCues?tone:Mix(p.Line,tone,.13f+hot*.44f))){
                g.FillPath(brush,path);
                var save=g.Save();
                g.SetClip(path,CombineMode.Intersect);
                g.TranslateTransform(w-Px(42),h-Px(30)-hot*Px(3));
                float scale=density/96f*(shortHome?.68f:1)*(1+hot*.055f);
                g.ScaleTransform(scale,scale);
                using(var pen=new Pen(Color.FromArgb(night?105:91,tone),1.8f))
                using(var wash=new SolidBrush(Color.FromArgb(night?21:14,tone))){
                    pen.StartCap=pen.EndCap=LineCap.Round;
                    if(isLocal){
                        g.RotateTransform(-23+hot*28);
                        g.FillEllipse(wash,-40,-40,80,80);
                        g.DrawEllipse(pen,-40,-40,80,80);
                        g.DrawEllipse(pen,-12,-12,24,24);
                        Circle(g,pen.Color,-3,-3,6);
                        for(int r=22;r<35;r+=5){
                            g.DrawArc(pen,-r,-r,2*r,2*r,196,56);
                            g.DrawArc(pen,-r,-r,2*r,2*r,16,56);
                        }
                    }else if(shared){
                        g.RotateTransform(-32+hot*9);
                        g.FillEllipse(wash,-48,-32,64,64);
                        g.FillEllipse(wash,-16,-32,64,64);
                        g.DrawEllipse(pen,-48,-32,64,64);
                        g.DrawEllipse(pen,-16,-32,64,64);
                        g.DrawArc(pen,-40,-24,48,48,128,100);
                        g.DrawArc(pen,-8,-24,48,48,-52,100);
                    }else{
                        g.RotateTransform(-14+hot*7);
                        using(var shell=Round(new Rectangle(-25,-43,51,86),10)){
                            g.FillPath(wash,shell);g.DrawPath(pen,shell);
                        }
                        g.DrawLine(pen,-6,-36,6,-36);
                        for(int j=-2;j<=2;j++){
                            float v=(j==0?14:Math.Abs(j)==1?8:4)*(1+hot*.32f);
                            g.DrawLine(pen,7*j,-v,7*j,v);
                        }
                    }
                }
                g.Restore(save);g.DrawPath(outline,path);
            }
            int pad=Px(18);
            Caption(g,button.Text,button.Font,new Rectangle(pad,Px(shortHome?5:11),w-pad-Px(45),Px(25)),tone,false);
            int ax=w-Px(27)+(int)Math.Round(hot*Px(2)),ay=Px(shortHome?17:23);
            using(var arrow=new Pen(tone,Math.Max(1,Px(2)*.78f))){
                arrow.StartCap=arrow.EndCap=LineCap.Round;arrow.LineJoin=LineJoin.Round;
                int n=Px(4);
                g.DrawLines(arrow,new[]{new Point(ax-n,ay-n),new Point(ax+n,ay-n),new Point(ax+n,ay+n)});
                g.DrawLine(arrow,ax-n,ay+n,ax+n,ay-n);
            }
            var state=button.Tag as Overview;
            if(state==null)return;
            Caption(g,state.Value,shortHome?networkTitle.Font:HomeTitle.Font,
                new Rectangle(pad,Px(shortHome?29:36),w-pad-Px(76),Px(shortHome?31:41)),p.Ink,false);
            if(!shortHome)
                Caption(g,state.Detail,HomeSub.Font,new Rectangle(pad,Px(77),w-pad-Px(78),Px(26)),p.Quiet,false);
        }

        void PickMode(int x,int width){
            if(!mode.Enabled || !CanManage || link!=null)return;
            CloseChoices();mode.Focus();
            mode.SelectedIndex=x<width/2?0:1;
        }
        void DrawMode(Graphics g,int x,int y){
            int pad=Px(4),h=modeBox.Height,w=modeBox.Width,half=(w-2*pad)/2;
            var p=palette;
            float t=MotionValue(mode,!Listen,7);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            Solid(g,mode.Enabled?p.Tint:p.Soft,new Rectangle(x+pad+(int)Math.Round(t*half),y+pad,half,h-2*pad),Px(7),Color.Empty);
            for(int i=0;i<2;i++){
                var ink=mode.Enabled?Mix(p.Quiet,p.Lemon,i==0?1-t:t):p.Quiet;
                Caption(g,i==0?"主机":"从机",mode.Font,new Rectangle(x+pad+i*half,y,half,h),ink,true);
            }
        }
        static bool IsPairAddress(string value){
            IPAddress address;
            return IPAddress.TryParse(value,out address) && address.AddressFamily==AddressFamily.InterNetwork &&
                address.ToString()==value && !IPAddress.IsLoopback(address) && Lan(value);
        }
        internal static bool ParsePairing(string text,out string address,out string code){
            address=code="";
            if(String.IsNullOrEmpty(text) || text.Length>96)return false;
            var tokens=text.Trim().Split(new[]{' ','\t','\n','\r'},2,StringSplitOptions.RemoveEmptyEntries);
            if(tokens.Length!=2 || !IsPairAddress(tokens[0]))return false;
            var candidate=tokens[1].Trim();
            if(candidate.Length<8 || candidate.Length>32 || candidate.Any(Char.IsControl))return false;
            address=tokens[0];code=candidate;
            return true;
        }
        void TransferPairing(){
            if(!CanManage)return;
            if(Listen){
                string address,code;
                if(!ParsePairing(ip.Text+" "+pin.Text,out address,out code))return;
                Clipboard.SetText(address+" "+code);
                pairTransfer.Text="已复制";
            }else{
                if(link!=null)return;
                string address,code;
                if(!ParsePairing(Clipboard.GetText(),out address,out code)){
                    pairTransfer.Text="配对信息无效";
                }else{
                    ip.Text=remoteAddress=address;pin.Text=code;
                    pairTransfer.Text="已填入";
                }
            }
            pairingNoteUntil=motionTime.ElapsedMilliseconds+1800;
        }

        void AttachDrop(TextBox field){
            field.AllowDrop=true;
            field.DragEnter+=delegate(object sender,DragEventArgs e){
                e.Effect=field.Enabled && CanManage && !Active && e.Data.GetDataPresent(DataFormats.FileDrop)
                    ?DragDropEffects.Copy:DragDropEffects.None;
            };
            field.DragDrop+=delegate(object sender,DragEventArgs e){
                if(!field.Enabled || !CanManage || Active)return;
                var files=e.Data.GetData(DataFormats.FileDrop) as string[];
                if(files==null || files.Length!=1)return;
                TryAction(delegate{
                    string file=files[0];
                    if(field==game){
                        string root=Package.Folder(file,Mai);
                        Package.Validate(root,Mai);
                        game.Text=root;script.Text=Package.DefaultStart(root,Mai);StartScan();
                    }else{
                        if(!File.Exists(file) || !new[]{".bat",".cmd",".exe",".lnk"}.Contains(Path.GetExtension(file).ToLowerInvariant()))
                            throw new IOException("请选择启动脚本、程序或快捷方式");
                        script.Text=file;
                    }
                });
            };
        }
    }
}
