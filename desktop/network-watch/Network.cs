using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using Microsoft.Win32;

namespace DesktopGuard {
internal sealed class Link {
    public string Adapter, TunnelDns, Node; public bool Yunti; public int Port;
}
internal static class Net {
    internal static string Section(string yaml,string name){return Regex.Match(yaml,@"(?ms)^"+Regex.Escape(name)+@":[ \t]*\r?\n.*?(?=^[^\s#]|\z)").Value;}
    internal static readonly string[] SecureDns={"https://1.1.1.1/dns-query#GLOBAL","https://8.8.8.8/dns-query#GLOBAL"};
    internal static string DnsList(string yaml){return Regex.Match(Section(yaml,"dns"),@"(?m)^  nameserver:[ \t]*\r?\n(?:[ \t]+-[ \t]+[^\r\n]+(?:\r?\n|$))+").Value;}
    internal static string[] DnsValues(string yaml){return Regex.Matches(DnsList(yaml),@"(?m)^[ \t]+-[ \t]+([^\r\n]+)").Cast<Match>().Select(m=>m.Groups[1].Value.Trim().Trim('\'','"')).ToArray();}
    internal static string Controller(){
        var xml=new XmlDocument{XmlResolver=null};xml.LoadXml(Files.Read(Path.Combine(Files.Cloud,"service.xml")));
        var a=xml.SelectSingleNode("/service/arguments");
        var m=Regex.Match(a==null?"":a.InnerText,@"(?:^|\s)-ext-ctl\s+""?(127\.0\.0\.1:\d{1,5})""?(?=\s|$)");
        if(!m.Success)throw new InvalidDataException("云梯控制接口未就绪"); return "http://"+m.Groups[1].Value;
    }
    internal static string Request(string uri,int port,int ms,int limit,string method="GET",string payload=null) {
        var req=(HttpWebRequest)WebRequest.Create(uri);
        req.Proxy=port>0 ? new WebProxy("http://127.0.0.1:"+port) : null; req.Method=method;req.AllowAutoRedirect=false;
        req.Timeout=ms;req.ReadWriteTimeout=ms;req.UserAgent="ClaudeDesktopNetworkGuard/1.0";req.AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate;
        if(payload!=null){var b=Encoding.UTF8.GetBytes(payload);req.ContentType="application/json; charset=utf-8";req.ContentLength=b.Length;using(var w=req.GetRequestStream())w.Write(b,0,b.Length);}
        using(var res=(HttpWebResponse)req.GetResponse()){
            if((int)res.StatusCode<200 || (int)res.StatusCode>299)throw new IOException("HTTP "+(int)res.StatusCode);
            using(var stream=res.GetResponseStream())using(var rd=new StreamReader(stream,Encoding.UTF8)){
                var text=new StringBuilder();var buf=new char[4096];int n;
                while((n=rd.Read(buf,0,buf.Length))>0){if(text.Length+n>limit)throw new InvalidDataException("响应超出限制");text.Append(buf,0,n);}return text.ToString();
            }
        }
    }
    internal static Dictionary<string,object> Core(string url,string route,int timeout=900){return Files.Dict(Request(url+route,0,timeout,2000000));}
    static bool Vpn(NetworkInterface n){return n.NetworkInterfaceType==NetworkInterfaceType.Tunnel || Regex.IsMatch(n.Name+" "+n.Description,@"\b(?:Wintun|Tun\d*|Mihomo|Clash|Meta|WireGuard|sing-box)\b",RegexOptions.IgnoreCase);}
    static string Route(string addr,bool optional){
        var ip=IPAddress.Parse(addr);
        using(var s=new Socket(ip.AddressFamily,SocketType.Dgram,ProtocolType.Udp)){
            try{s.Connect(new IPEndPoint(ip,443));return ((IPEndPoint)s.LocalEndPoint).Address.ToString();}
            catch(SocketException e){if(optional && (e.SocketErrorCode==SocketError.NetworkUnreachable||e.SocketErrorCode==SocketError.HostUnreachable||e.SocketErrorCode==SocketError.AddressNotAvailable||e.SocketErrorCode==SocketError.AddressFamilyNotSupported))return null;throw;}
        }
    }
    static int SystemProxy() {
        using(var k=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings")){
            if(k==null||Convert.ToInt32(k.GetValue("ProxyEnable",0))==0)return 0;
            string spec=Convert.ToString(k.GetValue("ProxyServer",""));
            var m=Regex.Match(spec,@"(?:^|;)(?:https?=)?(?:https?://)?(?:127\.0\.0\.1|localhost):(\d{1,5})(?:;|$)",RegexOptions.IgnoreCase);
            if(!m.Success)throw new InvalidDataException("系统代理没有指向可核对的本机端口");
            return int.Parse(m.Groups[1].Value);
        }
    }
    internal static bool LocalListener(int port){
        if(port<=0)return true;
        var system=IPGlobalProperties.GetIPGlobalProperties();
        var tcp=system.GetActiveTcpListeners().Where(e=>e.Port==port).ToArray();
        return tcp.Length>0 && tcp.Concat(system.GetActiveUdpListeners().Where(e=>e.Port==port)).All(e=>IPAddress.IsLoopback(e.Address));
    }
    internal static Sample Local(Profile p,out Link link,bool preserveSharing=false) {
        link=new Link();
        try{
            bool cloud=File.Exists(Path.Combine(Files.Cloud,"service.xml"));link.Yunti=cloud;
            if(p!=null && p.Yunti!=cloud)return Sample.Bad("代理客户端类型发生变化");
            var all=NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up).ToArray();
            var source=Route("1.1.1.1",false);
            var ncard=all.FirstOrDefault(n=>n.GetIPProperties().UnicastAddresses.Any(a=>a.Address.ToString()==source));
            if(ncard==null||!Vpn(ncard))return Sample.Bad("公网 IPv4 路由已离开 TUN");
            link.Adapter=ncard.Name;
            if(p!=null && link.Adapter!=p.Adapter)return Sample.Bad("实际出接口已从 "+p.Adapter+" 变为 "+link.Adapter);
            var owned=new HashSet<string>(ncard.GetIPProperties().UnicastAddresses.Select(a=>a.Address.ToString()));
            foreach(var target in new[]{"208.67.222.222","2606:4700:4700::1111","2001:4860:4860::8888"}){
                string src=Route(target,target.Contains(":"));if(src!=null&&!owned.Contains(src))return Sample.Bad("公网路由绕开 TUN（"+target+"）");
            }
            var dns=ncard.GetIPProperties().DnsAddresses.FirstOrDefault(a=>a.AddressFamily==AddressFamily.InterNetwork);
            if(dns==null)return Sample.Bad("TUN 没有可验证的 IPv4 DNS");link.TunnelDns=dns.ToString();
            int systemProxy=SystemProxy();link.Port=systemProxy;
            if(cloud){
                string ctl=Controller();
                var cfg=Core(ctl,"/configs");var tun=Files.Sub(cfg,"tun");
                if(!Files.B(tun,"enable")||Files.S(tun,"device")!=link.Adapter)return Sample.Bad("云梯 TUN 已关闭或网卡不一致");
                if(!Files.B(tun,"strict-route"))return Sample.Bad("云梯 TUN 严格路由已关闭");
                if(!string.Equals(Files.S(cfg,"mode"),"global",StringComparison.OrdinalIgnoreCase))return Sample.Bad("云梯退出了全局模式");
                link.Port=Convert.ToInt32(Files.Val(cfg,"mixed-port"));
                if(link.Port<=0 || link.Port>65535 || (systemProxy>0 && link.Port!=systemProxy))return Sample.Bad("系统代理与云梯监听端口不一致");
                var node=Core(ctl,"/proxies/GLOBAL");link.Node=Files.S(node,"now");
                if(string.IsNullOrWhiteSpace(link.Node)||link.Node=="DIRECT"||link.Node=="REJECT")return Sample.Bad("云梯未选中可用的代理节点");
                if(p!=null&&link.Node!=p.Node)return Sample.Bad("云梯选中的节点已变化");
                if(!new HashSet<string>(DnsValues(Files.Read(Path.Combine(Files.Cloud,"config.yaml")))).SetEquals(SecureDns))return Sample.Bad("云梯的加密 DNS 配置已变化");
            }
            bool localOnly=p==null?!preserveSharing:!p.AllowLanSharing;
            if(localOnly && !LocalListener(link.Port))return Sample.Bad("代理端口没有只绑定本机，请检修监听范围");
            var pref=Files.Dict(Files.Read(Path.Combine(Files.GuardState,"protection-preference.json")));
            var mon=Files.Dict(Files.Read(Path.Combine(Files.GuardState,"session-monitor-state.json")));DateTimeOffset updated;
            if(!Files.B(pref,"enabled")||!Files.B(mon,"active")||Files.B(mon,"guardActive")||Files.S(mon,"tunState")!="ready")return Sample.Bad("EnvGuardCC 的受保护通道未就绪");
            if(!DateTimeOffset.TryParse(Files.S(mon,"updatedAt"),out updated)||Math.Abs((DateTimeOffset.UtcNow-updated).TotalSeconds)>125)return Sample.Bad("EnvGuardCC 监测数据已超过 125 秒未更新");
            if(Convert.ToInt32(Files.Val(mon,"quicBlockedPrograms"))<1)return Sample.Bad("EnvGuardCC 未报告有效的 QUIC 防火墙规则");
            string address=Files.S(Files.Sub(mon,"currentExit"),"ip");IPAddress parsed;
            if(!IPAddress.TryParse(address,out parsed))return Sample.Unknown("EnvGuardCC 尚未确认出口");
            if(p!=null&&address!=p.Exit)return Sample.Bad("EnvGuardCC 出口变化，当前 "+address);
            var ok=Sample.Ok();ok.Data["guardExit"]=address;ok.Data["adapter"]=link.Adapter;ok.Data["node"]=link.Node??"";ok.Data["port"]=link.Port.ToString();ok.Data["tunDns"]=link.TunnelDns;ok.Data["监听范围"]=link.Port==0?"无本机代理端口":localOnly?"仅本机":"保留已有共享设置";return ok;
        }catch(Exception e){return Sample.Unknown("无法核实本机保护（"+e.GetType().Name+"）");}
    }
    static Dictionary<string,string> Trace(string host,int port){
        var raw=Request("https://"+host+"/cdn-cgi/trace",port,6000,32768);
        var kv=new Dictionary<string,string>();foreach(Match m in Regex.Matches(raw,@"(?m)^(ip|loc)=([^\r\n]+)"))kv[m.Groups[1].Value]=m.Groups[2].Value.Trim();
        IPAddress ip;if(!kv.ContainsKey("ip")||!IPAddress.TryParse(kv["ip"],out ip)||!kv.ContainsKey("loc")||!Regex.IsMatch(kv["loc"],"^[A-Z]{2}$"))throw new InvalidDataException();return kv;
    }
    static string Domestic(int port){
        foreach(var host in new[]{DateTime.UtcNow.Year+".ip138.com","my.ip.cn"})try{
            string body=Request("https://"+host+"/",port,4500,262144);var m=Regex.Match(body,@"(?<![\d.])(?:\d{1,3}\.){3}\d{1,3}(?![\d.])");
            IPAddress ip;if(m.Success&&IPAddress.TryParse(m.Value,out ip))return ip.ToString();
        }catch{}throw new IOException();
    }
    internal static Sample Exits(Profile p,Link link){
        var result=Sample.Ok();
        var standard=Task.Run(()=>Trace("1.1.1.1",link.Port));var claude=Task.Run(()=>Trace("claude.ai",link.Port));var cn=Task.Run(()=>Domestic(link.Port));
        var viaTun=link.Port>0?Task.Run(()=>Trace("1.1.1.1",0)):standard;
        try{Task.WaitAll(standard,claude,cn,viaTun);}catch(AggregateException){}
        if(standard.Status==TaskStatus.RanToCompletion){result.Data["exit"]=standard.Result["ip"];result.Data["region"]=standard.Result["loc"];}
        if(claude.Status==TaskStatus.RanToCompletion){result.Data["claude"]=claude.Result["ip"];result.Data["claudeRegion"]=claude.Result["loc"];}
        if(cn.Status==TaskStatus.RanToCompletion)result.Data["domestic"]=cn.Result;
        if(viaTun.Status==TaskStatus.RanToCompletion)result.Data["TUN"]=viaTun.Result["ip"];
        string expect=p==null ? (result.Data.ContainsKey("exit")?result.Data["exit"]:null) : p.Exit;
        string region=p==null ? (result.Data.ContainsKey("region")?result.Data["region"]:null) : p.Region;
        foreach(var key in new[]{"exit","domestic","TUN"})if(expect!=null&&result.Data.ContainsKey(key)&&result.Data[key]!=expect)return result.Fail("常规出口与基线不同（"+result.Data[key]+"）");
        foreach(var key in new[]{"region","claudeRegion"})if(region!=null&&result.Data.ContainsKey(key)&&result.Data[key]!=region)return result.Fail("出口地区变化（"+result.Data[key]+"）");
        if(result.Data.Count!=6){result.State="unknown";result.Reason="出口探针未返回："+string.Join("、",new[]{standard.IsFaulted?"Cloudflare":null,claude.IsFaulted?"Claude 公开页":null,cn.IsFaulted?"国内检测站":null,viaTun.IsFaulted?"TUN 公网出口":null}.Where(k=>k!=null));}
        return result;
    }
    static void DirectDns(string name,string resolver){
        byte[] id=Guid.NewGuid().ToByteArray();var packet=new List<byte>(new byte[]{id[0],id[1],1,0,0,1,0,0,0,0,0,0});
        foreach(var label in name.Split('.')){packet.Add((byte)label.Length);packet.AddRange(Encoding.ASCII.GetBytes(label));}packet.AddRange(new byte[]{0,0,1,0,1});
        using(var udp=new UdpClient(AddressFamily.InterNetwork)){udp.Client.ReceiveTimeout=2500;udp.Connect(IPAddress.Parse(resolver),53);byte[] d=packet.ToArray();udp.Send(d,d.Length);
            IPEndPoint sender=null;byte[] answer=udp.Receive(ref sender);if(answer.Length<12||answer[0]!=id[0]||answer[1]!=id[1]||(answer[2]&128)==0)throw new IOException();}
    }
    const string Site="https://ip.net.coffee";
    static readonly Dictionary<string,string> GeoCache=new Dictionary<string,string>();
    static string Owner(string address,int port){
        lock(GeoCache){string cached;if(GeoCache.TryGetValue(address,out cached))return cached;}
        var geo=Files.Dict(Request(Site+"/api/geoip/"+address,port,4500,65536));
        string country=Files.S(geo,"country_code").ToUpperInvariant();string isp=Files.S(geo,"isp");
        if(!Regex.IsMatch(country,"^[A-Z]{2}$")||string.IsNullOrWhiteSpace(isp))throw new InvalidDataException();
        string owner=country+"/"+(isp.IndexOf("Cloudflare",StringComparison.OrdinalIgnoreCase)>=0?"Cloudflare":isp.IndexOf("Google",StringComparison.OrdinalIgnoreCase)>=0?"Google":isp);
        lock(GeoCache){if(GeoCache.Count>512)GeoCache.Clear();GeoCache[address]=owner;}return owner;
    }
    static string[] ObserveDns(string path,Link link){
        string token=Guid.NewGuid().ToString("N"),name=token+"-1.d.ip.net.coffee";
        try{if(path=="Windows")Dns.GetHostAddresses(name);else if(path=="TUN")DirectDns(name,link.TunnelDns);
            else Request("https://"+name+"/pixel.gif",link.Port,4000,32000);}catch{}
        for(int round=0;round<3;round++){
            Thread.Sleep(round==0?1800:1000);
            var response=Files.Dict(Request(Site+"/api/dns/result/"+token,link.Port,4500,65536));
            var seen=Files.Strings(Files.Val(response,"dns_servers")).Distinct().ToArray();
            if(seen.Length==0)continue;
            return seen.Select(ip=>{IPAddress a;if(!IPAddress.TryParse(ip,out a))throw new InvalidDataException();return Owner(a.ToString(),link.Port);}).Distinct().OrderBy(v=>v).ToArray();
        }throw new IOException();
    }
    static int PublicStatus(string url,int port){
        var request=(HttpWebRequest)WebRequest.Create(url);request.Method="HEAD";request.Timeout=7000;request.ReadWriteTimeout=7000;
        request.Proxy=port>0?new WebProxy("http://127.0.0.1:"+port):null;request.AllowAutoRedirect=false;request.UserAgent="ClaudeDesktopNetworkGuard/1.0";
        try{using(var resp=(HttpWebResponse)request.GetResponse())return (int)resp.StatusCode;}
        catch(WebException e){using(var resp=e.Response as HttpWebResponse){if(resp!=null)return (int)resp.StatusCode;}return 0;}
    }
    internal static Sample DnsCheck(Profile p,Link link){
        string[] paths=link.Port>0?new[]{"Windows","TUN","本地代理"}:new[]{"Windows","TUN"};
        var home=Task.Run(()=>PublicStatus("https://claude.ai/",link.Port));var anthropic=Task.Run(()=>PublicStatus("https://www.anthropic.com/",link.Port));
        var jobs=paths.ToDictionary(k=>k,k=>Task.Run(()=>ObserveDns(k,link)));
        try{Task.WaitAll(jobs.Values.ToArray());}catch(AggregateException){}
        var ok=Sample.Ok();var owners=new HashSet<string>();
        foreach(var key in paths){var t=jobs[key];if(t.Status!=TaskStatus.RanToCompletion)continue;
            ok.Data[key]=string.Join(", ",t.Result);foreach(string o in t.Result){owners.Add(o);
                if(p!=null && !p.Resolvers.Contains(o))return ok.Fail(key+" 使用了基线以外的 DNS（"+o+"）");
                if(link.Yunti && !o.EndsWith("/Google")&&!o.EndsWith("/Cloudflare"))return ok.Fail(key+" 测到其他 DNS（"+o+"）");
            }}
        if(ok.Data.Count!=paths.Length){ok.State="unknown";ok.Reason="没有收到全部 DNS 路径的权威回执："+string.Join("、",paths.Where(v=>!ok.Data.ContainsKey(v)));}
        ok.Data["owners"]=string.Join("|",owners.OrderBy(v=>v));
        var pages=new Dictionary<string,int>{{"Claude 匿名首页",home.Result},{"Anthropic 官网",anthropic.Result}};
        foreach(var page in pages){
            int http=page.Value;ok.Data[page.Key]=http==0?"超时或未连接":"HTTP "+http+(http==403||http==401?"（匿名访问受限）":"");
            if(http==0||http==429||http>=500){ok.State="unknown";ok.Reason=(ok.Reason+" "+page.Key+" "+ok.Data[page.Key]).Trim();}
        }
        return ok;
    }
}
}
