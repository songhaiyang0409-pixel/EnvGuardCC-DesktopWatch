using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DesktopGuard {
internal sealed class Probe {
    readonly int interval,limit;
    public readonly string Name;
    public Sample Last; public int Misses; public bool Confirmed, Locked;
    public DateTime Next=DateTime.MinValue, Good=DateTime.MinValue, Started;
    Task<Sample> job; int epoch, launched; bool late;
    public Probe(string name,int seconds,int deadline){Name=name;interval=seconds;limit=deadline;}
    public void Reset(){epoch++;Confirmed=false;Locked=false;Last=null;Misses=0;Good=DateTime.MinValue;Next=DateTime.MinValue;}
    public void Accept(Sample result,DateTime now) {
        Last=result;
        if(result.State=="ok"){Good=now;Misses=0;Confirmed=true;Locked=false;Next=now.AddSeconds(interval);}
        else if(result.State=="fault"){Locked=true;Confirmed=false;Misses=0;Next=now.AddSeconds(12);}
        else{Misses++;if(Misses>=2){Locked=true;Confirmed=false;}Next=now.AddSeconds(Misses>=2?15:2);}
    }
    public void Tick(DateTime now,Func<Sample> run){
        if(job!=null){
            if(job.IsCompleted){if(launched==epoch&&!late)Accept(job.Status==TaskStatus.RanToCompletion?job.Result:Sample.Unknown(Name+"探针失败"),now);job=null;}
            else if(launched==epoch && !late && (now-Started).TotalSeconds>limit){late=true;Accept(Sample.Unknown(Name+"探测超时"),now);}
            else if(launched==epoch&&late&&(now-Started).TotalSeconds>limit+8){Confirmed=false;Locked=true;}
        }
        if(Confirmed && (now-Good).TotalSeconds>interval+limit+14){Confirmed=false;Locked=true;Last=Sample.Unknown(Name+"样本已过期");}
        if(job==null&&now>=Next){launched=epoch;late=false;Started=now;job=Task.Run(run);}
        // Supervision restarts a worker whose OS resolver or network stack never returns.
        if(job!=null&&(now-Started).TotalSeconds>100)throw new IOException(Name+"探针持续无响应");
    }
}
internal static class Alerts {
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd,uint msg,IntPtr w,IntPtr l);
    const string Title="Claude 桌面网络守护";static int showing;
    public static void Show(string text){
        if(Interlocked.Exchange(ref showing,1)!=0)return;
        var t=new Thread(delegate(){try{MessageBox.Show(text,Title,MessageBoxButtons.OK,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button1,MessageBoxOptions.DefaultDesktopOnly);}finally{Interlocked.Exchange(ref showing,0);}});
        t.IsBackground=true;t.SetApartmentState(ApartmentState.STA);t.Start();
    }
    public static bool Drill(){
        Show("这是守护安装自检。已对无联网的测试进程演练，不需要操作。");
        for(int i=0;i<40;i++){Thread.Sleep(100);IntPtr h=FindWindow(null,Title);if(h!=IntPtr.Zero){Thread.Sleep(900);PostMessage(h,0x0010,IntPtr.Zero,IntPtr.Zero);return true;}}return false;
    }
}
internal sealed class Watch {
    readonly Drill drill;
    public Watch(Drill drill=null){this.drill=drill;}
    internal const string StopName=@"Local\ClaudeDesktopNetworkGuard.Stop.v1";
    public static string Flag(string what){return Path.Combine(Files.Home,what+".request");}
    public static void Request(string what){Files.Save(Flag(what),DateTime.UtcNow.ToString("o"));}
    static bool Take(string what){string f=Flag(what);if(!File.Exists(f))return false;try{File.Delete(f);return true;}catch(IOException){return false;}}
    static bool GuardAlive(){
        var items=Process.GetProcessesByName("EnvGuardCC");try{return items.Any(x=>x.SessionId==Process.GetCurrentProcess().SessionId);}finally{foreach(var p in items)p.Dispose();}
    }
    public static void LaunchGuard(Profile p){
        if(GuardAlive())return;string path=Files.GuardPath();
        if(!string.IsNullOrEmpty(path)&&string.Equals(Path.GetFileName(path),"EnvGuardCC.exe",StringComparison.OrdinalIgnoreCase))Files.Start(path,"--envguardcc-login");
    }
    public int Run(EventWaitHandle stopped) {
        Profile p=drill==null?Profile.Load():drill.Profile;var exits=new Probe("出口",60,17);var dns=new Probe("DNS",300,28);
        DateTime began=DateTime.UtcNow, lastTick=began, localAt=DateTime.MinValue, nextLocal=DateTime.MinValue, lastWrite=DateTime.MinValue, lastLaunch=began;
        Task<Tuple<Sample,Link>> localJob=null;DateTime localStart=began;Task<string> repair=null;bool localGood=false,notified=false,everGreen=false;
        int stable=0,totalClosed=0;string why="正在核对本机、三个出口和 DNS",lastState="",repairNote="",lastLink="",alertReason="";
        Sample local=Sample.Unknown(why); Link link=null;
        Files.Log("守护启动，首次验证完成前关闭手动打开的 Claude 桌面版。");
        while(!stopped.WaitOne(0)){
            DateTime now=DateTime.UtcNow;
            if((now-lastTick).TotalSeconds>6 || now<lastTick){exits.Reset();dns.Reset();localGood=false;stable=0;local=Sample.Unknown("系统恢复，正在重新核实网络");nextLocal=DateTime.MinValue;localJob=null;}
            lastTick=now;
            if(drill==null && Take("reload")){p=Profile.Load();exits.Reset();dns.Reset();localGood=false;stable=0;localJob=null;nextLocal=DateTime.MinValue;}
            if(drill==null && Take("repair")&&repair==null){int unclosed;Desktop.Close(out unclosed);exits.Reset();dns.Reset();localGood=false;stable=0;localJob=null;repairNote="检修中";repair=Task.Run(()=>Repair.Run(p));}
            if(drill==null && Take("recheck")){exits.Reset();dns.Reset();localGood=false;stable=0;nextLocal=DateTime.MinValue;}
            if(repair!=null && repair.IsCompleted){repairNote=repair.Status==TaskStatus.RanToCompletion?repair.Result:"检修未完成："+repair.Exception.GetBaseException().Message;Files.Log(repairNote);repair=null;nextLocal=DateTime.MinValue;}
            if(localJob!=null && localJob.IsCompleted){
                if(localJob.Status==TaskStatus.RanToCompletion){local=localJob.Result.Item1;link=localJob.Result.Item2;}else local=Sample.Unknown("本机探测发生异常");
                localJob=null;localAt=now;
                string identity=link==null?"":link.Adapter+"|"+link.Port+"|"+link.TunnelDns+"|"+link.Node;
                if(local.State!="ok" || (lastLink!=""&&identity!=lastLink)){if(localGood||stable>0){exits.Reset();dns.Reset();}localGood=false;stable=0;}
                if(local.State=="ok"){localGood=true;stable=Math.Min(stable+1,2);lastLink=identity;}
            }
            if(localJob!=null&&(now-localStart).TotalSeconds>2.5 && localGood){localGood=false;stable=0;exits.Reset();dns.Reset();local=Sample.Unknown("本机探测超时");}
            if(localJob!=null&&(now-localStart).TotalSeconds>15)throw new IOException("本机检查长时间没有返回");
            if(localJob==null && now>=nextLocal && repair==null){
                localStart=now;nextLocal=now.AddSeconds(1);localJob=Task.Run(delegate {
                    Link l;Sample s=drill==null?Net.Local(p,out l):drill.Local(out l);
                    if(drill==null && s.State=="unknown"){Thread.Sleep(120);s=Net.Local(p,out l);}
                    if(drill==null&&s.State=="ok"&&!GuardAlive())s=Sample.Bad("EnvGuardCC 进程已退出");
                    return Tuple.Create(s,l);
                });
            }
            if(drill==null && !Session.Enabled && !localGood && repair==null && (now-lastLaunch).TotalSeconds>=20){
                lastLaunch=now;try{if(stable==0&&!GuardAlive())LaunchGuard(p);}catch{Files.Log("未能唤起 EnvGuardCC");}
            }
            if(localGood && repair==null && link!=null){Link l=link;exits.Tick(now,()=>drill==null?Net.Exits(p,l):Sample.Ok());dns.Tick(now,()=>drill==null?Net.DnsCheck(p,l):Sample.Ok());}
            bool ready=repair==null && localGood && stable>=2 && exits.Confirmed && dns.Confirmed;
            string state=ready?"ready":"locked";
            if(repair!=null)why="正在检修，桌面端暂时关闭";
            else if(!localGood)why=local.State=="ok"?"正在重验本机网络":local.Reason;
            else if(exits.Locked)why=exits.Last.Reason;
            else if(dns.Locked)why=dns.Last.Reason;
            else if(!ready)why="等待三个出口及 DNS 的新回执";
            else why="本机保护及最近的出口、DNS 实测通过";
            int closed=0,denied=0;
            if(!ready){
                closed=drill==null?Desktop.Close(out denied):drill.Close(out denied);totalClosed+=closed;
                if(closed>0)Files.Log("已关闭 "+closed+" 个已核实的桌面进程："+why);
                if(!notified && (closed>0||denied>0||everGreen||exits.Locked||dns.Locked||(now-began).TotalSeconds>30)){
                    string action=denied>0?"有进程无法核验或关闭，请立即手动退出桌面版。":(closed>0?"已关闭 Claude 桌面版。":"已进入保护，期间打开的 Claude 桌面版会被关闭。");
                    if(drill==null)Alerts.Show(action+"\r\n\r\n"+why+"\r\n\r\n在 EnvGuardCC 设置中的“桌面守护”查看或检修。");else drill.Alerts++;
                    notified=true;alertReason=why;Files.Log((drill==null?"":"[演练] ")+action+" "+why);
                }else if(notified && denied>0 && alertReason!="denied"){alertReason="denied";Files.Log("有桌面候选进程无法核验或关闭。");Alerts.Show("权限不足，请立即手动退出 Claude 桌面版。\r\n"+why);}
            }else{everGreen=true;notified=false;alertReason="";}
            if(lastState!=state){Files.Log((ready?"恢复就绪，桌面版由用户手动打开。":"进入保护。")+" "+why);}
            if(drill!=null)drill.Ready=ready;
            if(drill==null && (lastState!=state || closed>0 || denied>0 || (now-lastWrite).TotalSeconds>=3)){
                Files.Save(Files.StateFile,Files.Json(new {state=state,reason=why,utc=now.ToString("o"),pid=Process.GetCurrentProcess().Id,closed=totalClosed,denied=denied,local=local,exits=exits.Last,dns=dns.Last,lastExitUtc=exits.Good==DateTime.MinValue?"":exits.Good.ToString("o"),lastDnsUtc=dns.Good==DateTime.MinValue?"":dns.Good.ToString("o"),repair=repairNote}));lastWrite=now;
            }
            lastState=state;if(stopped.WaitOne(200))break;
        }
        Files.Log("本次守护会话已结束。");return 0;
    }
    public static void Supervise(){
        bool unique;using(var mutex=new Mutex(true,@"Local\ClaudeDesktopNetworkGuard.Supervisor.v1",out unique)){
            if(!unique)return;
            using(var stop=new EventWaitHandle(false,EventResetMode.ManualReset,StopName)){
                DateTime warned=DateTime.MinValue;
                while(!stop.WaitOne(0)){
                    using(var child=Process.Start(new ProcessStartInfo(Files.Exe,"--watch"){UseShellExecute=false,CreateNoWindow=true})){
                        DateTime started=DateTime.UtcNow,nextCheck=started;
                        while(!child.WaitForExit(300)){
                            if(stop.WaitOne(0)){child.WaitForExit(7000);return;}
                            var now=DateTime.UtcNow;if(now<nextCheck)continue;nextCheck=now.AddSeconds(2);
                            DateTime beat=File.Exists(Files.StateFile)?File.GetLastWriteTimeUtc(Files.StateFile):started;
                            if(beat<started)beat=started;
                            if((now-beat).TotalSeconds>16){
                                int denied;Desktop.Close(out denied);
                                if((now-warned).TotalMinutes>2){Alerts.Show("守护心跳中断，正在保护桌面端并恢复监测。");warned=now;}
                                if((now-beat).TotalSeconds>30){try{child.Kill();}catch(InvalidOperationException){}child.WaitForExit(3000);}
                            }
                        }
                        if(stop.WaitOne(0))return;
                        int refused;int closed=Desktop.Close(out refused);
                        Files.Log("守护进程已退出，正在重启。已关闭桌面进程 "+closed+"。");
                        if((DateTime.UtcNow-warned).TotalMinutes>2){Alerts.Show("守护进程中断，正在恢复。恢复前请保持 Claude 桌面版关闭。");warned=DateTime.UtcNow;}
                    }
                    if(stop.WaitOne(600))break;
                }
            }
        }
    }
    public static void Stop(){try{using(var stop=EventWaitHandle.OpenExisting(StopName)){stop.Set();}}catch(WaitHandleCannotBeOpenedException){}}
    public static void StopAndWait(){
        Stop();
        if (!SpinWait.SpinUntil(() => {
            try { using (EventWaitHandle.OpenExisting(StopName)) return false; }
            catch (WaitHandleCannotBeOpenedException) { return true; }
        }, 8500)) throw new IOException("守护尚在退出，请稍后重试。");
    }
}
}
