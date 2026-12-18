using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Mainithm
{
    internal sealed partial class MainWindow
    {
        [DllImport("user32.dll",EntryPoint="SendMessageW")]
        static extern IntPtr SendChoiceMessage(IntPtr window,int id,IntPtr wParam,IntPtr lParam);

        // Send only to our test windows. Include the popup's normal input
        // filter, without synthesizing global keystrokes or moving the cursor.
        static void ChoiceInput(Control target,int id,int wParam,int lParam){
            var m=Message.Create(target.Handle,id,new IntPtr(wParam),new IntPtr(lParam));
            if(!Application.FilterMessage(ref m))SendChoiceMessage(m.HWnd,id,m.WParam,m.LParam);
        }
        void ClickChoice(ComboBox field,int row){
            int point=(field.Height/2<<16)|(field.Width-Px(7));
            ChoiceInput(field,0x201,1,point);
            ChoiceInput(field,0x202,0,point);
            Application.DoEvents();
            var popup=choices;
            if(popup==null || !popup.Visible || popup.Combo!=field || !field.ContainsFocus)
                throw new Exception("First click did not open "+field.Name);
            // A direct WM_LBUTTONDOWN alone bypasses the activation request
            // which used to dismiss the list via MainWindow.Deactivate.
            const int mouseDown=0x201,client=1,noActivate=3;
            var answer=SendChoiceMessage(popup.Handle,0x21,popup.Handle,new IntPtr((mouseDown<<16)|client));
            if(answer.ToInt32()!=noActivate)throw new Exception("Popup would activate or eat the first click");
            if(SendChoiceMessage(popup.Handle,0x24b,new IntPtr((client<<16)|1),popup.Handle).ToInt32()!=noActivate)
                throw new Exception("Pointer activation would dismiss the popup");
            int y=Px(5)+Px(36)*row+Px(18);
            if(y>=popup.Height)throw new Exception("Test row outside popup");
            point=(y<<16)|(popup.Width/2);
            ChoiceInput(popup,0x200,0,point);
            ChoiceInput(popup,mouseDown,1,point);
            if(!popup.IsDisposed)ChoiceInput(popup,0x202,0,point);
            Application.DoEvents();
            if(choices!=null || !popup.IsDisposed || !field.ContainsFocus || field.SelectedIndex!=row)
                throw new Exception("First click did not select "+field.Name+" row "+row+" in place");
        }
        sealed partial class ChoicePopup {
            internal void CheckScrollingChoice(){
                if(Last<4)throw new Exception("Expected the full song list");
                scroll.Jump(0);
                scroll.Shift(3*rowHeight,Last*rowHeight,Px(12),0,135);
                scroll.Sample(28);
                int hit=inset+rowHeight/2;
                if(Offset%rowHeight==0 || IndexAt(hit)!=(hit-inset+Offset)/rowHeight)
                    throw new Exception("Popup hit testing during motion");
                int expected=rows[IndexAt(hit)];
                OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,Width/2,hit,0));
                if(Combo.SelectedIndex!=expected || owner.choices!=null)
                    throw new Exception("Moving popup selected the wrong song");
            }
        }
        void CheckAddressEditor(){
            Rectangle edit;
            IntPtr hwnd=ChoiceFrame.Editor(ip,out edit);
            if(hwnd==IntPtr.Zero || edit.Width<=0 || edit.Right>=ip.Width)throw new Exception("Remote address EDIT not found");
            using(var frame=new Bitmap(ip.Width,ip.Height)){
                // Simulate a native white separator even on systems whose
                // default scrollbar happens to match the combo button width.
                using(var g=Graphics.FromImage(frame)){g.Clear(Color.White);DrawChoice(g,ip);}
                for(int y=0;y<frame.Height;y++)for(int x=0;x<frame.Width;x++)
                    if(frame.GetPixel(x,y).ToArgb()!=(edit.Contains(x,y)?Color.White:palette.Field).ToArgb())
                        throw new Exception("Address frame leaves a separator, arrow or overpaints the native editor");
                foreach(bool enabled in new[]{false,true}){
                    ip.Enabled=enabled;
                    ip.DrawToBitmap(frame,ip.ClientRectangle);
                    for(int x=edit.Right-3;x<frame.Width;x++)
                        if(frame.GetPixel(x,frame.Height/2).ToArgb()!=palette.Field.ToArgb())
                            throw new Exception("Address editor switched to native colours");
                }
            }
            int point=(ip.Height/2<<16)|(ip.Width-4);
            ChoiceInput(ip,0x201,1,point);ChoiceInput(ip,0x202,0,point);
            if(!ip.ContainsFocus || choices!=null || ip.SelectionStart!=ip.Text.Length)
                throw new Exception("Empty address button must focus the editor without opening a list");
            // Read a selection and replace it in the native EDIT only. Leave
            // the user's clipboard and global input untouched.
            ip.Select(0,3);
            if(ip.SelectedText!="192")throw new Exception("Address selection failed");
            ip.SelectAll();
            SendMessage(hwnd,0xc2,new IntPtr(1),"192.0.2.1");
            SendChoiceMessage(hwnd,0x102,new IntPtr((int)'8'),new IntPtr(1));
            if(ip.Text!="192.0.2.18" || !ProcessDialogKey(Keys.Tab) || !pin.Focused)
                throw new Exception("Address replacement, typing or Tab failed");
        }
        void CheckSongHint(){
            song.SelectedIndex=-1;song.Text="";
            Rectangle edit;
            if(ChoiceFrame.Editor(song,out edit)==IntPtr.Zero)throw new Exception("Song EDIT not found");
            foreach(bool focus in new[]{false,true}){
                if(focus)song.Focus();else query.Focus();
                using(var frame=new Bitmap(song.Width,song.Height)){
                    song.DrawToBitmap(frame,song.ClientRectangle);
                    bool cue=false;
                    for(int y=edit.Top;y<edit.Bottom && !cue;y++)for(int x=edit.Left+Px(6);x<edit.Right;x++){
                        Color pixel=frame.GetPixel(x,y),target=palette.Quiet;
                        if(Math.Abs(pixel.R-target.R)+Math.Abs(pixel.G-target.G)+Math.Abs(pixel.B-target.B)<32){cue=true;break;}
                    }
                    if(song.ContainsFocus!=focus || cue==focus)throw new Exception("Manual invite hint colour / visibility");
                }
            }
        }
        void CheckHomeNavigation(){
            string host,code;
            if(!ParsePairing("192.168.0.150 12345678",out host,out code) || host!="192.168.0.150" || code!="12345678" ||
               !ParsePairing("10.0.0.1\r\nABCD1234",out host,out code) || code!="ABCD1234")
                throw new Exception("LAN pairing transfer");
            foreach(string bad in new[]{null,"","127.0.0.1 12345678","10.0.0.1 1234","10.1 12345678",
                "http://192.168.0.1 12345678","192.168.0.1 12345678\nmore","8.8.8.8 ABCD1234",
                "172.32.0.1 12345678","172.16.0.1 "+new string('a',33)})
                if(ParsePairing(bad,out host,out code) || host!="" || code!="")
                    throw new Exception("Invalid pairing accepted "+bad);
            if(!game.AllowDrop || !script.AllowDrop)throw new Exception("Drop targets");
            int digit=(int)Keys.D1;
            var msg=new Message();
            foreach(int page in new[]{0,4,1,2,3}){
                if(!ProcessCmdKey(ref msg,Keys.Control|(Keys)(digit++)) || current!=page)
                    throw new Exception("Navigation shortcut to "+page);
            }
            Go(0);
            homeLocal.PerformClick();
            if(current!=4)throw new Exception("Local library card");
            Go(0);
            homePhone.PerformClick();
            if(current!=2)throw new Exception("Phone card");
            Go(0);
            review.PerformClick();
            if(current!=1)throw new Exception("Shared catalog card");
            query.Focus();query.Text="abc";
            if(!ProcessCmdKey(ref msg,Keys.Escape) || query.Text!="")throw new Exception("Clear filter");
            Go(0);viewport.FinishScroll();
            Console.WriteLine("PASS LAN address and code validation, home navigation, drop targets and keyboard");
        }
        internal static void CheckChoiceFocus(){
            using(var f=new MainWindow()){
                f.scanning=true;f.ShowInTaskbar=false;f.Opacity=0;
                f.StartPosition=FormStartPosition.Manual;
                f.Location=new Point(SystemInformation.VirtualScreen.Left-6000,SystemInformation.VirtualScreen.Top);
                f.Show();Application.DoEvents();f.timer.Stop();
                f.CheckHomeNavigation();
                f.mode.SelectedIndex=0;f.pin.Focus();
                int changes=0,deactivated=0;
                f.mode.SelectedIndexChanged+=delegate{changes++;};
                f.Deactivate+=delegate{deactivated++;};
                foreach(int dpi in new[]{96,144}){
                    f.SetPalette(dpi==144?f.midnight:f.daylight);
                    f.ApplyDpi(dpi,new Rectangle(0,0,3840,2160));
                    f.ClientSize=new Size(f.Px(dpi==96?1096:867),f.Px(588));
                    f.LayoutBoard();Application.DoEvents();
                    string expectedAddress=f.remoteAddress="192.0.2.17";
                    for(int pass=0;pass<4;pass++){
                        int row=1-f.mode.SelectedIndex,before=changes;
                        int px=f.mode.Width*(row==0?1:3)/4,py=f.mode.Height/2;
                        ChoiceInput(f.mode,0x201,1,(py<<16)|px);
                        ChoiceInput(f.mode,0x202,0,(py<<16)|px);
                        Application.DoEvents();
                        if(f.choices!=null || f.mode.SelectedIndex!=row)
                            throw new Exception("Segment did not switch in a single click");
                        if(changes!=before+1 || f.ActiveControl!=f.mode || !f.ContainsFocus ||
                           f.ip.DropDownStyle!=(row==0?ComboBoxStyle.DropDownList:ComboBoxStyle.DropDown) ||
                           (row==1 && f.ip.Text!=expectedAddress))
                            throw new Exception("Role selection / address editor changed incorrectly");
                        if(row==1){f.CheckAddressEditor();expectedAddress="192.0.2.18";}
                    }
                    f.mode.DroppedDown=true;
                    ChoiceInput(f.mode,0x100,(int)Keys.Escape,0);
                    if(f.choices!=null || !f.mode.Focused || !f.Listen)throw new Exception("Escape changed role or focus");
                    f.mode.DroppedDown=true;
                    ChoiceInput(f.mode,0x100,(int)Keys.Down,0);
                    ChoiceInput(f.mode,0x100,(int)Keys.Enter,0);
                    if(f.choices!=null || !f.mode.Focused || f.Listen)throw new Exception("Keyboard choice failed");
                    f.mode.DroppedDown=true;
                    ChoiceInput(f.mode,0x100,(int)Keys.Up,0);
                    ChoiceInput(f.mode,0x100,(int)Keys.Enter,0);
                    if(!f.Listen)throw new Exception("Restore listener");
                    f.Go(1);f.viewport.FinishScroll();f.CheckSongHint();
                    f.Go(0);f.viewport.FinishScroll();
                }
                f.Go(1);f.viewport.FinishScroll();
                f.song.SelectedIndex=0;
                f.ClickChoice(f.song,1);
                f.song.DroppedDown=true;
                f.choices.CheckScrollingChoice();
                if(deactivated!=0)throw new Exception("Choosing a row deactivated the dashboard");
            }
            Console.WriteLine("PASS choice first click, role switches, editable frame, theme cues, activation and keyboard focus");
        }
    }
}
