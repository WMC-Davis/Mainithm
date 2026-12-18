using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Mainithm
{
    internal sealed partial class MainWindow
    {
        AdminSettings admin;
        readonly Stopwatch unlockTime=new Stopwatch();
        int unlockGeneration;
        bool adminView,adapterMissing,refreshingAdapters;
        bool CanManage {
            get{return !admin.Enabled || (unlockTime.IsRunning && unlockGeneration==admin.Generation &&
                unlockTime.ElapsedMilliseconds<300000);}
        }
        void ConfigureAdmin(){
            Bind(locker,ToggleLock,false);
            Bind(lockAction,ToggleLock,false);
            Bind(password,delegate{EditPassword(false);});
            adminSwitch.Click+=delegate{
                if(!CanManage)return;
                TryAction(delegate{
                    if(!admin.HasPassword){EditPassword(true);return;}
                    bool enable=!admin.Enabled;
                    if(AskPassword(enable?"开启管理锁":"关闭管理锁",true,false,delegate(string value,string unused){
                        admin.SetEnabled(enable,value);
                    })){
                        // The user has just verified their password. Give them
                        // time to configure access before the first auto-lock.
                        if(enable)GrantAccess();else unlockTime.Reset();
                    }
                    RefreshState();
                });
            };
            EventHandler access=delegate(object sender,EventArgs args){
                if(!CanManage || !admin.Enabled)return;
                TryAction(delegate{
                    admin.ToggleAccess(sender==requireCode?0:sender==allowJump?1:2);
                    RefreshState();
                });
            };
            requireCode.Click+=access;allowJump.Click+=access;allowQueue.Click+=access;
            EventHandler details=delegate(object sender,EventArgs args){
                if(!CanManage)return;
                TryAction(delegate{
                    int before=admin.DetailFlags;
                    int flags=sender==detailSwitch?(before==3?0:3):before^(sender==showSongInfo?1:2);
                    admin.SetDetails(flags);
                    if(link!=null)link.DetailFlags=flags;
                    if(phone!=null)phone.DetailFlags=flags;
                    RefreshState();
                });
            };
            detailSwitch.Click+=details;showSongInfo.Click+=details;showScoreInfo.Click+=details;
        }
        void SyncAdmin(){
            bool enabled=admin.Enabled,unlocked=CanManage;
            if(!enabled || !unlocked){
                if(unlockTime.IsRunning){EndThemeTransition();CloseChoices();}
                unlockTime.Reset();adminView=false;
            }
            if(pin.UseSystemPasswordChar==unlocked)pin.UseSystemPasswordChar=!unlocked;
            locker.Text=!enabled?"管理设置":unlocked?"立即锁定":"解锁管理";
            lockAction.Text=locker.Text;lockAction.Visible=enabled;
            adminSwitch.Enabled=password.Enabled=unlocked;
            password.Text=admin.HasPassword?"修改密码":"设置密码";
            adminSwitch.Checked=enabled;
            adminHint.Text=!enabled?"未上锁，所有人均可管理机台":
                !unlocked?"已上锁，修改设置需管理员密码":
                "已解锁，"+Math.Max(1,5-unlockTime.ElapsedMilliseconds/60000)+" 分钟后上锁";
            requireCode.Enabled=allowJump.Enabled=allowQueue.Enabled=enabled && unlocked;
            requireCode.Checked=admin.RequireCode;
            allowJump.Checked=admin.AllowJump;
            allowQueue.Checked=admin.AllowQueue;
            detailSwitch.Enabled=showSongInfo.Enabled=showScoreInfo.Enabled=unlocked;
            detailSwitch.Checked=admin.DetailFlags!=3;
            // Hiding the active checkbox would send focus to the first tab
            // stop on the rail. Keep the next Space press on the same row.
            if(!detailSwitch.Checked && (ActiveControl==showSongInfo || ActiveControl==showScoreInfo)
                && detailSwitch.CanSelect)ActiveControl=detailSwitch;
            showSongInfo.Visible=showScoreInfo.Visible=detailSwitch.Checked;
            showSongInfo.Checked=(admin.DetailFlags&1)==0;
            showScoreInfo.Checked=(admin.DetailFlags&2)==0;
            import.Enabled=restore.Enabled=logFolder.Enabled=unlocked;
        }
        void GrantAccess(){unlockGeneration=admin.Generation;unlockTime.Restart();}
        void ToggleLock(){
            if(!admin.Enabled){Go(3);return;}
            if(CanManage)unlockTime.Reset();
            else UnlockAdmin();
            RefreshState();
        }
        bool UnlockAdmin(){
            if(CanManage)return true;
            if(!AskPassword("解锁管理（5 分钟）",true,false,delegate(string value,string unused){
                if(!admin.Verify(value))throw new ArgumentException("管理员密码不正确");
            }))return false;
            GrantAccess();
            return CanManage;
        }
        void EditPassword(bool enable){
            if(AskPassword(admin.HasPassword?"修改管理员密码":"设置管理员密码",admin.HasPassword,true,delegate(string previous,string next){
                admin.SetPassword(previous,next);
                if(enable)admin.SetEnabled(true,next);
            }) && admin.Enabled)GrantAccess();
            RefreshState();
        }
        // Keep passwords outside the dashboard, logs and settings text files.
        // ShowDialog keeps the UI timer (including the lock deadline) running.
        bool AskPassword(string title,bool askOld,bool askNew,Action<string,string> submit){
            CloseChoices();
            using(var dialog=new Form{Text=title,BackColor=palette.Card,ForeColor=palette.Ink,
                StartPosition=FormStartPosition.CenterParent,ShowInTaskbar=false,MinimizeBox=false,
                MaximizeBox=false,AutoScaleMode=AutoScaleMode.None,FormBorderStyle=FormBorderStyle.FixedDialog,
                Font=game.Font}){
                int y=17;
                Func<string,TextBox> input=delegate(string caption){
                    var label=new Label{Text=caption,ForeColor=palette.Quiet,TextAlign=ContentAlignment.MiddleLeft,
                        Bounds=new Rectangle(Px(24),Px(y),Px(330),Px(24))};
                    var box=new TextBox{UseSystemPasswordChar=true,MaxLength=128,BorderStyle=BorderStyle.None,
                        BackColor=palette.Field,ForeColor=palette.Ink,Width=Px(304),Left=Px(12)};
                    var frame=new Panel{Bounds=new Rectangle(Px(24),Px(y+28),Px(328),Px(38)),
                        BackColor=palette.Field,Tag="field"};
                    frame.Paint+=PaintPanel;frame.Enter+=delegate{frame.Invalidate();};frame.Leave+=delegate{frame.Invalidate();};
                    frame.Controls.Add(box);box.Top=(frame.Height-box.Height)/2;
                    dialog.Controls.Add(label);dialog.Controls.Add(frame);
                    y+=78;
                    return box;
                };
                TextBox previous=askOld?input(askNew?"当前密码":"管理员密码"):null;
                TextBox next=askNew?input("新密码（8 至 128 个字符）"):null;
                TextBox repeat=askNew?input("再次输入新密码"):null;
                var error=new Label{ForeColor=palette.Warn,Bounds=new Rectangle(Px(24),Px(y),Px(328),Px(42))};
                var cancel=new Button{Text="取消",DialogResult=DialogResult.Cancel};
                var ok=new Button{Text="确定",Tag="primary"};
                foreach(var b in new[]{cancel,ok}){
                    b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderSize=0;b.Cursor=Cursors.Hand;
                    b.Bounds=new Rectangle(Px(b==ok?196:24),Px(y+44),Px(156),Px(38));
                    b.Paint+=PaintButton;
                }
                dialog.Controls.AddRange(new Control[]{error,cancel,ok});
                dialog.AcceptButton=ok;dialog.CancelButton=cancel;
                dialog.ClientSize=new Size(Px(376),Px(y+104));
                bool working=false;
                dialog.FormClosing+=delegate(object sender,FormClosingEventArgs e){
                    if(working && e.CloseReason==CloseReason.UserClosing)e.Cancel=true;
                };
                ok.Click+=async delegate{
                    if(working)return;
                    if(askNew && next.Text!=repeat.Text){error.Text="两次输入的新密码不一致";repeat.SelectAll();repeat.Focus();return;}
                    string current=askOld?previous.Text:"",replacement=askNew?next.Text:"";
                    working=true;cancel.Enabled=ok.Enabled=false;
                    error.Text=askNew?"正在保存密码…":"正在验证密码…";
                    try{
                        // Keep the 50 ms cabinet heartbeat running while deriving
                        // or verifying a password, also on slower cabinet PCs.
                        await Task.Run(delegate{submit(current,replacement);});
                        working=false;
                        if(!dialog.IsDisposed)dialog.DialogResult=DialogResult.OK;
                    }catch(Exception e){
                        working=false;
                        if(!dialog.IsDisposed){error.Text=UiText.Prompt(e.Message);cancel.Enabled=ok.Enabled=true;}
                    }
                };
                return dialog.ShowDialog(this)==DialogResult.OK;
            }
        }

        void ConfigureQr(){
            tip.SetToolTip(requireCode,"关闭后扫码直接连接，输入网址时仍需授权码");
            tip.SetToolTip(rotateCode,"仅更换六位玩家授权码，已打印的玩家二维码仍可用");
            tip.SetToolTip(rotateQr,"旧玩家二维码和带密钥的链接将失效");
            Bind(playerTab,delegate{adminView=false;SyncPhone();},false);
            Bind(adminTab,delegate{adminView=admin.Enabled;SyncPhone();});
            Bind(exportQr,delegate{OutputQr(false);});
            Bind(printQr,delegate{OutputQr(true);});
            Bind(rotateCode,delegate{RotateAccess(false);});
            Bind(rotateQr,delegate{RotateAccess(true);});
            keepAlive.Click+=delegate{
                if(!CanManage)return;
                TryAction(delegate{admin.SetStartup(!admin.KeepAlive,adapterMissing?admin.Adapter:webIp.Text);SyncPhone();});
            };
        }
        void RotateAccess(bool key){
            if(phone==null)return;
            string message=key?"旧链接和已打印的玩家二维码会立即失效。确定更换？":
                admin.RequireCode?"玩家需要输入新的六位授权码，已打印的二维码仍可用。确定更换？":
                "旧授权码将失效。已连接的玩家和已打印的二维码不受影响。确定更换？";
            if(MessageBox.Show(this,message,key?"更换玩家码":"更换授权码",MessageBoxButtons.OKCancel,
                MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK || !CanManage || phone==null)return;
            if(key)phone.RotateQr();else phone.RotateCode();
            SyncPhone();
        }
        void OutputQr(bool print){
            if(phone==null || qrSource==null || !CanManage)return;
            bool management=adminView;
            Bitmap original=qrSource;
            string title="Mainithm  "+(Mai?"舞萌":"中二")+"  "+(management?"管理码":"玩家码");
            // A remote rotation can replace and dispose the live player bitmap
            // while the file / printer dialog pumps messages.
            using(var code=new Bitmap(qrSource)){
                if(!print){
                    using(var d=new SaveFileDialog{FileName=title+".png",Filter="PNG 图片|*.png",RestoreDirectory=true}){
                        if(d.ShowDialog(this)!=DialogResult.OK || !CanManage || management!=adminView)return;
                        if(original!=qrSource)throw new InvalidOperationException("二维码已更新，请重新导出");
                        using(var page=new Bitmap(1200,1520)){
                            page.SetResolution(300,300);
                            using(var g=Graphics.FromImage(page))DrawPrintCard(g,page.Size,code,title,management);
                            page.Save(d.FileName,ImageFormat.Png);
                        }
                    }
                }else{
                    using(var document=new PrintDocument{DocumentName=title})
                    using(var dialog=new PrintDialog{Document=document,UseEXDialog=true}){
                        if(dialog.ShowDialog(this)!=DialogResult.OK || !CanManage || management!=adminView)return;
                        if(original!=qrSource)throw new InvalidOperationException("二维码已更新，请重新打印");
                        document.PrintPage+=delegate(object sender,PrintPageEventArgs args){
                            args.Graphics.TranslateTransform(args.MarginBounds.Left,args.MarginBounds.Top);
                            DrawPrintCard(args.Graphics,args.MarginBounds.Size,code,title,management);
                            args.HasMorePages=false;
                        };
                        document.Print();
                    }
                }
            }
        }
        static void DrawPrintCard(Graphics g,Size size,Bitmap code,string title,bool management){
            float scale=Math.Min(size.Width/1200f,size.Height/1520f);
            g.TranslateTransform((size.Width-1200*scale)/2,(size.Height-1520*scale)/2);
            g.ScaleTransform(scale,scale);
            g.FillRectangle(Brushes.White,0,0,1200,1520);
            using(var heading=new Font("Microsoft YaHei UI",64,FontStyle.Bold,GraphicsUnit.Pixel))
            using(var caption=new Font("Microsoft YaHei UI",42,GraphicsUnit.Pixel))
            using(var format=new StringFormat{Alignment=StringAlignment.Center}){
                g.DrawString(title,heading,Brushes.Black,600,76,format);
                g.DrawString(management?"扫码后输入管理员密码":"连接机台所在网络，扫码找歌或排队",caption,Brushes.Black,600,1340,format);
            }
            int n=code.Width/8,unit=1080/n,offset=(1200-n*unit)/2;
            for(int y=0;y<n;y++)for(int x=0;x<n;x++)
                if(code.GetPixel(x*8+4,y*8+4).R<128)
                    g.FillRectangle(Brushes.Black,offset+x*unit,155+offset+y*unit,unit,unit);
        }
    }
}
