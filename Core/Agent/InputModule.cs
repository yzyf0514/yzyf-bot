using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace YzyfBot.Core.Agent
{
    /// <summary>输入与接管模块：SendInput 点击/键盘 + 窗口聚焦/枚举（软件接管）。</summary>
    public class InputModule
    {
        [DllImport("user32.dll")] static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
        [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        struct INPUT { public uint type; public MOUSEKEYBOARD union; }
        [StructLayout(LayoutKind.Explicit)]
        struct MOUSEKEYBOARD { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy, mouseData; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }

        const uint INPUT_MOUSE = 0, INPUT_KEYBOARD = 1;
        const uint MOUSEEVENTF_LEFTDOWN = 0x0002, MOUSEEVENTF_LEFTUP = 0x0004;
        const uint MOUSEEVENTF_RIGHTDOWN = 0x0008, MOUSEEVENTF_RIGHTUP = 0x0010;
        const uint KEYEVENTF_KEYUP = 0x0002;
        const int SW_RESTORE = 9;

        public async Task<string> ClickAsync(int x, int y)
        {
            return await Task.Run(() => MoveAndClick(x, y, true));
        }

        /// <summary>右键点击（接管右键菜单）</summary>
        public async Task<string> RightClickAsync(int x, int y)
        {
            return await Task.Run(() => MoveAndClick(x, y, false));
        }

        /// <summary>只移动鼠标（不点击，用于先定位再观察）</summary>
        public async Task<string> MouseMoveAsync(int x, int y)
        {
            return await Task.Run(() =>
            {
                try { SetCursorPos(x, y); return $"鼠标已移动到 ({x}, {y})"; }
                catch (Exception ex) { return $"移动失败: {ex.Message}"; }
            });
        }

        private string MoveAndClick(int x, int y, bool left)
        {
            try
            {
                SetCursorPos(x, y);
                System.Threading.Thread.Sleep(50);
                var down = left ? MOUSEEVENTF_LEFTDOWN : MOUSEEVENTF_RIGHTDOWN;
                var up = left ? MOUSEEVENTF_LEFTUP : MOUSEEVENTF_RIGHTUP;
                var inputs = new INPUT[2];
                inputs[0].type = INPUT_MOUSE; inputs[0].union.mi.dwFlags = down;
                inputs[1].type = INPUT_MOUSE; inputs[1].union.mi.dwFlags = up;
                SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT)));
                return $"{(left ? "左键" : "右键")}点击 ({x}, {y})";
            }
            catch (Exception ex) { return $"点击错误: {ex.Message}"; }
        }

        public async Task<string> TypeTextAsync(string text)
        {
            return await Task.Run(() =>
            {
                try
                {
                    foreach (var ch in text)
                    {
                        var inputs = new INPUT[2];
                        inputs[0].type = INPUT_KEYBOARD; inputs[0].union.ki.wScan = ch; inputs[0].union.ki.dwFlags = 0x0004;
                        inputs[1].type = INPUT_KEYBOARD; inputs[1].union.ki.wScan = ch; inputs[1].union.ki.dwFlags = 0x0004 | KEYEVENTF_KEYUP;
                        SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT)));
                        System.Threading.Thread.Sleep(20);
                    }
                    return $"Typed: {text}";
                }
                catch (Exception ex) { return $"Type error: {ex.Message}"; }
            });
        }

        public async Task<string> FindAndClickButtonAsync(string buttonName)
        {
            return await Task.Run(() =>
            {
                try
                {
                    var cond = new PropertyCondition(AutomationElement.NameProperty, buttonName);
                    var btn = AutomationElement.RootElement.FindFirst(TreeScope.Descendants, cond);
                    if (btn == null) return $"Button '{buttonName}' not found.";
                    var pattern = btn.GetCurrentPattern(InvokePattern.Pattern) as InvokePattern;
                    pattern?.Invoke();
                    return $"Clicked button: {buttonName}";
                }
                catch (Exception ex) { return $"Find button error: {ex.Message}"; }
            });
        }

        /// <summary>聚焦窗口（按标题子串匹配）——接管软件的第一步</summary>
        public async Task<string> FocusWindowAsync(string titlePart)
        {
            return await Task.Run(() =>
            {
                try
                {
                    IntPtr found = IntPtr.Zero;
                    EnumWindows((h, l) =>
                    {
                        if (!IsWindowVisible(h)) return true;
                        var len = GetWindowTextLength(h);
                        if (len <= 0) return true;
                        var sb = new StringBuilder(len + 1);
                        GetWindowText(h, sb, sb.Capacity);
                        if (sb.ToString().IndexOf(titlePart, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            found = h;
                            return false; // 找到即停
                        }
                        return true;
                    }, IntPtr.Zero);
                    if (found == IntPtr.Zero) return $"未找到标题包含“{titlePart}”的窗口";
                    ShowWindow(found, SW_RESTORE); // 最小化则还原
                    SetForegroundWindow(found);
                    var sb2 = new StringBuilder(256);
                    GetWindowText(found, sb2, 256);
                    return "已聚焦窗口: " + sb2;
                }
                catch (Exception ex) { return $"聚焦失败: {ex.Message}"; }
            });
        }

        /// <summary>枚举可见顶层窗口（定位软件用）</summary>
        public async Task<string> ListWindowsAsync()
        {
            return await Task.Run(() =>
            {
                try
                {
                    var wins = new List<string>();
                    EnumWindows((h, l) =>
                    {
                        if (!IsWindowVisible(h)) return true;
                        var len = GetWindowTextLength(h);
                        if (len <= 0) return true;
                        var sb = new StringBuilder(len + 1);
                        GetWindowText(h, sb, sb.Capacity);
                        wins.Add(sb.ToString());
                        return true;
                    }, IntPtr.Zero);
                    wins.Sort(StringComparer.OrdinalIgnoreCase);
                    return wins.Count > 0 ? string.Join("\n", wins) : "没有可见窗口";
                }
                catch (Exception ex) { return "枚举失败: " + ex.Message; }
            });
        }
    }
}
