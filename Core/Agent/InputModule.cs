using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace YzyfBot.Core.Agent
{
    public class InputModule
    {
        [DllImport("user32.dll")] static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);

        [StructLayout(LayoutKind.Sequential)]
        struct INPUT { public uint type; public MOUSEKEYBOARD union; }
        [StructLayout(LayoutKind.Explicit)]
        struct MOUSEKEYBOARD { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy, mouseData; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

        const uint INPUT_MOUSE = 0, INPUT_KEYBOARD = 1;
        const uint MOUSEEVENTF_LEFTDOWN = 0x0002, MOUSEEVENTF_LEFTUP = 0x0004, MOUSEEVENTF_ABSOLUTE = 0x8000;
        const uint KEYEVENTF_KEYUP = 0x0002;

        public async Task<string> ClickAsync(int x, int y)
        {
            return await Task.Run(() =>
            {
                try
                {
                    SetCursorPos(x, y);
                    System.Threading.Thread.Sleep(50);
                    var inputs = new INPUT[2];
                    inputs[0].type = INPUT_MOUSE; inputs[0].union.mi.dwFlags = MOUSEEVENTF_LEFTDOWN;
                    inputs[1].type = INPUT_MOUSE; inputs[1].union.mi.dwFlags = MOUSEEVENTF_LEFTUP;
                    SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT)));
                    return $"Clicked at ({x}, {y})";
                }
                catch (Exception ex) { return $"Click error: {ex.Message}"; }
            });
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
    }
}
