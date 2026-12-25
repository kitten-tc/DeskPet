using System.Runtime.InteropServices;

namespace DeskPet;

/// <summary>
/// Win32 API 声明。
/// 桌宠"背景真的透明、边缘没有锯齿"的关键是「分层窗口（Layered Window）」：
/// 每次把一张 32 位带 Alpha 通道的位图交给 UpdateLayeredWindow，由系统直接合成到桌面。
/// </summary>
internal static class NativeMethods
{
    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_LAYERED = 0x00080000;
    public const int WS_EX_TRANSPARENT = 0x00000020;   // 鼠标事件穿透
    public const int WS_EX_TOOLWINDOW = 0x00000080;    // 不在任务栏/Alt+Tab 中显示

    public const int WM_NCHITTEST = 0x0084;
    public const int HTCLIENT = 1;
    public const int HTTRANSPARENT = -1;

    public const int AttachParentProcess = -1;   // AttachConsole 的"父进程控制台"
    public const int STD_OUTPUT_HANDLE = -11;
    public const uint FILE_TYPE_DISK = 1;        // 输出被重定向到文件
    public const uint FILE_TYPE_PIPE = 3;        // 输出被重定向到管道

    public const int ULW_ALPHA = 0x00000002;
    public const byte AC_SRC_OVER = 0x00;
    public const byte AC_SRC_ALPHA = 0x01;

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;

        public POINT(int x, int y)
        {
            X = x;
            Y = y;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SIZE
    {
        public int Width;
        public int Height;

        public SIZE(int width, int height)
        {
            Width = width;
            Height = height;
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct BLENDFUNCTION
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [DllImport("gdi32.dll")]
    public static extern IntPtr CreateDIBSection(
        IntPtr hdc,
        ref BITMAPINFOHEADER pbmi,
        uint usage,
        out IntPtr ppvBits,
        IntPtr hSection,
        uint offset);

    private static bool _layeredWindowFailureLogged;

    /// <summary>分层窗口推送失败时，往临时目录记一条日志，方便排查。</summary>
    public static void LogLayeredWindowFailure(int errorCode)
    {
        if (_layeredWindowFailureLogged)
        {
            return;
        }

        _layeredWindowFailureLogged = true;
        try
        {
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "DeskPetError.log");
            System.IO.File.AppendAllText(
                path,
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} UpdateLayeredWindow 失败，错误码 = {errorCode}{Environment.NewLine}");
        }
        catch
        {
            // 日志写不进去就算了
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool AttachConsole(int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool FreeConsole();

    /// <summary>当前进程挂着的控制台窗口（没有控制台返回 0）。</summary>
    [DllImport("kernel32.dll")]
    public static extern IntPtr GetConsoleWindow();

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr GetStdHandle(int nStdHandle);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern uint GetFileType(IntPtr hFile);

    /// <summary>
    /// 标准输出是不是已经被父进程重定向到文件 / 管道（cmd 的 `> v.txt`、PowerShell 的 `|`）。
    /// GUI 子系统的程序没有控制台，但只要句柄有效就能照样往文件和管道里写。
    /// </summary>
    public static bool IsStandardOutputRedirected()
    {
        uint type = GetFileType(GetStdHandle(STD_OUTPUT_HANDLE));
        return type == FILE_TYPE_DISK || type == FILE_TYPE_PIPE;
    }

    [DllImport("user32.dll")]
    public static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDc);

    [DllImport("gdi32.dll")]
    public static extern IntPtr CreateCompatibleDC(IntPtr hDc);

    [DllImport("gdi32.dll")]
    public static extern bool DeleteDC(IntPtr hDc);

    [DllImport("gdi32.dll")]
    public static extern IntPtr SelectObject(IntPtr hDc, IntPtr hObject);

    [DllImport("gdi32.dll")]
    public static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UpdateLayeredWindow(
        IntPtr hwnd,
        IntPtr hdcDst,
        ref POINT pptDst,
        ref SIZE psize,
        IntPtr hdcSrc,
        ref POINT pptSrc,
        int crKey,
        ref BLENDFUNCTION pblend,
        int dwFlags);

    [DllImport("user32.dll")]
    public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    public static extern bool DestroyIcon(IntPtr hIcon);

    /// <summary>
    /// 设置 DWM 的窗口属性。控制面板是无边框窗口，用它把窗口四角按系统规范裁圆；
    /// Win10 上这个接口存在但不认识这个属性，会返回错误码，不抛异常。
    /// </summary>
    [DllImport("dwmapi.dll")]
    public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
