using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace CodexLongxiaSwitcher
{
    /// <summary>
    /// 本机 Codex 环境探测器：自动扫描官方桌面端、npm 全局包、VS Code / Cursor 插件与微软商店目录，通过真实执行 --version 校验可用性。
    /// </summary>
    internal static class CodexEnvironment
    {
        public static string GetCodexHome()
        {
            string configured = Environment.GetEnvironmentVariable("CODEX_HOME");
            if (!string.IsNullOrWhiteSpace(configured))
            {
                return Path.GetFullPath(Environment.ExpandEnvironmentVariables(configured.Trim()));
            }
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(userProfile, ".codex");
        }

        public static CodexExecutable ResolveCodex()
        {
            List<string> candidates = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            Action<string> addCandidate = delegate(string p)
            {
                if (string.IsNullOrWhiteSpace(p)) return;
                string trimmed = p.Trim().Trim('"');
                if (IsWindowsStoreStub(trimmed)) return;
                if (File.Exists(trimmed) && seen.Add(trimmed))
                {
                    candidates.Add(trimmed);
                }
            };

            string configured = Environment.GetEnvironmentVariable("CODEX_COMMAND");
            if (!string.IsNullOrWhiteSpace(configured))
            {
                addCandidate(configured);
                addCandidate(FindInPath(configured.Trim()));
            }

            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            // 1. Official Codex Windows binaries (%LOCALAPPDATA%\OpenAI\Codex\bin\*\codex.exe)
            string[] codexBinRoots = new string[]
            {
                Path.Combine(localAppData, "OpenAI", "Codex", "bin"),
                Path.Combine(localAppData, "Programs", "OpenAI", "Codex", "bin")
            };
            foreach (string root in codexBinRoots)
            {
                if (Directory.Exists(root))
                {
                    addCandidate(Path.Combine(root, "codex.exe"));
                    try
                    {
                        string[] subFiles = Directory.GetFiles(root, "codex.exe", SearchOption.AllDirectories);
                        Array.Sort(subFiles, delegate(string a, string b)
                        {
                            return File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a));
                        });
                        foreach (string f in subFiles) addCandidate(f);
                    }
                    catch { }
                }
            }

            // 2. npm global @openai/codex native vendor binary
            string npmModules = Path.Combine(appData, "npm", "node_modules", "@openai", "codex");
            if (Directory.Exists(npmModules))
            {
                try
                {
                    string[] vendorExes = Directory.GetFiles(npmModules, "codex.exe", SearchOption.AllDirectories);
                    foreach (string f in vendorExes) addCandidate(f);
                }
                catch { }
            }

            // 3. VS Code / Cursor OpenAI Codex extension native binary
            string[] ideRoots = new string[]
            {
                Path.Combine(userProfile, ".vscode", "extensions"),
                Path.Combine(userProfile, ".cursor", "extensions")
            };
            foreach (string ideRoot in ideRoots)
            {
                if (Directory.Exists(ideRoot))
                {
                    try
                    {
                        string[] extDirs = Directory.GetDirectories(ideRoot, "openai.chatgpt-*");
                        Array.Sort(extDirs, delegate(string a, string b)
                        {
                            return Directory.GetLastWriteTimeUtc(b).CompareTo(Directory.GetLastWriteTimeUtc(a));
                        });
                        foreach (string extDir in extDirs)
                        {
                            string binDir = Path.Combine(extDir, "bin");
                            if (Directory.Exists(binDir))
                            {
                                string[] exes = Directory.GetFiles(binDir, "codex.exe", SearchOption.AllDirectories);
                                foreach (string f in exes) addCandidate(f);
                            }
                        }
                    }
                    catch { }
                }
            }

            // 4. Windows Store Codex Desktop bundled CLI (if referenced in existing config.toml)
            try
            {
                string existingCfg = Path.Combine(GetCodexHome(), "config.toml");
                if (File.Exists(existingCfg))
                {
                    string rawCfg = File.ReadAllText(existingCfg, Encoding.UTF8);
                    Match cliMatch = Regex.Match(rawCfg, @"CODEX_CLI_PATH\s*=\s*['""]([^'""]+codex\.exe)['""]", RegexOptions.IgnoreCase);
                    if (cliMatch.Success)
                    {
                        addCandidate(cliMatch.Groups[1].Value);
                    }
                }
            }
            catch { }

            // 5. Standard PATH lookup
            foreach (string name in new string[] { "codex.exe", "codex.cmd", "codex.ps1" })
            {
                addCandidate(FindInPath(name));
            }
            addCandidate(Path.Combine(appData, "npm", "codex.cmd"));

            foreach (string candidate in candidates)
            {
                int exitCode;
                string stdout;
                string stderr;
                if (RunCodexProcess(candidate, new string[] { "--version" }, null, null, 8000, out exitCode, out stdout, out stderr))
                {
                    if (exitCode == 0)
                    {
                        string combined = (!string.IsNullOrWhiteSpace(stdout) ? stdout : stderr).Trim();
                        string firstLine = combined.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                        if (!string.IsNullOrWhiteSpace(firstLine))
                        {
                            CodexExecutable found = new CodexExecutable();
                            found.Path = candidate;
                            found.Version = firstLine.Trim();
                            return found;
                        }
                    }
                }
            }
            return null;
        }

        private static bool IsWindowsStoreStub(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            try
            {
                if (path.IndexOf("\\Microsoft\\WindowsApps\\", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    FileInfo fi = new FileInfo(path);
                    if (fi.Exists && fi.Length == 0) return true;
                }
            }
            catch { }
            return false;
        }

        private static string FindInPath(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return null;
            if (Path.IsPathRooted(fileName))
            {
                return File.Exists(fileName) ? fileName : null;
            }
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            foreach (string dir in pathEnv.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    string cleanDir = dir.Trim().Trim('"');
                    if (cleanDir.Length == 0) continue;
                    string full = Path.Combine(cleanDir, fileName);
                    if (File.Exists(full) && !IsWindowsStoreStub(full))
                    {
                        return full;
                    }
                }
                catch { }
            }
            return null;
        }

        public static bool RunCodexProcess(
            string codexPath,
            IList<string> args,
            string stdinText,
            string customCodexHome,
            int timeoutMs,
            out int exitCode,
            out string stdout,
            out string stderr)
        {
            exitCode = -1;
            stdout = string.Empty;
            stderr = string.Empty;

            try
            {
                ProcessStartInfo psi = BuildStartInfo(codexPath, args);
                if (!string.IsNullOrWhiteSpace(customCodexHome))
                {
                    psi.EnvironmentVariables["CODEX_HOME"] = customCodexHome;
                }
                psi.EnvironmentVariables.Remove("OPENAI_API_KEY");
                psi.EnvironmentVariables.Remove("OPENAI_BASE_URL");

                using (Process proc = new Process())
                {
                    proc.StartInfo = psi;
                    object outLock = new object();
                    object errLock = new object();
                    StringBuilder outSb = new StringBuilder();
                    StringBuilder errSb = new StringBuilder();
                    using (ManualResetEvent outDone = new ManualResetEvent(false))
                    using (ManualResetEvent errDone = new ManualResetEvent(false))
                    {
                        proc.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                        {
                            if (e.Data == null) outDone.Set();
                            else { lock (outLock) { outSb.AppendLine(e.Data); } }
                        };
                        proc.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                        {
                            if (e.Data == null) errDone.Set();
                            else { lock (errLock) { errSb.AppendLine(e.Data); } }
                        };

                        if (!proc.Start()) return false;
                        proc.BeginOutputReadLine();
                        proc.BeginErrorReadLine();

                        if (stdinText != null)
                        {
                            byte[] utf8 = new UTF8Encoding(false).GetBytes(stdinText);
                            proc.StandardInput.BaseStream.Write(utf8, 0, utf8.Length);
                            proc.StandardInput.Flush();
                        }
                        proc.StandardInput.Close();

                        if (!proc.WaitForExit(timeoutMs))
                        {
                            try { proc.Kill(); } catch { }
                            stderr = "进程执行超时。";
                            return false;
                        }
                        outDone.WaitOne(2000);
                        errDone.WaitOne(2000);

                        exitCode = proc.ExitCode;
                        lock (outLock) { stdout = outSb.ToString(); }
                        lock (errLock) { stderr = errSb.ToString(); }
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                stderr = ex.Message;
                return false;
            }
        }

        private static ProcessStartInfo BuildStartInfo(string command, IList<string> args)
        {
            string ext = Path.GetExtension(command).ToLowerInvariant();
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardInput = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;

            if (ext == ".cmd" || ext == ".bat")
            {
                psi.FileName = Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe";
                StringBuilder cmdLine = new StringBuilder("/d /s /c \"");
                cmdLine.Append(QuoteWindowsArg(command));
                foreach (string a in args)
                {
                    cmdLine.Append(' ').Append(QuoteWindowsArg(a));
                }
                cmdLine.Append('"');
                psi.Arguments = cmdLine.ToString();
            }
            else if (ext == ".ps1")
            {
                psi.FileName = "powershell.exe";
                StringBuilder psArgs = new StringBuilder("-NoProfile -ExecutionPolicy Bypass -File ");
                psArgs.Append(QuoteWindowsArg(command));
                foreach (string a in args)
                {
                    psArgs.Append(' ').Append(QuoteWindowsArg(a));
                }
                psi.Arguments = psArgs.ToString();
            }
            else
            {
                psi.FileName = command;
                StringBuilder exeArgs = new StringBuilder();
                for (int i = 0; i < args.Count; i++)
                {
                    if (i > 0) exeArgs.Append(' ');
                    exeArgs.Append(QuoteWindowsArg(args[i]));
                }
                psi.Arguments = exeArgs.ToString();
            }
            return psi;
        }

        public static string QuoteWindowsArg(string arg)
        {
            if (arg == null) return "\"\"";
            if (arg.Length > 0 && arg.IndexOfAny(new char[] { ' ', '\t', '\n', '\v', '"' }) < 0)
            {
                return arg;
            }
            StringBuilder sb = new StringBuilder();
            sb.Append('"');
            for (int i = 0; i < arg.Length; i++)
            {
                int backslashes = 0;
                while (i < arg.Length && arg[i] == '\\')
                {
                    backslashes++;
                    i++;
                }
                if (i == arg.Length)
                {
                    sb.Append('\\', backslashes * 2);
                    break;
                }
                else if (arg[i] == '"')
                {
                    sb.Append('\\', backslashes * 2 + 1);
                    sb.Append('"');
                }
                else
                {
                    sb.Append('\\', backslashes);
                    sb.Append(arg[i]);
                }
            }
            sb.Append('"');
            return sb.ToString();
        }
    }

    /// <summary>
    /// 模型目录生成器：严格仅写入用户勾选的模型，自动为上游新模型继承完整原生指令、识图与思考强度档位，并移除中转不支持的 Fast 加速档。
    /// </summary>
    internal static class ModelCatalogBuilder
    {
        public static List<string> NormalizeSelectedSlugs(IList<string> selectedModels)
        {
            List<string> clean = new List<string>();
            if (selectedModels == null) return clean;
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < selectedModels.Count; i++)
            {
                string s = (selectedModels[i] ?? string.Empty).Trim();
                if (s.Length > 0 && seen.Add(s))
                {
                    clean.Add(s);
                }
            }
            return clean;
        }

        public static string BuildFromBundledJson(string bundledRawJson, IList<string> selectedModels)
        {
            List<string> cleanSelected = NormalizeSelectedSlugs(selectedModels);
            if (cleanSelected.Count == 0)
            {
                throw new InvalidOperationException("请至少勾选 1 个模型后再登录。");
            }
            selectedModels = cleanSelected;

            IDictionary<string, object> bundledRoot = JsonHelper.Parse(bundledRawJson) as IDictionary<string, object>;
            IEnumerable rawEntries = bundledRoot != null ? JsonHelper.GetEnumerable(bundledRoot, "models") : null;
            if (rawEntries == null)
            {
                throw new InvalidOperationException("无法解析本机 Codex 内置模型目录，请更新 Codex 后重试。");
            }

            List<IDictionary<string, object>> entries = new List<IDictionary<string, object>>();
            Dictionary<string, IDictionary<string, object>> known = new Dictionary<string, IDictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
            foreach (object item in rawEntries)
            {
                IDictionary<string, object> d = item as IDictionary<string, object>;
                if (d == null) continue;
                entries.Add(d);
                string s = JsonHelper.GetString(d, "slug");
                if (!string.IsNullOrEmpty(s) && !known.ContainsKey(s))
                {
                    known[s] = d;
                }
            }
            if (entries.Count == 0)
            {
                throw new InvalidOperationException("本机 Codex 内置模型目录为空，请更新 Codex 后重试。");
            }

            List<object> outputModels = new List<object>();
            for (int i = 0; i < selectedModels.Count; i++)
            {
                string slug = selectedModels[i];
                IDictionary<string, object> exact;
                bool isExact = known.TryGetValue(slug, out exact);
                IDictionary<string, object> sourceTemplate = isExact ? exact : PickBestTemplate(slug, known, entries);

                IDictionary<string, object> cloned = (IDictionary<string, object>)JsonHelper.DeepClone(sourceTemplate);
                if (!isExact)
                {
                    cloned.Remove("comp_hash");
                    cloned.Remove("availability_nux");
                    cloned["upgrade"] = null;
                    cloned["description"] = "Longxia API model";
                }

                // Disable Fast speed tiers uniformly per relay capability
                cloned["service_tiers"] = new List<object>();
                cloned["additional_speed_tiers"] = new List<object>();

                cloned["slug"] = slug;
                cloned["display_name"] = slug;
                cloned["visibility"] = "list";
                cloned["supported_in_api"] = true;
                cloned["priority"] = selectedModels.Count - i;
                cloned["context_window"] = Constants.ContextWindow;
                cloned["max_context_window"] = Constants.ContextWindow;

                outputModels.Add(cloned);
            }

            Dictionary<string, object> resultRoot = new Dictionary<string, object>(StringComparer.Ordinal);
            resultRoot["models"] = outputModels;
            return JsonHelper.StringifyPretty(resultRoot);
        }

        private static IDictionary<string, object> PickBestTemplate(
            string slug,
            Dictionary<string, IDictionary<string, object>> known,
            List<IDictionary<string, object>> entries)
        {
            string lower = (slug ?? string.Empty).ToLowerInvariant();
            string[] candidates;
            if (lower.Contains("astra"))
            {
                candidates = new string[] { "gpt-6.3-astra", "gpt-6.2-astra", "gpt-6-astra", "gpt-6.2-sol", "gpt-6.1-sol", "gpt-6-sol", "gpt-5.6-sol" };
            }
            else if (lower.Contains("terra"))
            {
                candidates = new string[] { "gpt-6.2-terra", "gpt-6.1-terra", "gpt-6-terra", "gpt-5.6-terra", "gpt-6.2-sol", "gpt-6.1-sol", "gpt-6.3-astra", "gpt-6-astra" };
            }
            else if (lower.Contains("luna"))
            {
                candidates = new string[] { "gpt-6-luna", "gpt-5.6-luna", "gpt-6.1-sol", "gpt-6-astra" };
            }
            else
            {
                candidates = new string[] { "gpt-6.2-sol", "gpt-6.1-sol", "gpt-6.3-astra", "gpt-6.2-astra", "gpt-6-astra", "gpt-6-sol", "gpt-5.6-sol" };
            }

            foreach (string name in candidates)
            {
                IDictionary<string, object> found;
                if (known.TryGetValue(name, out found)) return found;
            }

            foreach (IDictionary<string, object> entry in entries)
            {
                IEnumerable levels = JsonHelper.GetEnumerable(entry, "supported_reasoning_levels");
                IEnumerable mods = JsonHelper.GetEnumerable(entry, "input_modalities");
                bool hasLevels = levels != null && levels.Cast<object>().Any();
                bool hasImage = mods != null && mods.Cast<object>().Any(m => m != null && string.Equals(m.ToString(), "image", StringComparison.OrdinalIgnoreCase));
                if (hasLevels && hasImage) return entry;
            }
            return entries[0];
        }

        public static string BuildAndWriteCatalog(string codexPath, string codexHome, IList<string> selectedModels)
        {
            int exitCode;
            string stdout;
            string stderr;
            if (!CodexEnvironment.RunCodexProcess(codexPath, new string[] { "debug", "models", "--bundled" }, null, null, 25000, out exitCode, out stdout, out stderr)
                || exitCode != 0 || string.IsNullOrWhiteSpace(stdout))
            {
                throw new InvalidOperationException("当前本机 Codex 无法读取内置模型模板，请升级 Codex 后重试。");
            }

            string catalogJson = BuildFromBundledJson(stdout, selectedModels);

            string tempDir = Path.Combine(Path.GetTempPath(), "codexswitcher-val-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string candidatePath = Path.Combine(tempDir, Constants.CatalogFileName);
                File.WriteAllText(candidatePath, catalogJson, new UTF8Encoding(false));

                string configOverride = "model_catalog_json=" + JsonHelper.TomlQuote(candidatePath);
                int valExit;
                string valOut;
                string valErr;
                if (!CodexEnvironment.RunCodexProcess(
                        codexPath,
                        new string[] { "debug", "models", "-c", configOverride },
                        null,
                        tempDir,
                        25000,
                        out valExit,
                        out valOut,
                        out valErr) || valExit != 0)
                {
                    throw new InvalidOperationException("本机 Codex 校验生成的模型目录未通过，请升级 Codex 后重试。");
                }

                IDictionary<string, object> loadedRoot = JsonHelper.Parse(valOut) as IDictionary<string, object>;
                IEnumerable loadedList = loadedRoot != null ? JsonHelper.GetEnumerable(loadedRoot, "models") : null;
                if (loadedList == null)
                {
                    throw new InvalidOperationException("Codex 模型目录校验返回异常。");
                }
                HashSet<string> loadedSlugs = new HashSet<string>(StringComparer.Ordinal);
                foreach (object item in loadedList)
                {
                    IDictionary<string, object> d = item as IDictionary<string, object>;
                    string s = JsonHelper.GetString(d, "slug");
                    if (!string.IsNullOrEmpty(s)) loadedSlugs.Add(s);
                }
                HashSet<string> expectedSlugs = new HashSet<string>(NormalizeSelectedSlugs(selectedModels), StringComparer.Ordinal);
                if (!loadedSlugs.SetEquals(expectedSlugs))
                {
                    throw new InvalidOperationException("Codex 载入的模型列表与您勾选的模型不一致，请升级 Codex 后重试。");
                }
            }
            finally
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }

            Directory.CreateDirectory(codexHome);
            string targetPath = Path.Combine(codexHome, Constants.CatalogFileName);
            WriteFileAtomically(targetPath, catalogJson);
            return Path.GetFullPath(targetPath);
        }

        public static void WriteFileAtomically(string targetPath, string content)
        {
            string dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmpPath = Path.Combine(dir ?? ".", "." + Path.GetFileName(targetPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllText(tmpPath, content, new UTF8Encoding(false));
            try
            {
                if (File.Exists(targetPath))
                {
                    File.Copy(tmpPath, targetPath, true);
                    File.Delete(tmpPath);
                }
                else
                {
                    File.Move(tmpPath, targetPath);
                }
            }
            finally
            {
                if (File.Exists(tmpPath))
                {
                    try { File.Delete(tmpPath); } catch { }
                }
            }
        }
    }

    /// <summary>
    /// 无损 TOML 配置合并器：外科手术式更新中转地址与模型目录，100% 保留沙盒权限、思考档位、桌面端设置与 MCP 插件，并提供失败自动事务回滚。
    /// </summary>
    internal static class CodexConfigEditor
    {
        private static readonly HashSet<string> ManagedAndConflictingTopKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "model",
            "model_context_window",
            "model_catalog_json",
            "model_provider",
            "openai_base_url",
            "cli_auth_credentials_store",
            "profile",
            "chatgpt_base_url",
            "openai_api_key",
            "api_key"
        };

        public static string ReadCurrentModel(string configPath)
        {
            if (!File.Exists(configPath)) return string.Empty;
            try
            {
                string raw = File.ReadAllText(configPath, Encoding.UTF8);
                string normalized = raw.Replace("\r\n", "\n").Replace("\r", "\n");
                if (normalized.Length > 0 && normalized[0] == '\uFEFF')
                {
                    normalized = normalized.Substring(1);
                }
                string[] lines = normalized.Split('\n');
                int bracketDepth = 0;
                string multilineQuote = null;
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (multilineQuote == null && bracketDepth == 0)
                    {
                        if (TryParseSectionHeader(line) != null) break;
                        string trimmed = line.Trim();
                        string keyName = TryParseTopLevelAssignmentKey(trimmed);
                        if (string.Equals(keyName, "model", StringComparison.Ordinal))
                        {
                            Match m = Regex.Match(trimmed, @"^model\s*=\s*['""]([^'""]+)['""]");
                            if (m.Success) return m.Groups[1].Value.Trim();
                        }
                    }
                    UpdateDelimiterState(line, ref bracketDepth, ref multilineQuote);
                }
                return string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        public static string MergeConfigContent(string existingToml, string selectedModel, string catalogFullPath)
        {
            string normalized = (existingToml ?? string.Empty).Replace("\r\n", "\n").Replace("\r", "\n");
            if (normalized.Length > 0 && normalized[0] == '\uFEFF')
            {
                normalized = normalized.Substring(1);
            }

            string[] lines = normalized.Length == 0 ? new string[0] : normalized.Split('\n');

            List<string> topLines = new List<string>();
            List<TomlSection> sections = new List<TomlSection>();

            int bracketDepth = 0;
            string multilineQuote = null;
            TomlSection currentSection = null;

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (multilineQuote == null && bracketDepth == 0)
                {
                    string headerName = TryParseSectionHeader(line);
                    if (headerName != null)
                    {
                        currentSection = new TomlSection();
                        currentSection.HeaderName = headerName;
                        currentSection.Lines.Add(line);
                        sections.Add(currentSection);
                        continue;
                    }
                }

                if (currentSection == null) topLines.Add(line);
                else currentSection.Lines.Add(line);

                UpdateDelimiterState(line, ref bracketDepth, ref multilineQuote);
            }

            List<string> preservedTop = FilterTopLevelLines(topLines);
            List<TomlSection> preservedSections = sections
                .Where(s => !IsConflictingProviderOrProfileSection(s.HeaderName))
                .ToList();

            List<string> managedBlock = new List<string>
            {
                Constants.ManagedComment,
                "model = " + JsonHelper.TomlQuote(selectedModel),
                "model_context_window = " + Constants.ContextWindow.ToString(CultureInfo.InvariantCulture),
                "model_catalog_json = " + JsonHelper.TomlQuote(catalogFullPath),
                "model_provider = \"openai\"",
                "openai_base_url = " + JsonHelper.TomlQuote(Constants.ApiBaseUrl),
                "cli_auth_credentials_store = \"file\""
            };

            List<string> finalLines = new List<string>();
            finalLines.AddRange(managedBlock);

            while (preservedTop.Count > 0 && string.IsNullOrWhiteSpace(preservedTop[0]))
                preservedTop.RemoveAt(0);
            while (preservedTop.Count > 0 && string.IsNullOrWhiteSpace(preservedTop[preservedTop.Count - 1]))
                preservedTop.RemoveAt(preservedTop.Count - 1);

            if (preservedTop.Count > 0)
            {
                finalLines.Add(string.Empty);
                finalLines.AddRange(preservedTop);
            }

            foreach (TomlSection sec in preservedSections)
            {
                while (sec.Lines.Count > 1 && string.IsNullOrWhiteSpace(sec.Lines[sec.Lines.Count - 1]))
                {
                    sec.Lines.RemoveAt(sec.Lines.Count - 1);
                }
                finalLines.Add(string.Empty);
                finalLines.AddRange(sec.Lines);
            }

            return string.Join("\n", finalLines.ToArray()) + "\n";
        }

        public static string UpdateConfigFileWithBackup(string configPath, string selectedModel, string catalogFullPath, out bool hadOriginalFile)
        {
            hadOriginalFile = File.Exists(configPath);
            string existing = string.Empty;
            string backupPath = null;
            if (hadOriginalFile)
            {
                existing = File.ReadAllText(configPath, Encoding.UTF8);
                string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
                backupPath = configPath + ".codexswitcher-backup-" + stamp;
                File.Copy(configPath, backupPath, true);
            }

            string merged = MergeConfigContent(existing, selectedModel, catalogFullPath);
            ModelCatalogBuilder.WriteFileAtomically(configPath, merged);
            return backupPath;
        }

        public static string BackupAndResetAuthFile(string codexHome)
        {
            string authPath = Path.Combine(codexHome, "auth.json");
            if (!File.Exists(authPath)) return null;
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            string backupPath = Path.Combine(codexHome, "auth.json.codexswitcher-backup-" + stamp);
            File.Copy(authPath, backupPath, true);
            File.Delete(authPath);
            return backupPath;
        }

        public static void RestoreFromBackups(
            string configPath,
            bool hadOriginalConfig,
            string configBackupPath,
            string codexHome,
            string authBackupPath)
        {
            try
            {
                if (hadOriginalConfig)
                {
                    if (!string.IsNullOrEmpty(configBackupPath) && File.Exists(configBackupPath))
                    {
                        File.Copy(configBackupPath, configPath, true);
                    }
                }
                else if (File.Exists(configPath))
                {
                    File.Delete(configPath);
                }
            }
            catch { }

            try
            {
                string authPath = Path.Combine(codexHome, "auth.json");
                if (!string.IsNullOrEmpty(authBackupPath) && File.Exists(authBackupPath))
                {
                    File.Copy(authBackupPath, authPath, true);
                }
            }
            catch { }
        }

        private sealed class TomlSection
        {
            public string HeaderName { get; set; }
            public List<string> Lines { get; private set; }

            public TomlSection()
            {
                Lines = new List<string>();
            }
        }

        private static List<string> FilterTopLevelLines(List<string> lines)
        {
            List<string> result = new List<string>();
            int bracketDepth = 0;
            string multilineQuote = null;
            bool skippingValue = false;

            for (int i = 0; i < lines.Count; i++)
            {
                string line = lines[i];
                if (skippingValue)
                {
                    UpdateDelimiterState(line, ref bracketDepth, ref multilineQuote);
                    if (bracketDepth == 0 && multilineQuote == null)
                    {
                        skippingValue = false;
                    }
                    continue;
                }

                string trimmed = line.Trim();
                if (string.Equals(trimmed, Constants.ManagedComment, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string keyName = TryParseTopLevelAssignmentKey(trimmed);
                if (keyName != null && IsManagedOrConflictingTopKey(keyName))
                {
                    UpdateDelimiterState(line, ref bracketDepth, ref multilineQuote);
                    if (bracketDepth != 0 || multilineQuote != null)
                    {
                        skippingValue = true;
                    }
                    continue;
                }

                UpdateDelimiterState(line, ref bracketDepth, ref multilineQuote);
                result.Add(line);
            }
            return result;
        }

        private static bool IsManagedOrConflictingTopKey(string keyExpr)
        {
            if (ManagedAndConflictingTopKeys.Contains(keyExpr)) return true;
            List<string> segs = SplitTomlHeaderSegments(keyExpr);
            if (segs.Count >= 2)
            {
                if (string.Equals(segs[0], "profiles", StringComparison.Ordinal)) return true;
                if (string.Equals(segs[0], "model_providers", StringComparison.Ordinal)
                    && string.Equals(segs[1], "openai", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static string TryParseTopLevelAssignmentKey(string trimmedLine)
        {
            if (string.IsNullOrEmpty(trimmedLine) || trimmedLine.StartsWith("#") || trimmedLine.StartsWith("[")) return null;
            int eqIdx = FindUnquotedEquals(trimmedLine);
            if (eqIdx <= 0) return null;
            return trimmedLine.Substring(0, eqIdx).Trim();
        }

        private static int FindUnquotedEquals(string text)
        {
            char quote = '\0';
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (quote != '\0')
                {
                    if (quote == '"' && c == '\\') { i++; continue; }
                    if (c == quote) quote = '\0';
                    continue;
                }
                if (c == '#') return -1;
                if (c == '"' || c == '\'') { quote = c; continue; }
                if (c == '=') return i;
            }
            return -1;
        }

        private static string TryParseSectionHeader(string line)
        {
            string trimmed = line.Trim();
            if (!trimmed.StartsWith("[")) return null;
            if (trimmed.StartsWith("[["))
            {
                int closeIdx = FindClosingHeaderBracket(trimmed, 2, "]]");
                if (closeIdx < 0) return null;
                string rest = trimmed.Substring(closeIdx + 2).Trim();
                if (rest.Length > 0 && !rest.StartsWith("#")) return null;
                return trimmed.Substring(2, closeIdx - 2).Trim();
            }
            else
            {
                int closeIdx = FindClosingHeaderBracket(trimmed, 1, "]");
                if (closeIdx < 0) return null;
                string rest = trimmed.Substring(closeIdx + 1).Trim();
                if (rest.Length > 0 && !rest.StartsWith("#")) return null;
                return trimmed.Substring(1, closeIdx - 1).Trim();
            }
        }

        private static int FindClosingHeaderBracket(string text, int startIdx, string token)
        {
            char quote = '\0';
            for (int i = startIdx; i <= text.Length - token.Length; i++)
            {
                char c = text[i];
                if (quote != '\0')
                {
                    if (quote == '"' && c == '\\') { i++; continue; }
                    if (c == quote) quote = '\0';
                    continue;
                }
                if (c == '"' || c == '\'')
                {
                    quote = c;
                    continue;
                }
                if (string.CompareOrdinal(text, i, token, 0, token.Length) == 0)
                {
                    return i;
                }
            }
            return -1;
        }

        private static bool IsConflictingProviderOrProfileSection(string rawHeader)
        {
            if (string.IsNullOrWhiteSpace(rawHeader)) return false;
            List<string> parts = SplitTomlHeaderSegments(rawHeader);
            if (parts.Count == 0) return false;
            string firstSeg = parts[0];
            if (string.Equals(firstSeg, "profiles", StringComparison.Ordinal))
            {
                return true;
            }
            if (string.Equals(firstSeg, "model_providers", StringComparison.Ordinal))
            {
                if (parts.Count == 1) return true;
                string providerName = parts[1];
                return string.Equals(providerName, "openai", StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }

        private static List<string> SplitTomlHeaderSegments(string rawHeader)
        {
            List<string> segments = new List<string>();
            if (string.IsNullOrWhiteSpace(rawHeader)) return segments;
            StringBuilder current = new StringBuilder();
            char quote = '\0';
            for (int i = 0; i < rawHeader.Length; i++)
            {
                char c = rawHeader[i];
                if (quote != '\0')
                {
                    if (quote == '"' && c == '\\' && i + 1 < rawHeader.Length)
                    {
                        current.Append(rawHeader[i + 1]);
                        i++;
                        continue;
                    }
                    if (c == quote)
                    {
                        quote = '\0';
                        continue;
                    }
                    current.Append(c);
                    continue;
                }
                if (c == '"' || c == '\'')
                {
                    quote = c;
                    continue;
                }
                if (c == '.')
                {
                    segments.Add(current.ToString().Trim());
                    current.Clear();
                    continue;
                }
                current.Append(c);
            }
            segments.Add(current.ToString().Trim());
            return segments;
        }

        private static void UpdateDelimiterState(string line, ref int bracketDepth, ref string multilineQuote)
        {
            int i = 0;
            while (i < line.Length)
            {
                if (multilineQuote != null)
                {
                    if (multilineQuote == "\"\"\"")
                    {
                        if (line[i] == '\\') { i += 2; continue; }
                        if (i + 2 < line.Length && line.Substring(i, 3) == "\"\"\"")
                        {
                            multilineQuote = null;
                            i += 3;
                            continue;
                        }
                    }
                    else if (multilineQuote == "'''")
                    {
                        if (i + 2 < line.Length && line.Substring(i, 3) == "'''")
                        {
                            multilineQuote = null;
                            i += 3;
                            continue;
                        }
                    }
                    i++;
                    continue;
                }

                char c = line[i];
                if (c == '#') break;

                if (i + 2 < line.Length && line.Substring(i, 3) == "\"\"\"")
                {
                    multilineQuote = "\"\"\"";
                    i += 3;
                    continue;
                }
                if (i + 2 < line.Length && line.Substring(i, 3) == "'''")
                {
                    multilineQuote = "'''";
                    i += 3;
                    continue;
                }
                if (c == '"')
                {
                    i++;
                    while (i < line.Length)
                    {
                        if (line[i] == '\\') { i += 2; continue; }
                        if (line[i] == '"') { i++; break; }
                        i++;
                    }
                    continue;
                }
                if (c == '\'')
                {
                    i++;
                    while (i < line.Length)
                    {
                        if (line[i] == '\'') { i++; break; }
                        i++;
                    }
                    continue;
                }
                if (c == '[') bracketDepth++;
                else if (c == ']' && bracketDepth > 0) bracketDepth--;
                i++;
            }
        }

        public static List<string> DetectConflictingUserEnvVars()
        {
            List<string> conflicts = new List<string>();
            string userBase = Environment.GetEnvironmentVariable("OPENAI_BASE_URL", EnvironmentVariableTarget.User);
            if (!string.IsNullOrWhiteSpace(userBase) &&
                !string.Equals(userBase.Trim().TrimEnd('/'), Constants.ApiBaseUrl.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
            {
                conflicts.Add("OPENAI_BASE_URL");
            }
            string userKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY", EnvironmentVariableTarget.User);
            if (!string.IsNullOrWhiteSpace(userKey))
            {
                conflicts.Add("OPENAI_API_KEY");
            }
            return conflicts;
        }

        public static void ClearUserEnvVars(IEnumerable<string> names)
        {
            foreach (string name in names)
            {
                Environment.SetEnvironmentVariable(name, null, EnvironmentVariableTarget.User);
                Environment.SetEnvironmentVariable(name, null, EnvironmentVariableTarget.Process);
            }
        }
    }

    /// <summary>
    /// Codex 登录执行器：调用本机 codex login --with-api-key 安全写入文件凭证并校验生成的 auth.json。
    /// </summary>
    internal static class CodexAuthRunner
    {
        public static ApiResult<string> RunLoginWithApiKey(string codexPath, string codexHome, string apiKey)
        {
            int exitCode;
            string stdout;
            string stderr;
            bool started = CodexEnvironment.RunCodexProcess(
                codexPath,
                new string[] { "login", "--with-api-key", "-c", "cli_auth_credentials_store=\"file\"" },
                apiKey.Trim() + "\n",
                codexHome,
                90000,
                out exitCode,
                out stdout,
                out stderr);

            if (!started)
            {
                return ApiResult<string>.Fail("调用本机 Codex 登录失败：" + stderr);
            }
            if (exitCode != 0)
            {
                string combined = (stdout + "\n" + stderr).Trim();
                if (combined.Length > 1200) combined = combined.Substring(combined.Length - 1200);
                return ApiResult<string>.Fail(string.IsNullOrWhiteSpace(combined)
                    ? string.Format("Codex 登录返回非零退出码（{0}）。", exitCode)
                    : "Codex 登录失败：" + combined);
            }

            string authPath = Path.Combine(codexHome, "auth.json");
            if (!File.Exists(authPath) || new FileInfo(authPath).Length < 5)
            {
                return ApiResult<string>.Fail("Codex 登录命令已结束，但未生成有效的 auth.json 凭证文件。");
            }

            return ApiResult<string>.Success("登录成功");
        }
    }
}
