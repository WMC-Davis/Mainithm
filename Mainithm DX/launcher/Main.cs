using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Mainithm
{
    internal sealed partial class MainWindow : Form
    {
        readonly ConcurrentQueue<string> lines=new ConcurrentQueue<string>();
        readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=50};
        // Empty until the first adapter snapshot. A pending scan is not a
        // decision to listen on loopback or replace a saved address.
        string[] ips=new string[0];
#if TEST_HOST
        readonly string dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"LauncherTestData");
#else
        readonly string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Mainithm");
#endif
        Link link;
        SkinBook style;
        Song selection;
        string lastLookup,listenAddress="",remoteAddress="";
        bool loading,closing,submitting;
        int savedRole=-1;
        bool Mai {get{return role.SelectedIndex==0;}}
        bool Listen {get{return mode.SelectedIndex==0;}}
        bool Active {get{return link!=null && link.Current!=0;}}
        string SettingsPath(int index){return Path.Combine(dir,index==0?"Mai.txt":"Chu.txt");}

        public MainWindow()
        {
            InitializeComponent();
            if(LicenseManager.UsageMode==LicenseUsageMode.Designtime)return;
            try { Directory.CreateDirectory(dir); }
            catch (UnauthorizedAccessException) {
                dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"MainithmData");
                Directory.CreateDirectory(dir);
            }
            Text="Mainithm  v"+BuildVersion.Number;
            version.Text="v"+BuildVersion.Number;
            try {Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);} catch(Exception) {}
#if TEST_HOST
            ips=new[]{"127.0.0.1"};
            admin=new AdminSettings(null);
#else
            admin=new AdminSettings(dir);
#endif
            PrepareDashboard();
            ConfigureAdmin();
            ConfigureCatalog();
            ConfigurePhone();
            tip.SetToolTip(roleBox,"切换游戏前，请先断开联机。手机助手会切换至对应机台");
            role.Items.AddRange(new string[]{"舞萌 DX","中二节奏"});
            mode.Items.AddRange(new string[]{"主机","从机"});
            pin.MaxLength=32;
            song.MaxDropDownItems=12; song.IntegralHeight=false;
            trim.Minimum=-2000;trim.Maximum=2000;
            Bind(connect,delegate {if(link==null) Connect();else Disconnect();});
            Bind(start,Launch);
            Bind(browsegame,PickGame);Bind(browsescript,PickScript);
            Bind(action,Recruit);Bind(abort,Abort);
            Bind(manualInvite,delegate{
                Go(1);
                if(Active){viewport.ScrollControlIntoView(session);if(action.Enabled)action.Focus();else abort.Focus();}
                else{filter.SelectedIndex=1;query.Clear();query.Focus();}
            });
            Bind(sim,delegate {if(link!=null) link.Invite(0,true);});
            Bind(remove,delegate{
                if(MessageBox.Show(this,"卸载当前游戏中的 Mainithm 插件？原有游戏文件和其他插件会保留","卸载本机 Mod",
                    MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes && CanManage)
                    Log("已卸载  "+Package.Install(game.Text,Mai,true));
            });
            Bind(import,PickStyle);Bind(restore,delegate{ApplySkin(null,"内置样式");});
            Bind(logFolder,delegate{Process.Start("explorer.exe","\""+dir+"\"");});
            ip.SelectedIndexChanged+=delegate{
                if(!loading && !refreshingAdapters && Listen && ip.SelectedIndex>=0)listenAddress=ip.Text;
            };
            mode.SelectedIndexChanged+=delegate{if(!loading){RememberAddress(!Listen);SetAddress();RefreshState();}};
            role.SelectedIndexChanged+=delegate{
                if(loading)return;
                bool restart=phone!=null;
                if(savedRole>=0){
                    if(link!=null || (restart && CanManage && MessageBox.Show(this,
                        "切换游戏会清空当前排队记录，手机助手将改用另一款游戏的玩家码。继续切换？",
                        "切换机台",MessageBoxButtons.OKCancel,MessageBoxIcon.Question,
                        MessageBoxDefaultButton.Button2)!=DialogResult.OK) || !CanManage){
                        loading=true;role.SelectedIndex=savedRole;loading=false;return;
                    }
                    SaveRole();
                    if(restart)StopPhone();
                }
                LoadRole();
                if(restart)TryAction(StartPhone);
            };
            game.TextChanged+=PathChanged;
            extra.TextChanged+=PathChanged;
            string[] prefs=ReadFile(Path.Combine(dir,"view.txt"));
            dark.Checked=At(prefs,0,"0")=="1";
            role.SelectedIndex=At(ReadFile(Path.Combine(dir,"role.txt")),0,"")=="Chu"?1:0;
            timer.Tick+=delegate{PollAdapters();if(waitingForAdapter)AutoStartPhone();RefreshState();};
            Shown+=delegate{
                startupMs=bootWatch.ElapsedMilliseconds;
                DiagnosticLog.Add("shown",new{ms=startupMs,dpi=density});
#if !TEST_HOST
                if(admin.KeepAlive)AutoStartPhone();else RefreshAdapters();
#endif
                RefreshState();StartScan();timer.Start();
            };
            FormClosing+=delegate(object sender,FormClosingEventArgs e){
                if(e.CloseReason==CloseReason.UserClosing && !CanManage && !UnlockAdmin()){e.Cancel=true;return;}
                closing=true;timer.Stop();adapterRead=null;scanJob++;StopPhone();Disconnect();SaveRole();
            };
            FormClosed+=delegate{ReleaseDashboard();};
            Disposed+=delegate{StopDiagnostics();};
            RefreshState();
        }

        string[] ReadFile(string path){
            try{return File.Exists(path)?File.ReadAllLines(path):new string[0];}
            catch(Exception e){Log("读取设置失败  "+e.Message);return new string[0];}
        }
        static string At(string[] values,int index,string fallback){
            return values.Length>index?values[index]:fallback;
        }
        static bool Lan(string address){
            var a=IPAddress.Parse(address).GetAddressBytes();
            return a[0]==10 || (a[0]==192 && a[1]==168) || (a[0]==172 && a[1]>=16 && a[1]<=31);
        }
        string[] LocalIps(){
            try{
                return NetworkInterface.GetAllNetworkInterfaces().Where(x=>x.OperationalStatus==OperationalStatus.Up)
                    .Select(x=>x.GetIPProperties())
                    .OrderByDescending(p=>p.GatewayAddresses.Any(g=>g.Address.AddressFamily==AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
                    .SelectMany(p=>p.UnicastAddresses).Select(u=>u.Address)
                    .Where(a=>a.AddressFamily==AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
                    .Select(a=>a.ToString()).Distinct().OrderByDescending(Lan).Concat(new[]{"127.0.0.1"}).ToArray();
            }catch(Exception e){Log("读取网卡失败  "+e.Message);return new[]{"127.0.0.1"};}
        }
        void RememberAddress(bool server){
            if(!server)remoteAddress=ip.Text;
            else if(listenAddress=="" && ip.SelectedIndex>=0)listenAddress=ip.Text;
        }
        void SetListenAddresses(){
            if(choices!=null && choices.Combo==ip)CloseChoices();
            refreshingAdapters=true;
            ip.BeginUpdate();
            try{
                ip.Items.Clear();
                ip.Items.AddRange(ips);
                if(ips.Length!=0)ip.SelectedIndex=Math.Max(0,Array.IndexOf(ips,listenAddress));
            }finally{ip.EndUpdate();refreshingAdapters=false;}
            pairHelp.Text=ips.Length==0?"正在读取本机网卡…":"在从机上输入这里的地址和配对码";
        }
        void SetAddress(){
            ip.Items.Clear();ip.Text="";
            ipLabel.Text=Listen?"本机监听地址":"主机地址";
            if(Listen){
                ip.DropDownStyle=ComboBoxStyle.DropDownList;
                SetListenAddresses();
                if(pin.Text.Length==0){
                    var rnd=new byte[4];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(rnd);
                    pin.Text=(10000000+BitConverter.ToUInt32(rnd,0)%90000000).ToString();
                }
            }else{
                ip.DropDownStyle=ComboBoxStyle.DropDown;ip.Text=remoteAddress;
                pairHelp.Text="填写主机上的地址和配对码";
            }
        }
        void LoadRole(){
            loading=true;
            try{
                savedRole=role.SelectedIndex;
                StartDiagnostics();
                var f=ReadFile(SettingsPath(savedRole));
                mode.SelectedIndex=At(f,7,Mai?"1":"0")=="1"?0:1;
                pin.Text=At(f,1,"");
                listenAddress=At(f,8,Listen?At(f,0,""):"");
                remoteAddress=At(f,9,Listen?"":At(f,0,""));
                SetAddress();
                game.Text=At(f,2,"");script.Text=At(f,3,"");
                extra.Text=At(f,10,"");
                int val;trim.Value=int.TryParse(At(f,4,"0"),out val) && Math.Abs((long)val)<=2000?val:0;
                song.Text=At(f,5,"");
                trimInfo.Text=Mai?"先响调大，晚响调小。按住 Shift 每次 10 ms":"请在舞萌机台上调整音频补偿";
                ResetCatalog();
                if(Visible && !closing)StartScan();
            }finally{loading=false;}
            RefreshState();
        }
        void SaveRole(){
            if(savedRole<0)return;
            try{
                RememberAddress(Listen);
                File.WriteAllLines(SettingsPath(savedRole),new[]{ip.Text,pin.Text,game.Text,script.Text,
                    trim.Value.ToString(),song.Text,"0",Listen?"1":"0",listenAddress,remoteAddress,extra.Text});
                File.WriteAllText(Path.Combine(dir,"role.txt"),savedRole==0?"Mai":"Chu");
                File.WriteAllLines(Path.Combine(dir,"view.txt"),new[]{dark.Checked?"1":"0"});
            }catch(Exception e){Log("保存设置失败  "+e.Message);}
        }
        void ApplySkin(SkinBook value,string name){
            if(link!=null)link.ApplySkin(value);
            style=value;styleLabel.Text=name;
            Log("本次运行使用  "+name);
        }
        void PickStyle(){
            using(var d=new OpenFileDialog{Title="导入 Mainithm 元素包（仅本次运行）",Filter="Mainithm 元素包|*.zip",RestoreDirectory=true}){
                if(d.ShowDialog(this)==DialogResult.OK && CanManage)ApplySkin(SkinIO.Load(d.FileName),Path.GetFileName(d.FileName));
            }
        }
        void PickGame(){
            using(var dlg=new OpenFileDialog{Title="选择游戏主程序",Filter=Mai?"舞萌|Sinmai.exe":"中二|chusanApp.exe",RestoreDirectory=true}){
                if(dlg.ShowDialog(this)!=DialogResult.OK || !CanManage)return;
                game.Text=Path.GetDirectoryName(dlg.FileName);
                script.Text=Package.DefaultStart(game.Text,Mai);
                StartScan();
                Package.Validate(game.Text,Mai);
                Log("游戏版本检查通过");
            }
        }
        void PickScript(){
            using(var dlg=new OpenFileDialog{Title="选择平时启动游戏的文件",Filter="启动文件|*.bat;*.cmd;*.exe;*.lnk",DereferenceLinks=false,RestoreDirectory=true})
                if(dlg.ShowDialog(this)==DialogResult.OK && CanManage)script.Text=dlg.FileName;
        }
        void Launch(){
            if(string.IsNullOrWhiteSpace(game.Text)){PickGame();if(string.IsNullOrWhiteSpace(game.Text))return;}
            string root=Package.Folder(game.Text,Mai);
            if(script.Text.Trim()=="")script.Text=Package.DefaultStart(root,Mai);
            if(script.Text.Trim()==""){PickScript();if(script.Text.Trim()=="")return;}
            string path=script.Text.Trim().Trim('"');
            if(!File.Exists(path) || !new[]{".exe",".lnk",".bat",".cmd"}.Contains(Path.GetExtension(path).ToLowerInvariant()))
                throw new IOException("请选择本机平时用于启动游戏的文件");
            if(link==null && phone==null) Connect();
            Log("已安装  "+Package.Install(root,Mai,false)); SaveRole();
            Process.Start(new ProcessStartInfo(path){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(Path.GetFullPath(path))});
            Log("已调用启动文件，等待游戏加载");
        }
        void Connect(){
            IPAddress addr;
            if(!IPAddress.TryParse(ip.Text.Trim(),out addr) || addr.AddressFamily!=AddressFamily.InterNetwork)
                throw new IOException("请输入主机的 IPv4 地址");
            if(pin.Text.Trim().Length<8)throw new IOException("请使用相同的配对码，至少 8 位");
            SaveRole();
            if(scanDirty)StartScan();
            link=new Link(Mai,Listen,addr.ToString(),pin.Text.Trim(),Log,local);
            try{if(style!=null)link.ApplySkin(style);}
            catch{link.Dispose();link=null;throw;}
            link.Trim=(int)trim.Value;
            link.DetailFlags=admin.DetailFlags;
            Log((Listen?"监听 ":"连接 ")+addr+"  TCP 39270");
            RefreshState();
        }
        void Disconnect(){
            if(link==null)return;
            link.Dispose();link=null;
            if(!closing && Listen)SetListenAddresses();
            Log("已断开");if(!closing)RefreshState();
        }
        void Abort(){if(link!=null && link.Phase<4)link.Abort();}
        Song PickedSong(){
            var s=song.SelectedItem as Song;
            return s!=null && song.Text==s.Title?s:Song.ByTitle(song.Text);
        }
        void Recruit(){
            if(link==null || !link.Connected)return;
            if(link.Current!=0){if(link.Owner)link.StartTrack();else link.Join();return;}
            var s=PickedSong();
            if(s==null || s.Blocked){track.Text=s==null?"请选择一首共有乐曲":s.Advice;return;}
            song.SelectedItem=s;link.InviteManual(Mai?s.A:s.Chu);
        }
        void Bind(Button b,Action click,bool restricted=true){
            b.Click+=delegate{if(!restricted || CanManage)TryAction(click);};
        }
        void TryAction(Action run){
            try{run();}
            catch(Exception e){Log(e.Message);MessageBox.Show(this,UiText.Prompt(e.Message),"Mainithm",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        }
        void Log(string message){lines.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff")+"   "+message);}
        void RefreshState(){
            if(closing || loading || submitting)return;
            submitting=true;
            try{
                SyncAdmin();
                bool unlocked=CanManage;
                bool online=link!=null && link.Connected,active=online && link.Current!=0;
                SetState(online,link==null?"尚未连接":link.Status);
                HomeSub.Text=!unlocked?"管理已锁定":
                    link==null?(Mai?"舞萌 DX":"中二节奏")+(Listen?"   /   主机":"   /   从机")+
                    (phone==null?"":"     手机助手已开启"):
                    link.Device+(online?"     局域网延迟  "+(link.Latency/1000.0).ToString("F2")+" ms":"");
                SyncCatalog();
                SyncPhone();
                RefreshHome();
                SyncDiagnostics(unlocked,online);
                if(lastLookup!=song.Text || (song.SelectedItem!=null && song.SelectedItem!=selection)){
                    lastLookup=song.Text;selection=lastLookup.Length==0?null:PickedSong();
                }
                track.Text=active?link.Track:selection!=null?selection.Advice:lastLookup.Length>0?"未找到可招募的乐曲":match!=null?"已匹配 "+match.Shared.Length+" 组共有曲":"内置 "+Song.List.Count+" 组共有曲";
                track.ForeColor=!active && selection!=null && selection.Blocked?palette.Warn:palette.Lemon;
                trim.Enabled=unlocked && Mai && !active;
                if(online)link.RefreshArt(game.Text);
                song.Enabled=unlocked && !active;
                manualInvite.Enabled=unlocked;
                manualInvite.Text=active?"当前招募":"手动招募";
                action.Text=active?(link.Owner?"确认开局":"确认加入"):"发起招募";
                role.Enabled=mode.Enabled=pin.Enabled=unlocked && link==null;
                bool addressReady=!Listen || ips.Length!=0;
                ip.Enabled=unlocked && link==null && addressReady;
                connect.Text=link==null?(Listen?"连接从机":"连接主机"):"断开连接";
                connect.Enabled=unlocked && (link==null?addressReady:link.Phase!=4);
                action.Enabled=unlocked && online && (!active?selection!=null && !selection.Blocked:link.Owner?link.Phase==3 && !link.Started:link.Phase==2);
                sim.Enabled=unlocked && online && !active;abort.Enabled=unlocked && active && link.Phase<4;
                remove.Enabled=script.Enabled=browsescript.Enabled=unlocked && !active;
                start.Enabled=unlocked && !active && (addressReady || link!=null || phone!=null);
                game.Enabled=browsegame.Enabled=extra.Enabled=browseExtra.Enabled=unlocked && !active;
                if(link!=null){link.Trim=(int)trim.Value;}
                DrainLogs();
            }finally{submitting=false;}
        }
        void DrainLogs(){
            if(lines.IsEmpty)return;
            string line;var output=new StringBuilder();
            while(lines.TryDequeue(out line))output.AppendLine(line);
            if(output.Length==0)return;
            if(logBox.TextLength>24000)logBox.Clear();
            logBox.AppendText(output.ToString());
            try{File.AppendAllText(Path.Combine(dir,DateTime.Today.ToString("yyyy-MM-dd")+".log"),output.ToString(),Encoding.UTF8);}
            catch(UnauthorizedAccessException){}catch(IOException){}
        }
    }
    internal static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr awareness);
        [STAThread] static void Main(){
            try{SetProcessDpiAwarenessContext(new IntPtr(-4));}catch(EntryPointNotFoundException){SetProcessDPIAware();}
            bool first;
            using(var single=new Mutex(true,@"Local\MainithmLauncherV3",out first)){
                if(!first){MessageBox.Show("Mainithm 已在本机运行");return;}
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                try{Application.Run(new MainWindow());}
                catch(Exception e){MessageBox.Show(UiText.Prompt(e.Message),"Mainithm");}
            }
        }
    }
}

