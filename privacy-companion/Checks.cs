using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;

namespace SitePrivacy {
    internal static class Checks {
        static void Require(bool condition,string message){if(!condition)throw new InvalidDataException(message);}
        static IEnumerable<Control> Descendants(Control parent) {
            foreach(Control child in parent.Controls) {
                yield return child;
                foreach(Control grandchild in Descendants(child)) yield return grandchild;
            }
        }
        static void VerifyForm() {
            Application.EnableVisualStyles();
            using (var form=new PrivacyForm()) {
                form.StartPosition=FormStartPosition.Manual;
                form.Location=new System.Drawing.Point(-32000,-32000);
                form.ShowInTaskbar=false;
                form.Show();
                form.PerformLayout();
                Control[] controls=Descendants(form).ToArray();
                var browsers=controls.OfType<ComboBox>().Single();
                var domain=controls.OfType<TextBox>().Single();
                Require(browsers.Items.Count==3 && domain.Text=="claude.ai","Default form choices");
                browsers.SelectedIndex=(int)Browser.Firefox;
                domain.Text="example.com";
                Require(controls.OfType<Label>().Any(l=>l.Text.Contains("Ctrl+Shift+H") && l.Text.Contains("example.com")), "Firefox history guidance");
                browsers.SelectedIndex=(int)Browser.Chrome;
                Require(controls.OfType<Label>().Any(l=>l.Text.Contains("example.com") && l.Text.Contains("麦克风")), "Native permission guidance");
                var layout=controls.OfType<TableLayoutPanel>().Single();
                Require(layout.Visible && layout.Width>400 && layout.Height>150,"Main content is visible");
                using(var bitmap=new System.Drawing.Bitmap(layout.Width,layout.Height)) {
                    layout.DrawToBitmap(bitmap,new System.Drawing.Rectangle(0,0,bitmap.Width,bitmap.Height));
                    if(Environment.GetEnvironmentVariable("SITE_PRIVACY_PREVIEW")=="1") bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"preview.png"));
                }
            }
        }
        [STAThread] static void Main(string[] args) {
            string result;
            foreach (string bad in new[]{"--do-thing", "chrome://version", "broken..example.com", "x.com#hello", "a.com/visit", "1.1.1.1", "a.com --arg", "a.com\\other", "a.com?data", "a.com:1234", "a.com@b.com"})
                Require(!Pages.TryDomain(bad,out result), "Unexpected domain accepted: "+bad);
            Require(Pages.TryDomain(" Claude.AI. ",out result) && result=="claude.ai","Domain normalization");
            Require(Pages.TryDomain("例子.中国",out result) && result.StartsWith("xn--"),"IDN");
            Require(Pages.PermissionPage(Browser.Chrome,"claude.ai")=="chrome://settings/content/siteDetails?site=https%3A%2F%2Fclaude.ai","Chrome permissions");
            Require(Pages.HistoryPage(Browser.Chrome,"example.com")=="chrome://history/?q=example.com","Chrome history");
            Require(Pages.PermissionPage(Browser.Edge,"example.com")=="edge://settings/privacy" && Pages.HistoryPage(Browser.Edge,"example.com")=="edge://history/all","Edge built-in addresses");
            Require(Pages.PermissionPage(Browser.Firefox,"example.com")=="about:preferences#privacy" && Pages.HistoryPage(Browser.Firefox,"example.com")==null,"Firefox instructions");
            VerifyForm();
            if (args.Length>0) {
                var app = File.ReadAllBytes(args[0]); var setup=File.ReadAllBytes(args[1]);
                int found=0;
                for(int i=0;i<=setup.Length-app.Length;i++){
                    if(setup[i]!=app[0] || setup[i+1]!=app[1])continue;
                    int j=2;while(j<app.Length && setup[i+j]==app[j])j++;
                    if(j==app.Length)found++;
                }
                Require(found==1,"Installer does not embed exactly one tested application payload");
                Require(FileVersionInfo.GetVersionInfo(args[1]).FileVersion=="1.0.0","Installer version mismatch");
            }
            Console.WriteLine("Domain validation, form rendering, native navigation, and installer payload checks passed.");
        }
    }
}
