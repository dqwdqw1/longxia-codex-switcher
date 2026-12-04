using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;

namespace CodexLongxiaSwitcher
{
    /// <summary>
    /// 程序主入口：负责初始化 TLS 1.2/1.3 与高并发连接池，支持命令行自动化自测（--self-test / --smoke-ui）与桌面 GUI 启动。
    /// </summary>
    internal static class Program
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AllocConsole();

        private const int ATTACH_PARENT_PROCESS = -1;

        [STAThread]
        public static int Main(string[] args)
        {
            ConfigureTls();

            if (args != null && args.Any(a => string.Equals(a, "--self-test", StringComparison.OrdinalIgnoreCase)))
            {
                if (!Console.IsOutputRedirected)
                {
                    if (!AttachConsole(ATTACH_PARENT_PROCESS))
                    {
                        AllocConsole();
                    }
                }
                return SelfTestRunner.Run();
            }

            if (args != null && args.Any(a => string.Equals(a, "--smoke-ui", StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    Application smokeApp = new Application();
                    MainWindow smokeWin = new MainWindow();
                    smokeWin.ShowActivated = false;
                    smokeWin.WindowState = WindowState.Minimized;
                    smokeWin.ContentRendered += delegate { smokeWin.Close(); };
                    smokeApp.Run(smokeWin);
                    return 0;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine(ex.ToString());
                    return 2;
                }
            }

            try
            {
                Application app = new Application();
                app.DispatcherUnhandledException += delegate(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
                {
                    e.Handled = true;
                    try
                    {
                        MessageBox.Show(
                            "界面操作遇到异常（已拦截保护，程序无需退出）：\n" + e.Exception.Message,
                            "龙虾 API · Codex 桌面助手",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                    }
                    catch { }
                };
                MainWindow win = new MainWindow();
                app.Run(win);
                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "程序运行遇到未预期错误：\n" + ex.Message,
                    "龙虾 API · Codex 桌面助手",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                return 1;
            }
        }

        public static void ConfigureTls()
        {
            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)12288;
            }
            catch
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            }
            ServicePointManager.DefaultConnectionLimit = 16;
            ServicePointManager.Expect100Continue = false;
        }
    }

    /// <summary>
    /// 全局常量配置：固定绑定龙虾 API 中转节点地址、官网接口路径、1:1 充值档位及主力模型推荐排序。
    /// </summary>
    internal static class Constants
    {
        public const string SiteOrigin = "https://api.longxiadev.store";
        public const string ApiBaseUrl = "https://api.longxiadev.store/v1";
        public const string PortalApiBase = SiteOrigin + "/api/v1";
        public const string ModelsUrl = ApiBaseUrl + "/models";
        public const string UsageUrl = ApiBaseUrl + "/usage";
        public const string WebPurchaseUrl = SiteOrigin + "/purchase";
        public const string WebOrdersUrl = SiteOrigin + "/orders";
        public const string SupportQq = "3817437893";
        public const string AppVersion = "v3.2";

        public const int ContextWindow = 800000;
        public const string CatalogFileName = "codexswitcher-models.json";
        public const string ManagedComment = "# Managed by Codex Longxia API Switcher";
        public const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) CodexLongxiaSwitcher/3.0 Safari/537.36";

        public static readonly int[] RechargeTiers = new int[] { 10, 30, 50, 100, 500, 1000 };

        public static readonly string[] PreferredModelOrder = new string[]
        {
            "gpt-6.2-astra",
            "gpt-6.2-sol",
            "gpt-6.1-sol",
            "gpt-6.1-terra",
            "gpt-6-astra",
            "gpt-6-sol",
            "gpt-6-luna",
            "gpt-6",
            "gpt-5.6-sol",
            "gpt-5.6-terra",
            "gpt-5.6-luna",
            "gpt-5.6",
            "gpt-5.4",
            "gpt-5.4-mini",
            "gpt-5.3-codex",
            "gpt-5.3-codex-spark",
            "gpt-5.2",
            "gpt-5.2-pro"
        };
    }

    internal sealed class CodexExecutable
    {
        public string Path { get; set; }
        public string Version { get; set; }
    }

    internal sealed class ApiResult<T>
    {
        public bool Ok { get; set; }
        public T Data { get; set; }
        public string ErrorMessage { get; set; }
        public string ErrorCode { get; set; }

        public static ApiResult<T> Success(T data)
        {
            ApiResult<T> r = new ApiResult<T>();
            r.Ok = true;
            r.Data = data;
            return r;
        }

        public static ApiResult<T> Fail(string message, string code = null)
        {
            ApiResult<T> r = new ApiResult<T>();
            r.Ok = false;
            r.ErrorMessage = message;
            r.ErrorCode = code;
            return r;
        }
    }

    internal sealed class ModelItemViewModel : INotifyPropertyChanged
    {
        private bool _isSelected;

        public string Slug { get; set; }
        public string TagText { get; set; }
        public bool IsAuxModel { get; set; }

        public bool IsSelected
        {
            get { return _isSelected; }
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    OnPropertyChanged("IsSelected");
                }
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged(string name)
        {
            PropertyChangedEventHandler handler = PropertyChanged;
            if (handler != null)
            {
                handler(this, new PropertyChangedEventArgs(name));
            }
        }
    }

    internal sealed class PortalSession
    {
        public string AccessToken { get; set; }
        public long UserId { get; set; }
        public string Email { get; set; }
        public string Username { get; set; }
        public double Balance { get; set; }
        public bool Requires2FA { get; set; }
        public string TempToken { get; set; }
    }

    internal sealed class AccountApiKeyItem
    {
        public long Id { get; set; }
        public string Name { get; set; }
        public string Key { get; set; }
        public string Status { get; set; }
        public double Quota { get; set; }
        public double QuotaUsed { get; set; }

        public string DisplayLabel
        {
            get
            {
                string masked = Key ?? string.Empty;
                if (masked.Length > 14)
                {
                    masked = masked.Substring(0, 7) + "…" + masked.Substring(masked.Length - 4);
                }
                string title = string.IsNullOrWhiteSpace(Name) ? "未命名 Key" : Name.Trim();
                string state = string.Equals(Status, "active", StringComparison.OrdinalIgnoreCase) ? "" : " [" + Status + "]";
                return string.Format(CultureInfo.InvariantCulture, "{0}  ({1}){2}", title, masked, state);
            }
        }

        public override string ToString()
        {
            return DisplayLabel;
        }
    }

    internal sealed class PortalCheckoutInfo
    {
        public bool AlipayAvailable { get; set; }
        public bool WxpayAvailable { get; set; }
        public bool BalanceDisabled { get; set; }
        public string HelpText { get; set; }
        public string BonusNotice { get; set; }
    }

    internal sealed class CreatedOrderInfo
    {
        public long OrderId { get; set; }
        public string OutTradeNo { get; set; }
        public double Amount { get; set; }
        public double PayAmount { get; set; }
        public string PaymentType { get; set; }
        public string PayUrl { get; set; }
        public string QrCode { get; set; }
        public string Status { get; set; }
        public string ExpiresAt { get; set; }
    }

    internal sealed class RedeemResultInfo
    {
        public string Type { get; set; }
        public double Value { get; set; }
        public int ValidityDays { get; set; }
        public string GroupName { get; set; }
        public string Notes { get; set; }
    }

    /// <summary>
    /// 轻量级 JSON 解析与格式化工具：设置无限长度上限（承载完整 Codex 内置模型目录）并提供防 NaN/Infinity 的安全序列化。
    /// </summary>
    internal static class JsonHelper
    {
        public static JavaScriptSerializer CreateSerializer()
        {
            JavaScriptSerializer s = new JavaScriptSerializer();
            s.MaxJsonLength = int.MaxValue;
            s.RecursionLimit = 256;
            return s;
        }

        public static object Parse(string raw)
        {
            return CreateSerializer().DeserializeObject(raw);
        }

        public static string StringifyCompact(object value)
        {
            return CreateSerializer().Serialize(value);
        }

        public static string StringifyPretty(object value)
        {
            StringBuilder sb = new StringBuilder(16384);
            WriteValue(sb, value, 0);
            sb.Append('\n');
            return sb.ToString();
        }

        public static object DeepClone(object value)
        {
            if (value == null) return null;
            IDictionary<string, object> dict = value as IDictionary<string, object>;
            if (dict != null)
            {
                Dictionary<string, object> copy = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (KeyValuePair<string, object> kv in dict)
                {
                    copy[kv.Key] = DeepClone(kv.Value);
                }
                return copy;
            }
            IEnumerable list = value as IEnumerable;
            if (list != null && !(value is string))
            {
                List<object> copyList = new List<object>();
                foreach (object item in list)
                {
                    copyList.Add(DeepClone(item));
                }
                return copyList;
            }
            return value;
        }

        private static void WriteValue(StringBuilder sb, object value, int indent)
        {
            if (value == null)
            {
                sb.Append("null");
                return;
            }
            if (value is bool)
            {
                sb.Append(((bool)value) ? "true" : "false");
                return;
            }
            string str = value as string;
            if (str != null)
            {
                WriteString(sb, str);
                return;
            }
            if (value is int || value is long || value is short || value is byte)
            {
                sb.Append(Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (value is double || value is float || value is decimal)
            {
                double d = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (double.IsNaN(d) || double.IsInfinity(d))
                {
                    sb.Append('0');
                }
                else
                {
                    sb.Append(d.ToString("G17", CultureInfo.InvariantCulture));
                }
                return;
            }
            IDictionary<string, object> dict = value as IDictionary<string, object>;
            if (dict != null)
            {
                if (dict.Count == 0)
                {
                    sb.Append("{}");
                    return;
                }
                sb.Append("{\n");
                int idx = 0;
                foreach (KeyValuePair<string, object> kv in dict)
                {
                    sb.Append(' ', indent + 2);
                    WriteString(sb, kv.Key);
                    sb.Append(": ");
                    WriteValue(sb, kv.Value, indent + 2);
                    idx++;
                    if (idx < dict.Count) sb.Append(',');
                    sb.Append('\n');
                }
                sb.Append(' ', indent);
                sb.Append('}');
                return;
            }
            IEnumerable enumerable = value as IEnumerable;
            if (enumerable != null)
            {
                List<object> items = new List<object>();
                foreach (object item in enumerable) items.Add(item);
                if (items.Count == 0)
                {
                    sb.Append("[]");
                    return;
                }
                sb.Append("[\n");
                for (int i = 0; i < items.Count; i++)
                {
                    sb.Append(' ', indent + 2);
                    WriteValue(sb, items[i], indent + 2);
                    if (i + 1 < items.Count) sb.Append(',');
                    sb.Append('\n');
                }
                sb.Append(' ', indent);
                sb.Append(']');
                return;
            }
            WriteString(sb, value.ToString());
        }

        public static void WriteString(StringBuilder sb, string value)
        {
            sb.Append('"');
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                        {
                            sb.AppendFormat(CultureInfo.InvariantCulture, "\\u{0:x4}", (int)c);
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            sb.Append('"');
        }

        public static string TomlQuote(string value)
        {
            StringBuilder sb = new StringBuilder();
            WriteString(sb, value ?? string.Empty);
            return sb.ToString();
        }

        public static string GetString(IDictionary<string, object> dict, string key)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
            {
                return val.ToString();
            }
            return null;
        }

        public static bool GetBool(IDictionary<string, object> dict, string key, bool fallback = false)
        {
            object val;
            if (dict == null || !dict.TryGetValue(key, out val) || val == null) return fallback;
            if (val is bool) return (bool)val;
            bool parsed;
            if (bool.TryParse(val.ToString(), out parsed)) return parsed;
            return fallback;
        }

        public static long GetLong(IDictionary<string, object> dict, string key, long fallback = 0)
        {
            object val;
            if (dict == null || !dict.TryGetValue(key, out val) || val == null) return fallback;
            if (val is int || val is long || val is short || val is byte)
            {
                return Convert.ToInt64(val, CultureInfo.InvariantCulture);
            }
            long parsed;
            if (long.TryParse(val.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
            {
                return parsed;
            }
            return fallback;
        }

        public static double? GetDouble(IDictionary<string, object> dict, string key)
        {
            object val;
            if (dict == null || !dict.TryGetValue(key, out val) || val == null) return null;
            if (val is int || val is long || val is double || val is float || val is decimal)
            {
                return Convert.ToDouble(val, CultureInfo.InvariantCulture);
            }
            double parsed;
            if (double.TryParse(val.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
            {
                return parsed;
            }
            return null;
        }

        public static IDictionary<string, object> GetDict(IDictionary<string, object> dict, string key)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val))
            {
                return val as IDictionary<string, object>;
            }
            return null;
        }

        public static IEnumerable GetEnumerable(IDictionary<string, object> dict, string key)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && !(val is string) && !(val is IDictionary<string, object>))
            {
                return val as IEnumerable;
            }
            return null;
        }

        public static double? GetNestedDouble(IDictionary<string, object> root, string k1, string k2, string k3 = null)
        {
            IDictionary<string, object> d1 = GetDict(root, k1);
            if (d1 == null) return null;
            if (k3 == null) return GetDouble(d1, k2);
            IDictionary<string, object> d2 = GetDict(d1, k2);
            return GetDouble(d2, k3);
        }
    }
}
