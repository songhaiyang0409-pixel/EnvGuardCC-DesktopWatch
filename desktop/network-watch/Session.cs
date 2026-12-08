using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace DesktopGuard {
internal sealed class RouteValues {
    public string Mode {get;set;} public bool Tun {get;set;} public bool Auto {get;set;}
    public bool Strict {get;set;} public string Node {get;set;}
}
internal sealed class RouteJournal {
    public RouteValues Before {get;set;} public RouteValues Applied {get;set;}
    public string Controller {get;set;}
}
internal static class Session {
    internal static readonly string ModeFile=Path.Combine(Files.Home,"on-demand.enabled");
    internal static readonly string JournalFile=Path.Combine(Files.Home,"route-session.json");
    static readonly string IntentFile=Path.Combine(Files.Home,"session-intent.json");
    static readonly string DailyFile=Path.Combine(Files.Home,"daily-direct.json");
    static readonly string Preferences=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"yunti\vortex.json");
    const string IdleRun="EnvGuardCC 按需启动";
    internal static bool Enabled {get{return File.Exists(ModeFile);}}
    internal static bool Leased {get{return File.Exists(JournalFile);}}
    internal static bool DailyDirect {get{return File.Exists(DailyFile);}}
    internal static bool CanSetDaily {get{return File.Exists(Preferences) && File.Exists(Path.Combine(Files.Cloud,"service.xml"));}}
    static readonly Regex ModeField=new Regex(@"(""proxy_mode""\s*:\s*)""(?:global|direct|rule)""");
    static readonly Regex TunField=new Regex(@"(""tun""\s*:\s*)(?:true|false)\b");
    internal static string PreferencesWith(string original,bool tun,string legacyMode) {
        var parsed=Files.Dict(original);
        string mode=Files.S(parsed,"proxy_mode");
        if(!(Files.Val(parsed,"tun") is bool) || !new[]{"rule","global","direct"}.Contains(mode) ||
           ModeField.Matches(original).Count!=1 || TunField.Matches(original).Count!=1)
            throw new InvalidDataException("无法确认云梯保存的 TUN 偏好。");
        // Older builds wrote a value for which CloudFly has no radio button.
        if(mode=="direct"){
            if(legacyMode!="global" && legacyMode!="rule")throw new InvalidDataException("请先在云梯选择并保存自己的规则或全局模式。");
            original=ModeField.Replace(original,m=>m.Groups[1].Value+"\""+legacyMode+"\"");
        }
        return TunField.Replace(original,m=>m.Groups[1].Value+(tun?"true":"false"));
    }
    internal static void SetDaily(bool on){
        Locked(delegate{
            if(!on && !DailyDirect)return;
            if(on && (!Enabled || !CanSetDaily))throw new InvalidOperationException("请先启用按需模式，并确认已安装云梯。");
            string current=Files.Read(Preferences);
            var cfg=Files.Dict(current);
            string mode=Files.S(cfg,"proxy_mode");bool tun=Files.B(cfg,"tun");
            var saved=DailyDirect?Files.Dict(Files.Read(DailyFile)):null;
            string legacyMode=Files.S(saved,"mode");
            if(mode=="direct"){
                try{
                    string live=Files.S(Net.Core(Net.Controller(),"/configs",1500),"mode");
                    if(live=="rule" || live=="global")legacyMode=live;
                }catch(System.Net.WebException){}catch(IOException){}
            }
            bool targetTun=on?false:tun || Files.B(saved,"tun");
            string desired=PreferencesWith(current,targetTun,legacyMode);
            if(on && saved==null)Files.Save(DailyFile,Files.Json(new{mode=mode=="direct"?legacyMode:mode,tun=tun}));
            if(Files.Read(Preferences)!=current)throw new IOException("云梯刚更新了设置，请重试。");
            if(desired!=current)Files.Save(Preferences,desired);
            if(!on)File.Delete(DailyFile);
        });
    }
    static string IdleCommand {get{return "\""+Files.Exe+"\" --idle-login";}}
    static string StartupLink {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup),"EnvGuardCC 按需监听.lnk");}}
    static bool LinkIsOurs(bool create){
        string path=StartupLink;
        if(!create && !File.Exists(path))return false;
        if(create)Directory.CreateDirectory(Path.GetDirectoryName(path));
        object rawShell=null,rawLink=null;
        try{
            rawShell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
            dynamic shell=rawShell;
            rawLink=shell.CreateShortcut(path);
            dynamic link=rawLink;
            if(File.Exists(path))
                return string.Equals((string)link.TargetPath,Files.Exe,StringComparison.OrdinalIgnoreCase) && (string)link.Arguments=="--idle-login";
            link.TargetPath=Files.Exe;
            link.Arguments="--idle-login";
            link.WorkingDirectory=Files.AppDir;
            link.Description="登录 Windows 时只监听 Claude 桌面版的手动启动。";
            link.IconLocation=Files.GuardPath()+",0";
            link.Save();
            return File.Exists(path);
        }finally{
            if(rawLink!=null)Marshal.FinalReleaseComObject(rawLink);
            if(rawShell!=null)Marshal.FinalReleaseComObject(rawShell);
        }
    }
    internal static bool OwnsLogin(){
        if(LinkIsOurs(false))return true;
        using(var k=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
            return k!=null && string.Equals(Convert.ToString(k.GetValue(IdleRun)),IdleCommand,StringComparison.OrdinalIgnoreCase);
    }
    internal static bool LoginLaunch(int parent) {
        using(var process=Process.GetProcessById(parent)) {
            if(!string.Equals(process.MainModule.FileName,Files.GuardPath(),StringComparison.OrdinalIgnoreCase)) return true;
            using(var query=new ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE ProcessId="+parent))
            using(var rows=query.Get()) foreach(ManagementObject row in rows) using(row)
                return Convert.ToString(row["CommandLine"]).IndexOf("--envguardcc-login",StringComparison.OrdinalIgnoreCase)>=0;
        }
        return true;
    }
    internal static void SetEnabled(bool on) {
        if(on && !File.Exists(Files.ProfileFile)) throw new InvalidOperationException("请先确认这台电脑的网络基线。");
        if(!on && Leased) throw new InvalidOperationException("请先结束本次使用并恢复网络。");
        if(!on && DailyDirect)SetDaily(false);
        var command=IdleCommand;
        using(var key=Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")){
            if(on){
                if(!LinkIsOurs(true) || !LinkIsOurs(false))
                    throw new IOException("无法确认本机启动文件夹中的按需监听快捷方式，请检查同名项。");
                if(Enrollment.LoginEnabled()) Enrollment.SetLogin(false);
                Files.Save(ModeFile,"1");
            }else{
                if(LinkIsOurs(false))File.Delete(StartupLink);
                if(Enabled) File.Delete(ModeFile);
            }
            if(string.Equals(Convert.ToString(key.GetValue(IdleRun)),command,StringComparison.OrdinalIgnoreCase))key.DeleteValue(IdleRun);
        }
    }
    internal static RouteValues ReadRoute(IDictionary<string,object> cfg,string node) {
        var tun=Files.Sub(cfg,"tun");
        if(tun==null || !(Files.Val(tun,"enable") is bool) ||
           new[]{"auto-route","strict-route"}.Any(k=>tun.ContainsKey(k) && !(tun[k] is bool)) ||
           !new[]{"global","rule","direct"}.Contains(Files.S(cfg,"mode")) || string.IsNullOrWhiteSpace(node))
            throw new InvalidDataException("云梯未提供完整的 TUN 状态，无法安全保存原设置。");
        // Mihomo omits disabled optional route flags. A requested true must still read back as true.
        return new RouteValues {Mode=Files.S(cfg,"mode"),Tun=Files.B(tun,"enable"),Auto=Files.B(tun,"auto-route"),
            Strict=Files.B(tun,"strict-route"),Node=node};
    }
    static RouteValues Current(string ctl) {
        return ReadRoute(Net.Core(ctl,"/configs",3000),Files.S(Net.Core(ctl,"/proxies/GLOBAL",3000),"now"));
    }
    static void StartInstalledCloud(){
        using(var run=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")){
            string app=run==null?"":Convert.ToString(run.GetValue("electron.app.云梯")).Trim().Trim('"');
            if(!Path.IsPathRooted(app) || !string.Equals(Path.GetFileName(app),"云梯.exe",StringComparison.OrdinalIgnoreCase) || !File.Exists(app))
                throw new IOException("云梯本机服务未运行，请打开已安装的云梯后重试。");
            var info=FileVersionInfo.GetVersionInfo(app);
            if(info.ProductName!="云梯" || info.CompanyName!="Vortex Maintainers")
                throw new IOException("无法核对云梯的启动程序，请手动打开云梯。");
            Files.Start(app,"");
        }
    }
    // Only changed TUN fields belong to this session. Never restore a mode or server from an old journal.
    internal static RouteValues RestorePlan(RouteValues before,RouteValues applied,RouteValues current) {
        return new RouteValues {Mode=current.Mode, Node=current.Node,
            Tun=before.Tun!=applied.Tun && current.Tun==applied.Tun?before.Tun:current.Tun,
            Auto=before.Auto!=applied.Auto && current.Auto==applied.Auto?before.Auto:current.Auto,
            Strict=before.Strict!=applied.Strict && current.Strict==applied.Strict?before.Strict:current.Strict};
    }
    static bool SameTun(RouteValues a,RouteValues b) {
        return a.Tun==b.Tun && a.Auto==b.Auto && a.Strict==b.Strict;
    }
    static void Patch(string ctl, RouteValues from, RouteValues to) {
        if(SameTun(from,to))return;
        var tun=new Dictionary<string,object>();
        if(from.Tun!=to.Tun)tun["enable"]=to.Tun;
        if(from.Auto!=to.Auto)tun["auto-route"]=to.Auto;
        if(from.Strict!=to.Strict)tun["strict-route"]=to.Strict;
        Net.Request(ctl+"/configs",0,12000,65536,"PATCH",Files.Json(new {tun=tun}));
        for(int i=0;i<14;i++) {
            var now=Current(ctl);
            if((from.Tun==to.Tun || now.Tun==to.Tun) && (from.Auto==to.Auto || now.Auto==to.Auto) &&
               (from.Strict==to.Strict || now.Strict==to.Strict))return;
            Thread.Sleep(250);
        }
        throw new IOException("云梯尚未确认虚拟网卡状态。");
    }
    static void Locked(Action run) {
        using(var mutex=new Mutex(false,@"Local\EnvGuardCC.NetworkSession.Config.v2")){
            bool owner;
            try{owner=mutex.WaitOne(30000);}catch(AbandonedMutexException){owner=true;}
            if(!owner)throw new IOException("另一个网络操作仍在运行。");
            try{run();}finally{mutex.ReleaseMutex();}
        }
    }
    static RouteJournal ReadJournal() {
        var journal=new JavaScriptSerializer().Deserialize<RouteJournal>(Files.Read(JournalFile));
        if(journal==null||journal.Before==null||journal.Applied==null)throw new InvalidDataException("无法读取本次网络备份。");
        return journal;
    }
    [DllImport("kernel32.dll")] static extern ulong GetTickCount64();
    static bool JournalFromCurrentBoot(){
        return File.GetLastWriteTimeUtc(JournalFile)>DateTime.UtcNow.AddMilliseconds(-(double)GetTickCount64());
    }
    static void RestoreLocked() {
        if(!Leased)return;
        var journal=ReadJournal();
        if(journal.Controller!="generic" && !SameTun(journal.Before,journal.Applied) && JournalFromCurrentBoot()){
            string ctl=Net.Controller();
            if(ctl==journal.Controller){
                var now=Current(ctl);
                Patch(ctl,now,RestorePlan(journal.Before,journal.Applied,now));
            }
        }
        File.Delete(JournalFile);
    }
    internal static void Restore(){Locked(RestoreLocked);}
    internal static void Prepare(){
        Locked(delegate{
            if(!Enabled)throw new InvalidOperationException("请先启用按需使用。");
            var p=Profile.Load();
            if(Leased){
                var journal=ReadJournal();
                if(JournalFromCurrentBoot()){
                    if(journal.Controller=="generic" && !p.Yunti)return;
                    if(p.Yunti && journal.Controller==Net.Controller() && SameTun(Current(journal.Controller),journal.Applied) && Repair.NetworkReady(p))return;
                }
                RestoreLocked();
            }
            if(!p.Yunti){
                // Other clients keep their own network settings; the normal monitor verifies their actual route.
                Files.Save(JournalFile, Files.Json(new RouteJournal{Controller="generic",Before=new RouteValues(),Applied=new RouteValues()}));
                return;
            }
            string ctl=Net.Controller();
            RouteValues previous=null;
            try{previous=Current(ctl);}catch(System.Net.WebException){
                StartInstalledCloud();
                for(int attempt=0;attempt<12 && previous==null;attempt++){
                    Thread.Sleep(600);
                    try{ctl=Net.Controller();previous=Current(ctl);}catch(System.Net.WebException){}
                }
                if(previous==null)throw new IOException("云梯本机控制服务尚未就绪，请稍后重试。");
            }
            var next=new RouteValues{Mode=previous.Mode,Tun=true,Auto=true,Strict=true,Node=previous.Node};
            Files.Save(JournalFile,Files.Json(new RouteJournal{Before=previous,Applied=next,Controller=ctl}));
            try{
                Patch(ctl,previous,next);
                if(!SpinWait.SpinUntil(()=>Repair.NetworkReady(p),10000))throw new IOException("实际公网路由尚未进入已确认的 TUN 网卡。");
                if(!SameTun(Current(ctl),next))throw new IOException("云梯网卡选项已变更，请确认当前网络。");
            }catch{RestoreLocked();throw;}
        });
    }
    internal static void Intent(string action){
        Files.Save(IntentFile,Files.Json(new{action=action,at=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}));
    }
    internal static void Open(bool safe) {
        string app=Files.GuardPath();
        if(!File.Exists(app))throw new FileNotFoundException("请先打开 EnvGuardCC。");
        if(safe){
            if(Enabled)Intent("safe");
            else Alerts.Show("请先在 EnvGuardCC 设置 → 桌面守护 中确认基线，并启用按需使用。");
        }
        Files.Start(app,"");
    }
    internal static void OpenClaude(){
        if(!Leased || !Enabled || !Ready())throw new InvalidOperationException("守护尚未完成核验。");
        if(Desktop.Running())return;
        var app=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"AnthropicClaude\Claude.exe");
        if(File.Exists(app)&&Desktop.IsDesktop(app)){Files.Start(app,"");return;}
        var family=@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData\Claude_pzs8sxrjxfjjc";
        using(var k=Registry.CurrentUser.OpenSubKey(family)){
            if(k==null)throw new FileNotFoundException("找不到可验证的 Claude 桌面安装，请手动打开。");
        }
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),@"shell:AppsFolder\Claude_pzs8sxrjxfjjc!Claude"){UseShellExecute=false,CreateNoWindow=true});
    }
    static bool Ready(){
        try{
            var s=Files.Dict(Files.Read(Files.StateFile));DateTimeOffset beat;int pid;
            if(Files.S(s,"state")!="ready"||!DateTimeOffset.TryParse(Files.S(s,"utc"),out beat)||Math.Abs((DateTimeOffset.UtcNow-beat).TotalSeconds)>8||!int.TryParse(Files.S(s,"pid"),out pid))return false;
            DateTimeOffset exit,dns;
            var start=File.GetLastWriteTimeUtc(JournalFile);
            if(!DateTimeOffset.TryParse(Files.S(s,"lastExitUtc"),out exit) || !DateTimeOffset.TryParse(Files.S(s,"lastDnsUtc"),out dns) ||
               exit.UtcDateTime<start || dns.UtcDateTime<start)return false;
            using(var worker=Process.GetProcessById(pid))return string.Equals(worker.MainModule.FileName,Files.Exe,StringComparison.OrdinalIgnoreCase);
        }catch{return false;}
    }
    static bool HostRunning(){
        var list=Process.GetProcessesByName("EnvGuardCC");
        try{return list.Any(p=>p.SessionId==Process.GetCurrentProcess().SessionId);}finally{foreach(var p in list)p.Dispose();}
    }
    const string IdleStop=@"Local\EnvGuardCC.OnDemand.IdleStop.v2";
    internal static void PauseIdle(){
        if(!OwnsLogin())return;
        try{using(var stop=EventWaitHandle.OpenExisting(IdleStop))stop.Set();}
        catch(WaitHandleCannotBeOpenedException){return;}
        if(!SpinWait.SpinUntil(()=>{
            try{using(EventWaitHandle.OpenExisting(IdleStop))return false;}
            catch(WaitHandleCannotBeOpenedException){return true;}
        },10000))throw new IOException("按需监听仍在退出。");
    }
    internal static void Idle(bool login){
        bool unique;using(var mutex=new Mutex(true,@"Local\EnvGuardCC.OnDemand.Idle.v2",out unique)){
            if(!unique)return;
            using(var stop=new EventWaitHandle(false,EventResetMode.ManualReset,IdleStop)){
            bool sawDesktop=false, warned=false;
            DateTime gone=DateTime.MinValue, lastIntent=DateTime.MinValue,orphan=DateTime.MinValue;
            // A lease left without a host at sign-in belongs to an earlier use of the client.
            DateTime? loginOrphan=login && Leased && !HostRunning()?(DateTime?)File.GetLastWriteTimeUtc(JournalFile):null;
            while(Enabled){
                try{
                    bool present=Desktop.Running();
                    if(Leased){
                        if(present&&!Ready()){int denied;Desktop.Close(out denied);if(denied>0&&!warned)Alerts.Show("网络仍在核验，请手动退出桌面版。");}
                        if(!HostRunning()){
                            if(orphan==DateTime.MinValue)orphan=DateTime.UtcNow;
                            if((DateTime.UtcNow-orphan).TotalSeconds>6){
                                int refused;Desktop.Close(out refused);if(refused>0)throw new IOException("桌面版仍在运行，等待安全恢复。");
                                Locked(delegate{
                                    if(HostRunning() || !Leased)return;
                                    Watch.StopAndWait();
                                    if(loginOrphan.HasValue && File.GetLastWriteTimeUtc(JournalFile)==loginOrphan.Value)File.Delete(JournalFile);
                                    else RestoreLocked();
                                });
                                sawDesktop=false;
                            }
                        }else orphan=DateTime.MinValue;
                        if(present&&Ready()){sawDesktop=true;gone=DateTime.MinValue;}
                        else if(sawDesktop&&!present&&Ready()){
                            if(gone==DateTime.MinValue)gone=DateTime.UtcNow;
                            if((DateTime.UtcNow-gone).TotalSeconds>=12){Intent("end");sawDesktop=false;gone=DateTime.MinValue;}
                        }else gone=DateTime.MinValue;
                    }else{
                        sawDesktop=false;orphan=DateTime.MinValue;
                        if(present){
                            int denied;Desktop.Close(out denied);
                            if((DateTime.UtcNow-lastIntent).TotalSeconds>8){lastIntent=DateTime.UtcNow;Intent("begin");Open(false);Alerts.Show(denied>0?"请先手动退出桌面版，正在准备网络。":"已暂时关闭提前打开的桌面版。网络就绪后可以手动重新打开，也可使用“安全打开 Claude”。");}
                        }
                    }
                    warned=false;
                }catch(Exception e){if(!warned){Files.Log("按需监听："+e.GetBaseException().Message);warned=true;}}
                if(stop.WaitOne(450))break;
            }
            }
        }
    }
}
}
