using System;
using System.Drawing;
using System.Diagnostics;
using System.Windows.Forms;

namespace Mainithm
{
    internal sealed partial class MainWindow
    {
        static void CheckGestures(){
            foreach(int sign in new[]{1,-1}){
                foreach(int delta in new[]{7,120}){
                    var axis=new Axis();
                    const int extent=1200;
                    int edge=sign>0?extent:0;
                    axis.Jump(edge-sign*12);
                    int peaks=0;
                    double last=0;
                    bool rising=false;
                    for(int ms=0;ms<=1440;ms+=8){
                        int amount=ms<100?delta:Math.Max(1,delta*100/ms);
                        axis.Wheel(-amount*sign,amount*sign,extent,16,ms,true,false);
                        double extra=(axis.Value-edge)*sign;
                        if(extra>last && !rising){rising=true;peaks++;}
                        if(extra<last)rising=false;
                        if(extra>16 || axis.Goal<0 || axis.Goal>extent)throw new Exception("Overscroll limit");
                        last=extra;
                    }
                    if(peaks!=1 || axis.Running || axis.Value!=edge)
                        throw new Exception("Repeated edge animation "+sign+" / "+delta+" / "+peaks);
                    axis.Wheel(-sign*10,sign*10,extent,16,2000,true,true);
                    axis.Sample(2040);
                    if(!axis.Running || (axis.Value-edge)*sign<=0)throw new Exception("New gesture blocked");
                    axis.Wheel(sign*4,-sign*4,extent,16,2042,true,true);
                    if(axis.Value!=edge-sign*4 || axis.Running)throw new Exception("Edge reversal not immediate");
                }
            }
            var a=new Axis();
            a.Jump(420);
            for(int i=0;i<48;i++){
                a.Wheel(-1,.75,1200,16,i*9,true,false);
                if(a.Running || a.Value!=420+(i+1)*.75)throw new Exception("Precision debt");
            }
            a.Wheel(120,-90,1200,16,500,true,false);
            if(a.Running || a.Value!=366)throw new Exception("Mixed precision stream");
            a.Wheel(-120,90,1200,16,1500,true,false);
            a.Sample(1532);
            if(!a.Running || a.Value<=366 || a.Value>=456)throw new Exception("Wheel interpolation");
            a.Sample(1800);
            a.Wheel(-120,90,1200,16,2500,true,true);
            if(a.Running || a.Value!=546)throw new Exception("Touchpad detent");
            a.Wheel(-120,999,1200,16,3000,false,false);
            if(a.Running || a.Value!=1200)throw new Exception("Reduced motion scroll");
            Console.WriteLine("PASS gesture latch, decaying momentum, subpixel input, immediate reversal, discrete wheel and reduced motion");
        }


        sealed partial class LocalSongs {
            internal void CheckStream(){
                int lines=SystemInformation.MouseWheelScrollLines;
                if(lines==0)return;
                LoadPaintFixture(64);
                try{
                    foreach(int interval in new[]{8,16}){
                        scroll.Jump(0);PresentOffset();Refresh();
                        int paints=0,last=0;
                        PaintEventHandler painted=delegate{
                            if(offset!=last){paints++;last=offset;}
                        };
                        Paint+=painted;
                        try{
                            const int count=48,delta=7;
                            var time=Stopwatch.StartNew();
                            for(int i=0;i<count;i++){
                                while(time.Elapsed.TotalMilliseconds<i*interval)Application.DoEvents();
                                OnMouseWheel(new HandledMouseEventArgs(MouseButtons.None,0,X(50),X(55),-delta));
                                Application.DoEvents();
                            }
                            Update();
                            double step=lines<0?Height:Math.Min(Height,RowHeight*lines/3.0);
                            double target=step*delta*count/SystemInformation.MouseWheelScrollDelta;
                            Console.WriteLine("Local {0}ms precision stream: {1}/{2} distinct offsets painted, final {3}px",interval,paints,count,last);
                            if(paints<2 || last!=offset || Math.Abs(last-target)>.51 || scroll.Running)
                                throw new Exception("Dropped precision input or delayed local paint");
                        }finally{Paint-=painted;}
                    }
                }finally{ClearCovers();ResetRows(new LocalRow[0][]);}
            }
        }

        internal static void CheckMotionWindow(){
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using(var f=new MainWindow()){
                f.scanning=true;
                f.ShowInTaskbar=false;
                f.StartPosition=FormStartPosition.Manual;
                f.Location=new Point(SystemInformation.VirtualScreen.Left-6000,SystemInformation.VirtualScreen.Top);
                f.Show();Application.DoEvents();f.timer.Stop();
                f.ApplyDpi(144,new Rectangle(0,0,3840,2160));
                f.ClientSize=new Size(f.Px(1096),f.Px(738));
                f.Go(3);f.FinishMotion();
                f.dark.Checked=false;f.EndThemeTransition();
                f.viewport.AutoScrollPosition=new Point(0,125);
                f.logBox.Text="Mainithm";
                if(f.MotionEnabled){
                    f.Go(4);f.FinishMotion();f.songList.CheckStream();
                    f.Go(1);f.FinishMotion();
                    int pulses=0, gridFrames=0;
                    var clock=Stopwatch.StartNew();
                    var pulse=f.CreateFrameTimer();
                    pulse.Tick+=delegate{pulses++;};
                    pulse.Start();
                    f.grid.Paint+=delegate{gridFrames++;};
                    int next=0;
                    while(clock.ElapsedMilliseconds<900){
                        if(clock.ElapsedMilliseconds>=next && next<640){
                            SendMessage(f.grid.Handle,0x20a,new IntPtr(-120<<16),null);
                            next+=80;
                        }
                        Application.DoEvents();
                    }
                    pulse.Dispose();
                    Console.WriteLine("Pacing pulses {0}, grid paint events {1} over {2}ms",pulses,gridFrames,clock.ElapsedMilliseconds);
                    if(pulses<1)throw new Exception("No motion pulse");
                    f.Go(3);f.FinishMotion();
                    f.viewport.AutoScrollPosition=new Point(0,Int32.MaxValue);
                    Application.DoEvents();
                    int furthest=0,positions=0,peaks=0,last=0;
                    bool rising=false;
                    EventHandler measure=delegate{
                        int value=f.viewport.Height-f.pageDev.Bottom;
                        if(value>last && !rising){peaks++;rising=true;}
                        if(value<last)rising=false;
                        furthest=Math.Max(furthest,value);last=value;positions++;
                    };
                    f.pageDev.LocationChanged+=measure;
                    clock.Restart();
                    f.viewport.Wheel(-120);
                    while(clock.ElapsedMilliseconds<600){
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(1);
                    }
                    f.pageDev.LocationChanged-=measure;
                    if(peaks>1 || furthest>f.Px(16))throw new Exception("Repeated or oversized rebound");
                    if(f.pageDev.Bottom!=f.viewport.Height || (SystemInformation.MouseWheelScrollLines!=0 && furthest==0))
                        throw new Exception("Page edge motion "+furthest+" / "+f.pageDev.Bottom);
                    Console.WriteLine("PASS test window page rebound: "+furthest+"px, "+positions+" positions, settled exactly at bottom");
                }
                f.viewport.AutoScrollPosition=new Point(0,125);
                int reversals=0;
                for(int i=0;i<7;i++){
                    f.dark.Checked=!f.dark.Checked;
                    var watch=Stopwatch.StartNew();
                    do{Application.DoEvents();System.Threading.Thread.Sleep(6);}while(watch.ElapsedMilliseconds<(i==6?640:105));
                    if(i<6 && f.transition!=null)reversals++;
                }
                if(f.transition!=null || f.themeTimer.Enabled || f.palette!=f.midnight || f.viewport.AutoScrollPosition.Y!=-125)
                    throw new Exception("unfinished transition");
                Console.WriteLine("PASS rapid reversal "+reversals+" interrupted theme transitions, scroll and final colour preserved");
                f.Go(0);f.Go(3);f.Go(2);f.Go(1);f.Go(3);
                var sw=Stopwatch.StartNew();
                do{Application.DoEvents();System.Threading.Thread.Sleep(5);}while(sw.ElapsedMilliseconds<600);
                if(f.changes.Count!=0 || f.motionTimer.Enabled || f.pageDev.Top!=0 || f.current!=3)
                    throw new Exception("unfinished page animation");
                Console.WriteLine("PASS interrupted navigation, animation timer idle");
            }
        }

        void CheckThemeFrames(){
            if(transition==null || Icon==null)return;
            // The rising circle must reveal the toggle's surroundings before
            // the opposite corner, including when printing into a memory DC.
            var near=new Point(Px(3),dark.Top+dark.Height/2);
            var far=new Point(ClientSize.Width-2,Px(3));
            Color a,b;
            transition.Progress=0;
            using(var frame=ThemeSnapshot(true))a=frame.GetPixel(far.X,far.Y);
            transition.Progress=1;
            using(var frame=ThemeSnapshot(true))b=frame.GetPixel(near.X,near.Y);
            transition.Progress=.35f;
            using(var frame=ThemeSnapshot(true)){
                if(frame.GetPixel(near.X,near.Y)!=b || frame.GetPixel(far.X,far.Y)!=a)
                    throw new Exception("Theme reveal clip changed outside its radius");
            }
            int d=Px(33),x=compact?(rail.Width-d)/2:Px(19),y=Px(22);
            var logoImage=RailLogo();
            foreach(float t in new[]{0f,.35f,.68f,1f}){
                transition.Progress=t;
                using(var frame=ThemeSnapshot()){
                    int checkedPixels=0;
                    for(int j=0;j<d;j+=2)
                        for(int i=0;i<d;i+=2){
                            Color expected=logoImage.GetPixel(i,j);
                            if(expected.A!=255)continue;
                            Color actual=frame.GetPixel(x+i,y+j);
                            if(Math.Abs(expected.R-actual.R)+Math.Abs(expected.G-actual.G)+
                                Math.Abs(expected.B-actual.B)>6)
                                throw new Exception("Logo changed during theme reveal at "+density+" dpi, "+t+", "+i+","+j);
                            checkedPixels++;
                        }
                    if(checkedPixels<10)throw new Exception("Empty logo");
                }
            }
        }
    }
}
