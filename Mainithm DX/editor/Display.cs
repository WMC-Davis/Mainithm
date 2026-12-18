using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Mainithm
{
    internal sealed partial class Editor
    {
        // Framework csc targets WinForms without modern DPI helpers. Store design
        // bounds once so repeated monitor changes never round-trip scaled pixels.
        readonly Dictionary<Control, Rectangle> design=new Dictionary<Control, Rectangle>();
        int dpi=96;
        bool built;
        Font body,bold,logo;
        Label wordmark;

        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr handle);
        [DllImport("user32.dll")] static extern uint GetDpiForSystem();
        static int SystemDpi(){
            try { return (int)GetDpiForSystem(); }
            catch(EntryPointNotFoundException){using(var g=Graphics.FromHwnd(IntPtr.Zero))return (int)g.DpiX;}
        }
        static int FitDpi(int value,Rectangle area){
            // At very high scales on small screens keep all three panes usable.
            int cap=Math.Min(area.Width*96/1040,area.Height*96/635);
            return Math.Max(80,Math.Min(value,cap));
        }
        int Px(int value){return (int)Math.Round(value*dpi/96.0,MidpointRounding.AwayFromZero);}
        void Place(Control c,Rectangle r){
            c.SetBounds(Px(r.Left),Px(r.Top),Px(r.Right)-Px(r.Left),Px(r.Bottom)-Px(r.Top));
        }
        void Put(Control p,Control c,int x,int y,int w,int h){
            p.Controls.Add(c);
            var rect=new Rectangle(x,y,w,h);
            if(!built)design[c]=rect;
            Place(c,rect);
        }
        void ApplyDpi(int value,Rectangle area){
            int next=FitDpi(value,area);
            if(dpi==next && body!=null)return;
            dpi=next;
            var oldBody=body; var oldBold=bold; var oldLogo=logo;
            body=UiFamily.Make(Px(13),FontStyle.Regular);
            bold=new Font(body.FontFamily,Px(13),FontStyle.Bold,GraphicsUnit.Pixel);
            logo=new Font(body.FontFamily,Px(23),FontStyle.Bold,GraphicsUnit.Pixel);
            SuspendLayout();
            try{
                if(built)props.AutoScrollPosition=Point.Empty;
                Font=body;
                MinimumSize=new Size(Px(1040),Px(635));
                detail.Density=scene.Density=dpi/96f;
                if(built){
                    foreach(var pair in design){
                        if(pair.Key.Font==oldBold)pair.Key.Font=bold;
                        Place(pair.Key,pair.Value);
                    }
                    wordmark.Font=logo;
                    pages.ItemHeight=layers.ItemHeight=Px(30);
                    face.DropDownWidth=Px(315);
                    LayoutAll();
                }
            } finally{
                ResumeLayout(true);
                if(oldBody!=null)oldBody.Dispose();
                if(oldBold!=null)oldBold.Dispose();
                if(oldLogo!=null)oldLogo.Dispose();
            }
        }
        protected override void OnHandleCreated(EventArgs e){
            base.OnHandleCreated(e);
            if(!built)return;
            try{
                int actual=(int)GetDpiForWindow(Handle);
                if(actual>0)ApplyDpi(actual,Screen.FromHandle(Handle).WorkingArea);
            }catch(EntryPointNotFoundException){}
        }
        protected override void WndProc(ref Message m){
            const int WM_DPICHANGED=0x02E0;
            if(m.Msg==WM_DPICHANGED && built && m.LParam!=IntPtr.Zero){
                var r=m.LParam;
                var suggested=Rectangle.FromLTRB(Marshal.ReadInt32(r,0),Marshal.ReadInt32(r,4),
                    Marshal.ReadInt32(r,8),Marshal.ReadInt32(r,12));
                var area=Screen.FromRectangle(suggested).WorkingArea;
                ApplyDpi(m.WParam.ToInt32()&65535,area);
                if(WindowState==FormWindowState.Normal)
                    SetBounds(suggested.X,suggested.Y,Math.Min(suggested.Width,area.Width),Math.Min(suggested.Height,area.Height));
                Invalidate(true);
                m.Result=IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }
    }
}
