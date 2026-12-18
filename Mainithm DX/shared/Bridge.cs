using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Mainithm
{
    // Local, one launcher and one game per role. Publish data first, tag last.
    internal sealed class Bridge : IDisposable
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateFileMapping(IntPtr file, IntPtr attrs, int access, int hi, int size, string name);
        [DllImport("kernel32.dll")] static extern IntPtr MapViewOfFile(IntPtr h, int mask, int hi, int lo, UIntPtr size);
        [DllImport("kernel32.dll")] static extern bool UnmapViewOfFile(IntPtr p);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] internal static extern bool QueryPerformanceCounter(out long count);
        [DllImport("kernel32.dll")] internal static extern bool QueryPerformanceFrequency(out long frequency);
        [DllImport("kernel32.dll")] internal static extern int GetTickCount();

        internal const int Beat=0, Stage=1, Arm=2, Mai1=3, Mai2=4, Commit=5, Target=6,
            Pid=8, Plugin=9, Request=10, Music=11, Ready=12, Done=13, Result=14, Actual=15,
            AudioTag=17, Audio=18, Observed=20, Card=21, Room=22, Owner=23, ChuId=24, Go=25, ForRoom=26,
            View=27, ViewTick=28, Focus=29, Kind=30, UiBeat=31;
        internal const int Mode=32, Pos=33, Frame=34, RenderStatus=35, Revision=36,
            Width=37, Height=38, Painted=39, SongId=40, DrawId=41, DrawTime=42,
            SlideFrom=43, SlideTo=44, SlideAt=45, NativeBar=46, ArtX=47,ArtY=48,ArtScale=49, CutId=50;
        // Indices 64 and above hold sprite data. Options follow the availability table.
        internal const int ManualRoom=1320100, DetailFlags=1320101, PhoneMaster=1320102;
        internal const int ClockStamp=1320103, ClockFps=1320104, ClockUnity=1320105, ClockNative=1320106, ClockScale=1320107;
        // The last availability ID ends at 1320033. Keep the V14 layout and
        // its 5,300,000-byte mapping unchanged. All additions use unused words.
        internal const int ClockUnscaled=1320108,ClockTarget=1320109,ClockVSync=1320110,
            ClockFrame95=1320111,ClockFrameMax=1320112,ClockFixed=1320113,ClockUpdates=1320114;
        const int ClockRevision=1320115;
        // Keep offsets in sync with chunithm/Link.c. A single game thread
        // publishes each record. Readers ignore old, partial or torn samples.
        const int GateRevision=1320120,GateTag=1320121,GateResult=1320122,GateStamp=1320123,
            GateReady=1320124,GateTarget=1320126,GateActual=1320128,GateAudio=1320130;
        const int PhoneRevision=1320132,SampleSeq=1320133,SampleId=1320134,SampleAsk=1320135,
            SampleResult=1320136,SampleStamp=1320137;

        internal sealed class ClockReading {
            internal int Stamp,Fps,Unity,Native,Scale,Unscaled,Target,VSync,Frame95,FrameMax,Fixed,Updates;
        }
        internal sealed class GateSample {
            internal int Tag,Result,Stamp;
            internal long Ready,Target,Actual,Audio; // local QPC ticks, 0 if not observed
        }
        internal sealed class PhoneSample {
            internal int Seq,Id,Ask,Result,Stamp;
        }
        internal void ResetDiagnostics(){
            this[ClockRevision]=this[GateRevision]=this[PhoneRevision]=0;
            this[ClockStamp]=0;
        }
        int BeginSample(int field){
            int version=unchecked((this[field]&~1)+1);
            if(version==-1)version=1;
            this[field]=version;
            System.Threading.Thread.MemoryBarrier();
            return version+1;
        }
        internal ClockReading ReadClock(){
            int seq=this[ClockRevision];
            if(seq==0 || (seq&1)!=0)return null;
            var value=new ClockReading{Stamp=this[ClockStamp],Fps=this[ClockFps],Unity=this[ClockUnity],
                Native=this[ClockNative],Scale=this[ClockScale],Unscaled=this[ClockUnscaled],
                Target=this[ClockTarget],VSync=this[ClockVSync],Frame95=this[ClockFrame95],
                FrameMax=this[ClockFrameMax],Fixed=this[ClockFixed],Updates=this[ClockUpdates]};
            System.Threading.Thread.MemoryBarrier();
            return this[ClockRevision]==seq?value:null;
        }
        internal GateSample ReadGate(){
            int seq=this[GateRevision];
            if(seq==0 || (seq&1)!=0)return null;
            var value=new GateSample{Tag=this[GateTag],Stamp=this[GateStamp],Result=this[GateResult],
                Ready=Read64(GateReady),Target=Read64(GateTarget),Actual=Read64(GateActual),Audio=Read64(GateAudio)};
            System.Threading.Thread.MemoryBarrier();
            return this[GateRevision]==seq?value:null;
        }
        internal PhoneSample ReadPhone(){
            int seq=this[PhoneRevision];
            if(seq==0 || (seq&1)!=0)return null;
            var value=new PhoneSample{Seq=this[SampleSeq],Id=this[SampleId],Ask=this[SampleAsk],
                Stamp=this[SampleStamp],Result=this[SampleResult]};
            System.Threading.Thread.MemoryBarrier();
            return this[PhoneRevision]==seq?value:null;
        }
        internal void PublishGate(int tag,int result,long ready,long actual){
            if(tag==0)return;
            int version=BeginSample(GateRevision);
            this[GateTag]=tag;this[GateResult]=result;this[GateStamp]=GetTickCount();
            Put64(GateReady,ready);Put64(GateTarget,this[Commit]==tag?Read64(Target):0);
            Put64(GateActual,actual);Put64(GateAudio,0);
            this[GateRevision]=version;
        }
        internal void PublishAudio(int tag,long value){
            if(tag==0 || this[GateTag]!=tag || this[GateResult]!=0 || this[GateRevision]==0)return;
            int version=BeginSample(GateRevision);
            Put64(GateAudio,value);
            this[GateRevision]=version;
        }
        internal void PublishPhone(int seq,int result){
            int id=this[PhoneId],ask=this[PhoneAsk];
            if(seq<=0 || this[PhoneSeq]!=seq)return;
            int version=BeginSample(PhoneRevision);
            this[SampleSeq]=seq;this[SampleId]=id;this[SampleAsk]=ask;
            this[SampleResult]=result;this[SampleStamp]=GetTickCount();
            this[PhoneRevision]=version;
        }

        // One sample per LateUpdate. Only publish after five continuous
        // seconds of selection. Histogram bins are 100 us, not frame counts.
        internal sealed class ClockSample {
            readonly int[] bins=new int[2501];
            long first,last;
            int frames,updates,peak;
            double unity,unscaled,native;
            internal void Reset(){frames=0;}
            internal void Record(Bridge pipe,int now,float dt,long nativeDelta,float scale){
                RecordAt(pipe,now,(long)(uint)now*1000,1000000,dt,nativeDelta,scale,dt,0,0,0,1);
            }
            internal void RecordAt(Bridge pipe,int now,long counter,long hz,float dt,long nativeDelta,
                float scale,float rawDelta,int target,int sync,float fixedStep,int calls){
                if(hz<=0)return;
                long delta=counter-last;
                last=counter;
                if(frames==0 || delta<=0 || delta>hz/4 || nativeDelta<0){
                    frames=1;first=counter;unity=unscaled=native=0;peak=updates=0;
                    Array.Clear(bins,0,bins.Length);return;
                }
                int us=(int)Math.Round(delta*1000000.0/hz);
                peak=Math.Max(peak,us);bins[(us+50)/100]++;
                frames++;updates+=calls;unity+=dt;unscaled+=rawDelta;native+=nativeDelta;
                double seconds=(counter-first)/(double)hz;
                if(seconds<5)return;
                int rank=(int)Math.Ceiling((frames-1)*.95),p95=0;
                while(p95<bins.Length-1 && (rank-=bins[p95])>0)p95++;
                int version=pipe.BeginSample(ClockRevision);
                pipe[ClockFps]=(int)Math.Round((frames-1)/seconds);
                pipe[ClockUpdates]=(int)Math.Round(updates/seconds);
                pipe[ClockUnity]=(int)Math.Round(unity*1000/seconds);
                pipe[ClockUnscaled]=(int)Math.Round(unscaled*1000/seconds);
                pipe[ClockNative]=(int)Math.Round(native/seconds);
                pipe[ClockScale]=(int)Math.Round(scale*1000.0);
                pipe[ClockTarget]=target;pipe[ClockVSync]=sync;
                pipe[ClockFixed]=(int)Math.Round(fixedStep*1000000.0);
                pipe[ClockFrame95]=p95*100;pipe[ClockFrameMax]=peak;
                pipe[ClockStamp]=now;
                pipe[ClockRevision]=version;
                frames=0;
            }
        }
        const int Capacity=5300000;
        // Independent of room lifetime. The launcher owns a positive command
        // tag, and the game acknowledges the same tag after consuming it.
        internal const int PhoneBeat=51,PhoneSeq=52,PhoneId=53,PhoneAsk=54,PhoneAck=55,PhoneResult=56,
            GameBeat=57,GameSession=58,GameTrack=59,GameLimit=60,GamePage=61,GamePlayer=62,PhonePlayer=63;
        const int Names=1280000, PolicyTag=1280032, PolicyCount=1280033, PolicyIds=1280034, MaxIds=40000;
        internal void SetPlayerName(int player,string value) {
            if((uint)player>=2)return;
            value=value??"";
            int offset=4*(Names+16*player);
            int length=Math.Min(31,value.Length);
            for(int i=0;i<length;i++)Marshal.WriteInt16(ptr,offset+i*2,unchecked((short)value[i]));
            Marshal.WriteInt16(ptr,offset+length*2,0);
            System.Threading.Thread.MemoryBarrier();
        }
        internal string GetPlayerName(int player) {
            if((uint)player>=2)return "";
            var v=Marshal.PtrToStringUni(IntPtr.Add(ptr,4*(Names+16*player)),32);
            int z=v.IndexOf('\0');
            return z<0?"":v.Substring(0,z);
        }
        internal void SetAvailability(int[] ids) {
            if(ids!=null && ids.Length>MaxIds) throw new ArgumentOutOfRangeException("ids");
            int seq=unchecked((this[PolicyTag]&~1)+1);
            this[PolicyTag]=seq;
            System.Threading.Thread.MemoryBarrier();
            if(ids!=null)Marshal.Copy(ids,0,IntPtr.Add(ptr,PolicyIds*4),ids.Length);
            this[PolicyCount]=ids==null?-1:ids.Length;
            this[PolicyTag]=unchecked(seq+1);
        }
        internal int[] ReadAvailability(ref int revision,out bool changed) {
            changed=false;
            int seq=this[PolicyTag];
            if(seq==revision || (seq&1)!=0 || seq==0)return null;
            int count=this[PolicyCount];
            if(count < -1 || count>MaxIds)return null;
            int[] ids=count<0?null:new int[count];
            if(count>0)Marshal.Copy(IntPtr.Add(ptr,PolicyIds*4),ids,0,count);
            System.Threading.Thread.MemoryBarrier();
            if(seq!=this[PolicyTag])return null;
            revision=seq;changed=true;
            return ids;
        }
        internal void Publish(byte[] bytes,int w,int h,int mode,int id,int x=0,int y=0,int scale=100)
        {
            if(w<=0 || h<=0 || w>1024 || h>640 || bytes.Length!=4*w*h) throw new ArgumentException();
            int seq=unchecked((this[Revision]&~1)+1);
            this[Revision]=seq;
            System.Threading.Thread.MemoryBarrier();
            Marshal.Copy(bytes,0,IntPtr.Add(ptr,256),bytes.Length);
            this[ArtX]=x;this[ArtY]=y;this[ArtScale]=scale;
            this[Width]=w;this[Height]=h;this[Painted]=mode;this[DrawId]=id;
            this[Revision]=unchecked(seq+1);
        }
        // The two cabinets have separate mappings. Mai uses the pixel area
        // for eight cards. A generation protects the whole atlas.
        internal const int MaiSlots=9, MaiSide=350, MaiBytes=MaiSide*MaiSide*4, MaiStride=16+MaiBytes;
        internal int MaiRevision {get{return this[Painted]==0?0:this[Revision];}}
        internal void PublishMai(byte[] atlas)
        {
            if(atlas!=null && atlas.Length!=MaiSlots*MaiStride) throw new ArgumentException();
            int seq=unchecked((this[Revision]&~1)+1);
            this[Revision]=seq;
            System.Threading.Thread.MemoryBarrier();
            if(atlas!=null) Marshal.Copy(atlas,0,IntPtr.Add(ptr,256),atlas.Length);
            this[Painted]=atlas==null?0:1;
            this[Revision]=unchecked(seq+1);
        }
        internal bool ReadMai(int revision,int slot,byte[] rgba,out int x,out int y,out int scale)
        {
            x=y=0;scale=100;
            if((uint)slot>=MaiSlots || rgba==null || rgba.Length!=MaiBytes || revision==0 ||
               (revision&1)!=0 || MaiRevision!=revision || this[Painted]!=1) return false;
            int at=256+slot*MaiStride;
            if(Marshal.ReadInt32(ptr,at)!=1)return false;
            x=Marshal.ReadInt32(ptr,at+4);y=Marshal.ReadInt32(ptr,at+8);
            scale=Marshal.ReadInt32(ptr,at+12);
            if(scale<25 || scale>200 || x<-1080 || x>1080 || y<-1080 || y>1080) return false;
            Marshal.Copy(IntPtr.Add(ptr,at+16),rgba,0,rgba.Length);
            System.Threading.Thread.MemoryBarrier();
            return MaiRevision==revision;
        }
        internal const int Cancel=-1, Join=-2, Start=-3, Unready=-4;
        internal void RequestAction(int command)
        {
            this[ForRoom]=command>0 ? 0 : this[Room];
            this[Music]=command;
            this[Request]=unchecked(this[Request]+1);
        }
        readonly IntPtr handle;
        IntPtr ptr;
#if TEST_HOST
        internal IntPtr TestPointer {get{return ptr;}}
#endif
        internal Bridge(bool mai, string suffix = "")
        {
            int capacity=Capacity;
            handle = CreateFileMapping(new IntPtr(-1),IntPtr.Zero,4,0,capacity,
                @"Local\MainithmV14_" + (mai ? "Mai" : "Chu") + suffix);
            if (handle != IntPtr.Zero) ptr = MapViewOfFile(handle,6,0,0,(UIntPtr)capacity);
            if (ptr == IntPtr.Zero)
            {
                int e = Marshal.GetLastWin32Error();
                Dispose();
                throw new System.ComponentModel.Win32Exception(e);
            }
        }
        internal int this[int i]
        {
            get { int v = Marshal.ReadInt32(ptr,i*4); System.Threading.Thread.MemoryBarrier(); return v; }
            set { System.Threading.Thread.MemoryBarrier(); Marshal.WriteInt32(ptr,i*4,value); }
        }
        internal void Put64(int i, long value) { Marshal.WriteInt64(ptr,i*4,value); }
        internal long Read64(int i) { return Marshal.ReadInt64(ptr,i*4); }
        internal static long Counter { get { long v; QueryPerformanceCounter(out v); return v; } }
        internal bool Live { get { return (uint)(GetTickCount() - this[Beat]) < 1500U && this[Stage] > 0; } }
        internal void Clear()
        {
            this[CutId]=0; this[Go]=0; this[Room]=0; this[ManualRoom]=0; this[Owner]=0; this[Arm]=0; this[Commit]=0; this[Stage]=0; this[Beat]=0;
        }
        public void Dispose()
        {
            if(ptr!=IntPtr.Zero) UnmapViewOfFile(ptr);
            if(handle!=IntPtr.Zero) CloseHandle(handle);
            ptr=IntPtr.Zero;
        }
    }
}
