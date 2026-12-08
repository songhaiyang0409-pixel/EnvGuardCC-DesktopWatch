using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace DesktopGuard {
internal static class Repair {
    static string SetScalar(string src,string key,string value,string indent) {
        var re=new Regex("(?m)^"+indent+Regex.Escape(key)+@":[^\r\n]*(?=\r?$)");
        if(re.Matches(src).Count!=1)throw new InvalidDataException("无法唯一识别 "+key);return re.Replace(src,indent+key+": "+value,1);
    }
    static string EditTun(string cfg, bool enable, bool strict, bool setEnable){
        string t=Net.Section(cfg,"tun");if(t.Length==0)throw new InvalidDataException("未找到 TUN 配置段");
        string next=t;if(setEnable)next=SetScalar(next,"enable",enable?"true":"false","  ");
        if(Regex.IsMatch(next,@"(?m)^  strict-route:"))next=SetScalar(next,"strict-route",strict?"true":"false","  ");
        else if(strict){var m=Regex.Match(next,@"(?m)^  auto-route:[^\r\n]*(\r?\n)");if(!m.Success)throw new InvalidDataException("无法识别自动路由");next=next.Insert(m.Index+m.Length,"  strict-route: true"+m.Groups[1].Value);}
        return cfg.Replace(t,next);
    }
    internal static string Desired(string cfg){
        string[] old=Net.DnsValues(cfg);var known=new[]{"https://dns.alidns.com/dns-query","https://doh.pub/dns-query"};
        if(old.Length!=2 || !(new HashSet<string>(old).SetEquals(known)||new HashSet<string>(old).SetEquals(Net.SecureDns)))throw new InvalidDataException("发现自定义 DNS 列表，请先在云梯确认配置。");
        string list=Net.DnsList(cfg);string segment=Net.Section(cfg,"dns");
        return EditTun(cfg.Replace(segment,segment.Replace(list,list.Replace(known[0],Net.SecureDns[0]).Replace(known[1],Net.SecureDns[1]))),false,true,false);
    }
    static string Live(string cfg,string ctl,string mode,bool tun,bool strict){
        return EditTun(SetScalar(SetScalar(cfg,"mode",mode,""),"external-controller",new Uri(ctl).Authority,""),tun,strict,true);
    }
    static void Put(string ctl,string route,object value){
        Net.Request(ctl+route,0,15000,262144,"PUT",Files.Json(value));
    }
    static Dictionary<string,string> Selections(string ctl){
        var raw=Files.Sub(Net.Core(ctl,"/proxies",4000),"proxies");
        return raw.Where(e=>Files.S(e.Value as Dictionary<string,object>,"type")=="Selector")
            .ToDictionary(e=>e.Key,e=>Files.S(e.Value as Dictionary<string,object>,"now"));
    }
    static void Apply(string ctl,string payload,Dictionary<string,string> selections){
        Put(ctl,"/configs?force=false",new{payload=payload});var actual=Selections(ctl);
        foreach(var s in selections){string current;if(!actual.TryGetValue(s.Key,out current))throw new InvalidDataException("订阅分组已变化");
            if(current!=s.Value)Put(ctl,"/proxies/"+Uri.EscapeDataString(s.Key),new{name=s.Value});}
    }
    static string BindLocal(string yaml){return SetScalar(SetScalar(yaml,"allow-lan","false",""),"bind-address","127.0.0.1","");}
    public static void RestrictListener(){
        if(!File.Exists(Path.Combine(Files.Cloud,"service.xml")))return;
        string ctl=Net.Controller(),path=Path.Combine(Files.Cloud,"config.yaml");var live=Net.Core(ctl,"/configs");
        int port=Convert.ToInt32(Files.Val(live,"mixed-port"));if(port<=0)throw new IOException("云梯代理端口未开启");
        string before=Files.Read(path),after=BindLocal(before);bool touched=false;
        try {
            if(Files.B(live,"allow-lan") || Files.S(live,"bind-address")!="127.0.0.1" || !Net.LocalListener(port)){
                var update=new Dictionary<string,object>{{"allow-lan",false},{"bind-address","127.0.0.1"}};
                touched=true;Net.Request(ctl+"/configs",0,6500,65536,"PATCH",Files.Json(update));Thread.Sleep(400);
            }
            if(!Net.LocalListener(port))throw new IOException("TCP 或 UDP 仍在接受非本机连接");
            if(Files.Read(path)!=before)throw new IOException("云梯正在更新订阅，请稍后再试");
            if(before!=after)Files.Save(path,after);
        }catch{
            if(touched){var old=new Dictionary<string,object>{{"allow-lan",Files.B(live,"allow-lan")},{"bind-address",Files.S(live,"bind-address")}};
                Net.Request(ctl+"/configs",0,6500,65536,"PATCH",Files.Json(old));}throw;
        }
    }
    public static string Run(Profile p,bool preserveSharing=false){
        if(!File.Exists(Path.Combine(Files.Cloud,"service.xml")))return "通用 TUN 模式已请求重新检测。代理设置请在自己的客户端中修改。";
        bool localOnly=p==null?!preserveSharing:!p.AllowLanSharing;
        if(localOnly)RestrictListener();
        string ctl=Net.Controller(),path=Path.Combine(Files.Cloud,"config.yaml");
        var general=Net.Core(ctl,"/configs");var tunnel=Files.Sub(general,"tun");
        var available=Net.Core(ctl,"/proxies/GLOBAL");string node=p==null?Files.S(available,"now"):p.Node;
        if(string.IsNullOrWhiteSpace(node)||node=="DIRECT"||node=="REJECT"||!Files.Strings(Files.Val(available,"all")).Contains(node))throw new InvalidDataException("请先在云梯的全局模式选定自己的可用节点。");
        string before=Files.Read(path),after=Desired(before);bool current=Files.S(general,"mode")=="global" && Files.B(tunnel,"enable") && Files.B(tunnel,"strict-route") && Files.S(available,"now")==node;
        string preferences=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"yunti\vortex.json");
        string oldPrefs=null,newPrefs=null;
        if(File.Exists(preferences)){
            oldPrefs=Files.Read(preferences);var values=Files.Dict(oldPrefs);
            if(!values.ContainsKey("tun")||!values.ContainsKey("proxy_mode"))throw new InvalidDataException("云梯偏好设置格式已变化");
            var modeRe=new Regex(@"(""proxy_mode""\s*:\s*)""(?:global|rule|direct)""");
            var tunRe=new Regex(@"(""tun""\s*:\s*)(?:true|false)\b");
            if(modeRe.Matches(oldPrefs).Count!=1||tunRe.Matches(oldPrefs).Count!=1)throw new InvalidDataException("云梯偏好无法安全更新");
            newPrefs=tunRe.Replace(modeRe.Replace(oldPrefs,m=>m.Groups[1].Value+"\"global\""),m=>m.Groups[1].Value+"true");
        }
        bool routeWorks=NetworkReady(p);
        if(before==after&&current&&routeWorks&&oldPrefs==newPrefs)return "云梯设置与实际路由已就位，正在重新实测。";
        var rr=Files.Val(Net.Core(ctl,"/rules",5000),"rules") as System.Collections.ICollection;
        int disk=Regex.Matches(Net.Section(before,"rules"),@"(?m)^\s*-\s+\S").Count;
        if(rr==null||disk==0||disk!=rr.Count)throw new InvalidDataException("运行规则与云梯保存的订阅不一致，请先在云梯同步。");
        var old=Selections(ctl);var selected=new Dictionary<string,string>(old);selected["GLOBAL"]=node;
        string oldPayload=Live(before,ctl,Files.S(general,"mode"),Files.B(tunnel,"enable"),Files.B(tunnel,"strict-route"));
        bool attempted=false,committed=false;
        try{
            if(Files.Read(path)!=before)throw new IOException("云梯正在更新订阅，请稍后再试。");
            attempted=true;Apply(ctl,Live(after,ctl,"global",true,true),selected);
            var check=Net.Core(ctl,"/configs");if(!Files.B(Files.Sub(check,"tun"),"strict-route")||!Files.B(Files.Sub(check,"tun"),"enable")||Files.S(check,"mode")!="global"||Selections(ctl)["GLOBAL"]!=node)throw new IOException("云梯没有应用设置");
            if(!NetworkReady(p))throw new IOException("TUN 没有接管公网路由");
            int port=Convert.ToInt32(Files.Val(check,"mixed-port"));var h=Net.Request("https://1.1.1.1/cdn-cgi/trace",port,7500,32768);
            if(!Regex.IsMatch(h,@"(?m)^ip="))throw new IOException("出口未返回有效结果");
            if(Files.Read(path)!=before)throw new IOException("订阅在检修时发生变化");
            if(before!=after){Files.Save(path,after);committed=true;}
            if(oldPrefs!=newPrefs){if(Files.Read(preferences)!=oldPrefs)throw new IOException("云梯偏好已被修改，请重试。");Files.Save(preferences,newPrefs);}
            return "已应用全局模式、原节点、TUN 严格路由和加密 DNS，正在重新实测。";
        }catch{
            if(attempted){try{Apply(ctl,oldPayload,old);}catch{throw new IOException("云梯未能恢复检修前的运行状态，请打开客户端检查。");}}
            if(committed && Files.Read(path)==after)Files.Save(path,before);
            throw;
        }
    }
    internal static bool NetworkReady(Profile p){
        try{
            var ip=System.Net.IPAddress.Parse("1.1.1.1");
            using(var s=new System.Net.Sockets.Socket(ip.AddressFamily,System.Net.Sockets.SocketType.Dgram,System.Net.Sockets.ProtocolType.Udp)){
                s.Connect(ip,443);var src=((IPEndPoint)s.LocalEndPoint).Address;
                return System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().Any(n=>
                    n.OperationalStatus==System.Net.NetworkInformation.OperationalStatus.Up && (p==null?Regex.IsMatch(n.Name+" "+n.Description,@"(?i)\b(meta|tun|wintun)\b"):n.Name==p.Adapter) && n.GetIPProperties().UnicastAddresses.Any(a=>a.Address.Equals(src)));
            }
        }catch{return false;}
    }
}
}
