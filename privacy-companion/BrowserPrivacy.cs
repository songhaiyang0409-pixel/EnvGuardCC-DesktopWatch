using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("浏览器站点隐私")]
[assembly: AssemblyProduct("Browser Site Privacy")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace SitePrivacy {
    internal enum Browser { Edge, Chrome, Firefox }

    internal static class Pages {
        internal static bool TryDomain(string input, out string domain) {
            domain = null;
            string value = (input ?? "").Trim().TrimEnd('.');
            if (value.Length == 0 || value.IndexOfAny(new char[] {'/', '\\', ':', '?', '#', '@', '%', '*', ' '}) >= 0) return false;
            try { value = new IdnMapping { UseStd3AsciiRules = true }.GetAscii(value).ToLowerInvariant(); }
            catch (ArgumentException) { return false; }
            if (value.Length > 253 || !value.Contains(".") || Uri.CheckHostName(value) != UriHostNameType.Dns) return false;
            foreach (string label in value.Split('.')) {
                if (label.Length == 0 || label.Length > 63 || label[0] == '-' || label[label.Length-1] == '-') return false;
            }
            domain = value;
            return true;
        }

        internal static string PermissionPage(Browser browser, string domain) {
            switch (browser) {
                case Browser.Chrome: return "chrome://settings/content/siteDetails?site=" + Uri.EscapeDataString("https://" + domain);
                case Browser.Edge: return "edge://settings/privacy";
                case Browser.Firefox: return "about:preferences#privacy";
                default: throw new ArgumentOutOfRangeException("browser");
            }
        }

        internal static string HistoryPage(Browser browser, string domain) {
            switch (browser) {
                case Browser.Chrome: return "chrome://history/?q=" + Uri.EscapeDataString(domain);
                case Browser.Edge: return "edge://history/all";
                case Browser.Firefox: return null; // Firefox exposes the history library via its keyboard shortcut.
                default: throw new ArgumentOutOfRangeException("browser");
            }
        }

        internal static string FindBrowser(Browser browser) {
            string relative, exe;
            switch (browser) {
                case Browser.Chrome: exe = "chrome.exe"; relative = @"Google\Chrome\Application"; break;
                case Browser.Edge: exe = "msedge.exe"; relative = @"Microsoft\Edge\Application"; break;
                case Browser.Firefox: exe = "firefox.exe"; relative = "Mozilla Firefox"; break;
                default: throw new ArgumentOutOfRangeException("browser");
            }
            var paths = new List<string>();
            foreach (var folder in new[]{Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.LocalApplicationData}) {
                string root = Environment.GetFolderPath(folder);
                if (root.Length > 0) paths.Add(Path.Combine(root, relative, exe));
            }
            foreach (var root in new[]{Registry.CurrentUser, Registry.LocalMachine}) {
                using (RegistryKey key = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\" + exe)) {
                    string item = key == null ? null : key.GetValue(null) as string;
                    if (item != null) paths.Add(item.Trim('"'));
                }
            }
            foreach (string candidate in paths) {
                if (Path.IsPathRooted(candidate) && string.Equals(Path.GetFileName(candidate),exe,StringComparison.OrdinalIgnoreCase) && File.Exists(candidate)) return candidate;
            }
            return null;
        }
    }

    internal sealed class PrivacyForm : Form {
        readonly ComboBox browser = new ComboBox();
        readonly TextBox domain = new TextBox();
        readonly Label permissions = new Label(), history = new Label(), feedback = new Label();
        readonly Button historyButton = new Button();
        readonly TableLayoutPanel layout = new TableLayoutPanel();

        internal PrivacyForm() {
            Text = "浏览器站点隐私";
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft YaHei UI",10f);
            BackColor = Color.White;
            ForeColor = Color.FromArgb(36,43,53);
            ClientSize = new Size(622, 465);
            MinimumSize = new Size(575, 480);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScroll = true;
            layout.Dock = DockStyle.Top;
            layout.ColumnCount = 1;
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            layout.Padding = new Padding(20,14,20,12);
            layout.AutoSize = true;
            Controls.Add(layout);
            AddText("管理一个网站的浏览器权限", 15f, true);
            AddText("选择你实际使用的浏览器。如果有多个个人资料，请先切到要检查的那一个。", 10f, false);
            var inputs = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true };
            inputs.Controls.Add(new Label{Text="浏览器",AutoSize=true,Margin=new Padding(0,7,4,0)});
            browser.DropDownStyle = ComboBoxStyle.DropDownList;
            browser.Width = 98;
            browser.AccessibleName = "浏览器";
            browser.Items.AddRange(new object[]{"Edge","Chrome","Firefox"});
            inputs.Controls.Add(browser);
            inputs.Controls.Add(new Label{Text="网站域名",AutoSize=true,Margin=new Padding(14,7,4,0)});
            domain.Text = "claude.ai";
            domain.Width = 178;
            domain.MaxLength = 253;
            domain.AccessibleName = "网站域名";
            inputs.Controls.Add(domain);
            Add(inputs);
            ConfigureText(permissions);
            Add(permissions);
            Add(Buttons(MakeButton("打开权限设置", delegate { Open(false); }), MakeButton("复制设置地址", delegate { Copy(false); })));
            ConfigureText(history);
            Add(history);
            historyButton.AutoSize = true;
            historyButton.Click += delegate { Open(true); };
            Add(Buttons(historyButton,MakeButton("复制域名",delegate { Copy(true); })));
            AddText("这个工具使用原有浏览器个人资料，不会隔离登录身份。登录情况请看网站的账号菜单。删除已同步的历史可能影响其他设备。",10f,false);
            ConfigureText(feedback);
            feedback.ForeColor = Color.FromArgb(25,77,109);
            Add(feedback);
            browser.SelectedIndexChanged += delegate { RefreshHints(); };
            domain.TextChanged += delegate { RefreshHints(); };
            browser.SelectedIndex = 0;
        }

        Browser Selected { get { return (Browser)browser.SelectedIndex; } }
        static Button MakeButton(string text, EventHandler handle) {
            var b = new Button { Text=text, AutoSize=true, Padding=new Padding(6,1,6,1), UseVisualStyleBackColor=true };
            b.Click += handle;
            return b;
        }
        static FlowLayoutPanel Buttons(params Button[] controls) {
            var row = new FlowLayoutPanel { AutoSize=true, Dock=DockStyle.Fill };
            row.Controls.AddRange(controls);
            return row;
        }
        void Add(Control item) {
            int row = layout.RowCount++;
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(item,0,row);
        }
        static void ConfigureText(Label label) {
            label.AutoSize = true;
            label.Dock = DockStyle.Fill;
            label.Margin = new Padding(2,7,2,4);
        }
        void AddText(string text,float size,bool bold) {
            var label = new Label { Text=text, Font=new Font(Font.FontFamily,size,bold?FontStyle.Bold:FontStyle.Regular) };
            ConfigureText(label);
            Add(label);
        }
        void RefreshHints() {
            feedback.Text = "";
            if (browser.SelectedIndex < 0) return;
            string site;
            if (!Pages.TryDomain(domain.Text,out site)) site = "目标网站";
            permissions.Text = Selected == Browser.Firefox ? "在「隐私与安全」的「权限」中打开相机、麦克风、位置或通知的设置，查找 "+site+" 并选择需要的权限。"
                : Selected == Browser.Edge ? "在设置中搜索「站点权限」，查看 "+site+" 的相机、麦克风、位置或通知授权。选择「阻止」可以关闭对应权限。"
                : "在站点权限页核对 "+site+" 的相机、麦克风、位置和通知。选择「阻止」可以关闭对应权限。";
            history.Text = Selected == Browser.Firefox ? "在 Firefox 按 Ctrl+Shift+H 打开历史记录资料库，然后搜索 "+site+"。"
                : "在历史记录页搜索 "+site+"，核对具体条目后可在浏览器中删除。";
            historyButton.Visible = Selected != Browser.Firefox;
            historyButton.Text = "打开历史记录";
        }
        bool GetDomain(out string value) {
            if (Pages.TryDomain(domain.Text,out value)) return true;
            feedback.Text = "请输入网站域名，例如 claude.ai。";
            domain.Focus(); return false;
        }
        void Open(bool showHistory) {
            string site;
            if (!GetDomain(out site)) return;
            try {
                string address = showHistory ? Pages.HistoryPage(Selected,site) : Pages.PermissionPage(Selected,site);
                if (address == null) return;
                string exe = Pages.FindBrowser(Selected);
                if (exe == null) { feedback.Text = "没有找到这个浏览器。请手动打开它，再按界面上的说明操作。"; return; }
                using (Process.Start(new ProcessStartInfo(exe, address) { UseShellExecute=false })) { }
                feedback.Text = "已请求浏览器打开页面。若浏览器停在新标签页，权限设置可用「复制设置地址」，历史记录可按 Ctrl+H。";
            } catch (Exception error) {
                feedback.Text = "浏览器未能打开，可复制地址后手动访问。"+error.Message;
            }
        }
        void Copy(bool justDomain) {
            string site;
            if (!GetDomain(out site)) return;
            try { Clipboard.SetText(justDomain?site:Pages.PermissionPage(Selected,site)); feedback.Text=justDomain?"已复制域名。":"已复制设置地址，请粘贴到所选浏览器的地址栏。"; }
            catch (System.Runtime.InteropServices.ExternalException) { feedback.Text="剪贴板正忙，请重试。"; }
        }
    }
    internal static class Program {
        [STAThread] static void Main() {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new PrivacyForm());
        }
    }
}
