using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Forms;

namespace Mainithm
{
    internal sealed partial class MainWindow
    {
        // Hover, checked, pressed and navigation are independent. A reversal
        // starts at the visible value, not the previous endpoint.
        sealed class Tween {
            internal Control Target;
            internal int Channel;
            internal float From,Value,Goal;
            internal double Start,Duration;
        }
        readonly List<Tween> changes=new List<Tween>();
        FrameTimer motionTimer;
        readonly Stopwatch motionTime=Stopwatch.StartNew();
        // Fluent entry curve cubic-bezier(0, 0, 0, 1).
        static double EnterEase(double time){
            double u=Math.Pow(Math.Min(1,Math.Max(0,time)),1.0/3);
            return u*u*(3-2*u);
        }
        bool MotionEnabled {
            get{return ready && Visible && !closing && WindowState!=FormWindowState.Minimized &&
                SystemInformation.IsMenuAnimationEnabled && !SystemInformation.HighContrast;}
        }
        float MotionValue(Control target,bool active,int channel=0){
            foreach(var t in changes)
                if(t.Target==target && t.Channel==channel)return t.Value;
            return active?1:0;
        }
        void Animate(Control target,bool active,int channel=0){
            if(target.IsDisposed || closing)return;
            float goal=active?1:0;
            Tween prior=null;
            foreach(var t in changes)if(t.Target==target && t.Channel==channel){prior=t;break;}
            if(!target.Visible || !MotionEnabled || !target.Enabled){
                if(prior!=null)changes.Remove(prior);
                target.Invalidate();return;
            }
            if(prior!=null && prior.Goal==goal)return;
            if(prior==null){
                prior=new Tween{Target=target,Channel=channel,Value=1-goal};
                changes.Add(prior);
            }
            prior.Goal=goal;prior.From=prior.Value;
            prior.Start=motionTime.Elapsed.TotalMilliseconds;
            prior.Duration=(channel==2 && active?83:channel==3?250:167)*
                (.45+.55*Math.Abs(prior.From-goal));
            motionTimer.Start();
        }
        bool markerMoving;
        double markerStart,markerOrigin;
        float markerY;
        void MoveMarker(Control previous){
            markerOrigin=markerMoving?markerY:previous.Top+previous.Height/2f;
            markerY=(float)markerOrigin;
            markerStart=motionTime.Elapsed.TotalMilliseconds;
            markerMoving=MotionEnabled;
            if(markerMoving)motionTimer.Start();
        }
        void AdvanceMotion(object sender,EventArgs e){
            double now=motionTime.Elapsed.TotalMilliseconds;
            for(int i=changes.Count-1;i>=0;i--){
                var t=changes[i];
                if(t.Target.IsDisposed || !t.Target.Visible){changes.RemoveAt(i);continue;}
                float k=(float)Math.Min(1,(now-t.Start)/t.Duration);
                float ease=t.Channel==1?k*k*(3-2*k):1-(1-k)*(1-k)*(1-k);
                t.Value=t.From+(t.Goal-t.From)*ease;
                if(k>=1)changes.RemoveAt(i);
                t.Target.Invalidate();
            }
            if(markerMoving){
                double t=Math.Min(1,(now-markerStart)/250);
                double dest=links[current].Top+links[current].Height/2f;
                markerY=(float)(dest+(markerOrigin-dest)*Math.Pow(1-t,3)*(1+2*t));
                markerMoving=t<1;
                rail.Invalidate(new System.Drawing.Rectangle(0,0,Px(11),rail.Height));
            }
            if(changes.Count==0 && !markerMoving)motionTimer.Stop();
        }
        void FinishMotion(){
            motionTimer.Stop();
            markerMoving=false;rail.Invalidate();
            foreach(var t in changes)if(!t.Target.IsDisposed)t.Target.Invalidate();
            changes.Clear();
            viewport.FinishScroll();grid.FinishScroll();songList.FinishScroll();
        }
    }
}
