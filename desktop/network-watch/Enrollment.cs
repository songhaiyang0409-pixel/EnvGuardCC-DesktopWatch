using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DesktopGuard {
internal static class Enrollment {
    static Sample Confirm(Func<Sample> run){var first=run();if(first.State!="unknown")return first;Thread.Sleep(1500);return run();}
    public static Profile Inspect(out string details,bool preserveSharing=false){

        Link link;Sample local=Net.Local(null,out link,preserveSharing);if(local.State!="ok")throw new InvalidDataException(local.Reason+"。请核对代理、EnvGuardCC 防护及 TUN。");
        var a=Task.Run(()=>Confirm(()=>Net.Exits(null,link)));var d=Task.Run(()=>Confirm(()=>Net.DnsCheck(null,link)));
        if(!Task.WaitAll(new Task[]{a,d},65000))throw new TimeoutException("公网核验超时，请稍后再检测。");
        if(a.Result.State!="ok"||d.Result.State!="ok")throw new InvalidDataException(a.Result.Reason+" "+d.Result.Reason);
        var ips=a.Result.Data;string region=ips["region"];
        if(ips["exit"]!=local.Data["guardExit"])throw new InvalidDataException("EnvGuardCC 与独立探针的常规出口不一致");
        var owners=d.Result.Data["owners"].Split('|').ToList();
        if(owners.Count==0||owners.Any(o=>!o.StartsWith(region+"/")))throw new InvalidDataException("DNS 解析方地区与所选出口不同，需要先核实");
        if(link.Yunti){owners.Add(region+"/Cloudflare");owners.Add(region+"/Google");}
        string path=Files.GuardPath();if(path=="")throw new InvalidDataException("请先打开 EnvGuardCC，让安装程序确认其位置。");
        var p=new Profile{Version=1,Exit=ips["exit"],Region=region,Adapter=link.Adapter,Node=link.Node,GuardExe=path,Yunti=link.Yunti,AllowLanSharing=preserveSharing,Resolvers=owners.Distinct().ToArray()};
        details="常规出口   "+p.Exit+"  ("+region+")\r\n国内检测站   "+ips["domestic"]+"\r\nClaude 公开页   "+ips["claude"]+"  ("+ips["claudeRegion"]+")\r\n网卡   "+link.Adapter+"\r\n节点   "+(link.Node??"由本机代理客户端管理")+"\r\nDNS   "+string.Join("、",owners.Distinct());
        return p;
    }
    public static bool LoginEnabled(){
        using(var k=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
            return k!=null && string.Equals(Convert.ToString(k.GetValue(Files.RunName)),"\""+Files.Exe+"\" --supervise",StringComparison.OrdinalIgnoreCase);
    }
    public static void SetLogin(bool enabled){
        using(var k=Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")){
            string command="\""+Files.Exe+"\" --supervise";
            bool ours=string.Equals(Convert.ToString(k.GetValue(Files.RunName)),command,StringComparison.OrdinalIgnoreCase);
            if(enabled&&!ours)k.SetValue(Files.RunName,command);
            if(!enabled&&ours)k.DeleteValue(Files.RunName);
            if(string.Equals(Convert.ToString(k.GetValue("ClaudeDesktopNetworkGuard")),command,StringComparison.OrdinalIgnoreCase))k.DeleteValue("ClaudeDesktopNetworkGuard");
        }
    }
}
}
