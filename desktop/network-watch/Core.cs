using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("EnvGuardCC 网络监控")]
[assembly: System.Reflection.AssemblyProduct("EnvGuardCC Network Monitor for Claude Desktop")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]
namespace DesktopGuard {
internal static class Files {
    public static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeDesktopNetworkGuard");
    public static readonly string ProfileFile = Path.Combine(Home, "profile.json");
    public static readonly string StateFile = Path.Combine(Home, "status.json");
    public static readonly string LogFile = Path.Combine(Home, "events.log");
    public static readonly string AppDir = Path.GetDirectoryName(typeof(Files).Assembly.Location);
    public static readonly string Exe = typeof(Files).Assembly.Location;
    public static readonly string GuardState = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"CheckCC\state");
    public static readonly string Cloud = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @".config\com.vortex.helper");
    public const string RunName = "EnvGuardCC 网络监控";
    public static string Read(string path) {
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(stream, Encoding.UTF8, true)) return reader.ReadToEnd();
    }
    public static void Save(string path, string text) {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        } finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
    public static string Json(object value) { return new JavaScriptSerializer().Serialize(value); }
    public static Dictionary<string,object> Dict(string json) {
        return new JavaScriptSerializer {MaxJsonLength=4194304}.Deserialize<Dictionary<string,object>>(json);
    }
    public static object Val(IDictionary<string,object> obj, string name) {
        object v; return obj != null && obj.TryGetValue(name,out v) ? v : null;
    }
    public static Dictionary<string,object> Sub(IDictionary<string,object> obj,string name) { return Val(obj,name) as Dictionary<string,object>; }
    public static string S(IDictionary<string,object> obj,string name) { return Convert.ToString(Val(obj,name)); }
    public static bool B(IDictionary<string,object> obj,string name) { return Val(obj,name) is bool && (bool)Val(obj,name); }
    public static string[] Strings(object obj) { var e=obj as IEnumerable; return e==null || obj is string ? new string[0] : e.Cast<object>().Select(Convert.ToString).ToArray(); }
    public static void Log(string message) {
        try { Directory.CreateDirectory(Home);
            if (File.Exists(LogFile) && new FileInfo(LogFile).Length>524288) { File.Copy(LogFile,LogFile+".1",true); File.Delete(LogFile); }
            File.AppendAllText(LogFile, DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz")+"  "+message.Replace("\r"," ").Replace("\n"," ")+Environment.NewLine,Encoding.UTF8);
        } catch(IOException) {} catch(UnauthorizedAccessException) {}
    }
    public static void Start(string exe,string args) {
        Process.Start(new ProcessStartInfo(exe,args) { UseShellExecute=false, CreateNoWindow=true, WorkingDirectory=Path.GetDirectoryName(exe) });
    }
    public static string GuardPath() {
        string bundled = Path.GetFullPath(Path.Combine(AppDir, @"..\..\..\EnvGuardCC.exe"));
        if (File.Exists(bundled)) return bundled;
        foreach (var p in Process.GetProcessesByName("EnvGuardCC")) using(p) {
            try { var path=p.MainModule.FileName; if(File.Exists(path)) return path; } catch {}
        }
        foreach(string name in new[]{ "EnvGuardCC", "EnvGuardCC_is1" }) using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\"+name)) {
            if(key!=null){string path=Path.Combine(Convert.ToString(key.GetValue("InstallLocation")),"EnvGuardCC.exe"); if(Path.IsPathRooted(path)&&File.Exists(path))return path;}
        }
        foreach(string baseDir in new[]{Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)}) {
            foreach(string sub in new[]{@"Programs\EnvGuardCC\EnvGuardCC.exe",@"EnvGuardCC\EnvGuardCC.exe"}) {string path=Path.Combine(baseDir,sub);if(File.Exists(path))return path;}
        }
        return "";
    }
}
public sealed class Profile {
    public int Version { get; set; }
    public string Exit { get; set; }
    public string Region { get; set; }
    public string Adapter { get; set; }
    public string GuardExe { get; set; }
    public string Node { get; set; }
    public bool Yunti { get; set; }
    public bool AllowLanSharing { get; set; }
    public string[] Resolvers { get; set; }
    public static Profile Load() {
        var p = new JavaScriptSerializer().Deserialize<Profile>(Files.Read(Files.ProfileFile));
        IPAddress ip;
        if (p==null || p.Version!=1 || !IPAddress.TryParse(p.Exit,out ip) || !Regex.IsMatch(p.Region??"","^[A-Z]{2}$") ||
            string.IsNullOrEmpty(p.Adapter) || p.Resolvers==null || p.Resolvers.Length==0 || (p.Yunti && string.IsNullOrEmpty(p.Node)))
            throw new InvalidDataException("网络基线不完整，请重新检修。");
        return p;
    }
}
public sealed class Sample {
    public string State {get;set;} public string Reason {get;set;}
    public Dictionary<string,string> Data {get;set;}
    public Sample(){Data=new Dictionary<string,string>();}
    public static Sample Ok(){return new Sample {State="ok",Reason=""};}
    public static Sample Bad(string m){return new Sample {State="fault",Reason=m};}
    public static Sample Unknown(string m){return new Sample {State="unknown",Reason=m};}
    public Sample Fail(string m){State="fault";Reason=m;return this;}
}
internal static class Desktop {
    [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr OpenProcess(uint access,bool inherit,int id);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool QueryFullProcessImageName(IntPtr proc,uint flags,StringBuilder name,ref int length);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool TerminateProcess(IntPtr proc,uint exitCode);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h,uint ms);
    static readonly int OurSession=Process.GetCurrentProcess().SessionId;
    static readonly string Apps=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"WindowsApps")+@"\";
    static readonly string Squirrel=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AnthropicClaude")+@"\";
    internal static bool IsDesktop(string path) {
        if(path.StartsWith(Apps,StringComparison.OrdinalIgnoreCase))
            return Regex.IsMatch(path.Substring(Apps.Length),@"^Claude_[^\\]+__pzs8sxrjxfjjc\\app\\(?:Claude\.exe|resources\\claude-ssh-(?:proxy|askpass)\.exe)$",RegexOptions.IgnoreCase);
        if(path.StartsWith(Squirrel,StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(path.Substring(Squirrel.Length),@"^(?:app-[\d.]+\\)?Claude\.exe$",RegexOptions.IgnoreCase)){
            try{var info=FileVersionInfo.GetVersionInfo(path);return string.Equals(info.CompanyName,"Anthropic",StringComparison.OrdinalIgnoreCase)&&string.Equals(info.ProductName,"Claude",StringComparison.OrdinalIgnoreCase);}catch{}
        }
        return false;
    }
    // Validate and terminate on the same kernel handle so a recycled PID cannot select another program.
    internal static int CloseVerified(int id,Func<string,bool> matches) {
        IntPtr h=OpenProcess(0x1000|0x100000|1,false,id);
        if(h==IntPtr.Zero){
            IntPtr q=OpenProcess(0x1000,false,id);
            if(q==IntPtr.Zero)return Marshal.GetLastWin32Error()==5 ? -2 : 0;
            try{string name=ImagePath(q);return name!=null && matches(name) ? -1 : 0;}finally{CloseHandle(q);}
        }
        try{string name=ImagePath(h);if(name==null || !matches(name))return 0;
            if(!TerminateProcess(h,1))return WaitForSingleObject(h,0)==0 ? 0 : -1;
            return 1;
        } finally{CloseHandle(h);}
    }
    static string ImagePath(IntPtr h) {int len=32768;var buf=new StringBuilder(len);return QueryFullProcessImageName(h,0,buf,ref len)?buf.ToString():null;}
    internal static bool Running() {
        foreach(var p in Process.GetProcessesByName("Claude")) using(p) {
            try{if(p.SessionId!=OurSession)continue;var h=OpenProcess(0x1000,false,p.Id);if(h==IntPtr.Zero)continue;
                try{var s=ImagePath(h);if(s!=null&&IsDesktop(s))return true;}finally{CloseHandle(h);}
            }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        }
        return false;
    }
    public static int Close(out int denied) {
        int count=0;denied=0;
        foreach (string exe in new[]{"Claude","claude-ssh-proxy","claude-ssh-askpass"}) foreach(var p in Process.GetProcessesByName(exe)) using(p) {
            try{if(p.SessionId!=OurSession)continue;int rv=CloseVerified(p.Id,IsDesktop);if(rv>0)count++;if(rv<0)denied++;}
            catch(InvalidOperationException){} catch(System.ComponentModel.Win32Exception){denied++;}
        }
        return count;
    }
}
}
