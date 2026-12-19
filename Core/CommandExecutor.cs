using System;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;

namespace YzyfBot
{
    public class CommandExecutor
    {
        public async Task<ExecResult> ExecuteAsync(string command, string language, int timeoutSec)
        {
            return await Task.Run(() =>
            {
                var psi = new ProcessStartInfo
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };

                switch (language?.ToLower() ?? "cmd")
                {
                    case "python":
                        psi.FileName = "python";
                        psi.Arguments = "-c \"" + command.Replace("\"", "\\\"") + "\"";
                        break;
                    case "powershell":
                        psi.FileName = "powershell";
                        psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \"" + command.Replace("\"", "\\\"") + "\"";
                        break;
                    default:
                        psi.FileName = "cmd.exe";
                        psi.Arguments = "/C " + command;
                        break;
                }

                using var proc = new Process { StartInfo = psi };
                var stdout = new StringBuilder();
                var stderr = new StringBuilder();

                proc.OutputDataReceived += (s, e) => { if (e.Data != null) stdout.AppendLine(e.Data); };
                proc.ErrorDataReceived += (s, e) => { if (e.Data != null) stderr.AppendLine(e.Data); };

                try
                {
                    proc.Start();
                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();
                    var exited = proc.WaitForExit(timeoutSec * 1000);
                    if (!exited)
                    {
                        proc.Kill();
                        return new ExecResult { Stdout = stdout.ToString(), Stderr = "TIMEOUT: " + timeoutSec + "s", ExitCode = -1 };
                    }
                    return new ExecResult { Stdout = stdout.ToString(), Stderr = stderr.ToString(), ExitCode = proc.ExitCode };
                }
                catch (Exception ex)
                {
                    return new ExecResult { Stdout = "", Stderr = "EXEC_ERROR: " + ex.Message, ExitCode = -2 };
                }
            });
        }

        public async Task<ExecResult> ExecuteFileAsync(string filePath, string language, string workingDir, int timeoutSec)
        {
            return await Task.Run(() =>
            {
                var psi = new ProcessStartInfo
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    WorkingDirectory = workingDir ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };

                switch (language?.ToLower() ?? "bat")
                {
                    case "python":
                        psi.FileName = "python";
                        psi.Arguments = "\"" + filePath + "\"";
                        break;
                    case "powershell":
                        psi.FileName = "powershell";
                        psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + filePath + "\"";
                        break;
                    default:
                        psi.FileName = filePath;
                        break;
                }

                using var proc = new Process { StartInfo = psi };
                var stdout = new StringBuilder();
                var stderr = new StringBuilder();

                proc.OutputDataReceived += (s, e) => { if (e.Data != null) stdout.AppendLine(e.Data); };
                proc.ErrorDataReceived += (s, e) => { if (e.Data != null) stderr.AppendLine(e.Data); };

                try
                {
                    proc.Start();
                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();
                    var exited = proc.WaitForExit(timeoutSec * 1000);
                    if (!exited)
                    {
                        proc.Kill();
                        return new ExecResult { Stdout = stdout.ToString(), Stderr = "TIMEOUT: " + timeoutSec + "s", ExitCode = -1 };
                    }
                    return new ExecResult { Stdout = stdout.ToString(), Stderr = stderr.ToString(), ExitCode = proc.ExitCode };
                }
                catch (Exception ex)
                {
                    return new ExecResult { Stdout = "", Stderr = "EXEC_ERROR: " + ex.Message, ExitCode = -2 };
                }
            });
        }
    }
}
