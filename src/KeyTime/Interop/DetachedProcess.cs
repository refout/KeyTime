#if WINDOWS
using System.Runtime.InteropServices;
using System.Text;

namespace KeyTime.Interop;

/// <summary>
/// Starts a process with bInheritHandles=false. Process.Start on Windows inherits every
/// inheritable handle (even when stdio is redirected), which lets a spawned daemon keep the
/// caller's stdout pipe open and hang scripts such as `cmd | Out-String`.
/// </summary>
internal static class DetachedProcess
{
    private const uint DETACHED_PROCESS = 0x00000008;
    private const uint CREATE_NEW_CONSOLE = 0x00000010;
    private const uint CREATE_NEW_PROCESS_GROUP = 0x00000200;
    private const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFOW
    {
        public int cb;
        public IntPtr lpReserved;
        public IntPtr lpDesktop;
        public IntPtr lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public int dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public int dwProcessId;
        public int dwThreadId;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessW(
        string? lpApplicationName,
        StringBuilder lpCommandLine,
        IntPtr lpProcessAttributes,
        IntPtr lpThreadAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool bInheritHandles,
        uint dwCreationFlags,
        IntPtr lpEnvironment,
        string? lpCurrentDirectory,
        ref STARTUPINFOW lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    public static bool Start(string exePath, string arguments, string workingDirectory)
        => StartCore(exePath, arguments, workingDirectory, DETACHED_PROCESS);

    /// <summary>Starts an interactive TUI in its own visible console window (used by the tray menu).</summary>
    public static bool StartInNewConsole(string exePath, string arguments, string workingDirectory)
        => StartCore(exePath, arguments, workingDirectory, CREATE_NEW_CONSOLE);

    private static bool StartCore(string exePath, string arguments, string workingDirectory, uint consoleFlag)
    {
        var si = new STARTUPINFOW { cb = Marshal.SizeOf<STARTUPINFOW>() };
        var commandLine = new StringBuilder();
        commandLine.Append(QuoteArgument(exePath));
        if (!string.IsNullOrEmpty(arguments)) commandLine.Append(' ').Append(arguments);
        uint flags = consoleFlag | CREATE_NEW_PROCESS_GROUP | CREATE_UNICODE_ENVIRONMENT;

        if (!CreateProcessW(exePath, commandLine, IntPtr.Zero, IntPtr.Zero, false, flags, IntPtr.Zero, workingDirectory, ref si, out var pi))
        {
            return false;
        }

        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
        return true;
    }

    public static string QuoteArgument(string value)
    {
        if (value.Length > 0 && value.IndexOfAny([' ', '\t', '"']) < 0) return value;

        var sb = new StringBuilder(value.Length + 8);
        sb.Append('"');
        int backslashes = 0;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '\\')
            {
                backslashes++;
                continue;
            }
            if (c == '"')
            {
                sb.Append('\\', backslashes * 2 + 1);
                sb.Append('"');
            }
            else
            {
                sb.Append('\\', backslashes);
                sb.Append(c);
            }
            backslashes = 0;
        }
        sb.Append('\\', backslashes * 2);
        sb.Append('"');
        return sb.ToString();
    }
}
#else
using System.Diagnostics;

namespace KeyTime.Interop;

internal static class DetachedProcess
{
    public static bool Start(string exePath, string arguments, string workingDirectory)
    {
        try
        {
            string command = $"nohup {QuoteArgument(exePath)} {arguments} </dev/null >/dev/null 2>&1 &";
            var psi = new ProcessStartInfo("/bin/sh")
            {
                UseShellExecute = false,
                WorkingDirectory = workingDirectory,
            };
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(command);
            using var p = Process.Start(psi);
            return p != null;
        }
        catch
        {
            return false;
        }
    }

    public static bool StartInNewConsole(string exePath, string arguments, string workingDirectory)
        => Start(exePath, arguments, workingDirectory);

    public static string QuoteArgument(string value)
        => "'" + value.Replace("'", "'\"'\"'") + "'";
}
#endif