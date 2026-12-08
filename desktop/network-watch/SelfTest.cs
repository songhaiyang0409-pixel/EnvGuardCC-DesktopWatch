using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace DesktopGuard {
internal sealed class Drill:IDisposable {
    public readonly Profile Profile=new Profile{Version=1,Adapter="Test",Exit="192.0.2.8",Region="ZZ",Resolvers=new[]{"test"}};
    public volatile bool Bad,Ready; public int Alerts;Process child;
    public Sample Local(out Link l){l=new Link{Adapter="Test",Node="Test",Port=1,TunnelDns="192.0.2.2"};return Bad?Sample.Bad("演练：TUN 路由中断"):Sample.Ok();}
    public Process Spawn(){
        lock(this){if(child!=null)child.Dispose();child=Process.Start(new ProcessStartInfo(Files.Exe,"--fixture"){UseShellExecute=false,CreateNoWindow=true});return child;}
    }
    public int Close(out int denied){
        denied=0;lock(this){if(child==null||child.HasExited)return 0;return Desktop.CloseVerified(child.Id,s=>string.Equals(s,Files.Exe,StringComparison.OrdinalIgnoreCase));}
    }
    public void Dispose(){lock(this){if(child!=null){if(!child.HasExited)child.Kill();child.Dispose();}}}
}
internal static class SelfTest {
    static void Check(bool ok,string why){if(!ok)throw new InvalidDataException("自检未通过："+why);}
    public static int Run(string output,bool popup){
        string root=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)+@"\WindowsApps\Claude_1.2.3.0_x64__pzs8sxrjxfjjc\app\";
        Check(Desktop.IsDesktop(root+"Claude.exe"),"桌面程序识别");Check(!Desktop.IsDesktop(root+@"resources\claude.exe"),"桌面包内 CLI 识别");
        Check(!Desktop.IsDesktop(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),@".local\bin\claude.exe")),"同名 CLI 隔离");
        var clock=DateTime.UtcNow;var probe=new Probe("DNS",300,28);probe.Accept(Sample.Ok(),clock);probe.Accept(Sample.Unknown("超时"),clock);
        Check(probe.Confirmed&&!probe.Locked,"单次超时");probe.Accept(Sample.Unknown("超时"),clock);Check(!probe.Confirmed&&probe.Locked,"连续超时");
        probe.Accept(Sample.Ok(),clock);probe.Accept(Sample.Bad("异常 DNS"),clock);Check(probe.Locked&&!probe.Confirmed,"首次确认的泄露");
        var baseline="mode: direct\r\ndns:\r\n  nameserver:\r\n    - https://dns.alidns.com/dns-query\r\n    - https://doh.pub/dns-query\r\nproxies:\r\n  - dummy\r\ntun:\r\n  enable: false\r\n  auto-route: true\r\n";
        string patch=Repair.Desired(baseline);Check(patch.Contains("strict-route: true")&&patch.Contains(Net.SecureDns[0])&&patch.Contains("  - dummy"),"定向检修");
        Check(Repair.Desired(patch)==patch,"重复检修");
        var previous=new RouteValues{Mode="direct",Tun=false,Auto=false,Strict=false,Node="A"};
        var applied=new RouteValues{Mode="global",Tun=true,Auto=true,Strict=true,Node="B"};
        var restored=Session.RestorePlan(previous,applied,applied);
        Check(restored.Mode=="global"&&!restored.Tun&&!restored.Strict&&!restored.Auto&&restored.Node=="B","旧会话只恢复 TUN 字段");
        var external=new RouteValues{Mode="rule",Tun=true,Auto=true,Strict=true,Node="C"};
        var kept=Session.RestorePlan(previous,applied,external);
        Check(kept.Mode=="rule"&&!kept.Tun&&kept.Node=="C","保留手动更改");
        var mixed=new RouteValues{Mode="rule",Tun=true,Auto=false,Strict=true,Node="new node"};
        var unowned=Session.RestorePlan(applied,applied,mixed);
        Check(unowned.Tun && !unowned.Auto && unowned.Strict && unowned.Mode=="rule" && unowned.Node=="new node","无所有权不回滚");
        var partiallyChanged=new RouteValues{Mode="rule",Tun=true,Auto=true,Strict=false,Node="original"};
        var partial=Session.RestorePlan(partiallyChanged,applied,mixed);
        Check(partial.Tun && !partial.Auto && !partial.Strict && partial.Node=="new node","保留手动网卡更改，只撤回本次严格路由");
        var cold=Files.Dict("{\"mode\":\"rule\",\"tun\":{\"enable\":false,\"auto-route\":true}}");
        var coldRoute=Session.ReadRoute(cold,"original");
        Check(!coldRoute.Tun && !coldRoute.Strict && coldRoute.Auto && coldRoute.Node=="original","重启后省略严格路由");
        Files.Sub(cold,"tun")["strict-route"]="wrong type";
        bool rejected=false;
        try{Session.ReadRoute(cold,"original");}catch(InvalidDataException){rejected=true;}
        Check(rejected,"忽略不受支持的网卡状态前必须报错");
        const string prefs="{ \"proxy_mode\" : \"global\", \"tun\":true, \"keep\": \"custom value\" }";
        foreach(string userMode in new[]{"global","rule"}){
            string original=prefs.Replace("global",userMode);
            string daily=Session.PreferencesWith(original,false,"ignored");
            Check(daily==original.Replace("\"tun\":true","\"tun\":false") && Session.PreferencesWith(daily,true,"ignored")==original,"保留用户选定的模式与格式");
            string legacy=prefs.Replace("global","direct");
            Check(Session.PreferencesWith(legacy,true,userMode)==original,"迁移旧偏好时沿用已确认的模式");
        }
        bool unknownModeRejected=false;
        try{Session.PreferencesWith(prefs.Replace("global","direct"),false,"direct");}
        catch(InvalidDataException){unknownModeRejected=true;}
        Check(unknownModeRejected,"缺少旧模式依据时不写入偏好");
        long first,second;int alerts;
        using(var drill=new Drill())using(var end=new EventWaitHandle(false,EventResetMode.ManualReset)){
            var watcher=Task.Run(()=>new Watch(drill).Run(end));
            try{Check(SpinWait.SpinUntil(()=>drill.Ready,6000),"正常放行");
                var f=drill.Spawn();var t=Stopwatch.StartNew();drill.Bad=true;Check(f.WaitForExit(4000),"异常关闭测试进程");first=t.ElapsedMilliseconds;
                var g=drill.Spawn();t.Restart();Check(g.WaitForExit(2500),"锁定时再次启动");second=t.ElapsedMilliseconds;
                Check(SpinWait.SpinUntil(()=>drill.Alerts==1,1500),"告警去重");drill.Bad=false;
                Check(SpinWait.SpinUntil(()=>drill.Ready,6000),"新回执恢复");alerts=drill.Alerts;
            }finally{end.Set();watcher.Wait(6000);}
        }
        bool shown=popup&&Alerts.Drill();if(popup)Check(shown,"同一桌面弹窗可见性");
        Program.WriteResult(output,new{ok=true,faultToExitMs=first,relaunchToExitMs=second,alerts=alerts,actualPopupVerified=shown,recovery=true,cliExcluded=true,remoteFailuresTested=true,repairIdempotent=true});return 0;
    }
}
}
