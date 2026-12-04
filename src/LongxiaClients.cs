using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace CodexLongxiaSwitcher
{
    /// <summary>
    /// 底层 HTTP JSON 客户端：内置标准浏览器 User-Agent 穿透 Cloudflare 防护，自动区分防火墙 HTML 拦截与真实的 401/403 业务鉴权错误。
    /// </summary>
    internal static class HttpJsonClient
    {
        public static ApiResult<object> SendJson(
            string method,
            string url,
            string bearerToken,
            object requestBody,
            string endpointLabel)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = method;
                req.Accept = "application/json";
                req.UserAgent = Constants.UserAgent;
                req.Headers["Accept-Language"] = "zh-CN,zh;q=0.9";
                if (!string.IsNullOrWhiteSpace(bearerToken))
                {
                    req.Headers["Authorization"] = "Bearer " + bearerToken.Trim();
                }
                req.Timeout = 20000;
                req.ReadWriteTimeout = 20000;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                req.Proxy = WebRequest.DefaultWebProxy;
                if (req.Proxy != null)
                {
                    req.Proxy.Credentials = CredentialCache.DefaultCredentials;
                }

                if (requestBody != null)
                {
                    string jsonBody = JsonHelper.StringifyCompact(requestBody);
                    byte[] bodyBytes = new UTF8Encoding(false).GetBytes(jsonBody);
                    req.ContentType = "application/json; charset=utf-8";
                    req.ContentLength = bodyBytes.Length;
                    using (Stream reqStream = req.GetRequestStream())
                    {
                        reqStream.Write(bodyBytes, 0, bodyBytes.Length);
                    }
                }

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream stream = resp.GetResponseStream())
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                {
                    string raw = reader.ReadToEnd();
                    try
                    {
                        object parsed = JsonHelper.Parse(raw);
                        return ApiResult<object>.Success(parsed);
                    }
                    catch
                    {
                        return ApiResult<object>.Fail(endpointLabel + "返回的不是有效 JSON，可能被网络代理或防火墙拦截。");
                    }
                }
            }
            catch (WebException wex)
            {
                HttpWebResponse httpResp = wex.Response as HttpWebResponse;
                if (httpResp != null)
                {
                    int code = (int)httpResp.StatusCode;
                    string body = string.Empty;
                    try
                    {
                        using (Stream s = httpResp.GetResponseStream())
                        {
                            if (s != null)
                            {
                                using (StreamReader r = new StreamReader(s, Encoding.UTF8))
                                {
                                    body = r.ReadToEnd();
                                }
                            }
                        }
                    }
                    catch { }

                    string errReason;
                    string apiErrMsg = TryExtractApiErrorMessage(body, out errReason);
                    bool looksCloudflareBlock = LooksLikeCloudflareChallengeOrBlock(httpResp, body);

                    if (code == 401)
                    {
                        string code401 = string.IsNullOrEmpty(errReason) ? "HTTP_401" : errReason;
                        return ApiResult<object>.Fail(string.IsNullOrWhiteSpace(apiErrMsg)
                            ? endpointLabel + "验证未通过（HTTP 401）：凭证无效或登录已过期。"
                            : string.Format("{0}验证未通过（HTTP 401）：{1}", endpointLabel, apiErrMsg), code401);
                    }
                    if (code == 403)
                    {
                        if (looksCloudflareBlock)
                        {
                            return ApiResult<object>.Fail("请求被 Cloudflare 或网络防火墙拦截（HTTP 403），并非账号/Key 错误，请切换代理节点或检查网络后重试。", "CF_BLOCKED");
                        }
                        return ApiResult<object>.Fail(string.IsNullOrWhiteSpace(apiErrMsg)
                            ? endpointLabel + "无访问权限或已被禁用（HTTP 403）。"
                            : string.Format("{0}拒绝访问（HTTP 403）：{1}", endpointLabel, apiErrMsg), errReason);
                    }
                    return ApiResult<object>.Fail(string.IsNullOrWhiteSpace(apiErrMsg)
                        ? string.Format("{0}返回状态码 HTTP {1}。", endpointLabel, code)
                        : apiErrMsg, errReason);
                }

                if (wex.Status == WebExceptionStatus.Timeout)
                {
                    return ApiResult<object>.Fail("连接中转站超时（20 秒未响应），请检查网络或代理开关后重试。", "TIMEOUT");
                }
                return ApiResult<object>.Fail("无法连接到中转站：" + wex.Message, "NETWORK_ERROR");
            }
            catch (Exception ex)
            {
                return ApiResult<object>.Fail(endpointLabel + "请求异常：" + ex.Message);
            }
        }

        public static string TryExtractApiErrorMessage(string rawBody, out string reason)
        {
            reason = null;
            if (string.IsNullOrWhiteSpace(rawBody)) return null;
            try
            {
                IDictionary<string, object> obj = JsonHelper.Parse(rawBody) as IDictionary<string, object>;
                if (obj == null) return null;
                reason = JsonHelper.GetString(obj, "reason");
                IDictionary<string, object> errObj = JsonHelper.GetDict(obj, "error");
                if (errObj != null)
                {
                    if (string.IsNullOrEmpty(reason)) reason = JsonHelper.GetString(errObj, "type");
                    string em = JsonHelper.GetString(errObj, "message");
                    if (!string.IsNullOrWhiteSpace(em)) return em;
                }
                string msg = JsonHelper.GetString(obj, "message");
                if (!string.IsNullOrWhiteSpace(msg)) return msg;
            }
            catch { }
            return null;
        }

        private static bool LooksLikeCloudflareChallengeOrBlock(HttpWebResponse resp, string body)
        {
            if (string.IsNullOrWhiteSpace(body)) return false;
            string trimmed = body.TrimStart();
            if (trimmed.StartsWith("{") || trimmed.StartsWith("[")) return false;

            string lower = trimmed.ToLowerInvariant();
            if (lower.Contains("<!doctype html") || lower.Contains("<html") || lower.Contains("cloudflare")
                || lower.Contains("just a moment") || lower.Contains("attention required")
                || lower.Contains("error code: 1010") || lower.Contains("error code: 1020"))
            {
                return true;
            }
            return resp.Headers["cf-mitigated"] != null;
        }
    }

    /// <summary>
    /// 龙虾中转接口客户端：并发请求 /v1/models 与 /v1/usage，自动解析钱包余额、Key 限额与包月订阅用量。
    /// </summary>
    internal static class LongxiaApiClient
    {
        public static ApiResult<List<string>> FetchModels(string apiKey)
        {
            ApiResult<object> res = HttpJsonClient.SendJson("GET", Constants.ModelsUrl, apiKey, null, "模型接口");
            if (!res.Ok) return ApiResult<List<string>>.Fail(res.ErrorMessage, res.ErrorCode);

            IDictionary<string, object> rootDict = res.Data as IDictionary<string, object>;
            IEnumerable rows = rootDict != null && rootDict.ContainsKey("data")
                ? rootDict["data"] as IEnumerable
                : res.Data as IEnumerable;

            if (rows == null || rows is string)
            {
                return ApiResult<List<string>>.Fail("模型接口未返回有效的模型列表（缺少 data 数组）。");
            }

            List<string> slugs = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (object row in rows)
            {
                string id = null;
                IDictionary<string, object> rowDict = row as IDictionary<string, object>;
                if (rowDict != null) id = JsonHelper.GetString(rowDict, "id");
                else if (row is string) id = (string)row;

                if (!string.IsNullOrWhiteSpace(id))
                {
                    string clean = id.Trim();
                    if (seen.Add(clean)) slugs.Add(clean);
                }
            }

            if (slugs.Count == 0)
            {
                return ApiResult<List<string>>.Fail("当前 Key 在中转站没有可用模型。");
            }

            return ApiResult<List<string>>.Success(SortModelsForDisplay(slugs));
        }

        public static List<string> SortModelsForDisplay(IEnumerable<string> rawModels)
        {
            Dictionary<string, int> rankMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < Constants.PreferredModelOrder.Length; i++)
            {
                rankMap[Constants.PreferredModelOrder[i]] = i;
            }

            List<string> list = rawModels.ToList();
            list.Sort(delegate(string a, string b)
            {
                bool aAux = IsNonChatOrAuxModel(a);
                bool bAux = IsNonChatOrAuxModel(b);
                if (aAux != bAux) return aAux ? 1 : -1;

                int ra;
                int rb;
                bool hasA = rankMap.TryGetValue(a, out ra);
                bool hasB = rankMap.TryGetValue(b, out rb);
                if (hasA && hasB) return ra.CompareTo(rb);
                if (hasA) return -1;
                if (hasB) return 1;

                return StringComparer.OrdinalIgnoreCase.Compare(a, b);
            });
            return list;
        }

        public static bool IsNonChatOrAuxModel(string slug)
        {
            if (string.IsNullOrWhiteSpace(slug)) return true;
            string s = slug.ToLowerInvariant();
            if (s.StartsWith("gpt-image") || s.Contains("-image-") || s.StartsWith("dall-e") || s.StartsWith("imagen"))
                return true;
            if (s.Contains("-audio") || s.Contains("-realtime") || s.StartsWith("whisper") || s.StartsWith("tts-"))
                return true;
            if (s.Contains("embedding") || s.Contains("moderation"))
                return true;
            if (s == "codex-auto-review")
                return true;
            return false;
        }

        public static string GetModelBadge(string slug)
        {
            if (string.IsNullOrWhiteSpace(slug)) return string.Empty;
            string s = slug.ToLowerInvariant();
            if (s.StartsWith("gpt-image") || s.Contains("-image-") || s.StartsWith("dall-e"))
                return "生图";
            if (s.Contains("-audio") || s.Contains("-realtime") || s.StartsWith("whisper") || s.StartsWith("tts-"))
                return "语音";
            if (s == "codex-auto-review")
                return "审查";
            for (int i = 0; i < 6 && i < Constants.PreferredModelOrder.Length; i++)
            {
                if (string.Equals(slug, Constants.PreferredModelOrder[i], StringComparison.OrdinalIgnoreCase))
                    return "主力推荐";
            }
            return string.Empty;
        }

        public static ApiResult<string> FetchBalanceSummary(string apiKey)
        {
            ApiResult<object> res = HttpJsonClient.SendJson("GET", Constants.UsageUrl, apiKey, null, "余额接口");
            if (!res.Ok) return ApiResult<string>.Fail(res.ErrorMessage, res.ErrorCode);

            IDictionary<string, object> data = res.Data as IDictionary<string, object>;
            if (data == null)
            {
                return ApiResult<string>.Fail("余额接口返回格式无法识别。");
            }
            return ApiResult<string>.Success(FormatUsagePayload(data));
        }

        public static string FormatUsagePayload(IDictionary<string, object> data)
        {
            if (data == null) return "账户状态：未知";

            string mode = JsonHelper.GetString(data, "mode");
            double? todayCost = JsonHelper.GetNestedDouble(data, "usage", "today", "actual_cost");
            if (!todayCost.HasValue) todayCost = JsonHelper.GetNestedDouble(data, "usage", "today", "cost");
            double? totalCost = JsonHelper.GetNestedDouble(data, "usage", "total", "actual_cost");

            IDictionary<string, object> quotaObj = JsonHelper.GetDict(data, "quota");
            IEnumerable rateLimits = JsonHelper.GetEnumerable(data, "rate_limits");
            if (string.Equals(mode, "quota_limited", StringComparison.OrdinalIgnoreCase) || quotaObj != null || rateLimits != null)
            {
                List<string> parts = new List<string>();
                if (quotaObj != null)
                {
                    double? rem = JsonHelper.GetDouble(quotaObj, "remaining");
                    double? lim = JsonHelper.GetDouble(quotaObj, "limit");
                    double? used = JsonHelper.GetDouble(quotaObj, "used");
                    if (rem.HasValue && lim.HasValue)
                    {
                        if (used.HasValue)
                        {
                            parts.Add(string.Format(CultureInfo.InvariantCulture,
                                "Key 剩余：${0:F2} / 总额 ${1:F2}（已用 ${2:F2}）", rem.Value, lim.Value, used.Value));
                        }
                        else
                        {
                            parts.Add(string.Format(CultureInfo.InvariantCulture,
                                "Key 剩余：${0:F2} / 总额 ${1:F2}", rem.Value, lim.Value));
                        }
                    }
                }
                if (rateLimits != null)
                {
                    List<string> winParts = new List<string>();
                    foreach (object item in rateLimits)
                    {
                        IDictionary<string, object> win = item as IDictionary<string, object>;
                        if (win == null) continue;
                        string wName = JsonHelper.GetString(win, "window");
                        double? wRem = JsonHelper.GetDouble(win, "remaining");
                        double? wLim = JsonHelper.GetDouble(win, "limit");
                        if (!string.IsNullOrWhiteSpace(wName) && wRem.HasValue && wLim.HasValue)
                        {
                            winParts.Add(string.Format(CultureInfo.InvariantCulture, "{0}剩余 ${1:F2}/${2:F2}", wName, wRem.Value, wLim.Value));
                        }
                    }
                    if (winParts.Count > 0) parts.Add(string.Join(" · ", winParts.ToArray()));
                }
                if (parts.Count == 0)
                {
                    double? topRem = JsonHelper.GetDouble(data, "remaining");
                    parts.Add(topRem.HasValue
                        ? string.Format(CultureInfo.InvariantCulture, "Key 剩余：${0:F2}", topRem.Value)
                        : "Key 状态：有效（限额模式）");
                }
                if (todayCost.HasValue && quotaObj == null)
                {
                    parts.Add(string.Format(CultureInfo.InvariantCulture, "今日已用：${0:F2}", todayCost.Value));
                }
                return string.Join("  |  ", parts.ToArray());
            }

            double? balance = JsonHelper.GetDouble(data, "balance");
            if (!balance.HasValue) balance = JsonHelper.GetDouble(data, "remaining");
            if (balance.HasValue)
            {
                List<string> parts = new List<string>();
                parts.Add(string.Format(CultureInfo.InvariantCulture, "账户余额：${0:F2}", balance.Value));
                if (todayCost.HasValue)
                {
                    parts.Add(string.Format(CultureInfo.InvariantCulture, "今日已用：${0:F2}", todayCost.Value));
                }
                else if (totalCost.HasValue)
                {
                    parts.Add(string.Format(CultureInfo.InvariantCulture, "累计已用：${0:F2}", totalCost.Value));
                }
                return string.Join("  |  ", parts.ToArray());
            }

            string planName = JsonHelper.GetString(data, "planName");
            if (!string.IsNullOrWhiteSpace(planName))
            {
                List<string> parts = new List<string>();
                parts.Add("当前套餐：" + planName);
                double? subDaily = JsonHelper.GetNestedDouble(data, "subscription", "daily_usage_usd");
                if (subDaily.HasValue)
                {
                    parts.Add(string.Format(CultureInfo.InvariantCulture, "今日套餐已用：${0:F2}", subDaily.Value));
                }
                else if (todayCost.HasValue)
                {
                    parts.Add(string.Format(CultureInfo.InvariantCulture, "今日已用：${0:F2}", todayCost.Value));
                }
                return string.Join("  |  ", parts.ToArray());
            }

            return "Key 验证有效";
        }
    }

    /// <summary>
    /// 龙虾账户与支付客户端：支持内存态登录（含两步验证）、一键拉取用户名下 API Key、创建支付宝/微信 1:1 充值订单、实时查单核实与全类型卡密核销。
    /// </summary>
    internal static class LongxiaPortalClient
    {
        public static ApiResult<object> UnwrapEnvelope(ApiResult<object> rawRes, string label)
        {
            if (!rawRes.Ok) return rawRes;
            IDictionary<string, object> env = rawRes.Data as IDictionary<string, object>;
            if (env == null)
            {
                return ApiResult<object>.Fail(label + "响应结构异常。");
            }
            long code = JsonHelper.GetLong(env, "code", -1);
            if (code != 0)
            {
                string msg = JsonHelper.GetString(env, "message");
                string reason = JsonHelper.GetString(env, "reason");
                return ApiResult<object>.Fail(string.IsNullOrWhiteSpace(msg) ? (label + "操作失败") : msg, reason);
            }
            object data = env.ContainsKey("data") ? env["data"] : null;
            return ApiResult<object>.Success(data);
        }

        public static ApiResult<PortalSession> Login(string email, string password)
        {
            Dictionary<string, object> body = new Dictionary<string, object>();
            body["email"] = (email ?? string.Empty).Trim();
            body["password"] = password ?? string.Empty;

            ApiResult<object> raw = HttpJsonClient.SendJson("POST", Constants.PortalApiBase + "/auth/login", null, body, "账号登录");
            ApiResult<object> unwrapped = UnwrapEnvelope(raw, "账号登录");
            if (!unwrapped.Ok) return ApiResult<PortalSession>.Fail(unwrapped.ErrorMessage, unwrapped.ErrorCode);

            return ParseAuthSessionData(unwrapped.Data as IDictionary<string, object>);
        }

        public static ApiResult<PortalSession> Login2FA(string tempToken, string totpCode)
        {
            Dictionary<string, object> body = new Dictionary<string, object>();
            body["temp_token"] = (tempToken ?? string.Empty).Trim();
            body["totp_code"] = (totpCode ?? string.Empty).Trim();

            ApiResult<object> raw = HttpJsonClient.SendJson("POST", Constants.PortalApiBase + "/auth/login/2fa", null, body, "两步验证");
            ApiResult<object> unwrapped = UnwrapEnvelope(raw, "两步验证");
            if (!unwrapped.Ok) return ApiResult<PortalSession>.Fail(unwrapped.ErrorMessage, unwrapped.ErrorCode);

            return ParseAuthSessionData(unwrapped.Data as IDictionary<string, object>);
        }

        public static ApiResult<PortalSession> ParseAuthSessionData(IDictionary<string, object> data)
        {
            if (data == null) return ApiResult<PortalSession>.Fail("登录返回数据为空。");

            if (JsonHelper.GetBool(data, "requires_2fa", false) || !string.IsNullOrEmpty(JsonHelper.GetString(data, "temp_token")))
            {
                PortalSession twoFa = new PortalSession();
                twoFa.Requires2FA = true;
                twoFa.TempToken = JsonHelper.GetString(data, "temp_token");
                return ApiResult<PortalSession>.Success(twoFa);
            }

            string token = JsonHelper.GetString(data, "access_token");
            if (string.IsNullOrWhiteSpace(token))
            {
                return ApiResult<PortalSession>.Fail("登录响应缺少 access_token。");
            }

            IDictionary<string, object> user = JsonHelper.GetDict(data, "user");
            PortalSession session = new PortalSession();
            session.AccessToken = token;
            if (user != null)
            {
                session.UserId = JsonHelper.GetLong(user, "id", 0);
                session.Email = JsonHelper.GetString(user, "email") ?? string.Empty;
                session.Username = JsonHelper.GetString(user, "username") ?? string.Empty;
                double? bal = JsonHelper.GetDouble(user, "balance");
                session.Balance = bal.HasValue ? bal.Value : 0.0;
            }
            return ApiResult<PortalSession>.Success(session);
        }

        public static ApiResult<PortalSession> FetchProfile(string accessToken)
        {
            ApiResult<object> raw = HttpJsonClient.SendJson("GET", Constants.PortalApiBase + "/user/profile", accessToken, null, "账户信息");
            ApiResult<object> unwrapped = UnwrapEnvelope(raw, "账户信息");
            if (!unwrapped.Ok) return ApiResult<PortalSession>.Fail(unwrapped.ErrorMessage, unwrapped.ErrorCode);

            IDictionary<string, object> user = unwrapped.Data as IDictionary<string, object>;
            if (user == null) return ApiResult<PortalSession>.Fail("账户资料为空。");

            PortalSession s = new PortalSession();
            s.AccessToken = accessToken;
            s.UserId = JsonHelper.GetLong(user, "id", 0);
            s.Email = JsonHelper.GetString(user, "email") ?? string.Empty;
            s.Username = JsonHelper.GetString(user, "username") ?? string.Empty;
            double? bal = JsonHelper.GetDouble(user, "balance");
            s.Balance = bal.HasValue ? bal.Value : 0.0;
            return ApiResult<PortalSession>.Success(s);
        }

        public static ApiResult<List<AccountApiKeyItem>> FetchUserKeys(string accessToken)
        {
            ApiResult<object> raw = HttpJsonClient.SendJson("GET", Constants.PortalApiBase + "/keys?page=1&page_size=50", accessToken, null, "API Key 列表");
            ApiResult<object> unwrapped = UnwrapEnvelope(raw, "API Key 列表");
            if (!unwrapped.Ok) return ApiResult<List<AccountApiKeyItem>>.Fail(unwrapped.ErrorMessage, unwrapped.ErrorCode);

            IDictionary<string, object> pageObj = unwrapped.Data as IDictionary<string, object>;
            IEnumerable items = pageObj != null ? JsonHelper.GetEnumerable(pageObj, "items") : unwrapped.Data as IEnumerable;
            List<AccountApiKeyItem> list = new List<AccountApiKeyItem>();
            if (items != null)
            {
                foreach (object row in items)
                {
                    IDictionary<string, object> d = row as IDictionary<string, object>;
                    if (d == null) continue;
                    string keyVal = JsonHelper.GetString(d, "key");
                    if (string.IsNullOrWhiteSpace(keyVal)) continue;

                    AccountApiKeyItem item = new AccountApiKeyItem();
                    item.Id = JsonHelper.GetLong(d, "id", 0);
                    item.Name = JsonHelper.GetString(d, "name") ?? string.Empty;
                    item.Key = keyVal.Trim();
                    item.Status = JsonHelper.GetString(d, "status") ?? "active";
                    double? q = JsonHelper.GetDouble(d, "quota");
                    double? qu = JsonHelper.GetDouble(d, "quota_used");
                    item.Quota = q.HasValue ? q.Value : 0;
                    item.QuotaUsed = qu.HasValue ? qu.Value : 0;
                    list.Add(item);
                }
            }
            list.Sort(delegate(AccountApiKeyItem a, AccountApiKeyItem b)
            {
                bool aActive = string.Equals(a.Status, "active", StringComparison.OrdinalIgnoreCase);
                bool bActive = string.Equals(b.Status, "active", StringComparison.OrdinalIgnoreCase);
                if (aActive != bActive) return aActive ? -1 : 1;
                return b.Id.CompareTo(a.Id);
            });
            return ApiResult<List<AccountApiKeyItem>>.Success(list);
        }

        public static ApiResult<PortalCheckoutInfo> FetchCheckoutInfo(string accessToken)
        {
            ApiResult<object> raw = HttpJsonClient.SendJson("GET", Constants.PortalApiBase + "/payment/checkout-info", accessToken, null, "充值配置");
            ApiResult<object> unwrapped = UnwrapEnvelope(raw, "充值配置");
            if (!unwrapped.Ok) return ApiResult<PortalCheckoutInfo>.Fail(unwrapped.ErrorMessage, unwrapped.ErrorCode);

            IDictionary<string, object> d = unwrapped.Data as IDictionary<string, object>;
            if (d == null) return ApiResult<PortalCheckoutInfo>.Fail("充值配置返回为空。");

            PortalCheckoutInfo info = new PortalCheckoutInfo();
            info.BalanceDisabled = JsonHelper.GetBool(d, "balance_disabled", false);
            info.HelpText = JsonHelper.GetString(d, "help_text") ?? string.Empty;
            info.BonusNotice = JsonHelper.GetString(d, "recharge_bonus_notice") ?? string.Empty;

            IDictionary<string, object> methods = JsonHelper.GetDict(d, "methods");
            if (methods != null)
            {
                foreach (KeyValuePair<string, object> kv in methods)
                {
                    string k = (kv.Key ?? string.Empty).ToLowerInvariant();
                    IDictionary<string, object> mDict = kv.Value as IDictionary<string, object>;
                    bool avail = mDict == null || JsonHelper.GetBool(mDict, "available", true);
                    if (!avail) continue;
                    if (k == "alipay" || k == "alipay_direct") info.AlipayAvailable = true;
                    if (k == "wxpay" || k == "wxpay_direct" || k == "wechat") info.WxpayAvailable = true;
                }
            }
            else
            {
                info.AlipayAvailable = true;
                info.WxpayAvailable = true;
            }
            return ApiResult<PortalCheckoutInfo>.Success(info);
        }

        public static ApiResult<CreatedOrderInfo> CreateBalanceOrder(string accessToken, int amountYuan, string paymentType)
        {
            Dictionary<string, object> body = new Dictionary<string, object>();
            body["amount"] = amountYuan;
            body["payment_type"] = paymentType;
            body["order_type"] = "balance";
            body["is_mobile"] = false;
            body["payment_source"] = "hosted_redirect";
            body["return_url"] = Constants.SiteOrigin + "/payment/result";

            ApiResult<object> raw = HttpJsonClient.SendJson("POST", Constants.PortalApiBase + "/payment/orders", accessToken, body, "创建充值订单");
            ApiResult<object> unwrapped = UnwrapEnvelope(raw, "创建充值订单");
            if (!unwrapped.Ok) return ApiResult<CreatedOrderInfo>.Fail(unwrapped.ErrorMessage, unwrapped.ErrorCode);

            return ParseCreatedOrder(unwrapped.Data as IDictionary<string, object>);
        }

        public static ApiResult<CreatedOrderInfo> ParseCreatedOrder(IDictionary<string, object> d)
        {
            if (d == null) return ApiResult<CreatedOrderInfo>.Fail("订单返回为空。");
            CreatedOrderInfo order = new CreatedOrderInfo();
            order.OrderId = JsonHelper.GetLong(d, "order_id", JsonHelper.GetLong(d, "id", 0));
            order.OutTradeNo = JsonHelper.GetString(d, "out_trade_no") ?? string.Empty;
            double? amt = JsonHelper.GetDouble(d, "amount");
            double? payAmt = JsonHelper.GetDouble(d, "pay_amount");
            order.Amount = amt.HasValue ? amt.Value : 0;
            order.PayAmount = payAmt.HasValue ? payAmt.Value : order.Amount;
            order.PaymentType = JsonHelper.GetString(d, "payment_type") ?? string.Empty;
            order.PayUrl = JsonHelper.GetString(d, "pay_url") ?? string.Empty;
            order.QrCode = JsonHelper.GetString(d, "qr_code") ?? string.Empty;
            order.Status = JsonHelper.GetString(d, "status") ?? "PENDING";
            order.ExpiresAt = JsonHelper.GetString(d, "expires_at") ?? string.Empty;
            return ApiResult<CreatedOrderInfo>.Success(order);
        }

        public static ApiResult<CreatedOrderInfo> QueryOrderStatus(string accessToken, long orderId)
        {
            ApiResult<object> raw = HttpJsonClient.SendJson(
                "GET",
                Constants.PortalApiBase + "/payment/orders/" + orderId.ToString(CultureInfo.InvariantCulture),
                accessToken,
                null,
                "查询订单状态");
            ApiResult<object> unwrapped = UnwrapEnvelope(raw, "查询订单状态");
            if (!unwrapped.Ok) return ApiResult<CreatedOrderInfo>.Fail(unwrapped.ErrorMessage, unwrapped.ErrorCode);

            return ParseCreatedOrder(unwrapped.Data as IDictionary<string, object>);
        }

        public static ApiResult<CreatedOrderInfo> VerifyOrderNow(string accessToken, string outTradeNo)
        {
            Dictionary<string, object> body = new Dictionary<string, object>();
            body["out_trade_no"] = (outTradeNo ?? string.Empty).Trim();

            ApiResult<object> raw = HttpJsonClient.SendJson(
                "POST",
                Constants.PortalApiBase + "/payment/orders/verify",
                accessToken,
                body,
                "核实支付结果");
            ApiResult<object> unwrapped = UnwrapEnvelope(raw, "核实支付结果");
            if (!unwrapped.Ok) return ApiResult<CreatedOrderInfo>.Fail(unwrapped.ErrorMessage, unwrapped.ErrorCode);

            IDictionary<string, object> d = unwrapped.Data as IDictionary<string, object>;
            IDictionary<string, object> innerOrder = d != null && JsonHelper.GetDict(d, "order") != null
                ? JsonHelper.GetDict(d, "order")
                : d;
            return ParseCreatedOrder(innerOrder);
        }

        public static ApiResult<string> CancelOrder(string accessToken, long orderId)
        {
            ApiResult<object> raw = HttpJsonClient.SendJson(
                "POST",
                Constants.PortalApiBase + "/payment/orders/" + orderId.ToString(CultureInfo.InvariantCulture) + "/cancel",
                accessToken,
                new Dictionary<string, object>(),
                "取消订单");
            ApiResult<object> unwrapped = UnwrapEnvelope(raw, "取消订单");
            if (!unwrapped.Ok) return ApiResult<string>.Fail(unwrapped.ErrorMessage, unwrapped.ErrorCode);
            return ApiResult<string>.Success("订单已取消");
        }

        public static ApiResult<RedeemResultInfo> RedeemCode(string accessToken, string code)
        {
            Dictionary<string, object> body = new Dictionary<string, object>();
            body["code"] = (code ?? string.Empty).Trim();

            ApiResult<object> raw = HttpJsonClient.SendJson(
                "POST",
                Constants.PortalApiBase + "/redeem",
                accessToken,
                body,
                "兑换码核销");
            ApiResult<object> unwrapped = UnwrapEnvelope(raw, "兑换码核销");
            if (!unwrapped.Ok) return ApiResult<RedeemResultInfo>.Fail(unwrapped.ErrorMessage, unwrapped.ErrorCode);

            IDictionary<string, object> d = unwrapped.Data as IDictionary<string, object>;
            RedeemResultInfo info = new RedeemResultInfo();
            if (d != null)
            {
                info.Type = JsonHelper.GetString(d, "type") ?? "balance";
                double? val = JsonHelper.GetDouble(d, "value");
                info.Value = val.HasValue ? val.Value : 0;
                info.ValidityDays = (int)JsonHelper.GetLong(d, "validity_days", 0);
                IDictionary<string, object> grp = JsonHelper.GetDict(d, "group");
                info.GroupName = grp != null ? (JsonHelper.GetString(grp, "name") ?? string.Empty) : string.Empty;
                info.Notes = JsonHelper.GetString(d, "notes") ?? string.Empty;
            }
            return ApiResult<RedeemResultInfo>.Success(info);
        }
    }
}
