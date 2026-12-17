using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace CodexLongxiaSwitcher
{
    // Only the verification widget runs in WebView2. Credentials stay in the native form.
    internal static class WebRuntime
    {
        internal static void Register()
        {
            AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs args)
            {
                string name = new AssemblyName(args.Name).Name;
                if (name != "Microsoft.Web.WebView2.Core" && name != "Microsoft.Web.WebView2.Wpf") return null;
                return Assembly.Load(Resource(name + ".dll"));
            };
        }

        private static byte[] Resource(string name)
        {
            using (Stream s = typeof(WebRuntime).Assembly.GetManifestResourceStream(name))
            using (MemoryStream buffer = new MemoryStream())
            {
                s.CopyTo(buffer);
                return buffer.ToArray();
            }
        }

        private static bool initialized;
        internal static void Initialize()
        {
            if (initialized) return;
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "LongxiaCodexHelper", "WebView2", "1.0.4402.50", Environment.Is64BitProcess ? "x64" : "x86");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "WebView2Loader.dll");
            byte[] data = Resource(Environment.Is64BitProcess ? "loader64" : "loader32");
            if (!File.Exists(path) || !System.Linq.Enumerable.SequenceEqual(File.ReadAllBytes(path), data))
            {
                File.WriteAllBytes(path, data);
            }
            CoreWebView2Environment.SetLoaderDllFolderPath(dir);
            initialized = true;
        }
    }

    internal sealed class PortalVerification : Window
    {
        private const string LoginPage = Constants.SiteOrigin + "/login";
        private readonly WebView2 view = new WebView2();
        private readonly DispatcherTimer timer = new DispatcherTimer();
        private readonly string siteKey;
        private readonly bool smoke;
        private bool finished;
        internal string Proof { get; private set; }
        internal string Failure { get; private set; }

        internal PortalVerification(string key, bool smokeTest = false)
        {
            siteKey = key;
            smoke = smokeTest;
            Title = "龙虾账户 · 安全验证";
            Width = 440;
            Height = 320;
            MinWidth = 370;
            MinHeight = 260;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            DockPanel panel = new DockPanel();
            TextBlock title = new TextBlock { Text = "请完成验证，通过后将自动登录。关闭窗口可取消。",
                Margin = new Thickness(16), TextWrapping = TextWrapping.Wrap };
            DockPanel.SetDock(title, Dock.Top);
            panel.Children.Add(title);
            panel.Children.Add(view);
            Content = panel;
            timer.Interval = TimeSpan.FromSeconds(smoke ? 20 : 180);
            timer.Tick += delegate { Complete(null, "验证超时，请重新登录。"); };
            Closed += delegate { finished = true; timer.Stop(); view.Dispose(); };
            Loaded += Start;
        }

        internal static bool Allowed(string address)
        {
            Uri uri;
            return Uri.TryCreate(address, UriKind.Absolute, out uri) && uri.GetLeftPart(UriPartial.Path) == LoginPage &&
                string.IsNullOrEmpty(uri.UserInfo);
        }

        private void Complete(string proof, string error)
        {
            if (finished) return;
            finished = true;
            Proof = proof;
            Failure = error;
            Dispatcher.BeginInvoke(new Action(delegate { if (IsVisible) DialogResult = proof != null; }));
        }

        private async void Start(object sender, RoutedEventArgs e)
        {
            Loaded -= Start;
            timer.Start();
            try
            {
                string profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "LongxiaCodexHelper", "VerificationProfile");
                var env = await CoreWebView2Environment.CreateAsync(null, profile);
                if (finished) return;
                await view.EnsureCoreWebView2Async(env);
                if (finished) return;
                var core = view.CoreWebView2;
                core.Settings.AreHostObjectsAllowed = false;
                core.Settings.IsPasswordAutosaveEnabled = false;
                core.Settings.IsGeneralAutofillEnabled = false;
                core.NewWindowRequested += delegate(object s, CoreWebView2NewWindowRequestedEventArgs ev) { ev.Handled = true; };
                if (smoke)
                {
                    core.NavigationCompleted += delegate(object s, CoreWebView2NavigationCompletedEventArgs ev)
                    {
                        Complete(ev.IsSuccess ? "ok" : null, null);
                    };
                    core.NavigateToString("<html><body>WebView2 ready</body></html>");
                    return;
                }
                core.NavigationStarting += delegate(object s, CoreWebView2NavigationStartingEventArgs ev)
                {
                    if (Allowed(ev.Uri)) return;
                    ev.Cancel = true;
                    Complete(null, "官网验证页地址发生变化，请重新登录。");
                };
                core.WebMessageReceived += delegate(object s, CoreWebView2WebMessageReceivedEventArgs ev)
                {
                    if (finished || !Allowed(ev.Source) || !Allowed(core.Source)) return;
                    string msg;
                    try { msg = ev.TryGetWebMessageAsString(); } catch { return; }
                    if (msg == null) return;
                    if (msg == "longxia:error") Complete(null, "验证未通过或已过期，请点击登录重新验证。");
                    else if (msg.StartsWith("longxia:ok:", StringComparison.Ordinal) && msg.Length > 11 && msg.Length <= 2059)
                        Complete(msg.Substring(11), null);
                };
                core.NavigationCompleted += OnPageLoaded;
                core.Navigate(LoginPage);
            }
            catch { Complete(null, "无法启动验证窗口，请安装或修复 Microsoft Edge WebView2 运行时。"); }
        }

        private async void OnPageLoaded(object sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (finished) return;
            const string error = "无法加载官网验证组件，请检查网络后重新登录。";
            try
            {
                var core = view.CoreWebView2;
                if (!e.IsSuccess || !Allowed(core.Source)) { Complete(null, error); return; }
                // Explicit rendering on the actual HTTPS login page; use only this widget's own callback.
                string script = @"(function(key) {
                    if (document.getElementById('longxia-desktop-verification')) return true;
                    const panel = document.createElement('dialog');
                    panel.id = 'longxia-desktop-verification';
                    panel.style.cssText = 'padding:12px;border:0;border-radius:12px;background:white;margin:auto;color:#222';
                    const box = document.createElement('div');
                    box.textContent = '正在加载安全验证…';
                    panel.appendChild(box);
                    document.body.appendChild(panel);
                    panel.showModal();
                    const style = document.createElement('style');
                    style.textContent = '#longxia-desktop-verification::backdrop{background:#f6f7f9}';
                    document.head.appendChild(style);
                    const fail = () => window.chrome.webview.postMessage('longxia:error');
                    panel.oncancel = fail;
                    function render() {
                        try {
                            box.textContent = '';
                            window.turnstile.render(box, {
                                sitekey: key,
                                callback: result => window.chrome.webview.postMessage('longxia:ok:' + result),
                                'error-callback': fail, 'expired-callback': fail, 'timeout-callback': fail
                            });
                        } catch (_) { fail(); }
                    }
                    if (window.turnstile) window.turnstile.ready(render);
                    else {
                        let api = document.querySelector('script[src^=""https://challenges.cloudflare.com/turnstile/v0/api.js""]');
                        if (!api) {
                            api = document.createElement('script');
                            api.src = 'https://challenges.cloudflare.com/turnstile/v0/api.js?render=explicit';
                            document.head.appendChild(api);
                        }
                        api.addEventListener('load', () => window.turnstile.ready(render), {once:true});
                        api.addEventListener('error', fail, {once:true});
                    }
                    return true;
                })(" + JsonHelper.StringifyCompact(siteKey) + ")";
                if (await core.ExecuteScriptAsync(script) != "true") Complete(null, error);
            }
            catch { Complete(null, error); }
        }
    }
}
