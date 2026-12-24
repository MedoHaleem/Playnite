using System;
using System.Runtime.InteropServices;
using System.Text;

// Starts a process on its own desktop so that its windows never show up on the user's screen.
static class HiddenDesktop
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO
    {
        public int cb; public string lpReserved; public string lpDesktop; public string lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern IntPtr CreateDesktopEx(string name, IntPtr device, IntPtr devmode, int flags, uint access, IntPtr sa, uint heapKb, IntPtr reserved);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CreateProcess(string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle, uint ms);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr handle, out int code);
    [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr handle, uint code);

    public static int Run(string exe, string args, uint timeoutMs)
    {
        const uint GENERIC_ALL = 0x10000000;
        var name = "PlayniteBench" + System.Diagnostics.Process.GetCurrentProcess().Id;
        var desktop = CreateDesktopEx(name, IntPtr.Zero, IntPtr.Zero, 0, GENERIC_ALL, IntPtr.Zero, 20480, IntPtr.Zero);
        if (desktop == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
        try
        {
            var si = new STARTUPINFO { lpDesktop = name };
            si.cb = Marshal.SizeOf(si);
            if (!CreateProcess(exe, new StringBuilder($"\"{exe}\" {args}"), IntPtr.Zero, IntPtr.Zero, false, 0x08000000, IntPtr.Zero, null, ref si, out var pi))
                throw new System.ComponentModel.Win32Exception();
            if (WaitForSingleObject(pi.hProcess, timeoutMs) != 0)
            {
                TerminateProcess(pi.hProcess, 99);
                return 99;
            }
            GetExitCodeProcess(pi.hProcess, out var code);
            return code;
        }
        finally { CloseDesktop(desktop); }
    }
}
