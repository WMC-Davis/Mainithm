using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace Mainithm
{
    internal sealed partial class MainWindow
    {
        readonly Stopwatch bootWatch=Stopwatch.StartNew();
        long startupMs,previousDispatch,previousPoll,updateAt,frameAt,noticeUntil;
        readonly int[] frameBuckets=new int[251];
        int frameCount,frameWorst,lastPage=-1,lastFlags=-1;
        const int diagnosticSpace=216;
        Panel bench;
        Label benchTitle,benchNote;
        readonly Label[] readings=new Label[6];
        Button benchMark,benchExport,benchFolder;
        bool exporting;
        string notice="";
        CabinetProbe probe;
        Bridge diagnostics;
        string DiagnosticFolder{get{return Path.Combine(dir,"Diagnostics");}}

        Label BenchLabel(string id,string text,Font font,string tag,int x,int y,int w,int h){
            var l=new Label{Name=id,Text=text,Tag=tag,Font=font,AutoEllipsis=true,
                TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false,Bounds=new Rectangle(x,y,w,h)};
            bench.Controls.Add(l);return l;
        }
        void PrepareBench(){
            bench=new Panel{Name="diagnostics",Tag="card",Bounds=new Rectangle(32,572,832,200),TabIndex=18,
                Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right};
            benchTitle=BenchLabel("benchTitle","实机诊断",logPanelTitle.Font,"",24,17,290,31);
            benchMark=PageButton("benchMark","标记问题","tinted",0);
            benchExport=PageButton("benchExport","一键导出","primary",1);
            benchFolder=PageButton("benchFolder","打开目录","link",2);
            benchMark.SetBounds(536,14,126,38);benchExport.SetBounds(674,14,134,38);
            benchFolder.SetBounds(696,149,112,34);
            benchMark.Anchor=benchExport.Anchor=benchFolder.Anchor=AnchorStyles.Right|AnchorStyles.Top;
            bench.Controls.AddRange(new Control[]{benchMark,benchExport,benchFolder});
            string[] titles={"选曲动画","拼机同步","手机选曲"};
            for(int i=0;i<3;i++){
                readings[i]=BenchLabel("metric"+i,titles[i],styleLabel.Font,"muted",24+260*i,68,250,24);
                readings[i+3]=BenchLabel("reading"+i,"",styleLabel.Font,"",24+260*i,96,250,32);
            }
            benchNote=BenchLabel("benchNote","",styleLabel.Font,"muted",24,149,645,34);
            benchNote.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            pageDev.Controls.Add(bench);
            Bind(benchMark,delegate{
                DiagnosticLog.Add("mark",new{tag=link==null?0:link.Current,page=current});
                ShowBenchNote("已标记   "+DateTime.Now.ToString("HH:mm:ss"));
            });
            Bind(benchExport,ExportDiagnostics);
            Bind(benchFolder,delegate{
                Directory.CreateDirectory(DiagnosticFolder);
                Process.Start("explorer.exe","\""+DiagnosticFolder+"\"");
            });
        }
        void PlaceReading(Control child,ref int x,ref int w){
            int index=Array.IndexOf(readings,child as Label);
            if(index<0)return;
            int width=bench.ClientSize.Width-Px(48);
            int col=index%3;
            int from=col==0?0:col==1?width*39/100:width*76/100;
            int to=col==0?width*39/100:col==1?width*76/100:width;
            x=Px(24)+from;w=to-from-Px(6);
        }
        void ShowBenchNote(string text){
            notice=text;noticeUntil=Clock.Now+7000000;
            benchNote.Text=text;tip.SetToolTip(benchNote,text);
        }
        void StartDiagnostics(){
            if(diagnostics!=null){diagnostics.Dispose();diagnostics=null;}
            probe=new CabinetProbe(Mai);lastFlags=-1;lastPage=-1;updateAt=0;noticeUntil=0;
            previousDispatch=previousPoll=frameAt=frameCount=frameWorst=0;
            Array.Clear(frameBuckets,0,frameBuckets.Length);
            DiagnosticLog.Reset(true);
#if !TEST_HOST
            try{diagnostics=new Bridge(Mai);}
            catch(System.ComponentModel.Win32Exception){ShowBenchNote("无法读取游戏状态，仍可记录启动器事件");}
#endif
        }
        void StopDiagnostics(){
            if(diagnostics!=null){diagnostics.Dispose();diagnostics=null;}
            DiagnosticLog.Reset(false);
        }
        void RecordFrame(){
            long now=Clock.Now,gap=now-previousDispatch;
            previousDispatch=now;
            if(gap<1 || gap>250000)return;
            int bucket=(int)((gap+999)/1000);
            frameBuckets[bucket]++;frameCount++;frameWorst=Math.Max(bucket,frameWorst);
        }
        void FlushFrames(long now){
            frameAt=now;
            if(frameCount==0)return;
            int count=0,p95=0;
            for(int i=0;i<frameBuckets.Length;i++){
                count+=frameBuckets[i];
                if(count*100>=frameCount*95){p95=i;break;}
            }
            DiagnosticLog.Add("ui",new{count=frameCount,p95Ms=p95,maxMs=frameWorst,page=current});
            Array.Clear(frameBuckets,0,frameBuckets.Length);frameCount=frameWorst=0;
        }
        void SyncDiagnostics(bool unlocked,bool online){
            if(probe==null)return;
            long now=Clock.Now;
            if(previousPoll!=0 && now-previousPoll>160000)
                DiagnosticLog.Add("ui_gap",new{ms=(now-previousPoll)/1000,page=current});
            previousPoll=now;
            if(lastPage!=current){
                lastPage=current;
                DiagnosticLog.Add("page",new{page=current});
            }
            if(now-frameAt>=5000000)FlushFrames(now);
            benchExport.Enabled=unlocked && !exporting;
            benchFolder.Enabled=benchMark.Enabled=unlocked;
            int flags=(Listen?1:0)|(online?2:0)|(phone!=null?4:0)|(admin.AllowJump?8:0)|(admin.RequireCode?16:0);
            if(flags!=lastFlags){
                lastFlags=flags;
                DiagnosticLog.Add("state",new{host=Listen,online,phone=phone!=null,allowJump=admin.AllowJump,code=admin.RequireCode});
            }
            if(now<updateAt)return;
            updateAt=now+200000;
            if(diagnostics!=null)probe.Sample(diagnostics,Bridge.GetTickCount());
            if(current!=3)return;
            readings[3].Text=probe.ClockText;
            readings[4].Text=probe.AudioText;
            readings[5].Text=phone==null?"助手未开启":DiagnosticLog.LastPhone??probe.PhoneText;
            if(now>=noticeUntil){
                string next=!unlocked?"解锁后可以导出诊断包":
                    "保留最近 30 分钟的记录，双机测试请分别导出同一局";
                if(benchNote.Text!=next){benchNote.Text=next;tip.SetToolTip(benchNote,next);}
            }
        }
        void ExportDiagnostics(){
            if(!CanManage || exporting || probe==null)return;
            if(diagnostics!=null)probe.Sample(diagnostics,Bridge.GetTickCount());
            FlushFrames(Clock.Now);
            var data=DiagnosticLog.Snapshot(Mai,Listen,(int)trim.Value,density,phone!=null,link!=null && link.Connected,
                admin.RequireCode,admin.AllowJump,startupMs,probe.ClockText,probe.AudioText,DiagnosticLog.LastPhone??probe.PhoneText);
            string folder=DiagnosticFolder;
            exporting=true;benchExport.Enabled=false;ShowBenchNote("正在打包…");
            ThreadPool.QueueUserWorkItem(delegate{
                string message;
                try{message="已导出   "+Path.GetFileName(data.Save(folder));}
                catch(Exception){message="导出失败，请检查日志目录权限和磁盘空间";}
                try{
                    BeginInvoke((Action)delegate{
                        exporting=false;
                        if(!closing){benchExport.Enabled=CanManage;ShowBenchNote(message);}
                    });
                }catch(InvalidOperationException){}
            });
        }
    }
}
