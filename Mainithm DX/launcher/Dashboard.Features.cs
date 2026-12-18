using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace Mainithm
{
    internal sealed partial class MainWindow
    {
        Catalog local;
        CatalogMatch match;
        PhoneHost phone;
        Bitmap qrSource;
        int scanJob;
        bool scanning,scanDirty,newEnabled;
        DateTime scanAfter;
        SongGrid grid;
        List<Song> indexedSongs;
        void CreateGrid(){
            // Keep the editable placeholder in the Studio designer only.
            var host=catalogGrid.Parent;
            grid=new SongGrid(this){Name=catalogGrid.Name,Bounds=catalogGrid.Bounds,
                Anchor=catalogGrid.Anchor,TabIndex=catalogGrid.TabIndex,Font=catalogGrid.Font};
            host.Controls.Remove(catalogGrid);
            host.Controls.Add(grid);
            catalogGrid.Dispose();
        }
        readonly System.Windows.Forms.Timer queryTimer=new System.Windows.Forms.Timer{Interval=80};
        sealed class Row {
            public string[] Cells;
            public string Search;
            public int Kind;
            public Song Target;
        }
        List<Row> rows=new List<Row>();
        void ConfigureCatalog(){
            filter.Items.AddRange(new string[]{"所有曲目","可招募","新增未复核","音源不同","缺少曲目","仅本机收录"});
            filter.SelectedIndex=0;
            filter.SelectedIndexChanged+=delegate{RenderRows();};
            query.TextChanged+=delegate{queryTimer.Stop();queryTimer.Start();};
            queryTimer.Tick+=delegate{queryTimer.Stop();RenderRows();};
            Bind(choose,ChooseSong);
            Bind(scan,StartScan);
            Bind(review,delegate{filter.SelectedIndex=match==null?0:!newEnabled && match.NewSongs.Length>0?2:1;query.Clear();Go(1);},false);
            Bind(allow,delegate{
                if(link==null || !Listen || match==null || match.NewSongs.Length==0 || Active)return;
                if(newEnabled){link.AllowNew(false);return;}
                var captured=match;
                if(MessageBox.Show(this,"发现 "+match.NewSongs.Length+" 首双方都有的新曲，暂未核对音源。剪辑或时长不同可能导致错拍。是否在本次连接中临时开放这些乐曲？\n\n已标记为音源不同的乐曲仍然禁用","临时开放新曲",
                    MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes &&
                    CanManage && link!=null && link.Match==captured && !Active)link.AllowNew(true);
            });
            Bind(browseExtra,delegate{
                using(var d=new FolderBrowserDialog{Description="选择额外的 Option 或更新包文件夹",ShowNewFolderButton=false}){
                    if(d.ShowDialog(this)!=DialogResult.OK || !CanManage)return;
                    extra.Text=String.Join(";",extra.Text.Split(new[]{';'},StringSplitOptions.RemoveEmptyEntries)
                        .Concat(new[]{d.SelectedPath}).Distinct(StringComparer.OrdinalIgnoreCase));
                    StartScan();
                }
            });
        }
        void PathChanged(object sender,EventArgs e){
            if(loading || closing)return;
            scanDirty=true;scanAfter=DateTime.UtcNow.AddMilliseconds(750);
            ++scanJob;scanning=false;
        }
        void ResetCatalog(){
            ++scanJob;scanning=scanDirty=false;
            local=Catalog.None(Mai);secondary=null;match=null;newEnabled=false;
            localGame.SelectedIndex=Mai?0:1;
            Reindex();
        }
        void StartScan(){
            if(closing || Active || scanning)return;
            int token=++scanJob;
            bool mai=Mai;
            string folder=game.Text, more=extra.Text;
            string[] alt=ReadFile(SettingsPath(mai?1:0));
            string otherRoot=At(alt,2,""),otherExtra=At(alt,10,"");
            scanning=true;scanDirty=false;
            scan.Text="正在扫描";scan.Enabled=false;
            ThreadPool.QueueUserWorkItem(delegate{
                Catalog result=null;string error=null;
                try{result=Catalog.Scan(mai,folder,more);}
                catch(Exception ex){error=ex.Message;}
                try{
                    BeginInvoke((Action)delegate{
                        if(closing || token!=scanJob || mai!=Mai)return;
                        scanning=false;
                        if(result==null){
                            Log("曲库扫描失败  "+error);
                            matchText.Text="扫描失败，已保留上次结果  "+UiText.Prompt(error);
                            return;
                        }
                        local=result;
                        Log(result.Summary);
                        if(phone!=null)phone.SetCatalog(result);
                        if(link!=null)link.SetCatalog(result);
                        Reindex();RefreshState();
                    });
                }catch(InvalidOperationException){return;}
                if((String.IsNullOrWhiteSpace(otherRoot) && String.IsNullOrWhiteSpace(otherExtra)) || token!=scanJob)return;
                try{
                    Catalog alternate=Catalog.Scan(!mai,otherRoot,otherExtra);
                    BeginInvoke((Action)delegate{
                        if(closing || token!=scanJob || mai!=Mai)return;
                        secondary=alternate;RefreshState();
                    });
                }catch(Exception ex){if(!closing)Log("另一款游戏的曲库扫描失败  "+ex.Message);}
            });
        }

        void SyncCatalog(){
            if(scanDirty && DateTime.UtcNow>=scanAfter && !Active)StartScan();
            CatalogMatch updated=link==null?null:link.Match;
            bool enabled=link!=null && link.NewEnabled;
            if(updated!=match || enabled!=newEnabled){
                match=updated;newEnabled=enabled;Reindex();
            }
            localRefresh.Enabled=scan.Enabled=CanManage && !Active && !scanning;
            localRefresh.Text=scanning?"正在扫描":"更新曲库";
            if(current==4)SyncLocalPage();
            scan.Text=scanning?"正在扫描":"更新曲库";
            allow.Visible=match!=null && match.NewSongs.Length>0;
            allow.Enabled=CanManage && Listen && link!=null && !Active && match!=null && match.NewSongs.Length>0 && !scanning;
            allow.Text=newEnabled?"关闭临时曲目":Listen?"临时开放新增曲目":"由主机确认新增曲目";
            choose.Enabled=CanChoose();
        }
        void Reindex(){
            if(local==null)return;
            var mapped=match!=null?match.Shared:Song.BuiltIn;
            var missing=match!=null?match.Missing:new Song[0];
            var fresh=match!=null?match.NewSongs:new Song[0];
            var live=Song.List;
            if(!ReferenceEquals(indexedSongs,live)){
                if(choices!=null && choices.Combo==song)CloseChoices();
                string selected=song.Text;
                song.BeginUpdate();
                try{
                    song.AutoCompleteMode=AutoCompleteMode.None;
                    song.Items.Clear();
                    song.Items.AddRange(live.Cast<object>().ToArray());
                    song.Text=selected;
                    indexedSongs=live;
                }finally{song.EndUpdate();}
            }
            lastLookup=null;
            var nextRows=new List<Row>();
            var tracks=local.Tracks.ToDictionary(t=>t.Id);
            var used=new HashSet<int>();
            var missingSongs=new HashSet<Song>(missing);
            foreach(var s in fresh.Concat(mapped).Concat(missing)){
                int id=Mai?(tracks.ContainsKey(s.A)?s.A:s.B):s.Chu;
                CatalogTrack info;tracks.TryGetValue(id,out info);
                if(Mai){used.Add(s.A);used.Add(s.B);}else used.Add(s.Chu);
                bool absent=missingSongs.Contains(s) || (info==null && local.Valid);
                int kind=absent?4:s.Blocked?3:s.Audio=="trial"?2:1;
                bool ok=kind==1 || (kind==2 && newEnabled);
                string label=absent?"机台缺曲":s.Blocked?"音源不同":kind==2?(newEnabled?"临时开放":"等待复核"):
                    s.Audio=="ok"?"可招募":
                    s.Audio=="tail"?"尾段不同":s.Audio=="range"?"音频差异较大":s.Audio=="missing"?"音频不完整":"待复核";
                string[] cells={s.Title,s.A==s.B?s.A.ToString():s.A+" / "+s.B,s.Chu.ToString(),info==null?"—":info.Pack,label};
                string terms=info==null?Catalog.SearchIndex(Catalog.Aliases(Mai,s.Title)):local.IndexFor(info).Linked;
                CatalogTrack dx;
                if(Mai && s.B!=id && tracks.TryGetValue(s.B,out dx))terms+="\t"+local.IndexFor(dx).Linked;
                // Keep both IDs searchable without creating matches across
                // the slash between STD and DX in the displayed cell.
                string index=Catalog.SearchIndex(String.Join("\t",s.Title,s.A,s.B,s.Chu,cells[3],label))+"\t"+terms;
                nextRows.Add(new Row{Cells=cells,Search=index,Kind=kind,Target=ok?s:null});
            }
            if(local.Valid)foreach(var t in local.Tracks.Where(x=>!used.Contains(x.Id))){
                string[] cells={t.Title,Mai?t.Id.ToString():"—",Mai?"—":t.Id.ToString(),t.Pack,"本机曲目"};
                nextRows.Add(new Row{Cells=cells,Search=Catalog.SearchIndex(String.Join("\t",cells))+"\t"+local.IndexFor(t).Linked,Kind=5});
            }
            rows=nextRows;
            navLibrary.Text=fresh.Length>0?"联机曲库  "+fresh.Length:"联机曲库";
            matchPanelTitle.Text=local.Valid?"常规谱面   "+local.Tracks.Length+" 组":"内置曲库   "+Song.BuiltIn.Length+" 组";
            var remote=link==null?null:link.RemoteCatalog;
            matchText.Text=match==null?(local.Valid?"连接另一台机后自动比对曲目":"未读取本地曲库，当前显示内置曲目"):
                (local.Valid && remote!=null && remote.Valid?"":"部分曲库未核实，")+
                mapped.Length+" 首共有曲，"+missing.Length+" 首缺曲，"+fresh.Length+" 首新曲"+(newEnabled?"，本次临时开放":"");
            RenderRows();
        }
        void RenderRows(){
            var terms=Catalog.Terms(query.Text);
            int ix=filter.SelectedIndex;
            var list=rows.Where(x=>(ix<=0 || ix==x.Kind || ix==1 && x.Target!=null) &&
                Catalog.ContainsAll(x.Search,terms)).ToList();
            grid.SetRows(list);RefreshChoice();
        }
        Row SelectedRow(){
            return grid.Selected;
        }
        bool CanChoose(){var row=SelectedRow();return CanManage && !Active && row!=null && row.Target!=null;}
        void RefreshChoice(){
            choose.Enabled=CanChoose();
            var row=SelectedRow();total.Text="显示 "+grid.Count+" / "+rows.Count+" 首"+
                (row==null?"":row.Target!=null?"      "+row.Target.Advice:"      "+row.Cells[4]);
        }
        void ChooseSong(){
            if(!CanChoose())return;
            Song target=SelectedRow().Target;
            song.SelectedItem=target;
            if(song.SelectedItem!=target){track.Text="曲库已更新，请重新选曲";return;}
            RefreshState();viewport.ScrollControlIntoView(session);
            if(action.Enabled)action.Focus();else song.Focus();
        }

        // One in-flight read serves the pairing field and the phone helper.
        // Poll completion on the existing UI timer, never block on DNS/DHCP or
        // post into a window whose handle may already have been destroyed.
        System.Threading.Tasks.Task<string[]> adapterRead;
#if TEST_HOST
        Func<string[]> readTestAdapters=null;
        Action<string> startTestPhone=null;
#endif
        void RefreshAdapters(){
            if(closing || phone!=null || adapterRead!=null)return;
#if TEST_HOST
            if(readTestAdapters==null){ApplyAdapters(ips);return;}
            adapterRead=System.Threading.Tasks.Task.Run(readTestAdapters);
#else
            adapterRead=System.Threading.Tasks.Task.Run((Func<string[]>)LocalIps);
#endif
        }
        void PollAdapters(){
            if(adapterRead==null || !adapterRead.IsCompleted || closing || IsDisposed)return;
            var completed=adapterRead;
            adapterRead=null;
            if(completed.IsFaulted){
                Log("读取网卡失败  "+completed.Exception.GetBaseException().Message);
                if(ips.Length==0)ApplyAdapters(new[]{"127.0.0.1"});
            }else if(!completed.IsCanceled)ApplyAdapters(completed.Result);
        }
        void ApplyAdapters(string[] addresses){
            if(closing || IsDisposed)return;
            if(!ips.SequenceEqual(addresses)){
                ips=addresses;
                if(Listen && link==null)SetListenAddresses();
            }
            if(phone!=null)return;
            SetPhoneAddresses();
            if(waitingForAdapter)TryAutoStartPhone();
            SyncPhone();
        }
        void SetPhoneAddresses(){
            string selected=admin.Adapter;
            var addresses=ips.Where(Lan).ToArray();
            if(choices!=null && choices.Combo==webIp)CloseChoices();
            refreshingAdapters=true;
            webIp.BeginUpdate();
            try{
                webIp.Items.Clear();
                webIp.Items.Add("127.0.0.1");
                webIp.Items.AddRange(addresses);
                int pos=webIp.Items.IndexOf(selected);
                adapterMissing=selected!="" && pos<0;
                webIp.SelectedIndex=pos>=0?pos:!adapterMissing && addresses.Length>0?1:0;
            }finally{webIp.EndUpdate();refreshingAdapters=false;}
        }
        int copiedAt;
        void ConfigurePhone(){
            ConfigureQr();
            qr.Paint+=PaintQr;
            qr.VisibleChanged+=delegate{webPanel.Invalidate();};
            SetPhoneAddresses();
            webIp.SelectedIndexChanged+=delegate{
                if(refreshingAdapters || !CanManage)return;
                TryAction(delegate{admin.SetStartup(admin.KeepAlive,webIp.Text);adapterMissing=false;SyncPhone();});
            };
            limit.Items.Add("跟随游戏");
            for(int i=1;i<=9;i++)limit.Items.Add(i+" 曲");
            limit.SelectedIndex=0;
            limit.SelectedIndexChanged+=delegate{if(CanManage && phone!=null)phone.ManualLimit=limit.SelectedIndex;};
            Bind(webToggle,delegate{
                if(phone==null){
                    StartPhone();
                    admin.SetStartup(true,adapterMissing?admin.Adapter:webIp.Text);
                }else{
                    admin.SetStartup(false,admin.Adapter);
                    StopPhone();RefreshAdapters();
                }
                RefreshState();
            });
            Bind(openWeb,delegate{if(phone!=null)System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(webUrl.Text){UseShellExecute=true});});
            Bind(copy,delegate{if(phone!=null){Clipboard.SetText(webUrl.Text);copiedAt=Bridge.GetTickCount();webHint.Text=adminView?"已复制管理地址":"已复制玩家地址";}});
            Bind(manage,delegate{
                if(phone==null)return;
                ShowQueueMenu(manage,
                    delegate{TryAction(delegate{if(phone!=null && CanManage)phone.Next();});},
                    delegate{TryAction(delegate{if(phone!=null && CanManage)phone.OfferNext();});},
                    delegate{TryAction(delegate{if(phone!=null && CanManage)phone.Skip();});},
                    delegate{TryAction(delegate{
                        if(MessageBox.Show(this,"结束当前玩家的这一局？","排队管理",MessageBoxButtons.OKCancel,
                            MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.OK && CanManage && phone!=null)phone.Finish();
                    });});
            });
        }
        bool waitingForAdapter,reportStartupFailure;
        int lastAdapterPoll;
        // Startup may precede DHCP. Retry only the saved address, without
        // replacing a printed URL with a different interface or localhost.
        void AutoStartPhone(){
            if(!admin.KeepAlive || phone!=null || closing){waitingForAdapter=false;return;}
            int now=Bridge.GetTickCount();
            if(waitingForAdapter && unchecked((uint)(now-lastAdapterPoll))<10000)return;
            if(!waitingForAdapter)reportStartupFailure=true;
            lastAdapterPoll=now;waitingForAdapter=true;
            RefreshAdapters();
        }
        void TryAutoStartPhone(){
            if(!admin.KeepAlive || phone!=null || closing){waitingForAdapter=false;return;}
            if(adapterMissing || (admin.Adapter=="" && webIp.SelectedIndex==0))return;
            try{
#if TEST_HOST
                if(startTestPhone!=null)startTestPhone(webIp.Text);
                waitingForAdapter=false;
#else
                StartPhone();
#endif
            }catch(Exception e){
                if(reportStartupFailure)Log("连接手机助手失败，稍后重试  "+e.Message);
                reportStartupFailure=false;
            }
        }
        void StartPhone(){
            if(phone!=null)return;
            if(scanDirty)StartScan();
            if(admin.Adapter=="" && webIp.SelectedIndex>0)admin.SetStartup(admin.KeepAlive,webIp.Text);
            phone=new PhoneHost(Mai,webIp.Text,local,Log,settings:admin);
            waitingForAdapter=false;
            phone.DetailFlags=admin.DetailFlags;
            phone.ManualLimit=limit.SelectedIndex;
            SyncPhone();
        }
        void StopPhone(){
            if(phone==null)return;
            adminView=false;qrSource=null;phone.SetLink(null);phone.Dispose();phone=null;
            webUrl.Text="";webCode.Text="—";
        }
        static string DisplayCode(string code,bool unlocked){
            if(!unlocked)return "••••••";
            return code.Length==6?code.Insert(3," "):code;
        }
        void SyncPhone(){
            bool on=phone!=null,lan=webIp.SelectedIndex>0,unlocked=CanManage;
            if(!on || !admin.Enabled || !unlocked)adminView=false;
            webToggle.Enabled=keepAlive.Enabled=unlocked && ips.Length!=0;
            limit.Enabled=unlocked;
            keepAlive.Checked=admin.KeepAlive;
            webIp.Enabled=!on && unlocked && ips.Length!=0;
            openWeb.Enabled=copy.Enabled=manage.Enabled=on && unlocked;
            adminTab.Enabled=admin.Enabled && on && unlocked;
            playerTab.Enabled=on;
            playerTab.Tag=adminView?"":"tinted";adminTab.Tag=adminView?"tinted":"";
            rotateCode.Enabled=rotateQr.Enabled=on && unlocked && !adminView;
            exportQr.Enabled=printQr.Enabled=on && unlocked && lan;
            if(on){
                phone.SetLink(link);
                phone.SetOther(OtherLibrary,match,newEnabled);
                phone.RefreshArt(game.Text);
            }
            Bitmap source=!on?null:adminView?phone.AdminQr:phone.Qr;
            if(qrSource!=source){
                qrSource=source;qr.Invalidate();playerTab.Invalidate();adminTab.Invalidate();webHint.Text="";
            }
            codeLabel.Text=adminView?"管理端登录":"玩家授权码";
            webCode.Text=adminView?"管理员密码":!on?"—":DisplayCode(phone.Code,unlocked);
            string address=!on?"":adminView?phone.AdminUrl:phone.Url;
            if(webUrl.Text!=address)webUrl.Text=address;
            webToggle.Text=on?"关闭手机助手":"开启手机助手";
            if(!on || !webHint.Text.StartsWith("已复制",StringComparison.Ordinal) || unchecked((uint)(Bridge.GetTickCount()-copiedAt))>=2200U)
                webHint.Text=ips.Length==0?"正在读取本机网卡…":waitingForAdapter?(adapterMissing || !lan && admin.Adapter==""?
                    "等待局域网地址，网络就绪后自动开启":"正在等待手机助手启动，请检查网卡和端口"):
                    adapterMissing?(on?"原网卡不可用，暂用本机地址。请关闭助手后重新选择网卡":"原网卡不可用，请重新选择网卡"):
                    lan?(adminView?"扫码后输入管理员密码":
                    admin.RequireCode?"扫码或打开机台地址后，输入六位授权码":
                    "扫码直接连接，输入网址时用六位授权码登录"):
                    webIp.Items.Count==1?"连接局域网后，请重新打开此页":on?"当前仅本机可用，关闭助手后可切换到局域网网卡":"选择局域网网卡后开启助手，即可用手机扫码";
            qrText.Text=lan?(on?adminView?"管理员扫码登录":admin.RequireCode?"扫码后输入授权码":"扫码直接连接":"开启后显示二维码"):"仅限本机访问";
            waiting.Text=on?"等待 "+phone.Waiting+" 人":"等待 0 人";
            limitState.Text=on && phone.Limit>0?"当前每局 "+phone.Limit+" 曲，游戏设置优先":"等待游戏返回曲数";
            queueStatus.Text=on?phone.Status:"未开启手机助手";
            qr.Visible=lan && on;
            openWeb.Visible=on;
        }
    }
}

