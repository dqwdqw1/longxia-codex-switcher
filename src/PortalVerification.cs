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
        private const string Page = Constants.SiteOrigin + "/login";
        private readonly WebView2 view = new WebView2();
        private readonly DispatcherTimer timer = new DispatcherTimer();
        private readonly TextBlock status = new TextBlock { Margin = new Thickness(16, 12, 16, 12), TextWrapping = TextWrapping.Wrap };
        private readonly Button retry = new Button { Content = "重新加载", Padding = new Thickness(12, 5, 12, 5), IsEnabled = false };
        private readonly string siteKey;
        private readonly bool smoke;
        private bool finished, failed, initialized, interactive;
        private string current;
        internal string Proof { get; private set; }
        internal string Failure { get; private set; }

        internal PortalVerification(string key, bool smokeTest = false)
        {
            siteKey = key;
            smoke = smokeTest;
            Title = "龙虾账户 · 安全验证";
            Width = 460; Height = 380; MinWidth = 370; MinHeight = 320;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            var panel = new DockPanel();
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(12, 8, 12, 8) };
            var cancel = new Button { Content = "取消", Padding = retry.Padding, Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
            actions.Children.Add(retry);
            actions.Children.Add(cancel);
            DockPanel.SetDock(status, Dock.Top);
            DockPanel.SetDock(actions, Dock.Bottom);
            panel.Children.Add(status);
            panel.Children.Add(actions);
            panel.Children.Add(view);
            Content = panel;
            retry.Click += delegate { Navigate(); };
            timer.Tick += delegate
            {
                if (!initialized || smoke) Complete(null, "验证窗口启动超时，请重试。");
                else Fail(interactive ? "timeout" : "load");
            };
            Closed += delegate { finished = true; timer.Stop(); view.Dispose(); };
            Loaded += Start;
        }

        internal static bool Allowed(string address)
        {
            Uri uri;
            return Uri.TryCreate(address, UriKind.Absolute, out uri) && uri.GetLeftPart(UriPartial.Path) == Page &&
                string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Fragment);
        }

        private void Arm(int seconds)
        {
            timer.Stop();
            timer.Interval = TimeSpan.FromSeconds(seconds);
            timer.Start();
        }

        private void Complete(string proof, string error)
        {
            if (finished) return;
            finished = true;
            timer.Stop();
            Proof = proof;
            Failure = error;
            Dispatcher.BeginInvoke(new Action(delegate { if (IsVisible) DialogResult = proof != null; }));
        }

        private void Fail(string code)
        {
            if (finished || failed) return;
            failed = true;
            timer.Stop();
            retry.IsEnabled = true;
            view.Visibility = Visibility.Hidden;
            switch (code)
            {
                case "110200": status.Text = "验证域名未获授权，请联系站点管理员（110200）。"; break;
                case "110100": case "110110": status.Text = "站点验证配置无效，请联系站点管理员。"; break;
                case "timeout": case "expired": case "110600": case "110620":
                    status.Text = "验证已超时或过期，请重新加载。"; break;
                case "page": status.Text = "官网验证页未加载成功，请检查网络后重新加载。"; break;
                case "load": case "script": case "200500":
                    status.Text = "无法加载安全验证，请检查网络能否访问 challenges.cloudflare.com，然后重新加载。"; break;
                default:
                    string detail = System.Text.RegularExpressions.Regex.IsMatch(code, @"^[0-9]{6}$") ? "（" + code + "）" : "";
                    status.Text = "验证未完成" + detail + "，请重新加载。"; break;
            }
        }

        private void Navigate()
        {
            if (!initialized || finished) return;
            retry.IsEnabled = false;
            failed = interactive = false;
            view.Visibility = Visibility.Visible;
            status.Text = "正在连接官网验证页…";
            current = Page + "?attempt=" + Guid.NewGuid().ToString("N");
            Arm(15);
            try { view.CoreWebView2.Navigate(current); }
            catch { Fail("page"); }
        }

        private async void AttachWidget(CoreWebView2 core, string attempt)
        {
            if (finished || failed || core.Source != attempt || current != attempt || !Allowed(attempt)) return;
            const string script = @"(function() {
    if (document.getElementById('longxia-desktop-verification')) return true;
    const panel = document.createElement('dialog');
    panel.id = 'longxia-desktop-verification';
    panel.style.cssText = 'margin:auto;padding:12px;border:0;border-radius:12px;background:white;color:#334155;width:min(340px,90vw)';
    const style = document.createElement('style');
    style.textContent = '#longxia-desktop-verification::backdrop{background:#f6f7f9}';
    document.head.appendChild(style);
    const box = document.createElement('div');
    box.textContent = '正在连接安全验证服务…';
    panel.appendChild(box);
    document.body.appendChild(panel);
    panel.showModal();
    const bridge = window.chrome.webview;
    const send = message => bridge.postMessage(message);
    let started = false, finished = false, poll = 0;
    const fail = reason => {
        if (finished) return;
        finished = true;
        clearInterval(poll);
        send('error:' + reason);
    };
    panel.oncancel = () => fail('cancel');
    bridge.addEventListener('message', event => {
        const key = event.data;
        if (started || finished || typeof key !== 'string' || !/^[A-Za-z0-9_-]{8,128}$/.test(key)) return;
        started = true;
        let rendered = false;
        function show() {
            if (finished || rendered || typeof window.turnstile?.render !== 'function') return;
            rendered = true;
            clearInterval(poll);
            try {
                box.textContent = '';
                window.turnstile.render(box, {
                    sitekey: key, language: 'zh-cn', size: 'flexible',
                    callback: proof => {
                        if (!finished && typeof proof === 'string' && proof.length > 0 && proof.length <= 2048) {
                            finished = true;
                            send('ok:' + proof);
                        }
                    },
                    'before-interactive-callback': () => { if (!finished) send('interactive'); },
                    'error-callback': code => { fail(/^\d{6}$/.test(code) ? code : 'widget'); return true; },
                    'timeout-callback': () => fail('timeout'),
                    'expired-callback': () => fail('expired')
                });
                if (!finished) send('rendered');
            } catch (_) { fail('widget'); }
        }
        // Async Turnstile scripts reject ready() with error 3857.
        // Render once after load, including when the host page already loaded the API.
        show();
        if (rendered) return;
        const src = 'https://challenges.cloudflare.com/turnstile/v0/api.js';
        let api = Array.from(document.scripts).find(s => s.src.split('?')[0] === src);
        const create = !api;
        if (create) {
            api = document.createElement('script');
            api.src = src + '?render=explicit';
            api.async = true;
        }
        api.addEventListener('load', show, {once:true});
        api.addEventListener('error', () => { if (!rendered) fail('script'); }, {once:true});
        poll = setInterval(show, 80);
        setTimeout(() => { clearInterval(poll); if (!rendered) fail('load'); }, 14000);
        if (create) document.head.appendChild(api);
    }, {once:true});
    send('ready');
    return true;
})()";
            try
            {
                string result = await core.ExecuteScriptAsync(script);
                if (current == attempt && result != "true") Fail("page");
            }
            catch { if (current == attempt) Fail("page"); }
        }

        private async void Start(object sender, RoutedEventArgs e)
        {
            Loaded -= Start;
            status.Text = "正在启动安全验证…";
            Arm(20);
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
                ulong navigation = 0;
                core.NavigationStarting += delegate(object s, CoreWebView2NavigationStartingEventArgs ev)
                {
                    if (Allowed(ev.Uri) && ev.Uri == current) { navigation = ev.NavigationId; return; }
                    ev.Cancel = true;
                };
                core.DOMContentLoaded += delegate(object s, CoreWebView2DOMContentLoadedEventArgs ev)
                {
                    if (ev.NavigationId == navigation) AttachWidget(core, current);
                };
                core.NavigationCompleted += delegate(object s, CoreWebView2NavigationCompletedEventArgs ev)
                {
                    if (navigation == ev.NavigationId && (!ev.IsSuccess || ev.HttpStatusCode >= 400)) Fail("page");
                };
                core.WebMessageReceived += delegate(object s, CoreWebView2WebMessageReceivedEventArgs ev)
                {
                    if (finished || failed || !Allowed(ev.Source) || ev.Source != current || core.Source != current) return;
                    string msg;
                    try { msg = ev.TryGetWebMessageAsString(); } catch { return; }
                    if (string.IsNullOrEmpty(msg)) return;
                    if (msg == "ready")
                    {
                        status.Text = "正在连接 Cloudflare 验证服务…";
                        try { core.PostWebMessageAsString(siteKey); }
                        catch { Fail("page"); }
                    }
                    else if (msg == "rendered")
                    {
                        if (!interactive) status.Text = "正在验证，请稍候。";
                    }
                    else if (msg == "interactive")
                    {
                        interactive = true;
                        status.Text = "请完成下方验证，通过后将自动登录。";
                        Arm(180);
                    }
                    else if (msg == "error:cancel") Complete(null, null);
                    else if (msg.StartsWith("error:", StringComparison.Ordinal)) Fail(msg.Substring(6));
                    else if (msg.StartsWith("ok:", StringComparison.Ordinal) && msg.Length > 3 && msg.Length <= 2051)
                        Complete(msg.Substring(3), null);
                };
                initialized = true;
                Navigate();
            }
            catch { Complete(null, "无法启动验证窗口，请安装或修复 Microsoft Edge WebView2 运行时。"); }
        }
    }
}
