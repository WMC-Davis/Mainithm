using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Mainithm
{
    internal sealed partial class MainWindow
    {
        // One pacing source for the whole window. Do not wait for the compositor
        // on the UI thread, raise system timer resolution or queue missed frames.
        FramePump frames;
        FrameTimer CreateFrameTimer(){
            if(frames==null)frames=new FramePump(this);
            return new FrameTimer(frames);
        }
        sealed class FrameTimer : IDisposable
        {
            readonly FramePump pump;
            internal event EventHandler Tick;
            internal bool Enabled {get;private set;}
            internal FrameTimer(FramePump pump){this.pump=pump;}
            internal void Start(){if(!Enabled){Enabled=true;pump.Add(this);}}
            internal void Stop(){if(Enabled){Enabled=false;pump.Remove(this);}}
            internal void Fire(){
                var callback=Tick;
                if(Enabled && callback!=null)callback(this,EventArgs.Empty);
            }
            public void Dispose(){Stop();Tick=null;}
        }
        sealed class FramePump : IDisposable
        {
            [DllImport("dwmapi.dll")] static extern int DwmFlush();
            [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CreateWaitableTimerEx(
                IntPtr attributes,string name,uint flags,uint access);
            [DllImport("kernel32.dll")] static extern bool SetWaitableTimer(IntPtr timer,ref long due,
                int period,IntPtr completion,IntPtr arg,bool resume);
            [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr obj,uint milliseconds);
            [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

            readonly MainWindow window;
            readonly List<FrameTimer> active=new List<FrameTimer>();
            readonly List<FrameTimer> dispatch=new List<FrameTimer>();
            readonly AutoResetEvent wake=new AutoResetEvent(false);
            readonly MethodInvoker render;
            Thread thread;
            bool queued;
            volatile bool done;

            internal FramePump(MainWindow window){
                this.window=window;render=Dispatch;
                window.HandleCreated+=Resume;
                window.Shown+=PlanPages;
            }
            // Child HWND creation dominates the first tab change, especially
            // for a populated editable combo. Let the first paint finish,
            // then spread creation across low-priority WM_TIMER messages.
            // The pages remain hidden. There is no recurring idle job.
            System.Windows.Forms.Timer prepare;
            Queue<Control> pending;
            void PlanPages(object sender,EventArgs e){
                window.Shown-=PlanPages;
                if(done || window.boards==null)return;
                prepare=new System.Windows.Forms.Timer{Interval=450};
                prepare.Tick+=PreparePages;
                prepare.Start();
            }
            void PreparePages(object sender,EventArgs e){
                if(done || window.closing || !window.Visible || window.motionTime.ElapsedMilliseconds>9000){
                    StopPreparing();return;
                }
                if(active.Count!=0 || window.motionTime.ElapsedMilliseconds<window.deferPreparationUntil ||
                   Control.MouseButtons!=MouseButtons.None ||
                   window.WindowState==FormWindowState.Minimized || !window.ContainsFocus)return;
                if(pending==null){
                    prepare.Interval=25;
                    pending=new Queue<Control>();
                    foreach(var page in window.boards)if(!page.Visible)pending.Enqueue(page);
                }
                long start=Stopwatch.GetTimestamp();
                while(pending.Count>0){
                    var c=pending.Dequeue();
                    if(c.IsDisposed || c.Visible)continue;
                    if(!c.IsHandleCreated){
                        // Reading Handle also installs the normal HandleCreated
                        // hooks for themed controls, without showing the page.
                        // On a resource-constrained machine, abandon optional
                        // work and leave remaining controls to normal Show().
                        try{if(c.Handle==IntPtr.Zero){StopPreparing();return;}}
                        catch(System.ComponentModel.Win32Exception){StopPreparing();return;}
                        catch(InvalidOperationException){StopPreparing();return;}
                    }
                    if(c.HasChildren)foreach(Control child in c.Controls)pending.Enqueue(child);
                    if(Stopwatch.GetTimestamp()-start>=Stopwatch.Frequency/500)return;
                }
                StopPreparing();
            }
            void StopPreparing(){
                if(prepare!=null){prepare.Dispose();prepare=null;}
                pending=null;
            }
            void Resume(object sender,EventArgs e){Request();}
            internal void Add(FrameTimer timer){if(done)return;active.Add(timer);Request();}
            internal void Remove(FrameTimer timer){active.Remove(timer);}
            void Request(){
                if(queued || active.Count==0 || done || !window.IsHandleCreated)return;
                queued=true;
                if(thread==null){
                    thread=new Thread(Run){IsBackground=true,Name="Mainithm UI pacing"};
                    thread.Start();
                }
                wake.Set();
            }
            void Dispatch(){
                if(done)return;
                try{
                    window.RecordFrame();
                    dispatch.AddRange(active);
                    foreach(var timer in dispatch)timer.Fire();
                }finally{
                    dispatch.Clear();queued=false;Request();
                }
            }
            void Run(){
                IntPtr fallback=IntPtr.Zero;
                try{
                    // Some remote sessions have no compositor clock. Use a
                    // private one-shot timer there, with no global clock changes.
                    try{fallback=CreateWaitableTimerEx(IntPtr.Zero,null,2,0x100002);}
                    catch(EntryPointNotFoundException){}
                    bool compositor=true;
                    var watch=Stopwatch.StartNew();
                    while(true){
                        wake.WaitOne();
                        if(done)break;
                        double start=watch.Elapsed.TotalMilliseconds;
                        if(compositor){
                            try{if(DwmFlush()<0)compositor=false;}
                            catch(DllNotFoundException){compositor=false;}
                            catch(EntryPointNotFoundException){compositor=false;}
                        }
                        double elapsed=watch.Elapsed.TotalMilliseconds;
                        if(!compositor || elapsed-start<2){
                            double remaining=1000.0/120-elapsed;
                            if(remaining>0.1){
                                long delay=-(long)(remaining*10000);
                                if(fallback!=IntPtr.Zero && SetWaitableTimer(fallback,ref delay,0,IntPtr.Zero,IntPtr.Zero,false))
                                    WaitForSingleObject(fallback,24);
                                else Thread.Sleep((int)Math.Ceiling(remaining));
                            }
                        }
                        if(done)break;
                        watch.Restart();
                        try{window.BeginInvoke(render);}
                        catch(InvalidOperationException){if(done)break;Thread.Sleep(40);wake.Set();}
                    }
                }finally{
                    if(fallback!=IntPtr.Zero)CloseHandle(fallback);
                    wake.Dispose();
                }
            }
            public void Dispose(){
                if(done)return;
                window.HandleCreated-=Resume;
                window.Shown-=PlanPages;
                StopPreparing();
                active.Clear();done=true;
                if(thread==null)wake.Dispose();
                else{try{wake.Set();}catch(ObjectDisposedException){}}
            }
        }

        [DllImport("user32.dll")]
        static extern bool RegisterTouchpadCapableThread(bool enable);
        [StructLayout(LayoutKind.Sequential)]
        struct InputSource {internal int Device,Origin;}
        [DllImport("user32.dll")]
        static extern bool GetCurrentInputMessageSource(out InputSource source);
        bool touchpadRegistered;
        void EnablePrecisionInput(){
            try{touchpadRegistered=RegisterTouchpadCapableThread(true);}
            catch(EntryPointNotFoundException){} // Older Windows only sends wheel deltas.
        }
        long deferPreparationUntil;
        bool BeginWheelInput(){
            deferPreparationUntil=motionTime.ElapsedMilliseconds+150;
            InputSource source;
            return touchpadRegistered && GetCurrentInputMessageSource(out source) && source.Device==0x10;
        }

        sealed class Axis
        {
            internal double Value,Goal;
            double origin,peak,start,duration;
            internal bool Running {get{return duration>0;}}
            double lastInput=Double.NegativeInfinity;
            bool precise;
            int latchedEdge;
            internal void Jump(double target){
                ResetGesture();Settle(target);
            }
            void Settle(double target){
                Value=Goal=target;duration=0;
            }
            void ResetGesture(){
                precise=false;latchedEdge=0;lastInput=Double.NegativeInfinity;
            }
            // Smooth detents only. The OS already supplies the touchpad's momentum.
            internal void Wheel(int delta,double step,int limit,double edge,double now,bool animate,bool touchpad){
                if(delta==0 || step==0 || limit<0)return;
                double gap=now-lastInput;
                if(gap<0 || gap>400){ResetGesture();gap=Double.PositiveInfinity;}
                lastInput=now;
                if(touchpad || delta%120!=0 || gap<=18)precise=true;
                Sample(now);
                int direction=Math.Sign(step);
                if(latchedEdge==direction){
                    if(!animate)Settle(Goal);
                    return;
                }
                bool reverse=latchedEdge!=0 || (Goal-Value)*step<0;
                latchedEdge=0;
                double basis=reverse?Math.Max(0,Math.Min(limit,Value)):Goal;
                double target=basis+step;
                double clamped=Math.Max(0,Math.Min(limit,target));
                if(!animate){Settle(clamped);return;}
                if(target!=clamped){
                    // Keep this latch past the final animation frame. Residual
                    // wheel messages can continue for much longer than the bounce.
                    latchedEdge=direction;
                    if(precise)Settle(clamped);
                    Begin(target,limit,edge,now,precise?62:83);
                }else if(precise || reverse)Settle(target);
                else Begin(target,limit,0,now,116);
            }
            internal void Move(double target,double limit,double edge,double now,double ms){
                ResetGesture();
                Begin(target,limit,edge,now,ms);
            }
            void Begin(double target,double limit,double edge,double now,double ms){
                Goal=Math.Max(0,Math.Min(limit,target));
                if(ms<=0){Settle(Goal);return;}
                double extra=target-Goal;
                peak=Goal;
                if(edge>0 && extra!=0)
                    peak+=Math.Sign(extra)*edge*Math.Max(.24,1-Math.Exp(-Math.Abs(extra)/(edge*2)));
                if(peak==Goal && Math.Abs(Value-Goal)<.5){Settle(Goal);return;}
                start=now;origin=Value;
                duration=extra!=0?Math.Min(90,ms):ms;
            }
            internal void Shift(double step,int limit,double edge,double now,double ms){
                Sample(now);
                double basis=Goal;
                if((Goal-Value)*step<0 && Math.Abs(Goal-Value)>1)
                    basis=Math.Max(0,Math.Min(limit,Value));
                Move(basis+step,limit,edge,now,ms);
            }
            internal void Sample(double now){
                if(!Running)return;
                double t=Math.Max(0,now-start);
                if(t<duration){
                    double tail=1-t/duration;
                    Value=peak+(origin-peak)*tail*tail*tail;
                }else if(peak!=Goal && t<duration+167){
                    double s=(t-duration)/167,tail=1-s;
                    Value=Goal+(peak-Goal)*tail*tail*tail*(1+3*s);
                }else Settle(Goal);
            }
        }
    }
}
