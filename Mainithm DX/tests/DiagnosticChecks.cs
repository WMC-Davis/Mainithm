using System;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Mainithm
{
    internal sealed partial class MainWindow
    {
        static void RequireDiag(bool ok,string why){if(!ok)throw new Exception("Diagnostic: "+why);}
        static string ZipText(ZipArchive zip,string path){
            using(var s=new StreamReader(zip.GetEntry(path).Open()))return s.ReadToEnd();
        }
        internal static void CheckDiagnostics(bool saveSamples){
            string folder=saveSamples?Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"diagnostic-fixtures"):
                Path.Combine(Path.GetTempPath(),"Mainithm-Diag-"+Guid.NewGuid().ToString("N"));
            string suffix="_check_"+Guid.NewGuid().ToString("N");
            var json=new JavaScriptSerializer();
            DiagnosticLog.Reset(true);
            DiagnosticLog.Phone("outside_selection",0,1,0);
            RequireDiag(DiagnosticLog.LastPhone=="未在选曲页","phone rejection");
            DiagnosticLog.Phone("jump_issue",833,1,0);
            RequireDiag(DiagnosticLog.LastPhone=="等待机台确认","phone issue");
            DiagnosticLog.Phone("jump_result",833,1,3);
            RequireDiag(DiagnosticLog.LastPhone==null,"plugin result restored");
            long start=Clock.Now;
            foreach(bool mai in new[]{true,false}){
                using(var pipe=new Bridge(mai,suffix)){
                    DiagnosticLog.Reset(true);
                    var probe=new CabinetProbe(mai);
                    int now=Bridge.GetTickCount();
                    pipe.SetPlayerName(0,"SecretPlayer");
                    DiagnosticLog.Phone("sensitive 123456 /?key=SecretPlayer",0,0,0);
                    DiagnosticLog.Add("session",new{tag=729,sim=false,mai=mai,host=mai,maiId=833,chuId=1058});
                    if(mai){
                        var clock=new Bridge.ClockSample();
                        for(int i=0;i<=600;i++)clock.RecordAt(pipe,now-5000+i*1000/120,i*1000,120000,1f/120f,
                            i%3==0?16:17,1f,1f/120f,120,1,1f/60f,1);
                        DiagnosticLog.Add("plan",new{tag=729,sim=false,hostMai=true,trimMs=100,
                            hostTargetUs=start,guestTargetUs=start+3000,peerMinusHostUs=3000,rttUs=800});
                    }
                    pipe[Bridge.Commit]=729;pipe.Put64(Bridge.Target,Clock.Ticks(start+(mai?0:3000)));
                    long actual=Clock.Ticks(start+(mai?1000:3500));
                    pipe.PublishGate(729,0,Clock.Ticks(start-100000),actual);
                    probe.Sample(pipe,Bridge.GetTickCount());
                    pipe.PublishAudio(729,actual+Clock.Ticks(mai?20000:30000));
                    pipe[Bridge.PhoneId]=mai?833:1058;pipe[Bridge.PhoneSeq]=2;pipe[Bridge.PhoneAsk]=2;
                    pipe.PublishPhone(2,3);
                    DiagnosticLog.Phone("jump_issue",mai?833:1058,1,0);
                    probe.Sample(pipe,Bridge.GetTickCount());probe.Sample(pipe,Bridge.GetTickCount());
                    RequireDiag(probe.PhoneText.Contains("未找到") && probe.AudioText.Contains("事件"),"visible results");
                    var export=DiagnosticLog.Snapshot(mai,mai,100,144,true,true,true,true,123,
                        probe.ClockText,probe.AudioText,probe.PhoneText);
                    RequireDiag(export.Rows.Count(r=>r.kind=="clock")==(mai?1:0) &&
                        export.Rows.Count(r=>r.kind=="gate")==2 && export.Rows.Count(r=>r.kind=="plugin_phone")==1,"dedup / delayed audio");
                    string file=export.Save(folder);
                    if(saveSamples)Console.WriteLine("Fixture "+Path.GetFileName(file));
                    using(var input=File.OpenRead(file))
                    using(var zip=new ZipArchive(input,ZipArchiveMode.Read)){
                        RequireDiag(zip.Entries.Count==3,"zip membership");
                        string data=ZipText(zip,"events.jsonl"),context=ZipText(zip,"context.json"),summary=ZipText(zip,"summary.txt");
                        foreach(var line in data.Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries))
                            RequireDiag(json.DeserializeObject(line)!=null,"event JSON");
                        string combined=data+context+summary;
                        RequireDiag(combined.IndexOf("SecretPlayer",StringComparison.Ordinal)<0 && !combined.Contains("sensitive") &&
                            !combined.Contains("MainithmV14") && !combined.Contains(suffix),"private strings");
                        RequireDiag(data.Contains("plugin_phone") && context.Contains("startupMs") &&
                            (!mai || data.Contains("\"fps\":120")),"clock and phone data");
                    }
                    if(!saveSamples)File.Delete(file);
                    Console.WriteLine("PASS "+(mai?"mai":"chu")+" diagnostic ZIP, numeric events, clock, dedup, delayed audio, no player name");
                }
            }
            if(!saveSamples)Directory.Delete(folder);
            DiagnosticLog.Reset(true);
            for(int i=0;i<=DiagnosticLog.Limit;i++)DiagnosticLog.Phone("test",i,1,2);
            var full=DiagnosticLog.Snapshot(false,true,0,96,false,false,false,true,0,"","","");
            RequireDiag(full.Rows.Length==DiagnosticLog.Limit,"ring bounded");
            DiagnosticLog.Reset(false);
            using(var window=new MainWindow()){
                RequireDiag(UiFamily.Face!=null && UiFamily.Face.IsStyleAvailable(FontStyle.Regular) &&
                    UiFamily.Face.IsStyleAvailable(FontStyle.Bold) && window.HomeTitle.Font.Name=="Mainithm Round" &&
                    window.HomeTitle.Font.Bold,"private rounded font, regular and bold");
                window.CreateControl();var handle=window.Handle;
                window.ApplyDpi(144,new Rectangle(0,0,3840,2160));
                window.ClientSize=new Size(window.Px(1096),window.Px(738));
                window.Go(3);window.viewport.FinishScroll();
                RequireDiag(window.benchExport.Enabled && window.readings.All(c=>c.Text.Length>0),"diagnostic panel state");
                if(saveSamples){
                    window.ShowInTaskbar=false;window.Opacity=0;window.scanning=true;
                    window.StartPosition=FormStartPosition.Manual;
                    window.Location=new Point(SystemInformation.VirtualScreen.Left-6000,SystemInformation.VirtualScreen.Top);
                    window.Show();Application.DoEvents();window.timer.Stop();
                    window.Go(3);window.viewport.FinishScroll();
                    window.benchMark.PerformClick();
                    window.benchExport.PerformClick();
                    var timeout=System.Diagnostics.Stopwatch.StartNew();
                    while(window.exporting && timeout.ElapsedMilliseconds<10000){Application.DoEvents();Thread.Sleep(5);}
                    RequireDiag(window.notice.StartsWith("已导出") && !window.exporting,"export button");
                    string exported=Path.Combine(window.DiagnosticFolder,window.notice.Substring(3).Trim());
                    using(var input=File.OpenRead(exported))
                    using(var zip=new ZipArchive(input,ZipArchiveMode.Read)){
                        RequireDiag(ZipText(zip,"events.jsonl").Contains("\"mark\""),"mark button");
                    }
                    File.Delete(exported);
                    Console.WriteLine("PASS diagnostic mark and asynchronous export through real buttons");
                    window.benchNote.Text="保留最近 30 分钟的记录，双机测试请分别导出同一局";
                    window.SetPalette(window.midnight);
                    window.viewport.AutoScrollPosition=new Point(0,window.Px(336));
                    using(var frame=new Bitmap(window.ClientSize.Width,window.ClientSize.Height))
                    using(var surface=new Panel{Size=window.ClientSize, BackColor=window.BackColor}){
                        surface.Controls.Add(window.rail);surface.Controls.Add(window.viewport);
                        surface.CreateControl();surface.DrawToBitmap(frame,surface.ClientRectangle);
                        window.Controls.Add(window.rail);window.Controls.Add(window.viewport);
                        frame.Save(Path.Combine(folder,"panel.png"));
                    }
                }
            }
            Console.WriteLine("PASS bounded diagnostic memory, private font, initial panel");
        }
    }
}
