using System;
using System.Runtime.InteropServices;

namespace NexusTools;

public static class SingleInstanceHelper
{
    public const string MutexName = @"Local\NexusToolbox_SingleInstance_Mutex_v3_0";
    public const string MessageName = "NEXUS_TOOLBOX_SHOW_INSTANCE_MSG_V3_0";

    public static readonly uint WM_SHOWME = RegisterWindowMessage(MessageName);
    private static readonly IntPtr HWND_BROADCAST = new IntPtr(0xffff);

    public const int SW_RESTORE = 9;
    public const int SW_SHOW = 5;
    private const uint MSGFLT_ADD = 1;

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeWindowMessageFilter(uint message, uint dwFlag);

    public static void PostShowMessage()
    {
        if (WM_SHOWME != 0)
        {
            PostMessage(HWND_BROADCAST, WM_SHOWME, IntPtr.Zero, IntPtr.Zero);
        }
    }

    public static void AllowMessageThroughFilter()
    {
        if (WM_SHOWME != 0)
        {
            try
            {
                ChangeWindowMessageFilter(WM_SHOWME, MSGFLT_ADD);
            }
            catch { }
        }
    }
}
