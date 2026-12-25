using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace DeskPet;

/// <summary>
/// 分层窗口基类：提供一个「每像素透明、可以画任意形状」的无边框窗口。
///
/// 工作方式：
/// 1. 用 CreateDIBSection 建一块 32 位、带 Alpha 的自绘缓冲区，并直接用 Bitmap 包住它；
/// 2. 子类在 OnRender 里用 GDI+ 往缓冲区里画；
/// 3. 把这块缓冲区交给 UpdateLayeredWindow，由系统按 Alpha 合成到桌面；
/// 4. 处理 WM_NCHITTEST：点在完全透明的像素上返回 HTTRANSPARENT，点击会"漏"给下面的窗口。
/// </summary>
public abstract class LayeredWindow : Form
{
    private IntPtr _memDc;
    private IntPtr _dibSection;
    private IntPtr _oldBitmap;
    private Bitmap? _surface;
    private Graphics? _surfaceGraphics;

    private byte[]? _alphaMask;
    private int _maskWidth;
    private int _maskHeight;
    private byte[] _rowBuffer = Array.Empty<byte>();
    private bool _clickThrough;
    private bool _hasRendered;

    protected LayeredWindow()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        MinimizeBox = false;
        MaximizeBox = false;
        ControlBox = false;
        BackColor = Color.Black;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TOOLWINDOW;
            if (_clickThrough)
            {
                cp.ExStyle |= NativeMethods.WS_EX_TRANSPARENT;
            }

            return cp;
        }
    }

    /// <summary>整块窗口都让鼠标穿透（此时窗口收不到任何鼠标事件）。</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ClickThrough
    {
        get => _clickThrough;
        set
        {
            if (_clickThrough == value)
            {
                return;
            }

            _clickThrough = value;
            if (!IsHandleCreated)
            {
                return;
            }

            int exStyle = NativeMethods.GetWindowLong(Handle, NativeMethods.GWL_EXSTYLE);
            exStyle = value
                ? exStyle | NativeMethods.WS_EX_TRANSPARENT
                : exStyle & ~NativeMethods.WS_EX_TRANSPARENT;
            NativeMethods.SetWindowLong(Handle, NativeMethods.GWL_EXSTYLE, exStyle);
        }
    }

    /// <summary>确保后台绘制缓冲区存在且尺寸正确（尺寸变化时会重建）。</summary>
    protected void EnsureSurface(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        if (_surface != null && _surface.Width == width && _surface.Height == height)
        {
            return;
        }

        ReleaseSurface();

        IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
        _memDc = NativeMethods.CreateCompatibleDC(screenDc);
        NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);

        var header = new NativeMethods.BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
            biWidth = width,
            biHeight = -height, // 负高度 = 从上到下的行序，和 Bitmap 一致
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0 // BI_RGB
        };

        _dibSection = NativeMethods.CreateDIBSection(
            _memDc, ref header, 0, out IntPtr bits, IntPtr.Zero, 0);

        if (_dibSection == IntPtr.Zero || bits == IntPtr.Zero)
        {
            throw new InvalidOperationException("无法创建绘制缓冲区（CreateDIBSection 失败）。");
        }

        _oldBitmap = NativeMethods.SelectObject(_memDc, _dibSection);

        // 用 Bitmap 直接"包住"这块内存，GDI+ 画到哪里，UpdateLayeredWindow 就显示哪里
        _surface = new Bitmap(width, height, width * 4, PixelFormat.Format32bppPArgb, bits);
        _surfaceGraphics = Graphics.FromImage(_surface);

        _alphaMask = null;
        _hasRendered = false;
    }

    /// <summary>重画一帧并推到屏幕上。</summary>
    protected void RenderFrame()
    {
        if (_surface == null || _surfaceGraphics == null || !IsHandleCreated)
        {
            return;
        }

        Graphics g = _surfaceGraphics;
        g.ResetTransform();
        g.ResetClip();
        g.CompositingMode = CompositingMode.SourceOver;
        g.CompositingQuality = CompositingQuality.HighQuality;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.Clear(Color.Transparent);

        OnRender(g, _surface.Width, _surface.Height);
        g.Flush(FlushIntention.Sync);

        UpdateAlphaMask();
        Present();
        _hasRendered = true;
    }

    /// <summary>子类在这里绘制整块画布（画布原点在左上角）。</summary>
    protected abstract void OnRender(Graphics g, int width, int height);

    /// <summary>移动窗口（分层窗口靠 UpdateLayeredWindow 定位，这里同步一个位置）。</summary>
    protected void MoveTo(int x, int y)
    {
        if (Left == x && Top == y)
        {
            return;
        }

        Location = new Point(x, y);
    }

    /// <summary>某一点（客户区坐标）是否是"看得见"的像素。</summary>
    protected bool IsOpaqueAt(Point client)
    {
        if (_alphaMask == null)
        {
            return !_hasRendered;
        }

        if (client.X < 0 || client.Y < 0 || client.X >= _maskWidth || client.Y >= _maskHeight)
        {
            return false;
        }

        return _alphaMask[client.Y * _maskWidth + client.X] > 24;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_NCHITTEST && !ClickThrough)
        {
            long lParam = m.LParam.ToInt64();
            var screenPoint = new Point((short)(lParam & 0xFFFF), (short)((lParam >> 16) & 0xFFFF));
            Point client = PointToClient(screenPoint);
            m.Result = IsOpaqueAt(client)
                ? new IntPtr(NativeMethods.HTCLIENT)
                : new IntPtr(NativeMethods.HTTRANSPARENT);
            return;
        }

        base.WndProc(ref m);
    }

    private void UpdateAlphaMask()
    {
        if (_surface == null)
        {
            return;
        }

        int width = _surface.Width;
        int height = _surface.Height;
        var rect = new Rectangle(0, 0, width, height);
        BitmapData data = _surface.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            if (_alphaMask == null || _maskWidth != width || _maskHeight != height)
            {
                _alphaMask = new byte[width * height];
                _maskWidth = width;
                _maskHeight = height;
            }

            if (_rowBuffer.Length < data.Stride)
            {
                _rowBuffer = new byte[data.Stride];
            }

            for (int y = 0; y < height; y++)
            {
                Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), _rowBuffer, 0, data.Stride);
                int rowStart = y * width;
                for (int x = 0; x < width; x++)
                {
                    _alphaMask[rowStart + x] = _rowBuffer[x * 4 + 3];
                }
            }
        }
        finally
        {
            _surface.UnlockBits(data);
        }
    }

    private void Present()
    {
        if (_surface == null || _memDc == IntPtr.Zero)
        {
            return;
        }

        var size = new NativeMethods.SIZE(_surface.Width, _surface.Height);
        var src = new NativeMethods.POINT(0, 0);
        var dst = new NativeMethods.POINT(Left, Top);
        var blend = new NativeMethods.BLENDFUNCTION
        {
            BlendOp = NativeMethods.AC_SRC_OVER,
            BlendFlags = 0,
            SourceConstantAlpha = 255,
            AlphaFormat = NativeMethods.AC_SRC_ALPHA
        };

        bool ok = NativeMethods.UpdateLayeredWindow(
            Handle, IntPtr.Zero, ref dst, ref size, _memDc, ref src, 0, ref blend, NativeMethods.ULW_ALPHA);

        if (!ok)
        {
            NativeMethods.LogLayeredWindowFailure(Marshal.GetLastWin32Error());
        }
    }

    private void ReleaseSurface()
    {
        _surfaceGraphics?.Dispose();
        _surface?.Dispose();
        _surfaceGraphics = null;
        _surface = null;

        if (_memDc != IntPtr.Zero)
        {
            if (_dibSection != IntPtr.Zero)
            {
                NativeMethods.SelectObject(_memDc, _oldBitmap);
                NativeMethods.DeleteObject(_dibSection);
                _dibSection = IntPtr.Zero;
            }

            NativeMethods.DeleteDC(_memDc);
            _memDc = IntPtr.Zero;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ReleaseSurface();
        }

        base.Dispose(disposing);
    }
}
