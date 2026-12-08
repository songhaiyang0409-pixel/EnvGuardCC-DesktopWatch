using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DesktopGuard {
internal sealed class Tray : ApplicationContext {
    readonly NotifyIcon icon;
    readonly System.Windows.Forms.Timer timer;
    public Tray(EventWaitHandle stop) {
        var menu = new ContextMenuStrip();
        menu.Items.Add("打开 EnvGuardCC", null, delegate { OpenWorkspace(); });
        menu.Items.Add("退出本次守护", null, delegate {
            if (MessageBox.Show("停止监控，直到你再次启用守护？", "EnvGuardCC", MessageBoxButtons.OKCancel) == DialogResult.OK) Watch.Stop();
        });
        icon = new NotifyIcon { Icon = SystemIcons.Shield, Text = "EnvGuardCC 桌面守护", Visible = true, ContextMenuStrip = menu };
        icon.DoubleClick += delegate { OpenWorkspace(); };
        var worker = Task.Run(() => new Watch().Run(stop));
        timer = new System.Windows.Forms.Timer { Interval = 300 };
        timer.Tick += delegate {
            if (!worker.IsCompleted) return;
            if (worker.IsFaulted) Files.Log("监控中断：" + worker.Exception.GetBaseException().GetType().Name);
            timer.Stop(); timer.Dispose(); icon.Visible = false; icon.Dispose(); menu.Dispose(); ExitThread();
        };
        timer.Start();
    }
    static void OpenWorkspace() {
        string app = Files.GuardPath();
        if (File.Exists(app)) Files.Start(app, "");
    }
}

internal static class Program {
    static bool Exists { get { return File.Exists(Files.ProfileFile); } }
    internal static void WriteResult(string path, object value) { Files.Save(path, Files.Json(value)); }
    static string Digest(Profile p) {
        // Compare only the settings the user confirms. CDN addresses may rotate independently.
        string canonical = Files.Json(new { p.Exit, p.Region, p.Adapter, p.Node, p.AllowLanSharing, dns = p.Resolvers.OrderBy(x => x, StringComparer.Ordinal).ToArray() });
        using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(canonical))).Replace("-", "").ToLowerInvariant();
    }
    static bool ActiveWorker(Dictionary<string,object> snapshot, out bool integrated) {
        integrated = false;
        DateTimeOffset beat; int pid;
        if (!DateTimeOffset.TryParse(Files.S(snapshot, "utc"), out beat) || Math.Abs((DateTimeOffset.UtcNow - beat).TotalSeconds) >= 10 ||
            !int.TryParse(Files.S(snapshot, "pid"), out pid)) return false;
        try {
            using (var p = Process.GetProcessById(pid)) {
                var filename = p.MainModule.FileName;
                integrated = string.Equals(filename, Files.Exe, StringComparison.OrdinalIgnoreCase);
                return p.SessionId == Process.GetCurrentProcess().SessionId &&
                    (integrated || string.Equals(Path.GetFileName(filename), "ClaudeDesktopGuard.exe", StringComparison.OrdinalIgnoreCase));
            }
        } catch (ArgumentException) { return false; } catch (InvalidOperationException) { return false; } catch (System.ComponentModel.Win32Exception) { return false; }
    }
    static object Status() {
        var profile = Exists ? Profile.Load() : null;
        var snapshot = File.Exists(Files.StateFile) ? Files.Dict(Files.Read(Files.StateFile)) : null;
        bool integrated;
        bool active = snapshot != null && ActiveWorker(snapshot, out integrated);
        return new { supported = true, enrolled = profile != null, active, login = Enrollment.LoginEnabled(),
            demand = Session.Enabled, leased = Session.Leased, dailyDirect=Session.DailyDirect, dailySupported=Session.CanSetDaily,
            localOnly = profile == null || !profile.AllowLanSharing,
            baseline = profile == null ? null : new { exit = profile.Exit, region = profile.Region, node = profile.Node, adapter = profile.Adapter },
            state = active ? Files.S(snapshot, "state") : "stopped",
            reason = active ? Files.S(snapshot, "reason") : "", utc = Files.S(snapshot, "utc"),
            lastExitUtc = Files.S(snapshot, "lastExitUtc"), lastDnsUtc = Files.S(snapshot, "lastDnsUtc"), repair = Files.S(snapshot, "repair") };
    }
    static object Ui(string[] args) {
        string cmd = args[0];
        if (cmd == "--ui-demand-on") { Session.SetEnabled(true); return new { ok=true, startIdle=true }; }
        if (cmd == "--ui-demand-off") { Session.SetEnabled(false); return new { ok=true }; }
        if (cmd == "--ui-daily-on" || cmd == "--ui-daily-off") { Session.SetDaily(cmd=="--ui-daily-on"); return new {ok=true}; }
        if (cmd == "--ui-route-prepare") { Session.Prepare(); return new { ok=true }; }
        if (cmd == "--ui-route-restore") { Session.Restore(); return new { ok=true }; }
        if (cmd == "--ui-safe-execute") { Session.OpenClaude(); return new { ok=true }; }
        if (cmd == "--ui-presence") return new { running=Desktop.Running() };
        if (cmd == "--ui-hold-desktop") {
            int denied; Desktop.Close(out denied);
            if (denied>0 || Desktop.Running()) throw new IOException("请先手动退出无法关闭的 Claude 桌面进程。");
            return new { ok=true };
        }
        if (cmd == "--ui-host-origin") return new { loginLaunch=Session.LoginLaunch(int.Parse(args[1])) };
        if (cmd == "--ui-status") return Status();
        if (cmd == "--ui-stop") { Watch.StopAndWait(); return new { ok = true }; }
        if (cmd == "--ui-preview" || cmd == "--ui-enroll") {
            bool share = args[1] == "shared";
            string details; var p = Enrollment.Inspect(out details, share);
            string digest = Digest(p);
            if (cmd == "--ui-preview") return new { digest, details };
            if (args.Length != 3 || !Regex.IsMatch(args[2], "^[a-f0-9]{64}$") || digest != args[2])
                throw new InvalidOperationException("网络基线已有变化，请重新检测后确认。");
            Files.Save(Files.ProfileFile, Files.Json(p));
            Watch.Request("reload"); return new { ok = true, startMonitor = true };
        }
        if (cmd == "--ui-repair" && !Exists) return new { message = Repair.Run(null, args[1] == "shared") };
        if (!Exists) throw new InvalidOperationException("请先在本机检测并确认基线。");
        switch (cmd) {
            case "--ui-start": return new { ok = true, startMonitor = true };
            case "--ui-repair":
                if (Profile.Load().AllowLanSharing != (args[1] == "shared")) throw new InvalidOperationException("请先确认更改后的监听范围。");
                Watch.Request("repair"); return new { ok = true, startMonitor = true };
            case "--ui-recheck": Watch.Request("recheck"); return new { ok = true, startMonitor = true };
            case "--ui-login-on": Enrollment.SetLogin(true); break;
            case "--ui-login-off": Enrollment.SetLogin(false); break;
            default: throw new ArgumentException("未知操作。");
        }
        return new { ok = true };
    }
    static void Print(object value) {
        using (var writer = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false))) writer.WriteLine(Files.Json(value));
    }
    [STAThread] static int Main(string[] args) {
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        ServicePointManager.DefaultConnectionLimit = 32;
        string cmd = args.Length > 0 ? args[0] : "";
        try {
            if (cmd.StartsWith("--ui-", StringComparison.Ordinal)) { Print(Ui(args)); return 0; }
            switch (cmd) {
                case "--idle-login":
                case "--idle": Session.Idle(cmd=="--idle-login"); return 0;
                case "--prepare-upgrade":
                    if(Session.OwnsLogin()){
                        if(Session.Leased)throw new InvalidOperationException("请先结束使用。");
                        Session.PauseIdle();
                    }
                    return 0;
                case "--resume-idle":
                    if(Session.Enabled && Session.OwnsLogin())Files.Start(Files.Exe,"--idle");
                    return 0;
                case "--open-session": Session.Open(false); return 0;
                case "--safe-open": Session.Open(true); return 0;
                case "--supervise": if (!Exists) return 2; Watch.Supervise(); return 0;
                case "--watch":
                    bool first;
                    using (var m = new Mutex(true, @"Local\ClaudeDesktopNetworkGuard.Worker.v1", out first)) {
                        if (!first) return 0;
                        Application.EnableVisualStyles();
                        using (var stop = new EventWaitHandle(false, EventResetMode.ManualReset, Watch.StopName)) Application.Run(new Tray(stop));
                    }
                    return 0;
                case "--stop": Watch.Stop(); return 0;
                case "--prepare-uninstall":
                    // Only stop this installation. A different copy may be monitoring this session.
                    bool owns = false;
                    int currentPid = Process.GetCurrentProcess().Id;
                    foreach (var other in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Files.Exe))) using (other) {
                        try { if (other.Id != currentPid && string.Equals(other.MainModule.FileName, Files.Exe, StringComparison.OrdinalIgnoreCase)) owns = true; }
                        catch (System.ComponentModel.Win32Exception) {} catch (InvalidOperationException) {}
                    }
                    if (owns || Session.OwnsLogin()) {
                        Watch.StopAndWait();
                        if (Session.Leased) Session.Restore();
                        if (Session.Enabled) Session.SetEnabled(false);
                        Thread.Sleep(700);
                    }
                    if (Enrollment.LoginEnabled()) Enrollment.SetLogin(false);
                    return 0;
                case "--selftest": return SelfTest.Run(args[1], args.Contains("--popup"));
                case "--fixture": Thread.Sleep(30000); return 0;
                default: return 2;
            }
        } catch (Exception error) {
            if (cmd.StartsWith("--ui-", StringComparison.Ordinal)) Print(new { error = error.GetBaseException().Message });
            else if (cmd == "--selftest" && args.Length > 1) WriteResult(args[1], new { error = error.GetBaseException().Message });
            else Files.Log("监控操作失败：" + error.GetBaseException().GetType().Name);
            return 1;
        }
    }
}
}
