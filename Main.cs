using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;

namespace BilidownPlus {
    class Account { public bool isLogin { get; set; } public string uname { get; set; } public long mid { get; set; } }
    class Reply { public int code { get; set; } public Account data { get; set; } }
    partial class MainWindow : Form {
        readonly WebView2 browser = new WebView2();
        readonly Panel loginPane = new Panel();
        readonly Label account = new Label();
        readonly Button login = new Button();
        readonly Button logout = new Button { Text="退出账号", AutoSize=true, Enabled=false };
        int sessionVersion;
        readonly TextBox uid = new TextBox();
        readonly TextBox folder = new TextBox();
        readonly Timer timer = new Timer();
        readonly string state;
        bool checking, ready;
        static Label Caption(string value) {
            return new Label { Text = value, AutoSize = true, Margin = new Padding(8,9,6,4) };
        }
        static ListView Table(params string[] columns) {
            var table = new ListView { View = View.Details, Dock = DockStyle.Fill, FullRowSelect = true };
            foreach (var name in columns) table.Columns.Add(name, name == "标题" ? 320 : 115);
            return table;
        }
        public MainWindow(string storage) {
            state = storage;
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Text = "Bilidown Plus V2.14"; Font = new Font("Microsoft YaHei UI", 10);
            MinimumSize = new Size(800,560); Size = new Size(1000,700);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(14) };
            foreach (var height in new[]{42,42,34,0}) layout.RowStyles.Add(new RowStyle(SizeType.Absolute,height));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            Controls.Add(layout);
            var header = Row(layout,0); header.Controls.Add(Caption("Bilidown Plus V2.14"));
            account.AutoSize = true; account.Margin = new Padding(20,9,12,0); account.Text = "正在检查账号"; header.Controls.Add(account);
            login.Text = "登录 B 站"; login.AutoSize = true; header.Controls.Add(login); header.Controls.Add(logout);
            var notice=new Button {Text="使用声明",AutoSize=true}; 
            notice.Click+=delegate { ShowNotice(this); };
            logout.Click+=async delegate { await Logout(); };
            var settings=new Button {Text="下载设置 ▾",AutoSize=true}; header.Controls.Add(settings); header.Controls.Add(notice);
            var mediaOptions=Row(layout,3);mediaOptions.AutoScroll=true;mediaOptions.Visible=false;
            settings.Click+=delegate {
                bool open=!mediaOptions.Visible; layout.RowStyles[3].Height=open?56:0;
                mediaOptions.Visible=open;settings.Text=open?"收起设置 ▴":"下载设置 ▾";
            };
            AddOptions(mediaOptions,"画质上限",quality,"最高可用","1080P","720P","480P","360P","720P60","1080P+","1080P60","4K","HDR","杜比视界","8K");
            AddOptions(mediaOptions,"音质",sound,"自动","64k","132k","192k","杜比全景声","Hi-Res无损");
            AddOptions(mediaOptions,"编码",codec,"自动","AVC","AV1","HEVC"); SetupExportMenu(mediaOptions);
            login.Click += async delegate { await OpenLogin(); };
            var source = Row(layout,1); source.Controls.Add(Caption("UP 主 UID")); uid.Width = 240; source.Controls.Add(uid);
            SetupScan(source);
            var destination=source;destination.Controls.Add(Caption("保存目录"));folder.Width=215;
            folder.ReadOnly = true; folder.Text = File.Exists(SettingsPath) ? File.ReadAllText(SettingsPath) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"Bilidown Plus");
            destination.Controls.Add(folder);
            var choose = new Button {Text="选择目录", AutoSize=true}; destination.Controls.Add(choose); SetupNaming(mediaOptions);
            var summaryRow=Row(layout,2); summaryRow.Controls.Add(settingsSummary); summaryRow.Controls.Add(progress); UpdateSettingsSummary();
            foreach(var box in new[]{quality,codec,sound})box.SelectedIndexChanged+=delegate {UpdateSettingsSummary();};
            choose.Click += delegate {
                using(var picker = new FolderBrowserDialog { SelectedPath = folder.Text })
                    if(picker.ShowDialog(this) == DialogResult.OK) {
                        try { Directory.CreateDirectory(state); File.WriteAllText(SettingsPath,picker.SelectedPath); folder.Text = picker.SelectedPath; }
                        catch(IOException ex) { MessageBox.Show(this,ex.Message); }
                    }
            };
            var tabs = new TabControl { Dock = DockStyle.Fill };
            var works = new TabPage("作品列表"); tabs.TabPages.Add(works); SetupPreview(works);
            var queue = new TabPage("下载队列"); tabs.TabPages.Add(queue); queue.Controls.Add(downloads);
            SetupDownloads(works);
            var queueActions=new FlowLayoutPanel {Dock=DockStyle.Top,AutoSize=true,WrapContents=false};
            var retry=new Button {Text="重试失败任务",AutoSize=true};
            var clear=new Button {Text="清除下载记录",AutoSize=true};
            retry.Click+=delegate { RetryFailed(false); };
            var retryChecked=new Button {Text="重试勾选项",AutoSize=true}; retryChecked.Click+=delegate { RetryFailed(true); }; downloads.CheckBoxes=true;
            clear.Click+=delegate { ClearHistory(); };
            queueActions.Controls.AddRange(new Control[]{retry,retryChecked,clear});
            clear.Margin=new Padding(32,3,3,3); queue.Controls.Add(queueActions);SetupQueueDetails(queue);
            layout.Controls.Add(tabs,0,4);
            loginPane.Dock = DockStyle.Fill; loginPane.Visible = false; Controls.Add(loginPane);
            browser.Dock = DockStyle.Fill; loginPane.Controls.Add(browser);
            var back = new Button { Dock=DockStyle.Top, Height=36, Text="返回作品列表" };
            back.Click += async delegate { loginPane.Hide(); await RefreshAccount(); }; loginPane.Controls.Add(back);
            timer.Interval = 60000; timer.Tick += async delegate { await RefreshAccount(); };
            Shown += async delegate {
                scan.Enabled=false;
                try {
                    RestoreJobs();
                    if(await Initialize()) { await RefreshAccount(); timer.Start(); }
                    Drain(); scan.Enabled=true;
                    string previous=Path.Combine(state,"last-uid.txt");
                    if(File.Exists(previous)) {
                        uid.Text=File.ReadAllText(previous);
                        if(Regex.IsMatch(uid.Text,@"\A[0-9]+\z")) {
                            scanUid=uid.Text;
                            if(File.Exists(ScanFile("active"))) await StartScan();
                            else LoadCatalog();
                        }
                    }
                } catch(Exception ex) { progress.Text="恢复失败："+ex.Message; }
                finally {scan.Enabled=true;}
            };
            ApplyTheme(this); FormClosed += delegate { timer.Dispose(); };
        }
        string SettingsPath { get { return Path.Combine(state,"destination.txt"); } }
        static FlowLayoutPanel Row(TableLayoutPanel layout,int index) {
            var row = new FlowLayoutPanel { Dock=DockStyle.Fill, WrapContents=false }; layout.Controls.Add(row,0,index); return row;
        }
        async Task<bool> Initialize() {
            try {
                if(!ready) {
                    if(browser.CreationProperties == null) browser.CreationProperties = new CoreWebView2CreationProperties { UserDataFolder = Path.Combine(state,"AccountProfile") };
                    await browser.EnsureCoreWebView2Async(null);
                    browser.CoreWebView2.NewWindowRequested += (s,e) => { e.Handled = true; if(Allowed(e.Uri)) browser.CoreWebView2.Navigate(e.Uri); };
                    browser.CoreWebView2.NavigationStarting += (s,e) => { if(!Allowed(e.Uri)) e.Cancel = true; };
                    browser.CoreWebView2.NavigationCompleted += async (s,e) => { if(loginPane.Visible) await RefreshAccount(); };
                    ready = true;
                }
                return true;
            } catch(Exception) { account.Text = "登录组件未就绪，请检查 Edge WebView2"; return false; }
        }
        static bool Allowed(string url) {
            Uri uri; return Uri.TryCreate(url,UriKind.Absolute,out uri) && uri.Scheme == "https" &&
                (uri.Host == "bilibili.com" || uri.Host.EndsWith(".bilibili.com",StringComparison.OrdinalIgnoreCase));
        }
        async Task OpenLogin() {
            login.Enabled=false;
            try {
                loginPane.Show(); loginPane.BringToFront();
                if(!await Initialize()) {loginPane.Hide(); return;}
                browser.CoreWebView2.Navigate("https://passport.bilibili.com/login");
                timer.Interval = 5000; timer.Start();
            } finally {login.Enabled=true;}
        }
        async Task Logout() {
            sessionVersion++; logout.Enabled=false; login.Enabled=false;
            try {
                browser.CoreWebView2.Stop();
                await browser.CoreWebView2.Profile.ClearBrowsingDataAsync(Microsoft.Web.WebView2.Core.CoreWebView2BrowsingDataKinds.AllSite);
                account.Text="未登录，请登录 B 站"; loginPane.Hide();
            } catch(Exception ex) {account.Text="退出失败："+ex.Message; logout.Enabled=true;}
            finally {login.Enabled=true;}
        }
        async Task RefreshAccount() {
            if(!ready || checking || IsDisposed || (!login.Enabled && !loginPane.Visible)) return;
            checking = true;
            int version=sessionVersion;
            try {
                const string url = "https://api.bilibili.com/x/web-interface/nav";
                var cookies = await browser.CoreWebView2.CookieManager.GetCookiesAsync(url);
                if(version!=sessionVersion)return;
                logout.Enabled=cookies.Any(c=>c.Name=="SESSDATA");
                if(!logout.Enabled) { account.Text = "未登录，请登录 B 站"; return; }
                string cookie = string.Join("; ",cookies.Select(c => c.Name+"="+c.Value));
                string body = await Task.Run(() => {
                    var request = (HttpWebRequest)WebRequest.Create(url);
                    request.AllowAutoRedirect=false; request.Timeout=12000; request.UserAgent="Mozilla/5.0"; request.Referer="https://www.bilibili.com/";
                    request.Headers[HttpRequestHeader.Cookie]=cookie;
                    using(var response=request.GetResponse())
                    using(var reader=new StreamReader(response.GetResponseStream())) return reader.ReadToEnd();
                });
                if(version!=sessionVersion)return;
                var reply = new JavaScriptSerializer().Deserialize<Reply>(body);
                if(reply.code == 0 && reply.data != null && reply.data.isLogin) {
                    account.Text = reply.data.uname+"  ·  UID "+reply.data.mid;
                    loginPane.Hide(); timer.Interval=60000;
                    foreach(var job in jobs.Values.Where(j=>j.Status=="等待重新登录")) {
                        SetStatus(job,"排队中"); SaveJob(job); waiting.Enqueue(job);
                    }
                    Drain();
                } else if(reply.code == -101) account.Text = "会话已过期，请重新登录";
                else account.Text = "暂时无法确认登录状态";
            } catch(Exception) { if(!IsDisposed && version==sessionVersion) account.Text = "账号检查失败，稍后重试"; }
            finally {checking=false;}
        }
        [STAThread] static int Main(string[] args) {
            Application.EnableVisualStyles();
            string storage = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BilidownPlus");
            bool first;
            using(var mutex=new System.Threading.Mutex(true,@"Local\BilidownPlus.Archive",out first))
            using(var window = new MainWindow(storage)) {
                if(args.Contains("--check-ui")) return window.Controls.Count == 2 && !Allowed("https://bilibili.com.example.org") ? 0 : 1;
                if(!first) { MessageBox.Show("Bilidown Plus 已在运行"); return 0; }
                if(!ConfirmNotice(storage))return 0;
                Application.Run(window);
            }
            return 0;
        }
    }
}
