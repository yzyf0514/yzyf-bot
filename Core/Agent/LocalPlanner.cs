using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using YzyfBot;

namespace YzyfBot.Core.Agent
{
    /// <summary>
    /// 嵌入式智能体（无需 AI 配置）：纯关键词/规则 NLU + 任务拆解。
    /// 面向配置低的机器：零 ML 依赖、零额外进程，Win7 上轻量运行。
    /// 能理解"列出C盘文件并告诉我是哪个最大"这类复合指令：
    /// 拆成「列目录 → 找最大文件 → 总结」多步执行，全程通过 events 展示思维链。
    /// </summary>
    public class LocalPlanner
    {
        private readonly AgentLoop _agent;

        public LocalPlanner(AgentLoop agent)
        {
            _agent = agent;
        }

        public async Task<string> PlanAsync(string userMessage, Action<AgentLoop.AgentEvent> events)
        {
            var plan = Decompose(userMessage);
            if (plan.Count == 0)
            {
                // 规则未命中 → 判定是否“怎么做”类任务：自动联网学习、拼装、执行、纠错
                if (LooksLikeHowTo(userMessage))
                    return await ResearchAndBuildAsync(userMessage, events);
                events?.Invoke(new AgentLoop.AgentEvent { Kind = "thinking", Text = "未识别出可执行意图" });
                return ExplainCapabilities();
            }

            var trace = new StringBuilder();
            trace.AppendLine("【本地智能体】拆解任务：" + plan.Count + " 步");
            foreach (var step in plan) trace.AppendLine("  " + step);
            events?.Invoke(new AgentLoop.AgentEvent { Kind = "thinking", Text = trace.ToString() });

            var results = new List<string>();
            foreach (var step in plan)
            {
                events?.Invoke(new AgentLoop.AgentEvent { Kind = "thinking", Text = "执行第 " + (results.Count + 1) + " 步：" + step });
                var outcome = await StepToToolAsync(step, results, events);
                results.Add(outcome);
            }
            var summary = Summarize(results);
            events?.Invoke(new AgentLoop.AgentEvent { Kind = "thinking", Text = "任务完成" });
            return summary;
        }

        // ── 任务拆解：组合指令按连接词切分，每段指派一个工具步骤 ──
        private List<string> Decompose(string msg)
        {
            var steps = new List<string>();
            if (string.IsNullOrWhiteSpace(msg)) return steps;

            // 连接词切分（中文 + 英文）——注意不按单空格切，会把"执行 ipconfig"切成碎片
            var segments = msg.Split(new[] { "然后", "并且", "接着", "之后", "接下来", "最后", "再 ", "；", ";", "，", ",", "。", "." }, StringSplitOptions.RemoveEmptyEntries);

            foreach (var seg in segments)
            {
                var tool = MatchIntent(seg);
                if (tool != null) steps.Add(tool);
            }

            // "哪个最大/最大文件/最多"类追问：在列表步骤后追加分析步
            if (steps.Count > 0 && (msg.Contains("最大") || msg.Contains("最多") || msg.Contains("Minimal") || msg.Contains("biggest")))
                steps.Add("analyze-largest");
            // 一次性指令（无连接词）也可能本身就是多任务，如"列出C盘和D盘"
            if (steps.Count == 0)
            {
                // 兜底：尝试按盘符/路径批量匹配
                var pathHits = System.Text.RegularExpressions.Regex.Matches(msg, @"([A-Za-z]:\\[^\s,，。;；]+)");
                if (pathHits.Count >= 2)
                {
                    foreach (System.Text.RegularExpressions.Match m in pathHits)
                        steps.Add("list-dir:" + m.Value);
                }
            }
            // 去重相邻同名步骤
            var deduped = new List<string>();
            foreach (var s in steps) if (deduped.Count == 0 || deduped[deduped.Count - 1] != s) deduped.Add(s);
            return deduped;
        }

        // ── 意图匹配：返回步骤描述字符串（list-dir:path / tool:args…） ──
        private string MatchIntent(string seg)
        {
            var s = seg.Trim();
            if (s.Length == 0) return null;

            var listHit = s.Contains("列出") || s.Contains("查看") || s.Contains("浏览") || s.Contains("list") || s.Contains("show") || s.Contains("browse");
            var readHit = s.Contains("读取") || s.Contains("读一下") || s.Contains("read file");
            var writeHit = s.Contains("写入") || s.Contains("保存到") || s.Contains("write");
            var runHit = s.Contains("执行") || s.Contains("运行") || s.Contains("run ") || s.Contains("do ");
            var sysHit = s.Contains("系统信息") || s.Contains("内存") || s.Contains("uptime") || s.Contains("cpu");
            var procHit = s.Contains("进程") || s.Contains("process");
            var shotHit = s.Contains("截图") || s.Contains("screenshot");
            var openHit = s.Contains("打开") || s.Contains("启动") || s.Contains("open ") || s.Contains("launch");
            var remHit = s.Contains("记住") || s.Contains("记住我") || s.Contains("remember") || s.Contains("我喜欢") || s.Contains("偏好");
            var searchHit = s.Contains("搜索") || s.Contains("搜一下") || s.Contains("查一下") || s.Contains("查查") || s.Contains("search") || s.Contains("google") || s.Contains("百度");

            if (searchHit)
            {
                // 去掉前缀词，剩下的当查询词
                var q = s;
                foreach (var prefix in new[] { "帮我搜索", "搜索", "搜一下", "查一下", "查查", "search ", "google ", "百度一下" })
                    if (q.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { q = q.Substring(prefix.Length); break; }
                return q.Length > 0 ? "search-web:" + q : null;
            }
            if (listHit || readHit || procHit || shotHit || openHit) return IntentToStep(seg, s, listHit, readHit, procHit, shotHit, openHit);
            if (writeHit) return IntentToWriteStep(s);
            if (runHit) return IntentToRunStep(s);
            if (sysHit) return "system-info";
            if (remHit) return IntentToRemember(s);
            return null;
        }

        private string IntentToStep(string seg, string s, bool listHit, bool readHit, bool procHit, bool shotHit, bool openHit)
        {
            if (procHit)
            {
                var p = System.Text.RegularExpressions.Regex.Match(s, @"(?:进程|process)(?:列表)?|列出.{0,12}(进程|process)");
                return "list-processes";
            }
            if (shotHit) return "take-screenshot";
            if (openHit)
            {
                var m = System.Text.RegularExpressions.Regex.Match(s, @"(?:打开|启动|open|launch)\s*([\w.\-]+(?:\.exe)?)|([\w.\-]+(?:\.exe)?)");
                var app = m.Success ? (m.Groups[1].Value.Length > 0 ? m.Groups[1].Value : m.Groups[2].Value) : "explorer";
                return "open-app:" + app;
            }
            if (readHit)
            {
                var m = System.Text.RegularExpressions.Regex.Match(seg, @"([A-Za-z]:\\[\w.\\\- ]+\.[A-Za-z]{1,4})");
                return m.Success ? "read-file:" + m.Groups[1].Value : "read-file";
            }
            if (listHit)
            {
                var m = System.Text.RegularExpressions.Regex.Match(seg, @"([A-Za-z]:\\[\w.\\\- ]*)");
                return m.Success ? "list-dir:" + m.Groups[1].Value + (System.IO.Directory.Exists(m.Groups[1].Value) ? "" : "?") : "list-dir";
            }
            return null;
        }

        private string IntentToWriteStep(string s)
        {
            var m = System.Text.RegularExpressions.Regex.Match(s, @"(?:写入|保存到|write)[^\s]*([A-Za-z]:\\[\w.\\\- ]+\.[A-Za-z]{1,4})");
            if (m.Success) return "write-file:" + m.Groups[1].Value;
            var m2 = System.Text.RegularExpressions.Regex.Match(s, @"([A-Za-z]:\\[\w.\\\- ]+\.[A-Za-z]{1,4})");
            return m2.Success ? "write-file:" + m2.Groups[1].Value : null;
        }

        private string IntentToRunStep(string s)
        {
            // 剥掉前缀词，尽量保留原始命令体
            var cmd = s;
            foreach (var prefix in new[] { "帮我执行", "执行", "运行", "please run ", "run ", "do " })
                if (cmd.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { cmd = cmd.Substring(prefix.Length); break; }
            return cmd.Length > 0 ? "run-cmd:" + cmd : null;
        }

        private string IntentToRemember(string s)
        {
            var note = s;
            foreach (var prefix in new[] { "记住", "记住我", "remember ", "我喜欢", "my preference is " })
                if (note.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { note = note.Substring(prefix.Length); break; }
            return note.Length > 0 ? "remember:" + note : null;
        }

        // ── 步骤 → 工具调用 ──
        private async Task<string> StepToToolAsync(string step, List<string> priorResults, Action<AgentLoop.AgentEvent> events)
        {
            var parts = step.Split(new[] { ':' }, 2);
            var kind = parts[0];
            var arg = parts.Length > 1 ? parts[1] : "";

            switch (kind)
            {
                case "list-dir":
                    var path = arg.Length > 0 ? arg : @"C:\";
                    events?.Invoke(new AgentLoop.AgentEvent { Kind = "tool_call", ToolName = "list_files", Text = "path=" + path });
                    return await RunToolSafeAsync("list_files", ("{\"path\":\"" + Escape(path) + "\"}"), events);
                case "read-file":
                    events?.Invoke(new AgentLoop.AgentEvent { Kind = "tool_call", ToolName = "read_file", Text = "path=" + arg });
                    return await RunToolSafeAsync("read_file", ("{\"path\":\"" + Escape(arg) + "\"}"), events);
                case "write-file":
                    // 内容取自之前步骤的结果或提示用户补充（本地模式无模型补全能力）
                    var content = priorResults.Count > 0 ? priorResults[0] : "";
                    events?.Invoke(new AgentLoop.AgentEvent { Kind = "tool_call", ToolName = "write_file", Text = "path=" + arg });
                    return await RunToolSafeAsync("write_file", ("{\"path\":\"" + Escape(arg) + "\",\"content\":\"" + Escape(content) + "\"}"), events);
                case "run-cmd":
                    events?.Invoke(new AgentLoop.AgentEvent { Kind = "tool_call", ToolName = "run_command", Text = "command=" + arg });
                    return await RunToolSafeAsync("run_command", ("{\"command\":\"" + Escape(arg) + "\",\"language\":\"cmd\"}"), events);
                case "system-info":
                    events?.Invoke(new AgentLoop.AgentEvent { Kind = "tool_call", ToolName = "system_info", Text = "" });
                    return await RunToolSafeAsync("system_info", "{}", events);
                case "list-processes":
                    events?.Invoke(new AgentLoop.AgentEvent { Kind = "tool_call", ToolName = "list_processes", Text = "" });
                    return await RunToolSafeAsync("list_processes", "{}", events);
                case "take-screenshot":
                    events?.Invoke(new AgentLoop.AgentEvent { Kind = "tool_call", ToolName = "take_screenshot", Text = "" });
                    return await RunToolSafeAsync("take_screenshot", "{}", events);
                case "open-app":
                    events?.Invoke(new AgentLoop.AgentEvent { Kind = "tool_call", ToolName = "open_app", Text = "name=" + arg });
                    return await RunToolSafeAsync("open_app", ("{\"name\":\"" + Escape(ResolveAppName(arg)) + "\"}"), events);
                case "search-web":
                    events?.Invoke(new AgentLoop.AgentEvent { Kind = "tool_call", ToolName = "search_web", Text = "query=" + arg });
                    var hit = await AgentLoop.SearchWebPublic(arg);
                    events?.Invoke(new AgentLoop.AgentEvent { Kind = "tool_result", ToolName = "search_web", Text = hit.Length > 300 ? hit.Substring(0, 300) + "…" : hit });
                    return hit;
                case "remember":
                    if (App.Memory != null) App.Memory.SetPreference("local_planner_note", arg);
                    return "已记住：" + arg;
                case "analyze-largest":
                    return await AnalyzeLargestAsync(priorResults);
                default:
                    return "未知步骤：" + step;
            }
        }

        /// <summary>从目录列表结果里找出最大文件（纯文本解析，不依赖模型）</summary>
        private static async Task<string> AnalyzeLargestAsync(List<string> priorResults)
        {
            foreach (var r in priorResults)
            {
                if (string.IsNullOrEmpty(r)) continue;
                long maxBytes = -1;
                string maxName = "";
                string maxLine = "";
                foreach (var line in r.Split('\n'))
                {
                    var m = System.Text.RegularExpressions.Regex.Match(line, @"^(?!\[DIR\])(.+?) \((\d+(?:\.\d+)?) (B|KB|MB|GB)\)$");
                    if (!m.Success) continue;
                    var size = ParseSize(m.Groups[2].Value, m.Groups[3].Value);
                    if (size > maxBytes) { maxBytes = size; maxName = m.Groups[1].Value; maxLine = line; }
                }
                if (maxBytes >= 0)
                    return "最大的文件是 " + maxName + "（" + maxLine.Substring(maxLine.IndexOf('(')) + "）";
            }
            return "没有可用于分析的结果";
        }

        private static long ParseSize(string num, string unit)
        {
            var v = double.Parse(num);
            return unit == "KB" ? (long)(v * 1024) : unit == "MB" ? (long)(v * 1048576) : unit == "GB" ? (long)(v * 1073741824) : (long)v;
        }

        private async Task<string> RunToolSafeAsync(string name, string argsJson, Action<AgentLoop.AgentEvent> events)
        {
            try
            {
                var result = await _agent.RunToolAsync(name, JsonDocument.Parse(argsJson).RootElement);
                events?.Invoke(new AgentLoop.AgentEvent { Kind = "tool_result", ToolName = name, Text = (result.Length > 300 ? result.Substring(0, 300) + "…" : result) });
                return result;
            }
            catch (Exception ex)
            {
                events?.Invoke(new AgentLoop.AgentEvent { Kind = "tool_result", ToolName = name, Text = "工具异常: " + ex.Message });
                return "工具异常: " + ex.Message;
            }
        }

        private static string Summarize(List<string> results)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < results.Count; i++)
            {
                sb.Append("第 ").Append(i + 1).Append(" 步结果：").Append(results[i]).Append('\n');
            }
            return sb.ToString().TrimEnd();
        }

        /// <summary>“怎么做”类任务判定：规则未命中但属于可自动查证生成的任务</summary>
        private static bool LooksLikeHowTo(string msg)
        {
            if (string.IsNullOrWhiteSpace(msg)) return false;
            var k = msg.ToLower();
            return k.Contains("怎么做") || k.Contains("如何") || k.Contains("写个脚本") || k.Contains("写一个脚本")
                || k.Contains("写个程序") || k.Contains("写一个程序") || k.Contains("帮我写")
                || k.Contains("写代码") || k.Contains("生成脚本") || k.Contains("做个脚本")
                || k.Contains("批量") || k.Contains("自动重命名") || k.Contains("自动整理")
                || k.Contains("归档") || k.Contains("how to") || k.Contains("write a script")
                || k.Contains("write me a") || k.Contains("sort files") || k.Contains("rename files");
        }

        /// <summary>联网学习闭环：搜索 → 读页面 → 提取代码 → 写入 → 执行 → 报错带着错误再搜再修</summary>
        private async Task<string> ResearchAndBuildAsync(string msg, Action<AgentLoop.AgentEvent> events)
        {
            var scriptName = DeriveScriptName(msg);
            var scriptDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "YzyfBot", "scripts");
            var scriptPath = Path.Combine(scriptDir, scriptName);

            events?.Invoke(new AgentLoop.AgentEvent
            { Kind = "thinking", Text = "规则未命中，识别为“怎么做”类任务 → 开始联网学习…" });

            // 1) 搜索（技术限定词帮它命中教程而不是百科词条）
            var query = BuildResearchQuery(msg);
            events?.Invoke(new AgentLoop.AgentEvent { Kind = "thinking", Text = "搜索：" + query });
            var searchResult = await AgentLoop.SearchWebPublic(query);
            if (searchResult.StartsWith("搜索失败") || searchResult.Contains("没搜到"))
                return "联网学习失败（" + searchResult + "）。这类复杂任务要到 Settings 配置 AI 才能完成。";
            events?.Invoke(new AgentLoop.AgentEvent { Kind = "tool_result", ToolName = "search_web", Text = searchResult.Length > 300 ? searchResult.Substring(0, 300) + "…" : searchResult });

            // 2) 依次打开前几条结果，直到提取到可用代码（单页无代码块/被反爬时换页重试）
            //    注意：直接用 HttpClient 取原始 HTML——browse_web 的 ExtractText 会压平换行，
            //    破坏 ``` 代码围栏，导致提不出代码
            string pageText = "";
            string code = null;
            var links = FirstLinks(searchResult, 3);
            foreach (var link in links)
            {
                events?.Invoke(new AgentLoop.AgentEvent { Kind = "tool_call", ToolName = "browse_web", Text = "url=" + link });
                pageText = await FetchRawAsync(link);
                events?.Invoke(new AgentLoop.AgentEvent { Kind = "tool_result", ToolName = "browse_web", Text = pageText.Length > 300 ? pageText.Substring(0, 300) + "…" : pageText });
                if (string.IsNullOrWhiteSpace(pageText) || pageText.Contains("验证") || pageText.Contains("Just a moment") || pageText.Contains("Enable JavaScript"))
                    continue; // 被反爬，换下一条
                code = ExtractCode(pageText);
                if (!string.IsNullOrWhiteSpace(code) && HasCodeShape(code)) break; // 提取到真代码了
                code = null; // 太小/不像代码，换下一条
            }
            if (string.IsNullOrWhiteSpace(code) && !string.IsNullOrWhiteSpace(pageText))
                code = ExtractCode(pageText); // 最后兜底：能读的页面再抠一次
            if (string.IsNullOrWhiteSpace(code)) pageText = searchResult; // 全被拦就拿搜索摘要兜底
            if (string.IsNullOrWhiteSpace(code)) code = ExtractCode(searchResult);

            // 3) 写入脚本文件
            if (string.IsNullOrWhiteSpace(code))
                return "联网学习完成但没提取到可用代码。请换更具体的需求重试，或到 Settings 配置 AI。";
            Directory.CreateDirectory(scriptDir);
            events?.Invoke(new AgentLoop.AgentEvent { Kind = "tool_call", ToolName = "write_file", Text = "path=" + scriptPath });
            try { File.WriteAllText(scriptPath, code); }
            catch (Exception ex)
            {
                events?.Invoke(new AgentLoop.AgentEvent { Kind = "tool_result", ToolName = "write_file", Text = "写入失败: " + ex.Message });
                return "脚本写入失败：" + ex.Message;
            }
            events?.Invoke(new AgentLoop.AgentEvent { Kind = "tool_result", ToolName = "write_file", Text = "写入成功（" + code.Length + " 字符）" });

            // 4) 执行 + 自纠错（最多 2 轮带着错误重新搜索修补）
            for (var round = 0; round <= 2; round++)
            {
                var runCmd = "python \"" + scriptPath + "\"";
                events?.Invoke(new AgentLoop.AgentEvent { Kind = "tool_call", ToolName = "run_command", Text = "command=" + scriptName + "（第 " + (round + 1) + " 次）" });
                var exec = await _agent.RunToolAsync("run_command",
                    JsonDocument.Parse("{\"command\":\"" + Escape(runCmd) + "\",\"language\":\"cmd\"}").RootElement);
                events?.Invoke(new AgentLoop.AgentEvent { Kind = "tool_result", ToolName = "run_command", Text = exec.Length > 300 ? exec.Substring(0, 300) + "…" : exec });
                if (!exec.Contains("[STDERR]") && exec.Length > 0)
                    return "✅ 已完成：脚本已联网学习生成并执行成功。\n位置: " + scriptPath + "\n输出:\n" + exec;
                if (round == 2) return "脚本已生成（" + scriptPath + "），但执行仍有报错（联网方案在你的机器上不完全适用）：\n" + exec;
                // 带着错误重新学习修补
                var errSnippet = ExtractErrorSnippet(exec);
                events?.Invoke(new AgentLoop.AgentEvent { Kind = "thinking", Text = "执行报错，带着错误重新搜索学习…" + errSnippet });
                var fixSearch = await AgentLoop.SearchWebPublic(query + " python error " + errSnippet);
                var fixLink = FirstLink(fixSearch);
                var fixPage = fixLink != null
                    ? await FetchRawAsync(fixLink)
                    : fixSearch;
                var fixedCode = ExtractCode(fixPage) ?? code;
                if (fixedCode == code) break; // 没学到新东西就别再空转
                try { File.WriteAllText(scriptPath, fixedCode); } catch { }
            }
            return "处理完毕，详见对话区的执行记录。";
        }

        private static string BuildResearchQuery(string msg)
        {
            var k = System.Text.RegularExpressions.Regex.Replace(msg, @"\s+", " ").Trim();
            foreach (var prefix in new[] { "帮我写一个脚本：", "帮我写一个脚本", "帮我写个脚本：", "帮我写个脚本",
                "写一个脚本：", "写个脚本：", "写一个程序：", "写个程序：", "帮我写：", "帮我写一下：" })
                if (k.StartsWith(prefix)) { k = k.Substring(prefix.Length); break; }
            k = System.Text.RegularExpressions.Regex.Replace(k, "^[:：、\\s]+", "");
            if (k.Length == 0) k = msg;
            // 中文查询易命中百科/词典；按领域词典翻译成英文技术查询，命中率显著更高
            var en = TranslateToEnglishQuery(k);
            if (!string.IsNullOrEmpty(en)) return "python " + en + " example code";
            return k + " python 脚本 代码示例";
        }

        /// <summary>领域词典翻译：把中文需求转成英文技术查询（模板式，无语义理解）</summary>
        private static string TranslateToEnglishQuery(string msg)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "重命名", "rename" }, { "批量", "batch" }, { "归档", "organize by date" }, { "整理", "organize" },
                { "按日期", "by date" }, { "按大小", "by size" }, { "按名称", "by name" }, { "统计", "statistics" },
                { "计算", "calculate" }, { "平均值", "average" }, { "求和", "sum" }, { "清理", "clean up" },
                { "删除", "delete" }, { "去重", "deduplicate" }, { "去空", "remove empty" }, { "压缩", "compress" },
                { "解压", "extract" }, { "转换", "convert" }, { "排序", "sort" }, { "合并", "merge" },
                { "拆分", "split" }, { "加水印", "add watermark" }, { "加密", "encrypt" }, { "解密", "decrypt" },
                { "定时", "scheduled" }, { "监控", "monitor" }, { "下载", "download" }, { "上传", "upload" },
                { "抓取", "scrape" }, { "合并成pdf", "merge to pdf" }, { "生成pdf", "generate pdf" },
                { "图片", "images" }, { "视频", "videos" }, { "音频", "audio" }, { "文件", "files" },
                { "文件夹", "folders" }, { "目录", "directory" }, { "csv", "csv" }, { "excel", "excel" },
                { "word", "word document" }, { "文本", "text" }, { "日志", "log" }, { "乱码", "encoding" },
                { "重名", "duplicate names" }, { "备份", "backup" }, { "恢复", "restore" },
            };
            var ordered = new List<string>();
            foreach (var kv in dict)
            {
                if (!msg.Contains(kv.Key)) continue;
                // 跳过与已有片段重叠的（如 "by date" ⊂ "organize by date"）
                var overlap = false;
                foreach (var o in ordered) if (o.Contains(kv.Value) || kv.Value.Contains(o)) { overlap = true; break; }
                if (!overlap) ordered.Add(kv.Value);
            }
            return ordered.Count > 0 ? string.Join(" ", ordered) : null;
        }

        /// <summary>取前 n 条结果链接（教程域优先，避开 python.org 这类非教程首页）</summary>
        private static List<string> FirstLinks(string searchResult, int n)
        {
            var links = new List<string>();
            if (string.IsNullOrEmpty(searchResult)) return links;
            var tutorialish = new[] { "runoob", "w3school", "tutorial", "tutorial", "cnblogs", "oschina",
                "zhihu", "csdn", "jianshu", "github", "stackoverflow", "geeksforgeeks", "pynote",
                "manong", "foofish", "feiyu" };
            var raw = new List<string>();
            foreach (System.Text.RegularExpressions.Match m in
                     System.Text.RegularExpressions.Regex.Matches(searchResult, @"https?://[^\s\n]+"))
            {
                var u = m.Value.TrimEnd('。', '.', '，', ',');
                if (!raw.Contains(u)) raw.Add(u);
            }
            // 教程域排前面
            foreach (var u in raw)
                if (tutorialish.Any(t => u.Contains(t)) && !links.Contains(u)) links.Add(u);
            foreach (var u in raw)
                if (!links.Contains(u)) links.Add(u);
            return links.Take(n).ToList();
        }

        private static string DeriveScriptName(string msg)
        {
            var safe = System.Text.RegularExpressions.Regex.Replace(msg, @"[^\w\u4e00-\u9fa5]", "");
            return (safe.Length > 0 ? safe : "task") + ".py";
        }

        private static string FirstLink(string searchResult)
        {
            if (string.IsNullOrEmpty(searchResult)) return null;
            var m = System.Text.RegularExpressions.Regex.Match(searchResult, @"(https?://[^\s\n]+)");
            return m.Success ? m.Groups[1].Value : null;
        }

        /// <summary>从页面文本提取代码块：优先任意围栏代码块</summary>
        /// <summary>直接取页面原始 HTML（保留代码围栏；browse_web 的文本化会压平换行破坏围栏）</summary>
        private static async System.Threading.Tasks.Task<string> FetchRawAsync(string url)
        {
            try
            {
                using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(20) };
                var bytes = await http.GetByteArrayAsync(url);
                // 页面编码探测：BOM > meta charset > UTF-8 兜底
                Encoding enc = Encoding.UTF8;
                if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) enc = Encoding.UTF8;
                else
                {
                    var head = Encoding.ASCII.GetString(bytes, 0, Math.Min(2048, bytes.Length));
                    var m = System.Text.RegularExpressions.Regex.Match(head, @"charset=[""']?([\w\-]+)");
                    if (m.Success)
                    {
                        var cs = m.Groups[1].Value.ToLower();
                        if (cs.Contains("gb") || cs.Contains("936")) enc = Encoding.GetEncoding(936);
                    }
                }
                return enc.GetString(bytes);
            }
            catch { return ""; }
        }

        /// <summary>代码形状校验：够长 + 有真实代码特征（过滤导航栏/pre 杂质块）</summary>
        private static bool HasCodeShape(string code)
        {
            if (string.IsNullOrWhiteSpace(code) || code.Length < 120) return false;
            var k = code.ToLower();
            return k.Contains("import ") || k.Contains("def ") || k.Contains("function")
                || k.Contains("class ") || k.Contains("for ") || k.Contains("while ")
                || k.Contains("if (") || k.Contains("if(") || k.Contains("os.") || k.Contains("print(")
                || k.Contains("#!/") || k.Contains(".csv") || k.Contains("csv.");
        }

        private static string ExtractCode(string pageText)
        {
            if (string.IsNullOrWhiteSpace(pageText)) return null;
            string best = null;
            // ① markdown 围栏块
            foreach (System.Text.RegularExpressions.Match m in
                     System.Text.RegularExpressions.Regex.Matches(pageText, @"```[\w]*\s*\r?\n(.*?)```", System.Text.RegularExpressions.RegexOptions.Singleline))
                if (m.Groups[1].Value.Trim().Length > 10 && (best == null || m.Groups[1].Value.Length > best.Length))
                    best = m.Groups[1].Value.Trim();
            if (best != null) return best;
            // ② <pre> 块（菜鸟教程这类站用 pre 而非围栏）
            foreach (System.Text.RegularExpressions.Match m in
                     System.Text.RegularExpressions.Regex.Matches(pageText, @"<pre[^>]*>(.*?)</pre>", System.Text.RegularExpressions.RegexOptions.Singleline))
            {
                var raw = m.Groups[1].Value;
                if (raw.Length < 40) continue;
                raw = System.Text.RegularExpressions.Regex.Replace(raw, @"<[^>]+>", "");
                raw = System.Net.WebUtility.HtmlDecode(raw).Trim();
                if (raw.Length > 10 && (best == null || raw.Length > best.Length)) best = raw;
            }
            return best;
        }

        private static string ExtractErrorSnippet(string execResult)
        {
            var m = System.Text.RegularExpressions.Regex.Match(execResult, @"\[STDERR\]\s*(.+)");
            if (m.Success)
            {
                var e = m.Groups[1].Value;
                return e.Length > 120 ? e.Substring(0, 120) : e;
            }
            var idx = execResult.IndexOf("找不到");
            return idx >= 0 ? execResult.Substring(idx, Math.Min(120, execResult.Length - idx)) : "unknown error";
        }

        private static string Escape(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");

        /// <summary>中文程序名 → 可执行名映射（本地智能体无模型补全能力）</summary>
        private static string ResolveAppName(string raw)
        {
            var name = (raw ?? "").Trim();
            if (name.Length == 0) return "explorer";
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return name;
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "记事本", "notepad" }, { "笔记本", "notepad" }, { "计算器", "calc" },
                { "cmd", "cmd" }, { "命令提示符", "cmd" }, { "资源管理器", "explorer" },
                { "任务管理器", "taskmgr" }, { "控制面板", "control" }, { "设置", "ms-settings" },
                { "画图", "mspaint" }, { "写字板", "write" }, { "截图工具", "snippingtool" },
            };
            foreach (var kv in map) if (name.Contains(kv.Key)) return kv.Value;
            // 纯 ASCII 名直接透传（Process.Start 可按文件名解析），否则补 .exe 再试
            foreach (var ch in name) if (ch > 127) return name + ".exe";
            return name;
        }

        /// <summary>无识别到意图时的能力说明（中文优先）</summary>
        private string ExplainCapabilities()
        {
            return "我（本地智能体，无需 AI）目前能拆解执行：\n" +
                "• 列目录/读文件/写入文件（说“列出C:\\Windows”或“读取D:\\a.txt”）\n" +
                "• 执行命令（说“执行 ipconfig /all”）\n" +
                "• 联网搜索查证（说“搜索 Python 日志模块用法”）\n" +
                "• 系统信息/进程列表/截图\n" +
                "• 打开程序（说“打开记事本”）\n" +
                "• 多步任务（说“列出C盘文件然后找出最大的”，“搜索X然后…”）\n" +
                "配置 AI 后我就能理解更自由的表达，并接入手绘式 GUI 接管与深推理。";
        }
    }
}
