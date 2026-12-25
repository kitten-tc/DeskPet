using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Text;

namespace DeskPet;

/// <summary>
/// 宠物头顶的对话气泡：分层窗口自己画一张圆角白卡片，底部一个小尾巴指着头顶。
///
/// v2.7.2 重做，原来那版有三个实打实的问题（用户看到的是"字太大、位置乱跳"）：
/// 1. 字号乘了两遍缩放 —— 字体按 14×_scale 建，画的时候外面又套了一层 ScaleTransform(_scale)，
///    巨型档实际字号 = 14×2.1×2.1 ≈ 62px，比角色脑袋还大，字自然撑出圆角跑进卡片外面；
/// 2. 量宽度用的 MaxLogicalWidth 是逻辑值，字体却是设备像素，两者不同尺度 →
///    MeasureString 按 250px 的框去折行，折完的宽度永远是整个框宽，短句也变成一张大宽条；
/// 3. ShowText 重建了绘制缓冲，却没有同步窗口 ClientSize，Reposition 还在用上一次的
///    Width/Height 算居中 → 气泡位置偏到一边、和尾巴对不上，这就是"位置不稳定"。
///
/// 现在所有几何量都在设备像素里算：字号只乘一次 s，宽度按真实字宽逐行累加（量多少画多少），
/// 位置用本次实际尺寸算，窗口尺寸也跟着走。
/// 顺带：气泡整块鼠标穿透（以前点它会挡住下层窗口的点击），入场有 0.16s 的轻微弹出 + 淡入。
/// </summary>
public sealed class SpeechBubble : LayeredWindow
{
    // ── 逻辑尺寸（96 DPI 基准），绘制时统一乘 s ──
    private const float FontLogical = 13f;
    private const float PadXLogical = 13f;
    private const float PadYLogical = 9f;
    private const float RadiusLogical = 12f;
    private const float TailWLogical = 12f;
    private const float TailHLogical = 8f;
    private const float MaxTextWidthLogical = 236f;
    private const float MinWidthLogical = 60f;
    private const float HeadGapLogical = 10f;

    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 16 };
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private long _lastMs;

    private readonly StringFormat _fmt = new(StringFormat.GenericTypographic)
    {
        Alignment = StringAlignment.Near,
        LineAlignment = StringAlignment.Near,
        FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces
    };

    private string _text = string.Empty;
    private float _s = 1f;
    private float _alpha;
    private float _appear;
    private float _holdLeft;
    private bool _fading;
    private Point _anchor;

    private Font? _font;
    private string[] _lines = Array.Empty<string>();
    private float _lineH;
    private float _padX;
    private float _padY;
    private float _tailH;
    private int _w;
    private int _h;
    private int _tailX;
    private int _tailW;

    public SpeechBubble()
    {
        TopMost = true;
        ClickThrough = true; // 气泡只是"说话"，不该挡住下面窗口的点击
        _timer.Tick += OnTick;
    }

    protected override bool ShowWithoutActivation => true;

    /// <summary>显示一句话。anchorScreen 是尾巴尖要指向的位置（宠物头顶）。scale 只该包含 DPI，不该再乘角色大小。</summary>
    public void ShowText(string text, float scale, Point anchorScreen)
    {
        _text = (text ?? string.Empty).Trim();
        _anchor = anchorScreen;

        MeasureBubble(Math.Clamp(scale, 0.6f, 3f));
        EnsureSurface(_w, _h);
        ClientSize = new Size(_w, _h); // 必须同步窗框尺寸：位置计算和 UpdateLayeredWindow 都依赖它

        _alpha = 0f;
        _appear = 0f;
        _fading = false;
        _holdLeft = 2.2f + Math.Min(4f, _text.Length * 0.08f);

        Place();
        if (!Visible)
        {
            Show();
        }

        RenderFrame();
        _lastMs = _clock.ElapsedMilliseconds;
        _timer.Start();
    }

    /// <summary>宠物移动 / 大小变化时让气泡跟着走。</summary>
    public void AnchorTo(Point anchorScreen)
    {
        _anchor = anchorScreen;
        Place();
    }

    /// <summary>换大小档时重排一遍：巨型档还用迷你档的字号会显得又小又飘。</summary>
    public void Rescale(float scale)
    {
        if (!Visible)
        {
            return;
        }

        MeasureBubble(Math.Clamp(scale, 0.6f, 3f));
        EnsureSurface(_w, _h);
        ClientSize = new Size(_w, _h);
        Place();
        RenderFrame();
    }

    public void HideBubble()
    {
        _timer.Stop();
        Hide();
    }

    // ─────────────────────────── 排版 ───────────────────────────

    /// <summary>算出这次的折行、字号、卡片尺寸。全部是设备像素。</summary>
    private void MeasureBubble(float s)
    {
        _s = s;

        using var probe = new Bitmap(1, 1);
        using var g = Graphics.FromImage(probe);
        g.TextRenderingHint = TextRenderingHint.AntiAlias;

        float fontSize = FontLogical * s;
        if (_font == null || Math.Abs(_font.Size - fontSize) > 0.05f)
        {
            _font?.Dispose();
            _font = new Font("Microsoft YaHei UI", fontSize, FontStyle.Regular, GraphicsUnit.Pixel);
        }

        float maxTextW = MaxTextWidthLogical * s;
        _lines = WrapLines(g, _font, maxTextW);

        float textW = 0f;
        foreach (string line in _lines)
        {
            textW = Math.Max(textW, g.MeasureString(line, _font, PointF.Empty, _fmt).Width);
        }

        _lineH = _font.GetHeight(g);
        _padX = PadXLogical * s;
        _padY = PadYLogical * s;
        _tailH = TailHLogical * s;
        _tailW = Math.Max(6, (int)Math.Round(TailWLogical * s));

        float w = Math.Min(maxTextW, textW) + _padX * 2f;
        w = Math.Max(w, MinWidthLogical * s);
        w = Math.Max(w, _tailW * 2f + RadiusLogical * 2f * s);

        // 宽度取偶数：淡入淡出时不会因为半像素来回抖动
        _w = Math.Max(8, ((int)Math.Ceiling(w) + 1) / 2 * 2);
        _h = Math.Max(8, (int)Math.Ceiling(_padY * 2f + _lines.Length * _lineH + _tailH));
    }

    /// <summary>按真实字宽贪心折行：中文按字断，英文尽量断在空格。</summary>
    private string[] WrapLines(Graphics g, Font font, float maxW)
    {
        var lines = new List<string>();

        foreach (string para in _text.Replace("\r", string.Empty).Split('\n'))
        {
            if (para.Length == 0)
            {
                lines.Add(string.Empty);
                continue;
            }

            var cur = new StringBuilder();
            int lastSpace = -1;

            foreach (char c in para)
            {
                cur.Append(c);
                if (c == ' ')
                {
                    lastSpace = cur.Length - 1;
                }

                if (g.MeasureString(cur.ToString(), font, PointF.Empty, _fmt).Width <= maxW)
                {
                    continue;
                }

                if (lastSpace > 0)
                {
                    string head = cur.ToString(0, lastSpace);
                    string tail = cur.ToString(lastSpace + 1, cur.Length - lastSpace - 1);
                    lines.Add(head.TrimEnd());
                    cur.Clear().Append(tail);
                    lastSpace = -1;
                }
                else
                {
                    // 把刚塞进来的这个字挪到下一行
                    cur.Length--;
                    if (cur.Length > 0)
                    {
                        lines.Add(cur.ToString());
                    }

                    cur.Clear().Append(c);
                }
            }

            if (cur.Length > 0)
            {
                lines.Add(cur.ToString().TrimEnd());
            }
        }

        if (lines.Count == 0)
        {
            lines.Add(string.Empty);
        }

        return lines.ToArray();
    }

    // ─────────────────────────── 位置 ───────────────────────────

    private void Place()
    {
        if (_w <= 0 || _h <= 0)
        {
            return;
        }

        var area = Screen.FromPoint(_anchor).WorkingArea;

        int x = _anchor.X - _w / 2;
        int y = _anchor.Y - (int)Math.Round(HeadGapLogical * _s) - _h;

        x = Math.Clamp(x, area.Left + 4, Math.Max(area.Left + 4, area.Right - _w - 4));
        y = Math.Clamp(y, area.Top + 4, Math.Max(area.Top + 4, area.Bottom - _h - 4));

        // 贴到屏幕边被夹住时，把尾巴左右挪去对准头顶，而不是让整个气泡歪在一边
        float r = RadiusLogical * _s;
        float minTail = r + _tailW / 2f + 2f * _s;
        float maxTail = _w - r - _tailW / 2f - 2f * _s;
        _tailX = (int)Math.Round(Math.Clamp(_anchor.X - x, minTail, Math.Max(minTail, maxTail)));

        MoveTo(x, y);
    }

    // ─────────────────────────── 绘制 ───────────────────────────

    protected override void OnRender(Graphics g, int width, int height)
    {
        if (_font == null || _lines.Length == 0)
        {
            return;
        }

        float bodyH = height - _tailH;
        using GraphicsPath path = BuildBodyPath(width, bodyH);

        // 入场：绕尾巴尖从 96% 弹到 100%，只有 0.16s，看不出"变尺寸"
        float k = 0.96f + 0.04f * _appear;
        GraphicsState state = g.Save();
        if (k < 0.9995f)
        {
            g.TranslateTransform(_tailX, height);
            g.ScaleTransform(k, k);
            g.TranslateTransform(-_tailX, -height);
        }

        // 两层淡投影代替模糊：GDI+ 没有便宜的模糊，两层错位足够"浮起来"
        using (var soft = new SolidBrush(Color.FromArgb((int)(26 * _alpha), 10, 14, 22)))
        {
            GraphicsState s1 = g.Save();
            g.TranslateTransform(0f, 3f * _s);
            g.FillPath(soft, path);
            g.Restore(s1);
        }

        using (var tight = new SolidBrush(Color.FromArgb((int)(14 * _alpha), 10, 14, 22)))
        {
            GraphicsState s2 = g.Save();
            g.TranslateTransform(0f, 1f * _s);
            g.FillPath(tight, path);
            g.Restore(s2);
        }

        // 卡片本身：极淡的上下渐变，纯白会显得像贴纸
        var bodyRect = new RectangleF(-2f, -2f, width + 4f, bodyH + 4f);
        using (var fill = new LinearGradientBrush(
                   bodyRect,
                   Color.FromArgb((int)(253 * _alpha), 255, 255, 255),
                   Color.FromArgb((int)(250 * _alpha), 246, 249, 253),
                   LinearGradientMode.Vertical))
        {
            g.FillPath(fill, path);
        }

        using (var border = new Pen(Color.FromArgb((int)(120 * _alpha), 208, 214, 224), 1f))
        {
            border.Alignment = PenAlignment.Inset;
            g.DrawPath(border, path);
        }

        using (var textBrush = new SolidBrush(Color.FromArgb((int)(255 * _alpha), 54, 56, 68)))
        {
            float y = _padY;
            foreach (string line in _lines)
            {
                g.DrawString(line, _font, textBrush, new PointF(_padX, y), _fmt);
                y += _lineH;
            }
        }

        g.Restore(state);
    }

    private GraphicsPath BuildBodyPath(float w, float bodyH)
    {
        float r = Math.Min(RadiusLogical * _s, Math.Min(w, bodyH) / 2f);
        float cx = _tailX;
        float halfTail = _tailW / 2f;
        var path = new GraphicsPath();
        path.AddArc(0f, 0f, r * 2f, r * 2f, 180f, 90f);
        path.AddArc(w - r * 2f, 0f, r * 2f, r * 2f, 270f, 90f);
        path.AddArc(w - r * 2f, bodyH - r * 2f, r * 2f, r * 2f, 0f, 90f);
        path.AddLine(w - r, bodyH, cx + halfTail, bodyH);
        path.AddLine(cx + halfTail, bodyH, cx, bodyH + _tailH);
        path.AddLine(cx, bodyH + _tailH, cx - halfTail, bodyH);
        path.AddLine(cx - halfTail, bodyH, r, bodyH);
        path.AddArc(0f, bodyH - r * 2f, r * 2f, r * 2f, 90f, 90f);
        path.CloseFigure();
        return path;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        // 用真实经过的毫秒算步长：宠物那边 60fps 重绘把 WinForms 定时器拖慢了，
        // 以前按"每 tick 固定 0.016s"累加，淡入要一两秒才走完，气泡前两秒一直是半透明的灰片
        long now = _clock.ElapsedMilliseconds;
        float dt = Math.Clamp((now - _lastMs) / 1000f, 0.001f, 0.1f);
        _lastMs = now;

        if (_appear < 1f)
        {
            _appear = Math.Min(1f, _appear + dt / 0.16f);
        }

        if (_fading)
        {
            _alpha -= dt / 0.28f;
            if (_alpha <= 0f)
            {
                _alpha = 0f;
                _timer.Stop();
                Hide();
                return;
            }
        }
        else
        {
            _alpha = Math.Min(1f, _alpha + dt / 0.12f);
            _holdLeft -= dt;
            if (_holdLeft <= 0f)
            {
                _fading = true;
            }
        }

        RenderFrame();
    }

    /// <summary>
    /// 离屏预览：把气泡按给定缩放画到一张深色底图上存盘。
    /// 和 --panelshot 同一个思路 —— 全屏玩游戏时截不到屏，改外观得有个不开窗就能核对的办法。
    /// </summary>
    internal static void SavePreview(string text, string path, float scale)
    {
        var bubble = new SpeechBubble();
        bubble._text = text;
        bubble._s = scale;
        bubble.MeasureBubble(scale);
        bubble._tailX = bubble._w / 2; // 预览图里尾巴居中，和真的贴边时不一样
        bubble._alpha = 1f;
        bubble._appear = 1f;

        int pad = (int)(14 * scale);
        using var bmp = new Bitmap(bubble._w + pad * 2, bubble._h + pad * 2);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(255, 38, 40, 46));
            g.TranslateTransform(pad, pad);
            bubble.OnRender(g, bubble._w, bubble._h);
        }

        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        bubble.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _fmt.Dispose();
            _font?.Dispose();
            _font = null;
        }

        base.Dispose(disposing);
    }
}
