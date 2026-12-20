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
using Microsoft.Win32;

namespace CodexLongxiaSwitcher
{
    /// <summary>
    /// 本机 Codex 环境探测器：自动扫描微软商店版 ChatGPT Work / Codex 桌面端 (MSIX)、独立桌面版、npm/pnpm/volta 全局包、
    /// VS Code / Cursor / Windsurf 插件与最新系统 PATH，通过 PE 控制台子系统校验防误触 GUI 并自动优选本机最高可用内核版本。
    /// </summary>
    internal static class CodexEnvironment
    {
        private const ushort IMAGE_SUBSYSTEM_WINDOWS_CUI = 3;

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
            string mergedPath = GetFreshMergedPathEnv();

            // 0. 用户显式指定的 CODEX_COMMAND 环境变量拥有最高优先级
            string configured = Environment.GetEnvironmentVariable("CODEX_COMMAND");
            if (!string.IsNullOrWhiteSpace(configured))
            {
                List<string> explicitCandidates = new List<string>();
                string rawTrimmed = configured.Trim().Trim('"');
                if (IsRunnableCliCandidate(rawTrimmed))
                {
                    explicitCandidates.Add(rawTrimmed);
                }
                List<string> inPath = FindAllInPath(rawTrimmed, mergedPath);
                for (int i = 0; i < inPath.Count; i++)
                {
                    if (IsRunnableCliCandidate(inPath[i]))
                    {
                        explicitCandidates.Add(inPath[i]);
                    }
                }
                for (int i = 0; i < explicitCandidates.Count; i++)
                {
                    CodexExecutable explicitFound = ProbeSingleCandidate(explicitCandidates[i], 8000);
                    if (explicitFound != null) return explicitFound;
                }
            }

            List<string> candidates = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            Action<string> addCandidate = delegate(string p)
            {
                if (string.IsNullOrWhiteSpace(p)) return;
                string trimmed = p.Trim().Trim('"');
                try
                {
                    trimmed = Path.GetFullPath(trimmed);
                }
                catch
                {
                    return;
                }
                if (!IsRunnableCliCandidate(trimmed)) return;
                if (seen.Add(trimmed))
                {
                    candidates.Add(trimmed);
                }
            };

            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

            // 1. 微软商店版 ChatGPT Work / OpenAI.Codex (MSIX AppModel 注册表直读，无需遍历受保护的 WindowsApps 根目录)
            List<string> msixRoots = DiscoverMsixPackageRoots();
            for (int i = 0; i < msixRoots.Count; i++)
            {
                AddPackageDirectoryCandidates(msixRoots[i], addCandidate);
            }

            // 2. 当前正在运行的 ChatGPT Work / Codex 桌面端进程目录反推
            List<string> procDirs = DiscoverRunningDesktopProcessDirs();
            for (int i = 0; i < procDirs.Count; i++)
            {
                AddPackageDirectoryCandidates(procDirs[i], addCandidate);
            }

            // 3. 现有 ~/.codex/config.toml 中记录的 CODEX_CLI_PATH 或 notify / WindowsApps 路径引用
            try
            {
                string existingCfg = Path.Combine(GetCodexHome(), "config.toml");
                if (File.Exists(existingCfg))
                {
                    string rawCfg = File.ReadAllText(existingCfg, Encoding.UTF8);
                    List<string> cfgCandidates = ExtractCandidatePathsFromConfigToml(rawCfg);
                    for (int i = 0; i < cfgCandidates.Count; i++)
                    {
                        addCandidate(cfgCandidates[i]);
                    }
                }
            }
            catch { }

            // 4. 官方独立二进制目录 (%LOCALAPPDATA%\OpenAI\Codex\bin\*\codex.exe 及桌面安装目录)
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

            string[] desktopInstallRoots = new string[]
            {
                Path.Combine(localAppData, "Programs", "OpenAI", "Codex"),
                Path.Combine(localAppData, "Programs", "codex"),
                Path.Combine(localAppData, "Programs", "ChatGPT"),
                !string.IsNullOrWhiteSpace(programFiles) ? Path.Combine(programFiles, "OpenAI", "Codex") : null,
                !string.IsNullOrWhiteSpace(programFiles) ? Path.Combine(programFiles, "ChatGPT") : null
            };
            foreach (string dRoot in desktopInstallRoots)
            {
                if (!string.IsNullOrWhiteSpace(dRoot) && Directory.Exists(dRoot))
                {
                    AddPackageDirectoryCandidates(dRoot, addCandidate);
                }
            }

            // 5. npm / pnpm / Volta / Scoop / Bun / Cargo 全局原生 codex.exe（优先原生二进制，跳过 .codex-* 临时残留目录）
            string[] openAiScopeRoots = new string[]
            {
                Path.Combine(appData, "npm", "node_modules", "@openai"),
                Path.Combine(localAppData, "pnpm", "global", "5", "node_modules", "@openai"),
                Path.Combine(localAppData, "Volta", "tools", "image", "packages", "@openai", "codex", "node_modules", "@openai")
            };
            foreach (string scopeRoot in openAiScopeRoots)
            {
                AddOpenAiNodeScopeCandidates(scopeRoot, addCandidate);
            }

            addCandidate(Path.Combine(userProfile, "scoop", "apps", "codex", "current", "codex.exe"));
            addCandidate(Path.Combine(userProfile, ".volta", "bin", "codex.exe"));
            addCandidate(Path.Combine(localAppData, "Volta", "bin", "codex.exe"));
            addCandidate(Path.Combine(userProfile, ".bun", "bin", "codex.exe"));
            addCandidate(Path.Combine(userProfile, ".cargo", "bin", "codex.exe"));

            // 6. VS Code / Cursor / Windsurf / Trae OpenAI Codex 插件内置原生二进制
            string[] ideRoots = new string[]
            {
                Path.Combine(userProfile, ".vscode", "extensions"),
                Path.Combine(userProfile, ".vscode-insiders", "extensions"),
                Path.Combine(userProfile, ".cursor", "extensions"),
                Path.Combine(userProfile, ".windsurf", "extensions"),
                Path.Combine(userProfile, ".trae", "extensions")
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

            // 7. 实时合并后的 Process + User + Machine PATH 环境变量检索
            foreach (string name in new string[] { "codex.exe", "codex.cmd", "codex.ps1" })
            {
                List<string> pathMatches = FindAllInPath(name, mergedPath);
                for (int i = 0; i < pathMatches.Count; i++)
                {
                    addCandidate(pathMatches[i]);
                }
            }
            addCandidate(Path.Combine(appData, "npm", "codex.cmd"));
            addCandidate(Path.Combine(localAppData, "pnpm", "codex.cmd"));

            // 在所有通过校验的候选中执行 --version，并自动优选本机最高版本（同版本优先原生 .exe）
            CodexExecutable best = null;
            bool bestIsNativeExe = false;
            int probedCount = 0;
            const int maxProbes = 8;

            for (int i = 0; i < candidates.Count && probedCount < maxProbes; i++)
            {
                string candidate = candidates[i];
                bool isNativeExe = string.Equals(Path.GetExtension(candidate), ".exe", StringComparison.OrdinalIgnoreCase);

                // 若已经找到原生 .exe，且当前候选只是包装脚本 (.cmd/.ps1)，仅在尚未探测够候选时作为补充探测
                int timeoutMs = (probedCount == 0 || !isNativeExe) ? 8000 : 4500;
                probedCount++;

                CodexExecutable current = ProbeSingleCandidate(candidate, timeoutMs);
                if (current == null) continue;

                if (best == null)
                {
                    best = current;
                    bestIsNativeExe = isNativeExe;
                }
                else
                {
                    int cmp = CompareCodexCliVersions(current.Version, best.Version);
                    if (cmp > 0 || (cmp == 0 && isNativeExe && !bestIsNativeExe))
                    {
                        best = current;
                        bestIsNativeExe = isNativeExe;
                    }
                }
            }

            if (best != null) return best;

            // 8. 极端兜底：仅当确认注册表存在 OpenAI/Codex MSIX 包但常规路径均不可达时，尝试 WindowsApps\codex.exe 执行别名
            if (msixRoots.Count > 0)
            {
                string aliasExe = Path.Combine(localAppData, "Microsoft", "WindowsApps", "codex.exe");
                if (File.Exists(aliasExe))
                {
                    CodexExecutable aliasFound = ProbeSingleCandidate(aliasExe, 6000);
                    if (aliasFound != null) return aliasFound;
                }
            }

            return null;
        }

        private static CodexExecutable ProbeSingleCandidate(string candidate, int timeoutMs)
        {
            int exitCode;
            string stdout;
            string stderr;
            if (RunCodexProcess(candidate, new string[] { "--version" }, null, null, timeoutMs, out exitCode, out stdout, out stderr))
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
            return null;
        }

        public static bool IsRunnableCliCandidate(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            try
            {
                if (IsWindowsStoreStub(path)) return false;
                FileInfo fi = new FileInfo(path);
                if (!fi.Exists || fi.Length <= 0) return false;

                string ext = (fi.Extension ?? string.Empty).ToLowerInvariant();
                if (ext == ".exe")
                {
                    return IsConsolePeExecutable(path);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool TryReadPeSubsystem(string path, out ushort subsystem)
        {
            subsystem = 0;
            if (string.IsNullOrWhiteSpace(path)) return false;
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long len = fs.Length;
                    if (len < 160) return false;

                    byte[] dos = new byte[64];
                    if (ReadExact(fs, dos, 0, 64) < 64) return false;
                    if (dos[0] != 0x4D || dos[1] != 0x5A) return false;

                    int peOffset = BitConverter.ToInt32(dos, 0x3C);
                    if (peOffset < 64 || peOffset > len - 94) return false;

                    fs.Seek(peOffset, SeekOrigin.Begin);
                    byte[] nt = new byte[94];
                    if (ReadExact(fs, nt, 0, 94) < 94) return false;
                    if (nt[0] != 0x50 || nt[1] != 0x45 || nt[2] != 0x00 || nt[3] != 0x00) return false;

                    ushort optHeaderSize = BitConverter.ToUInt16(nt, 20);
                    if (optHeaderSize < 70) return false;

                    ushort magic = BitConverter.ToUInt16(nt, 24);
                    if (magic != 0x010B && magic != 0x020B) return false;

                    subsystem = BitConverter.ToUInt16(nt, 24 + 68);
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool IsConsolePeExecutable(string path)
        {
            ushort subsystem;
            return TryReadPeSubsystem(path, out subsystem) && subsystem == IMAGE_SUBSYSTEM_WINDOWS_CUI;
        }

        private static int ReadExact(Stream stream, byte[] buffer, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int n = stream.Read(buffer, offset + total, count - total);
                if (n <= 0) break;
                total += n;
            }
            return total;
        }

        public static List<string> DiscoverMsixPackageRoots()
        {
            List<KeyValuePair<string, string>> entries = new List<KeyValuePair<string, string>>();
            HashSet<string> seenRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. 当前用户已注册的 MSIX / Microsoft Store 包目录 (最快且无需管理员权限)
            try
            {
                using (RegistryKey pkgsKey = Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages", false))
                {
                    if (pkgsKey != null)
                    {
                        string[] subNames = pkgsKey.GetSubKeyNames();
                        for (int i = 0; i < subNames.Length; i++)
                        {
                            string name = subNames[i];
                            if (!IsPotentialOpenAiCodexPackageName(name)) continue;
                            try
                            {
                                using (RegistryKey sub = pkgsKey.OpenSubKey(name, false))
                                {
                                    if (sub == null) continue;
                                    string root = sub.GetValue("PackageRootFolder") as string;
                                    if (!string.IsNullOrWhiteSpace(root) && Directory.Exists(root) && seenRoots.Add(root.Trim()))
                                    {
                                        entries.Add(new KeyValuePair<string, string>(name, root.Trim()));
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                }
            }
            catch { }

            // 2. 机器级 AppxAllUserStore 备用查询
            try
            {
                using (RegistryKey allUsersKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Appx\AppxAllUserStore\Applications", false))
                {
                    if (allUsersKey != null)
                    {
                        string[] subNames = allUsersKey.GetSubKeyNames();
                        for (int i = 0; i < subNames.Length; i++)
                        {
                            string name = subNames[i];
                            if (!IsPotentialOpenAiCodexPackageName(name)) continue;
                            try
                            {
                                using (RegistryKey sub = allUsersKey.OpenSubKey(name, false))
                                {
                                    if (sub == null) continue;
                                    string manifestOrDir = sub.GetValue("Path") as string;
                                    if (string.IsNullOrWhiteSpace(manifestOrDir)) continue;
                                    string root = manifestOrDir.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
                                        ? Path.GetDirectoryName(manifestOrDir)
                                        : manifestOrDir;
                                    if (!string.IsNullOrWhiteSpace(root) && Directory.Exists(root) && seenRoots.Add(root.Trim()))
                                    {
                                        entries.Add(new KeyValuePair<string, string>(name, root.Trim()));
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                }
            }
            catch { }

            entries.Sort(delegate(KeyValuePair<string, string> a, KeyValuePair<string, string> b)
            {
                return CompareNumericSegmentsDescending(a.Key, b.Key);
            });

            List<string> roots = new List<string>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                roots.Add(entries[i].Value);
            }
            return roots;
        }

        private static bool IsPotentialOpenAiCodexPackageName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            return name.IndexOf("OpenAI", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Codex", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("ChatGPT", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static int CompareNumericSegmentsDescending(string a, string b)
        {
            List<int> numsA = ExtractIntegers(a);
            List<int> numsB = ExtractIntegers(b);
            int max = Math.Max(numsA.Count, numsB.Count);
            for (int i = 0; i < max; i++)
            {
                int va = i < numsA.Count ? numsA[i] : 0;
                int vb = i < numsB.Count ? numsB[i] : 0;
                if (va != vb) return vb.CompareTo(va);
            }
            return string.Compare(b, a, StringComparison.OrdinalIgnoreCase);
        }

        private static List<int> ExtractIntegers(string text)
        {
            List<int> list = new List<int>();
            if (string.IsNullOrEmpty(text)) return list;
            MatchCollection mc = Regex.Matches(text, @"\d+");
            for (int i = 0; i < mc.Count; i++)
            {
                int v;
                if (int.TryParse(mc[i].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
                {
                    list.Add(v);
                }
            }
            return list;
        }

        private static void AddPackageDirectoryCandidates(string baseDir, Action<string> addCandidate)
        {
            if (string.IsNullOrWhiteSpace(baseDir) || !Directory.Exists(baseDir)) return;

            string[] fastRelPaths = new string[]
            {
                Path.Combine(baseDir, "app", "resources", "codex.exe"),
                Path.Combine(baseDir, "app", "resources", "bin", "codex.exe"),
                Path.Combine(baseDir, "resources", "codex.exe"),
                Path.Combine(baseDir, "resources", "bin", "codex.exe"),
                Path.Combine(baseDir, "bin", "codex.exe"),
                Path.Combine(baseDir, "codex.exe")
            };
            for (int i = 0; i < fastRelPaths.Length; i++)
            {
                addCandidate(fastRelPaths[i]);
            }

            string[] resourceDirs = new string[]
            {
                Path.Combine(baseDir, "app", "resources"),
                Path.Combine(baseDir, "resources")
            };
            for (int i = 0; i < resourceDirs.Length; i++)
            {
                string resDir = resourceDirs[i];
                if (!Directory.Exists(resDir)) continue;
                try
                {
                    string[] subExes = Directory.GetFiles(resDir, "codex.exe", SearchOption.TopDirectoryOnly);
                    for (int j = 0; j < subExes.Length; j++) addCandidate(subExes[j]);

                    string[] childDirs = Directory.GetDirectories(resDir);
                    for (int d = 0; d < childDirs.Length; d++)
                    {
                        string dirName = Path.GetFileName(childDirs[d]) ?? string.Empty;
                        if (string.Equals(dirName, "node_modules", StringComparison.OrdinalIgnoreCase) ||
                            dirName.EndsWith(".asar.unpacked", StringComparison.OrdinalIgnoreCase) == false && dirName.StartsWith(".", StringComparison.Ordinal))
                        {
                            continue;
                        }
                        addCandidate(Path.Combine(childDirs[d], "codex.exe"));
                        addCandidate(Path.Combine(childDirs[d], "bin", "codex.exe"));
                    }
                }
                catch { }
            }
        }

        private static List<string> DiscoverRunningDesktopProcessDirs()
        {
            List<string> dirs = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                Process[] procs = Process.GetProcesses();
                for (int i = 0; i < procs.Length; i++)
                {
                    Process p = procs[i];
                    try
                    {
                        string pname = p.ProcessName ?? string.Empty;
                        if (pname.IndexOf("codex", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            pname.IndexOf("chatgpt", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            string exePath = p.MainModule != null ? p.MainModule.FileName : null;
                            if (!string.IsNullOrWhiteSpace(exePath))
                            {
                                string dir = Path.GetDirectoryName(exePath);
                                if (!string.IsNullOrWhiteSpace(dir) && seen.Add(dir))
                                {
                                    dirs.Add(dir);
                                    string parent = Path.GetDirectoryName(dir);
                                    if (!string.IsNullOrWhiteSpace(parent) && seen.Add(parent))
                                    {
                                        dirs.Add(parent);
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                    finally
                    {
                        try { p.Dispose(); } catch { }
                    }
                }
            }
            catch { }
            return dirs;
        }

        public static List<string> ExtractCandidatePathsFromConfigToml(string rawCfg)
        {
            List<string> list = new List<string>();
            if (string.IsNullOrWhiteSpace(rawCfg)) return list;

            Match cliMatch = Regex.Match(rawCfg, @"CODEX_CLI_PATH\s*=\s*['""]([^'""]+codex\.exe)['""]", RegexOptions.IgnoreCase);
            if (cliMatch.Success)
            {
                string unescaped = cliMatch.Groups[1].Value.Replace("\\\\", "\\");
                list.Add(unescaped);
            }

            // 扫描 config.toml 中的所有 Windows .exe 路径（如 ChatGPT Work 写入的 notify = ["C:\\Program Files\\WindowsApps\\...\\app\\resources\\codex-command-runner.exe"]）
            MatchCollection exeMatches = Regex.Matches(rawCfg, @"['""]([A-Za-z]:\\[^'""\r\n]+?\.exe)['""]", RegexOptions.IgnoreCase);
            for (int i = 0; i < exeMatches.Count; i++)
            {
                string rawPath = exeMatches[i].Groups[1].Value;
                string cleanPath = rawPath.Replace("\\\\", "\\").Trim();
                if (cleanPath.IndexOf("codex", StringComparison.OrdinalIgnoreCase) < 0 &&
                    cleanPath.IndexOf("openai", StringComparison.OrdinalIgnoreCase) < 0 &&
                    cleanPath.IndexOf("chatgpt", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                if (string.Equals(Path.GetFileName(cleanPath), "codex.exe", StringComparison.OrdinalIgnoreCase))
                {
                    list.Add(cleanPath);
                }
                try
                {
                    string dir = Path.GetDirectoryName(cleanPath);
                    if (!string.IsNullOrWhiteSpace(dir))
                    {
                        list.Add(Path.Combine(dir, "codex.exe"));
                        list.Add(Path.Combine(dir, "resources", "codex.exe"));
                    }
                }
                catch { }
            }

            return list;
        }

        private static void AddOpenAiNodeScopeCandidates(string scopeRoot, Action<string> addCandidate)
        {
            if (string.IsNullOrWhiteSpace(scopeRoot) || !Directory.Exists(scopeRoot)) return;
            try
            {
                string[] pkgDirs = Directory.GetDirectories(scopeRoot, "codex*");
                for (int i = 0; i < pkgDirs.Length; i++)
                {
                    string folderName = Path.GetFileName(pkgDirs[i]) ?? string.Empty;
                    if (folderName.StartsWith(".", StringComparison.Ordinal)) continue;
                    try
                    {
                        string[] exes = Directory.GetFiles(pkgDirs[i], "codex.exe", SearchOption.AllDirectories);
                        for (int j = 0; j < exes.Length; j++)
                        {
                            addCandidate(exes[j]);
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        public static int CompareCodexCliVersions(string verA, string verB)
        {
            int[] coreA;
            string preA;
            bool okA = TryParseSemVerFromOutput(verA, out coreA, out preA);

            int[] coreB;
            string preB;
            bool okB = TryParseSemVerFromOutput(verB, out coreB, out preB);

            if (!okA && !okB) return 0;
            if (okA && !okB) return 1;
            if (!okA && okB) return -1;

            for (int i = 0; i < 3; i++)
            {
                if (coreA[i] != coreB[i])
                {
                    return coreA[i].CompareTo(coreB[i]);
                }
            }

            bool hasPreA = !string.IsNullOrEmpty(preA);
            bool hasPreB = !string.IsNullOrEmpty(preB);
            if (!hasPreA && !hasPreB) return 0;
            // SemVer 2.0: 正式版高于同版本号的预发布版 (0.179.0 > 0.179.0-alpha.5.1)
            if (!hasPreA && hasPreB) return 1;
            if (hasPreA && !hasPreB) return -1;

            string[] segsA = preA.Split('.');
            string[] segsB = preB.Split('.');
            int minLen = Math.Min(segsA.Length, segsB.Length);
            for (int i = 0; i < minLen; i++)
            {
                int na;
                int nb;
                bool isNumA = int.TryParse(segsA[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out na);
                bool isNumB = int.TryParse(segsB[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out nb);
                if (isNumA && isNumB)
                {
                    if (na != nb) return na.CompareTo(nb);
                }
                else
                {
                    int sc = string.Compare(segsA[i], segsB[i], StringComparison.OrdinalIgnoreCase);
                    if (sc != 0) return sc;
                }
            }
            return segsA.Length.CompareTo(segsB.Length);
        }

        private static bool TryParseSemVerFromOutput(string raw, out int[] core, out string prerelease)
        {
            core = new int[] { 0, 0, 0 };
            prerelease = string.Empty;
            if (string.IsNullOrWhiteSpace(raw)) return false;

            Match m = Regex.Match(raw, @"(\d+)\.(\d+)\.(\d+)(?:-([0-9A-Za-z\.-]+))?");
            if (!m.Success) return false;

            int major;
            int minor;
            int patch;
            if (!int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out major)) return false;
            if (!int.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out minor)) return false;
            if (!int.TryParse(m.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out patch)) return false;

            core = new int[] { major, minor, patch };
            prerelease = m.Groups[4].Success ? m.Groups[4].Value.Trim() : string.Empty;
            return true;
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

        public static string GetFreshMergedPathEnv()
        {
            List<string> dirs = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            Action<string> appendPathBlock = delegate(string block)
            {
                if (string.IsNullOrWhiteSpace(block)) return;
                string[] parts = block.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++)
                {
                    string clean = parts[i].Trim().Trim('"');
                    if (clean.Length > 0 && seen.Add(clean))
                    {
                        dirs.Add(clean);
                    }
                }
            };

            try { appendPathBlock(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Process)); } catch { }
            try { appendPathBlock(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User)); } catch { }
            try { appendPathBlock(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine)); } catch { }

            try
            {
                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                if (!string.IsNullOrWhiteSpace(pf))
                {
                    string nodeDir = Path.Combine(pf, "nodejs");
                    if (Directory.Exists(nodeDir) && seen.Add(nodeDir)) dirs.Add(nodeDir);
                }
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (!string.IsNullOrWhiteSpace(appData))
                {
                    string npmDir = Path.Combine(appData, "npm");
                    if (Directory.Exists(npmDir) && seen.Add(npmDir)) dirs.Add(npmDir);
                }
            }
            catch { }

            return string.Join(";", dirs.ToArray());
        }

        private static List<string> FindAllInPath(string fileName, string pathEnv)
        {
            List<string> matches = new List<string>();
            if (string.IsNullOrWhiteSpace(fileName)) return matches;
            if (Path.IsPathRooted(fileName))
            {
                if (File.Exists(fileName) && !IsWindowsStoreStub(fileName))
                {
                    matches.Add(fileName);
                }
                return matches;
            }
            string effectivePath = !string.IsNullOrWhiteSpace(pathEnv)
                ? pathEnv
                : (Environment.GetEnvironmentVariable("PATH") ?? string.Empty);

            foreach (string dir in effectivePath.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    string cleanDir = dir.Trim().Trim('"');
                    if (cleanDir.Length == 0) continue;
                    string full = Path.Combine(cleanDir, fileName);
                    if (File.Exists(full) && !IsWindowsStoreStub(full))
                    {
                        matches.Add(full);
                    }
                }
                catch { }
            }
            return matches;
        }

        /// <summary>
        /// 构建支持中国大陆免代理直连 + 多级自动回退的 Codex 安装脚本：
        /// 1) 若本机装有 Node.js / npm，优先走国内 npmmirror 高速镜像安装 @openai/codex；
        /// 2) 若无 Node.js 或安装失败，直接从国内 npmmirror 拉取 OpenAI 官方签名的 Windows 原生包并校验 SHA-1 解压至 %LOCALAPPDATA%\OpenAI\Codex\bin；
        /// 3) 若国内镜像不可达，自动回退 OpenAI 官方 chatgpt.com 安装脚本与系统 winget。
        /// </summary>
        public static string BuildResilientInstallScript()
        {
            string[] lines = new string[]
            {
                "$ErrorActionPreference = 'Stop'",
                "[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12",
                "$Host.UI.RawUI.WindowTitle = '龙虾助手 · 一键安装官方 OpenAI Codex'",
                "Write-Host '=========================================================' -ForegroundColor Cyan",
                "Write-Host '  龙虾助手 · 正在为您安装官方 OpenAI Codex CLI 内核' -ForegroundColor Cyan",
                "Write-Host '=========================================================' -ForegroundColor Cyan",
                "",
                "# 实时合并最新系统与用户 PATH，确保刚安装的 Node/工具立即可见",
                "$mergedDirs = New-Object System.Collections.Generic.List[string]",
                "$seenDirs = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)",
                "foreach ($scope in @('Process', 'User', 'Machine')) {",
                "    $raw = [Environment]::GetEnvironmentVariable('PATH', $scope)",
                "    if ($raw) {",
                "        foreach ($p in ($raw -split ';')) {",
                "            $c = ($p + '').Trim().Trim('\"')",
                "            if ($c -and $seenDirs.Add($c)) { $mergedDirs.Add($c) }",
                "        }",
                "    }",
                "}",
                "foreach ($extra in @(\"$env:ProgramFiles\\nodejs\", \"${env:ProgramFiles(x86)}\\nodejs\", \"$env:APPDATA\\npm\", \"$env:USERPROFILE\\.volta\\bin\", \"$env:LOCALAPPDATA\\Volta\\bin\")) {",
                "    if ($extra -and (Test-Path -LiteralPath $extra) -and $seenDirs.Add($extra)) { $mergedDirs.Add($extra) }",
                "}",
                "$env:PATH = ($mergedDirs -join ';')",
                "",
                "# 方案 1：若本机已有 Node.js / npm，优先走国内 npmmirror 镜像全局安装",
                "$npmCmd = Get-Command npm.cmd -ErrorAction SilentlyContinue",
                "if (-not $npmCmd) { $npmCmd = Get-Command npm -ErrorAction SilentlyContinue }",
                "if ($npmCmd) {",
                "    try {",
                "        Write-Host ''",
                "        Write-Host '[1/3] 检测到本机已安装 Node.js，正在通过国内高速镜像 (npmmirror) 安装 @openai/codex...' -ForegroundColor Cyan",
                "        & $npmCmd.Source install -g '@openai/codex@latest' --registry=https://registry.npmmirror.com --no-audit --no-fund",
                "        if ($LASTEXITCODE -eq 0) {",
                "            Write-Host ''",
                "            Write-Host '[完成] Codex CLI 已通过国内镜像安装成功！窗口即将自动关闭...' -ForegroundColor Green",
                "            Start-Sleep -Seconds 2",
                "            exit 0",
                "        }",
                "    } catch {",
                "        Write-Host ('[提示] npm 镜像安装未完成，自动切换原生包直装：' + $_.Exception.Message) -ForegroundColor Yellow",
                "    }",
                "}",
                "",
                "# 方案 2：免 Node.js / 免代理，直接从国内 npmmirror 下载官方原生 Windows 二进制包并校验 SHA-1",
                "$tarExe = Join-Path $env:SystemRoot 'System32\\tar.exe'",
                "if (Test-Path -LiteralPath $tarExe) {",
                "    $tmpTgz = $null",
                "    $tmpExtract = $null",
                "    try {",
                "        Write-Host ''",
                "        Write-Host '[2/3] 正在连接国内高速镜像直装官方 Codex 原生内核（无需 Node.js 与代理）...' -ForegroundColor Cyan",
                "        $isArm64 = ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') -or ($env:PROCESSOR_ARCHITEW6432 -eq 'ARM64')",
                "        $plat = if ($isArm64) { 'win32-arm64' } else { 'win32-x64' }",
                "        $latestMeta = Invoke-RestMethod -Uri 'https://registry.npmmirror.com/@openai/codex/latest' -TimeoutSec 15",
                "        $ver = ($latestMeta.version + '').Trim()",
                "        if (-not $ver) { throw '未能获取最新版本号' }",
                "        $optKey = '@openai/codex-' + $plat",
                "        $platVer = $ver + '-' + $plat",
                "        if ($latestMeta.optionalDependencies -and $latestMeta.optionalDependencies.$optKey) {",
                "            $aliasVal = ($latestMeta.optionalDependencies.$optKey + '').Trim()",
                "            if ($aliasVal.StartsWith('npm:@openai/codex@')) {",
                "                $platVer = $aliasVal.Substring('npm:@openai/codex@'.Length)",
                "            }",
                "        }",
                "        $platMeta = Invoke-RestMethod -Uri ('https://registry.npmmirror.com/@openai/codex/' + $platVer) -TimeoutSec 15",
                "        $tarUrl = ($platMeta.dist.tarball + '').Trim()",
                "        $expectedSha1 = ($platMeta.dist.shasum + '').Trim().ToLowerInvariant()",
                "        if (-not $tarUrl) { throw '未获取到原生安装包下载地址' }",
                "",
                "        $guid = [Guid]::NewGuid().ToString('N')",
                "        $tmpTgz = Join-Path ([System.IO.Path]::GetTempPath()) ('codex-native-' + $guid + '.tgz')",
                "        $tmpExtract = Join-Path ([System.IO.Path]::GetTempPath()) ('codex-extract-' + $guid)",
                "        New-Item -ItemType Directory -Path $tmpExtract -Force | Out-Null",
                "",
                "        Write-Host ('      正在高速下载 Codex v' + $ver + ' (' + $plat + ')，请稍候...') -ForegroundColor Gray",
                "        $req = [System.Net.HttpWebRequest]::Create($tarUrl)",
                "        $req.Timeout = 30000",
                "        $req.ReadWriteTimeout = 60000",
                "        $req.AutomaticDecompression = [System.Net.DecompressionMethods]::None",
                "        $resp = $req.GetResponse()",
                "        try {",
                "            $totalBytes = $resp.ContentLength",
                "            $inStream = $resp.GetResponseStream()",
                "            $outStream = [System.IO.File]::Create($tmpTgz)",
                "            try {",
                "                $buf = New-Object byte[] 65536",
                "                $downloaded = 0L",
                "                $lastPct = -10",
                "                while (($read = $inStream.Read($buf, 0, $buf.Length)) -gt 0) {",
                "                    $outStream.Write($buf, 0, $read)",
                "                    $downloaded += $read",
                "                    if ($totalBytes -gt 0) {",
                "                        $pct = [int](($downloaded * 100) / $totalBytes)",
                "                        if ($pct -ge ($lastPct + 10)) {",
                "                            $lastPct = $pct",
                "                            $mb = [Math]::Round($downloaded / 1MB, 1)",
                "                            $totalMb = [Math]::Round($totalBytes / 1MB, 1)",
                "                            Write-Progress -Activity ('下载 OpenAI Codex v' + $ver) -Status ($mb.ToString() + ' MB / ' + $totalMb.ToString() + ' MB') -PercentComplete $pct",
                "                        }",
                "                    }",
                "                }",
                "                Write-Progress -Activity ('下载 OpenAI Codex v' + $ver) -Completed",
                "            } finally {",
                "                $outStream.Dispose()",
                "                $inStream.Dispose()",
                "            }",
                "        } finally {",
                "            $resp.Close()",
                "        }",
                "",
                "        if ($expectedSha1) {",
                "            $actualSha1 = (Get-FileHash -LiteralPath $tmpTgz -Algorithm SHA1).Hash.ToLowerInvariant()",
                "            if ($actualSha1 -ne $expectedSha1) {",
                "                throw ('安装包 SHA-1 完整性校验失败 (' + $actualSha1 + ' != ' + $expectedSha1 + ')')",
                "            }",
                "        }",
                "",
                "        Write-Host '      校验通过，正在解压原生组件...' -ForegroundColor Gray",
                "        & $tarExe -xzf $tmpTgz -C $tmpExtract",
                "        if ($LASTEXITCODE -ne 0) { throw 'tar 解压返回非零状态码' }",
                "",
                "        $vendorRoot = Join-Path $tmpExtract 'package\\vendor'",
                "        $foundExes = Get-ChildItem -LiteralPath $vendorRoot -Recurse -Filter '*.exe' -File -ErrorAction Stop",
                "        $mainCodex = $foundExes | Where-Object { $_.Name -ieq 'codex.exe' } | Select-Object -First 1",
                "        if (-not $mainCodex) { throw '解压包中未找到 codex.exe' }",
                "",
                "        $destDir = Join-Path $env:LOCALAPPDATA ('OpenAI\\Codex\\bin\\v' + $ver)",
                "        New-Item -ItemType Directory -Path $destDir -Force | Out-Null",
                "        foreach ($exeFile in $foundExes) {",
                "            Copy-Item -LiteralPath $exeFile.FullName -Destination (Join-Path $destDir $exeFile.Name) -Force",
                "        }",
                "",
                "        $targetCodex = Join-Path $destDir 'codex.exe'",
                "        $verOut = & $targetCodex --version 2>&1",
                "        if ($LASTEXITCODE -ne 0) { throw 'codex.exe 启动自检未通过' }",
                "",
                "        try {",
                "            $userPath = [Environment]::GetEnvironmentVariable('PATH', 'User') + ''",
                "            $uParts = New-Object System.Collections.Generic.List[string]",
                "            foreach ($seg in ($userPath -split ';')) {",
                "                $s = $seg.Trim()",
                "                if ($s -and ($s -notlike '*\\OpenAI\\Codex\\bin\\v*')) { $uParts.Add($s) }",
                "            }",
                "            $uParts.Add($destDir)",
                "            [Environment]::SetEnvironmentVariable('PATH', ($uParts -join ';'), 'User')",
                "        } catch { }",
                "",
                "        Write-Host ''",
                "        Write-Host ('[完成] 官方 Codex 原生内核 (' + ($verOut | Select-Object -First 1) + ') 安装成功！') -ForegroundColor Green",
                "        Start-Sleep -Seconds 2",
                "        exit 0",
                "    } catch {",
                "        Write-Host ('[提示] 国内镜像直装遇到异常，正在尝试官方源回退：' + $_.Exception.Message) -ForegroundColor Yellow",
                "    } finally {",
                "        if ($tmpTgz -and (Test-Path -LiteralPath $tmpTgz)) { Remove-Item -LiteralPath $tmpTgz -Force -ErrorAction SilentlyContinue }",
                "        if ($tmpExtract -and (Test-Path -LiteralPath $tmpExtract)) { Remove-Item -LiteralPath $tmpExtract -Recurse -Force -ErrorAction SilentlyContinue }",
                "    }",
                "}",
                "",
                "# 方案 3：回退 OpenAI 官方安装脚本与系统 Winget",
                "try {",
                "    Write-Host ''",
                "    Write-Host '[3/3] 正在尝试连接 OpenAI 官方安装脚本 (chatgpt.com/codex/install.ps1)...' -ForegroundColor Cyan",
                "    $env:CODEX_NON_INTERACTIVE = '1'",
                "    $officialScript = Invoke-RestMethod -Uri 'https://chatgpt.com/codex/install.ps1' -TimeoutSec 18",
                "    if ($officialScript) {",
                "        Invoke-Expression $officialScript",
                "        exit 0",
                "    }",
                "} catch {",
                "    Write-Host ('[提示] 连接 chatgpt.com 失败：' + $_.Exception.Message) -ForegroundColor Yellow",
                "}",
                "",
                "$wingetCmd = Get-Command winget.exe -ErrorAction SilentlyContinue",
                "if ($wingetCmd) {",
                "    try {",
                "        Write-Host '正在尝试通过系统 Winget 安装 OpenAI.Codex...' -ForegroundColor Cyan",
                "        & $wingetCmd.Source install --id OpenAI.Codex --source winget --accept-package-agreements --accept-source-agreements",
                "        if ($LASTEXITCODE -eq 0) { exit 0 }",
                "    } catch { }",
                "}",
                "",
                "Write-Host ''",
                "Write-Host '[未完成] 所有自动安装通道均未能完成下载，请检查当前网络连接；或者打开系统自带 Microsoft Store（微软商店）搜索安装 ChatGPT 桌面端后再点龙虾助手左下角刷新按钮。' -ForegroundColor Red",
                "Read-Host '按回车键关闭此安装窗口'"
            };
            return string.Join("\r\n", lines);
        }

        public static string WriteTemporaryInstallScript()
        {
            string scriptPath = Path.Combine(
                Path.GetTempPath(),
                "codexswitcher-install-" + Guid.NewGuid().ToString("N") + ".ps1");
            // Windows PowerShell 5.1 要求包含中文的 .ps1 脚本带有 UTF-8 BOM 头
            File.WriteAllText(scriptPath, BuildResilientInstallScript(), new UTF8Encoding(true));
            return scriptPath;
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
                psi.EnvironmentVariables["PATH"] = GetFreshMergedPathEnv();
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
