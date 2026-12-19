using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Threading.Tasks;

namespace YzyfBot
{
    public class SystemManager
    {
        public async Task<SystemInfo> GetSystemInfoAsync()
        {
            return await Task.Run(() =>
            {
                var info = new SystemInfo();
                info.OS = Environment.OSVersion.VersionString;
                var psi = new ProcessStartInfo("wmic", "cpu get Name /value")
                { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
                try
                {
                    using var p = Process.Start(psi);
                    var output = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(3000);
                    var match = System.Text.RegularExpressions.Regex.Match(output, @"Name=(.+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (match.Success) info.CPU = match.Groups[1].Value.Trim();
                }
                catch { info.CPU = "Unknown"; }

                try
                {
                    var searcher = new ManagementObjectSearcher("SELECT TotalVisibleMemorySize, FreePhysicalMemory FROM Win32_OperatingSystem");
                    var mo = searcher.Get().Cast<ManagementObject>().FirstOrDefault();
                    if (mo != null)
                    {
                        info.TotalMemory = Convert.ToInt64(mo["TotalVisibleMemorySize"]) * 1024;
                        info.FreeMemory = Convert.ToInt64(mo["FreePhysicalMemory"]) * 1024;
                    }
                }
                catch { }

                try
                {
                    var cpuSearcher = new ManagementObjectSearcher("SELECT LoadPercentage FROM Win32_Processor");
                    var cpuMo = cpuSearcher.Get().Cast<ManagementObject>().FirstOrDefault();
                    if (cpuMo != null && cpuMo["LoadPercentage"] != null)
                        info.CPULoad = Convert.ToSingle(cpuMo["LoadPercentage"]);
                }
                catch { }

                try
                {
                    var upMs = Environment.TickCount;
                    var up = TimeSpan.FromMilliseconds(upMs < 0 ? (long)upMs + (long)int.MaxValue * 2 : upMs);
                    info.Uptime = (int)up.TotalDays + "天 " + up.Hours + "时 " + up.Minutes + "分";
                }
                catch { info.Uptime = "N/A"; }
                return info;
            });
        }

        public async Task<List<ProcessInfo>> GetProcessesAsync()
        {
            return await Task.Run(() =>
            {
                var result = new List<ProcessInfo>();
                foreach (var proc in Process.GetProcesses().OrderByDescending(p => p.WorkingSet64))
                {
                    try
                    {
                        result.Add(new ProcessInfo
                        {
                            Id = proc.Id,
                            Name = proc.ProcessName,
                            MemoryMB = (float)Math.Round(proc.WorkingSet64 / (1024.0 * 1024.0), 1),
                            CPU = 0
                        });
                    }
                    catch { }
                }
                return result;
            });
        }

        public async Task<bool> KillProcessAsync(int pid)
        {
            return await Task.Run(() =>
            {
                try { Process.GetProcessById(pid).Kill(); return true; }
                catch { return false; }
            });
        }

        public async Task<List<ServiceInfo>> GetServicesAsync()
        {
            return await Task.Run(() =>
            {
                var result = new List<ServiceInfo>();
                try
                {
                    var searcher = new ManagementObjectSearcher("SELECT Name, DisplayName, State, StartMode FROM Win32_Service");
                    foreach (var mo in searcher.Get().Cast<ManagementObject>())
                    {
                        result.Add(new ServiceInfo
                        {
                            Name = mo["Name"]?.ToString() ?? "",
                            DisplayName = mo["DisplayName"]?.ToString() ?? "",
                            Status = mo["State"]?.ToString() ?? "",
                            StartType = mo["StartMode"]?.ToString() ?? ""
                        });
                    }
                }
                catch { }
                result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                return result;
            });
        }

        public async Task<bool> ControlServiceAsync(string name, string action)
        {
            return await Task.Run(() =>
            {
                try
                {
                    var psi = new ProcessStartInfo("sc", action + " \"" + name + "\"")
                    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
                    using var p = Process.Start(psi);
                    p.WaitForExit(10000);
                    return p.ExitCode == 0;
                }
                catch { return false; }
            });
        }
    }
}
