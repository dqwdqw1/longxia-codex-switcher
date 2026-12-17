using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace CodexLongxiaSwitcher
{
    /// <summary>
    /// 底层 HTTP JSON 客户端：自动区分防火墙 HTML 拦截与真实的 401/403 业务鉴权错误。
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
                if (url == Constants.PortalApiBase + "/auth/login") req.AllowAutoRedirect = false;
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

        /// <summary>
        /// 执行双层真实连通性测试：1) 测量 /v1/models 网关鉴权延迟；2) 测量真实模型流式 /v1/responses 首字响应延迟 (TTFT)。
        /// </summary>
        public static ConnectivityTestResult RunConnectivityTest(string apiKey, string preferredModel)
        {
            ConnectivityTestResult result = new ConnectivityTestResult();
            Stopwatch gwSw = Stopwatch.StartNew();
            ApiResult<List<string>> modelsRes = FetchModels(apiKey);
            gwSw.Stop();
            result.GatewayMs = gwSw.ElapsedMilliseconds;

            if (!modelsRes.Ok)
            {
                result.GatewayOk = false;
                result.ErrorDetail = modelsRes.ErrorMessage;
                return result;
            }

            result.GatewayOk = true;
            result.ModelCount = modelsRes.Data.Count;

            string targetModel = (preferredModel ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(targetModel) || !modelsRes.Data.Contains(targetModel))
            {
                targetModel = modelsRes.Data.FirstOrDefault(m => !IsNonChatOrAuxModel(m)) ?? modelsRes.Data[0];
            }
            result.TestedModel = targetModel;

            // 优先使用与 Codex CLI 完全一致的 POST /v1/responses 流式探针测量首字延迟
            long ttftMs;
            long totalMs;
            string replyText;
            string probeErr;
            int statusCode;
            bool okResp = ProbeResponsesStream(apiKey, targetModel, out ttftMs, out totalMs, out replyText, out probeErr, out statusCode);
            if (!okResp && (statusCode == 404 || statusCode == 400 || statusCode == 405))
            {
                // 若当前分组仅支持 Chat Completions（例如非 Responses 渠道），自动回退测 /v1/chat/completions
                okResp = ProbeChatCompletions(apiKey, targetModel, out ttftMs, out totalMs, out replyText, out probeErr);
            }

            result.ModelOk = okResp;
            result.FirstByteMs = ttftMs;
            result.TotalMs = totalMs;
            result.ReplyPreview = replyText;
            result.ErrorDetail = probeErr;
            return result;
        }

        private static bool ProbeResponsesStream(
            string apiKey,
            string model,
            out long firstByteMs,
            out long totalMs,
            out string replyPreview,
            out string errorMsg,
            out int httpStatus)
        {
            firstByteMs = 0;
            totalMs = 0;
            replyPreview = string.Empty;
            errorMsg = null;
            httpStatus = 0;

            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(Constants.ResponsesUrl);
                req.Method = "POST";
                req.Accept = "text/event-stream";
                req.ContentType = "application/json; charset=utf-8";
                req.UserAgent = Constants.UserAgent;
                req.Headers["Authorization"] = "Bearer " + apiKey.Trim();
                req.Timeout = 25000;
                req.ReadWriteTimeout = 25000;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;

                Dictionary<string, object> textPart = new Dictionary<string, object>();
                textPart["type"] = "input_text";
                textPart["text"] = "Reply OK";

                Dictionary<string, object> userMsg = new Dictionary<string, object>();
                userMsg["role"] = "user";
                userMsg["content"] = new object[] { textPart };

                Dictionary<string, object> payload = new Dictionary<string, object>();
                payload["model"] = model;
                payload["instructions"] = "Reply with OK only.";
                payload["input"] = new object[] { userMsg };
                payload["store"] = false;
                payload["stream"] = true;

                byte[] bodyBytes = new UTF8Encoding(false).GetBytes(JsonHelper.StringifyCompact(payload));
                req.ContentLength = bodyBytes.Length;
                using (Stream rs = req.GetRequestStream())
                {
                    rs.Write(bodyBytes, 0, bodyBytes.Length);
                }

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream stream = resp.GetResponseStream())
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                {
                    httpStatus = (int)resp.StatusCode;
                    bool gotFirstData = false;
                    StringBuilder textAcc = new StringBuilder();
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (!gotFirstData && line.Length > 0)
                        {
                            gotFirstData = true;
                            firstByteMs = sw.ElapsedMilliseconds;
                        }
                        if (line.StartsWith("data:", StringComparison.Ordinal))
                        {
                            string dataPart = line.Substring(5).Trim();
                            if (dataPart == "[DONE]") break;
                            if (dataPart.StartsWith("{"))
                            {
                                try
                                {
                                    IDictionary<string, object> evt = JsonHelper.Parse(dataPart) as IDictionary<string, object>;
                                    string evtType = JsonHelper.GetString(evt, "type") ?? string.Empty;
                                    if (evtType == "response.output_text.delta")
                                    {
                                        string delta = JsonHelper.GetString(evt, "delta");
                                        if (!string.IsNullOrEmpty(delta) && textAcc.Length < 40)
                                            textAcc.Append(delta);
                                    }
                                    else if (evtType == "error" || evtType == "response.failed")
                                    {
                                        IDictionary<string, object> errObj = JsonHelper.GetDict(evt, "error");
                                        errorMsg = (errObj != null ? JsonHelper.GetString(errObj, "message") : null)
                                            ?? JsonHelper.GetString(evt, "message")
                                            ?? "模型返回流内错误";
                                        sw.Stop();
                                        totalMs = sw.ElapsedMilliseconds;
                                        return false;
                                    }
                                }
                                catch { }
                            }
                        }
                    }
                    sw.Stop();
                    totalMs = sw.ElapsedMilliseconds;
                    if (firstByteMs <= 0) firstByteMs = totalMs;
                    replyPreview = textAcc.ToString().Trim();
                    if (string.IsNullOrEmpty(replyPreview)) replyPreview = "OK";
                    return true;
                }
            }
            catch (WebException wex)
            {
                sw.Stop();
                totalMs = sw.ElapsedMilliseconds;
                HttpWebResponse hr = wex.Response as HttpWebResponse;
                if (hr != null)
                {
                    httpStatus = (int)hr.StatusCode;
                    string errBody = string.Empty;
                    try
                    {
                        using (Stream s = hr.GetResponseStream())
                        using (StreamReader r = new StreamReader(s, Encoding.UTF8))
                        {
                            errBody = r.ReadToEnd();
                        }
                    }
                    catch { }
                    string reason;
                    string extracted = HttpJsonClient.TryExtractApiErrorMessage(errBody, out reason);
                    errorMsg = string.IsNullOrWhiteSpace(extracted)
                        ? ("HTTP " + httpStatus)
                        : extracted;
                }
                else
                {
                    errorMsg = wex.Status == WebExceptionStatus.Timeout ? "模型响应超时 (25s)" : wex.Message;
                }
                return false;
            }
            catch (Exception ex)
            {
                sw.Stop();
                totalMs = sw.ElapsedMilliseconds;
                errorMsg = ex.Message;
                return false;
            }
        }

        private static bool ProbeChatCompletions(
            string apiKey,
            string model,
            out long firstByteMs,
            out long totalMs,
            out string replyPreview,
            out string errorMsg)
        {
            firstByteMs = 0;
            totalMs = 0;
            replyPreview = string.Empty;
            errorMsg = null;

            Dictionary<string, object> msg = new Dictionary<string, object>();
            msg["role"] = "user";
            msg["content"] = "Reply OK";

            Dictionary<string, object> body = new Dictionary<string, object>();
            body["model"] = model;
            body["messages"] = new object[] { msg };
            body["max_tokens"] = 8;

            Stopwatch sw = Stopwatch.StartNew();
            ApiResult<object> res = HttpJsonClient.SendJson("POST", Constants.ChatCompletionsUrl, apiKey, body, "对话连通测试");
            sw.Stop();
            firstByteMs = sw.ElapsedMilliseconds;
            totalMs = sw.ElapsedMilliseconds;
            if (!res.Ok)
            {
                errorMsg = res.ErrorMessage;
                return false;
            }
            replyPreview = "OK";
            return true;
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

        public static ApiResult<string> VerificationKey()
        {
            var raw = HttpJsonClient.SendJson("GET", Constants.PortalApiBase + "/settings/public", null, null, "登录设置");
            var settings = UnwrapEnvelope(raw, "登录设置");
            if (!settings.Ok) return ApiResult<string>.Fail(settings.ErrorMessage);
            return ParseVerification(settings.Data as IDictionary<string, object>);
        }

        internal static ApiResult<string> ParseVerification(IDictionary<string, object> settings)
        {
            if (settings == null || !settings.ContainsKey("turnstile_enabled"))
                return ApiResult<string>.Fail("无法读取登录验证设置，请稍后重试。");
            if (!JsonHelper.GetBool(settings, "turnstile_enabled", true)) return ApiResult<string>.Success("");
            string key = JsonHelper.GetString(settings, "turnstile_site_key");
            if (string.IsNullOrWhiteSpace(key)) return ApiResult<string>.Fail("网站未提供验证组件配置。");
            return ApiResult<string>.Success(key.Trim());
        }

        internal static Dictionary<string, object> LoginBody(string email, string password, string proof)
        {
            var body = new Dictionary<string, object>();
            body["email"] = (email ?? string.Empty).Trim();
            body["password"] = password ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(proof)) body["turnstile_token"] = proof;
            return body;
        }

        public static ApiResult<PortalSession> Login(string email, string password, string proof)
        {
            var body = LoginBody(email, password, proof);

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
            session.RefreshToken = JsonHelper.GetString(data, "refresh_token") ?? string.Empty;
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

        public static ApiResult<PortalSession> RefreshSession(string refreshToken)
        {
            if (string.IsNullOrWhiteSpace(refreshToken))
            {
                return ApiResult<PortalSession>.Fail("缺少 refresh_token。", "HTTP_401");
            }
            Dictionary<string, object> body = new Dictionary<string, object>();
            body["refresh_token"] = refreshToken.Trim();

            ApiResult<object> raw = HttpJsonClient.SendJson("POST", Constants.PortalApiBase + "/auth/refresh", null, body, "会话续期");
            ApiResult<object> unwrapped = UnwrapEnvelope(raw, "会话续期");
            if (!unwrapped.Ok) return ApiResult<PortalSession>.Fail(unwrapped.ErrorMessage, unwrapped.ErrorCode);

            IDictionary<string, object> d = unwrapped.Data as IDictionary<string, object>;
            string newAccess = JsonHelper.GetString(d, "access_token");
            if (string.IsNullOrWhiteSpace(newAccess))
            {
                return ApiResult<PortalSession>.Fail("续期响应缺少 access_token。", "HTTP_401");
            }
            PortalSession s = new PortalSession();
            s.AccessToken = newAccess;
            s.RefreshToken = JsonHelper.GetString(d, "refresh_token") ?? refreshToken.Trim();
            return ApiResult<PortalSession>.Success(s);
        }

        public static void LogoutBestEffort(string refreshToken)
        {
            if (string.IsNullOrWhiteSpace(refreshToken)) return;
            try
            {
                Dictionary<string, object> body = new Dictionary<string, object>();
                body["refresh_token"] = refreshToken.Trim();
                HttpJsonClient.SendJson("POST", Constants.PortalApiBase + "/auth/logout", null, body, "退出登录");
            }
            catch { }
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

                    AccountApiKeyItem item = ParseAccountKeyItem(d);
                    if (item != null) list.Add(item);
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

        public static AccountApiKeyItem ParseAccountKeyItem(IDictionary<string, object> d)
        {
            if (d == null) return null;
            string keyVal = JsonHelper.GetString(d, "key");
            if (string.IsNullOrWhiteSpace(keyVal)) return null;

            AccountApiKeyItem item = new AccountApiKeyItem();
            item.Id = JsonHelper.GetLong(d, "id", 0);
            item.Name = JsonHelper.GetString(d, "name") ?? string.Empty;
            item.Key = keyVal.Trim();
            item.Status = JsonHelper.GetString(d, "status") ?? "active";
            if (d.ContainsKey("group_id") && d["group_id"] != null)
            {
                item.GroupId = JsonHelper.GetLong(d, "group_id", 0);
            }
            IDictionary<string, object> grp = JsonHelper.GetDict(d, "group");
            if (grp != null)
            {
                if (!item.GroupId.HasValue) item.GroupId = JsonHelper.GetLong(grp, "id", 0);
                item.GroupName = JsonHelper.GetString(grp, "name") ?? string.Empty;
                item.GroupPlatform = JsonHelper.GetString(grp, "platform") ?? string.Empty;
            }
            double? q = JsonHelper.GetDouble(d, "quota");
            double? qu = JsonHelper.GetDouble(d, "quota_used");
            item.Quota = q.HasValue ? q.Value : 0;
            item.QuotaUsed = qu.HasValue ? qu.Value : 0;
            return item;
        }

        /// <summary>
        /// 获取当前登录用户可绑定的全部可用分组（自动合并 /groups/rates 用户专属折扣倍率）。
        /// </summary>
        public static ApiResult<List<UserGroupItem>> FetchAvailableGroups(string accessToken)
        {
            ApiResult<object> raw = HttpJsonClient.SendJson("GET", Constants.PortalApiBase + "/groups/available", accessToken, null, "可用分组列表");
            ApiResult<object> unwrapped = UnwrapEnvelope(raw, "可用分组列表");
            if (!unwrapped.Ok) return ApiResult<List<UserGroupItem>>.Fail(unwrapped.ErrorMessage, unwrapped.ErrorCode);

            Dictionary<long, double> customRates = new Dictionary<long, double>();
            try
            {
                ApiResult<object> rateRaw = HttpJsonClient.SendJson("GET", Constants.PortalApiBase + "/groups/rates", accessToken, null, "分组倍率");
                ApiResult<object> rateUnw = UnwrapEnvelope(rateRaw, "分组倍率");
                IDictionary<string, object> rateDict = rateUnw.Ok ? rateUnw.Data as IDictionary<string, object> : null;
                if (rateDict != null)
                {
                    foreach (KeyValuePair<string, object> kv in rateDict)
                    {
                        long gid;
                        double rVal;
                        if (long.TryParse(kv.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out gid) &&
                            kv.Value != null &&
                            double.TryParse(kv.Value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out rVal))
                        {
                            customRates[gid] = rVal;
                        }
                    }
                }
            }
            catch { }

            IEnumerable arr = unwrapped.Data as IEnumerable;
            List<UserGroupItem> groups = new List<UserGroupItem>();
            if (arr != null && !(arr is string))
            {
                foreach (object row in arr)
                {
                    IDictionary<string, object> d = row as IDictionary<string, object>;
                    if (d == null) continue;
                    UserGroupItem g = new UserGroupItem();
                    g.Id = JsonHelper.GetLong(d, "id", 0);
                    g.Name = JsonHelper.GetString(d, "name") ?? string.Empty;
                    g.Platform = JsonHelper.GetString(d, "platform") ?? string.Empty;
                    double? rm = JsonHelper.GetDouble(d, "rate_multiplier");
                    g.RateMultiplier = rm.HasValue ? rm.Value : 1.0;
                    double uRate;
                    if (customRates.TryGetValue(g.Id, out uRate))
                    {
                        g.UserRateMultiplier = uRate;
                    }
                    g.SubscriptionType = JsonHelper.GetString(d, "subscription_type") ?? string.Empty;
                    g.Description = JsonHelper.GetString(d, "description") ?? string.Empty;
                    groups.Add(g);
                }
            }
            return ApiResult<List<UserGroupItem>>.Success(groups);
        }

        /// <summary>
        /// 切换指定 API Key 绑定的分组（PUT /api/v1/keys/:id）。
        /// </summary>
        public static ApiResult<AccountApiKeyItem> UpdateKeyGroup(string accessToken, long keyId, long groupId)
        {
            Dictionary<string, object> body = new Dictionary<string, object>();
            body["group_id"] = groupId;

            ApiResult<object> raw = HttpJsonClient.SendJson(
                "PUT",
                Constants.PortalApiBase + "/keys/" + keyId.ToString(CultureInfo.InvariantCulture),
                accessToken,
                body,
                "切换密钥分组");
            ApiResult<object> unwrapped = UnwrapEnvelope(raw, "切换密钥分组");
            if (!unwrapped.Ok) return ApiResult<AccountApiKeyItem>.Fail(unwrapped.ErrorMessage, unwrapped.ErrorCode);

            AccountApiKeyItem updated = ParseAccountKeyItem(unwrapped.Data as IDictionary<string, object>);
            return ApiResult<AccountApiKeyItem>.Success(updated);
        }

        /// <summary>
        /// 在客户端内直接新建 API Key（POST /api/v1/keys）。
        /// </summary>
        public static ApiResult<AccountApiKeyItem> CreateUserApiKey(string accessToken, string name, long groupId)
        {
            Dictionary<string, object> body = new Dictionary<string, object>();
            body["name"] = string.IsNullOrWhiteSpace(name) ? "Codex 客户端密钥" : name.Trim();
            body["group_id"] = groupId;

            ApiResult<object> raw = HttpJsonClient.SendJson(
                "POST",
                Constants.PortalApiBase + "/keys",
                accessToken,
                body,
                "新建密钥");
            ApiResult<object> unwrapped = UnwrapEnvelope(raw, "新建密钥");
            if (!unwrapped.Ok) return ApiResult<AccountApiKeyItem>.Fail(unwrapped.ErrorMessage, unwrapped.ErrorCode);

            AccountApiKeyItem created = ParseAccountKeyItem(unwrapped.Data as IDictionary<string, object>);
            if (created == null) return ApiResult<AccountApiKeyItem>.Fail("新建密钥返回为空。");
            return ApiResult<AccountApiKeyItem>.Success(created);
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

    /// <summary>
    /// 客户端内置热更新器：优先从本站高速静态源检测版本清单（自动回退 GitHub Release），校验 PE 头与 SHA-256 后无感替换重启。
    /// </summary>
    internal static class AppAutoUpdater
    {
        public static ApiResult<UpdateManifestInfo> CheckForUpdate()
        {
            // 1. 优先请求本站免翻墙高速版本清单 /docs/codex-version.json
            string cacheBustUrl = Constants.VersionManifestUrl + "?t=" + DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture);
            ApiResult<object> primary = HttpJsonClient.SendJson("GET", cacheBustUrl, null, null, "版本检测");
            if (primary.Ok)
            {
                IDictionary<string, object> d = primary.Data as IDictionary<string, object>;
                string ver = JsonHelper.GetString(d, "version");
                if (!string.IsNullOrWhiteSpace(ver))
                {
                    UpdateManifestInfo info = new UpdateManifestInfo();
                    info.Version = ver.Trim().TrimStart('v', 'V');
                    info.DisplayVersion = JsonHelper.GetString(d, "display_version") ?? ("v" + info.Version);
                    info.DownloadUrl = JsonHelper.GetString(d, "download_url") ?? Constants.DirectExeDownloadUrl;
                    info.BackupDownloadUrl = JsonHelper.GetString(d, "backup_download_url") ?? Constants.GithubLatestExeUrl;
                    info.Sha256 = (JsonHelper.GetString(d, "sha256") ?? string.Empty).Trim().ToLowerInvariant();
                    info.Changelog = JsonHelper.GetString(d, "changelog") ?? string.Empty;
                    info.HasNewerVersion = IsRemoteVersionNewer(Constants.AppSemVer, info.Version);
                    return ApiResult<UpdateManifestInfo>.Success(info);
                }
            }

            // 2. 备用：回退查询 GitHub Latest Release API
            ApiResult<object> gh = HttpJsonClient.SendJson("GET", Constants.GithubLatestApiUrl, null, null, "GitHub 版本检测");
            if (gh.Ok)
            {
                IDictionary<string, object> gd = gh.Data as IDictionary<string, object>;
                string tag = JsonHelper.GetString(gd, "tag_name");
                if (!string.IsNullOrWhiteSpace(tag))
                {
                    UpdateManifestInfo info = new UpdateManifestInfo();
                    info.Version = tag.Trim().TrimStart('v', 'V');
                    info.DisplayVersion = tag.Trim();
                    info.DownloadUrl = Constants.DirectExeDownloadUrl;
                    info.BackupDownloadUrl = Constants.GithubLatestExeUrl;
                    info.Sha256 = string.Empty;
                    info.Changelog = JsonHelper.GetString(gd, "body") ?? string.Empty;
                    info.HasNewerVersion = IsRemoteVersionNewer(Constants.AppSemVer, info.Version);
                    return ApiResult<UpdateManifestInfo>.Success(info);
                }
            }

            return ApiResult<UpdateManifestInfo>.Fail(primary.ErrorMessage ?? "无法连接更新服务器，请稍后重试。");
        }

        public static bool IsRemoteVersionNewer(string localSemVer, string remoteSemVer)
        {
            int[] local = ParseVersionParts(localSemVer);
            int[] remote = ParseVersionParts(remoteSemVer);
            int max = Math.Max(local.Length, remote.Length);
            for (int i = 0; i < max; i++)
            {
                int lv = i < local.Length ? local[i] : 0;
                int rv = i < remote.Length ? remote[i] : 0;
                if (rv > lv) return true;
                if (rv < lv) return false;
            }
            return false;
        }

        private static int[] ParseVersionParts(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return new int[] { 0, 0, 0 };
            string clean = raw.Trim().TrimStart('v', 'V');
            int dash = clean.IndexOf('-');
            if (dash >= 0) clean = clean.Substring(0, dash);
            string[] segs = clean.Split('.');
            int[] nums = new int[segs.Length];
            for (int i = 0; i < segs.Length; i++)
            {
                int v;
                nums[i] = int.TryParse(segs[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : 0;
            }
            return nums;
        }

        public static string ComputeFileSha256(string filePath)
        {
            using (FileStream fs = File.OpenRead(filePath))
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder(64);
                for (int i = 0; i < hash.Length; i++)
                {
                    sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                }
                return sb.ToString();
            }
        }

        public static ApiResult<string> DownloadVerifyAndStageUpdate(UpdateManifestInfo manifest, out string stagedExePath)
        {
            stagedExePath = null;
            if (manifest == null) return ApiResult<string>.Fail("缺少更新清单信息。");

            string tempExe = Path.Combine(Path.GetTempPath(), "CodexSwitcher-update-" + Guid.NewGuid().ToString("N") + ".exe");
            string[] candidateUrls = new string[] { manifest.DownloadUrl, manifest.BackupDownloadUrl };
            string lastErr = null;

            for (int i = 0; i < candidateUrls.Length; i++)
            {
                string url = candidateUrls[i];
                if (string.IsNullOrWhiteSpace(url) || !MainWindow.IsAllowedExternalHttpUrl(url)) continue;

                try
                {
                    string bust = url.Contains("?") ? (url + "&t=" + DateTime.UtcNow.Ticks) : (url + "?t=" + DateTime.UtcNow.Ticks);
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(bust);
                    req.Method = "GET";
                    req.UserAgent = Constants.UserAgent;
                    req.Timeout = 30000;
                    req.ReadWriteTimeout = 30000;

                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    using (Stream rs = resp.GetResponseStream())
                    using (FileStream fs = File.Create(tempExe))
                    {
                        byte[] buf = new byte[32768];
                        int read;
                        while ((read = rs.Read(buf, 0, buf.Length)) > 0)
                        {
                            fs.Write(buf, 0, read);
                        }
                    }

                    FileInfo fi = new FileInfo(tempExe);
                    if (!fi.Exists || fi.Length < 50000)
                    {
                        lastErr = "下载的安装包体积异常。";
                        try { File.Delete(tempExe); } catch { }
                        continue;
                    }

                    byte[] header = new byte[2];
                    using (FileStream hs = File.OpenRead(tempExe))
                    {
                        hs.Read(header, 0, 2);
                    }
                    if (header[0] != 0x4D || header[1] != 0x5A)
                    {
                        lastErr = "下载文件不是有效的 Windows 可执行程序（可能被网络代理拦截）。";
                        try { File.Delete(tempExe); } catch { }
                        continue;
                    }

                    // 仅当使用的是主下载源（与 codex-version.json 同步构建）且提供了 SHA-256 时严格校验哈希
                    if (i == 0 && !string.IsNullOrEmpty(manifest.Sha256))
                    {
                        string actualHash = ComputeFileSha256(tempExe);
                        if (!string.Equals(actualHash, manifest.Sha256, StringComparison.OrdinalIgnoreCase))
                        {
                            lastErr = "安装包 SHA-256 完整性校验未通过，已拒绝替换保护安全。";
                            try { File.Delete(tempExe); } catch { }
                            continue;
                        }
                    }

                    stagedExePath = tempExe;
                    return ApiResult<string>.Success(tempExe);
                }
                catch (Exception ex)
                {
                    lastErr = ex.Message;
                    try { if (File.Exists(tempExe)) File.Delete(tempExe); } catch { }
                }
            }

            return ApiResult<string>.Fail("下载更新包失败：" + (lastErr ?? "未知网络错误"));
        }

        public static bool LaunchSelfSwapAndRestart(string stagedExePath)
        {
            try
            {
                string currentExe = Assembly.GetExecutingAssembly().Location;
                if (string.IsNullOrWhiteSpace(currentExe) || !File.Exists(stagedExePath)) return false;

                int currentPid = Process.GetCurrentProcess().Id;
                string escapedSrc = stagedExePath.Replace("'", "''");
                string escapedDst = currentExe.Replace("'", "''");

                string psScript =
                    "$ErrorActionPreference='SilentlyContinue'; " +
                    "Wait-Process -Id " + currentPid.ToString(CultureInfo.InvariantCulture) + " -Timeout 12; " +
                    "for ($i=0; $i -lt 20; $i++) { " +
                    "  Copy-Item -LiteralPath '" + escapedSrc + "' -Destination '" + escapedDst + "' -Force; " +
                    "  if ($?) { break } " +
                    "  Start-Sleep -Milliseconds 250 " +
                    "}; " +
                    "Remove-Item -LiteralPath '" + escapedSrc + "' -Force; " +
                    "Start-Process -FilePath '" + escapedDst + "'";

                string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(psScript));
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -EncodedCommand " + encoded,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                Process.Start(psi);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
