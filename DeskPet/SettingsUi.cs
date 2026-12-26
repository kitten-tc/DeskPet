using System.Drawing.Drawing2D;

namespace DeskPet;

/// <summary>
/// 控制面板的配色与绘制小工具。
///
/// 为什么要自己画：WinForms 的原生 CheckBox / RadioButton / Button 是 Windows 95 时代的
/// 立体边框加 3D 高光，放在一块 2026 年的屏幕上就是"能看出是十几年前的软件"。
/// 系统主题还能调，但 UserPaint 自绘连系统主题都不用管，直接按设计稿来。
///
/// 尺寸约定：本文件里所有尺寸常量都是"逻辑像素"（96 DPI 下的值），绘制时乘 Ui.S(控件)。
/// 用户这台机器是 125% 缩放，写死物理像素在高 DPI 上会变成一堆挤在一起的小字。
/// </summary>
internal static class Ui
{
    // ─────────────────────── 配色 ───────────────────────
    // 整体走"浅灰底 + 白卡片"，这是 Fluent / macOS 设置面板共同的做法：
    // 分区靠底色差和圆角阴影区分，不用一条条槽线，页面才不会显得像表单。
    public static readonly Color Page = Color.FromArgb(237, 240, 244);
    public static readonly Color Card = Color.White;
    public static readonly Color Line = Color.FromArgb(228, 231, 236);
    public static readonly Color Ink = Color.FromArgb(25, 29, 37);
    public static readonly Color Sub = Color.FromArgb(113, 120, 132);
    public static readonly Color Dim = Color.FromArgb(150, 157, 168);
    public static readonly Color Accent = Color.FromArgb(45, 105, 230);
    public static readonly Color AccentSoft = Color.FromArgb(232, 240, 254);
    public static readonly Color Track = Color.FromArgb(239, 242, 246);
    public static readonly Color TrackLine = Color.FromArgb(222, 226, 233);
    public static readonly Color TrackOff = Color.FromArgb(214, 219, 227);
    public static readonly Color BtnFace = Color.FromArgb(247, 248, 251);
    public static readonly Color BtnHot = Color.FromArgb(238, 241, 247);
    public static readonly Color BtnDown = Color.FromArgb(228, 232, 240);
    public static readonly Color BtnLine = Color.FromArgb(223, 227, 234);
    public static readonly Color Danger = Color.FromArgb(190, 45, 32);
    public static readonly Color DangerSoft = Color.FromArgb(253, 241, 240);
    public static readonly Color DangerHot = Color.FromArgb(250, 231, 229);

    /// <summary>DPI 系数：125% 缩放的机器上所有尺寸都要乘 1.25。</summary>
    public static float S(Control c) => Math.Max(1f, c.DeviceDpi / 96f);

    /// <summary>圆角矩形路径。d 是半径，会被限制在半宽/半高以内，避免小控件画出破角。</summary>
    public static GraphicsPath Round(RectangleF r, float d)
    {
        var path = new GraphicsPath();
        d = Math.Min(d, Math.Min(r.Width, r.Height) / 2f);
        if (d <= 0.5f)
        {
            path.AddRectangle(r);
            return path;
        }

        path.AddArc(r.X, r.Y, d * 2, d * 2, 180, 90);
        path.AddArc(r.Right - d * 2, r.Y, d * 2, d * 2, 270, 90);
        path.AddArc(r.Right - d * 2, r.Bottom - d * 2, d * 2, d * 2, 0, 90);
        path.AddArc(r.X, r.Bottom - d * 2, d * 2, d * 2, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void Fill(Graphics g, Color color, RectangleF r, float radius)
    {
        using GraphicsPath path = Round(r, radius);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    public static void Stroke(Graphics g, Color color, RectangleF r, float radius, float width)
    {
        using GraphicsPath path = Round(r, radius);
        using var pen = new Pen(color, width);
        g.DrawPath(pen, path);
    }

    /// <summary>画一行文字。用 TextRenderer（GDI）而不是 Graphics.DrawString：中文小字号下更锐。</summary>
    public static void Text(Graphics g, string text, Font font, Color color, Rectangle bounds,
        ContentAlignment align = ContentAlignment.MiddleLeft)
    {
        TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix
            | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
        flags |= align switch
        {
            ContentAlignment.MiddleCenter => TextFormatFlags.HorizontalCenter,
            ContentAlignment.MiddleRight => TextFormatFlags.Right,
            _ => TextFormatFlags.Left
        };
        TextRenderer.DrawText(g, text, font, bounds, color, flags);
    }

    /// <summary>
    /// 画一行文字，太长就用省略号收掉（不自动换行）。
    /// 台词编辑器里一行一条台词要用它：句子再长也不能把卡片撑破。
    /// </summary>
    public static void TextClip(Graphics g, string text, Font font, Color color, Rectangle bounds,
        ContentAlignment align = ContentAlignment.MiddleLeft)
    {
        TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix
            | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
        flags |= align switch
        {
            ContentAlignment.MiddleCenter => TextFormatFlags.HorizontalCenter,
            ContentAlignment.MiddleRight => TextFormatFlags.Right,
            _ => TextFormatFlags.Left
        };
        TextRenderer.DrawText(g, text, font, bounds, color, flags);
    }

    /// <summary>两色按 t 插值，用于开关滑块的开启/关闭过渡。</summary>
    public static Color Mix(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb(
            (int)(a.A + (b.A - a.A) * t),
            (int)(a.R + (b.R - a.R) * t),
            (int)(a.G + (b.G - a.G) * t),
            (int)(a.B + (b.B - a.B) * t));
    }
}

/// <summary>
/// 垂直堆叠容器：宽度一律撑满，高度由内容决定。
///
/// 为什么不用 FlowLayoutPanel：它的 AutoSize 在"子控件宽度要跟着容器变"时算不准，
/// 而且它的滚动条是系统老式滚动条。这里布局只有一件事（自上而下一行一行排），
/// 自己算反而更简单，高度也能算得准，面板才能按内容自适应高度。
/// </summary>
internal sealed class StackPanel : Panel
{
    public int Gap = 8;
    public int PadTop;
    public int PadBottom;

    public StackPanel()
    {
        // 透明背景：卡片圆角外面那四个角要露出页面底色，不能糊成一块白方块
        SetStyle(ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
    }

    public override Size GetPreferredSize(Size proposed)
    {
        float s = Ui.S(this);
        int w = proposed.Width > 0 ? proposed.Width : Math.Max(1, ClientSize.Width);
        int inner = Math.Max(1, w);
        int gap = (int)(Gap * s);
        int total = (int)((PadTop + PadBottom) * s);
        int count = 0;
        foreach (Control child in Controls)
        {
            // 藏起来的不占位置：台词窗口三类卡片只显示一类，藏起来那两张不能还占着空间
            if (!child.Visible)
            {
                continue;
            }

            total += child.GetPreferredSize(new Size(inner, 0)).Height;
            count++;
        }

        if (count > 1)
        {
            total += gap * (count - 1);
        }

        return new Size(w, total);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        float s = Ui.S(this);
        int y = (int)(PadTop * s);
        int w = Math.Max(1, ClientSize.Width);
        int gap = (int)(Gap * s);
        foreach (Control child in Controls)
        {
            if (!child.Visible)
            {
                continue;
            }

            int h = child.GetPreferredSize(new Size(w, 0)).Height;
            child.SetBounds(0, y, w, h);
            y += h + gap;
        }
    }
}

/// <summary>白底圆角卡片：一个分区一块，标题在左上角。</summary>
internal sealed class CardPanel : Panel
{
    private const int CapH = 18;
    private const int PadTop = 8;
    private const int PadBottom = 10;
    private const int PadX = 14;
    private const float Radius = 12f;

    public string Caption = string.Empty;

    /// <summary>卡片正文。默认白色底（不是透明），这样里面的行控件透明时只跟它合成一层，不用层层往上找。</summary>
    public readonly StackPanel Body = new() { Gap = 5, BackColor = Ui.Card };

    public CardPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
            | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Controls.Add(Body);
    }

    public override Size GetPreferredSize(Size proposed)
    {
        float s = Ui.S(this);
        int w = proposed.Width > 0 ? proposed.Width : Math.Max(1, ClientSize.Width);
        int padX = (int)(PadX * s);
        int bodyH = Body.GetPreferredSize(new Size(Math.Max(1, w - padX * 2), 0)).Height;
        return new Size(w, (int)((PadTop + CapH) * s) + bodyH + (int)(PadBottom * s));
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        float s = Ui.S(this);
        int padX = (int)(PadX * s);
        int top = (int)((PadTop + CapH) * s);
        int w = Math.Max(1, ClientSize.Width - padX * 2);
        int bodyH = Body.GetPreferredSize(new Size(w, 0)).Height;
        int maxH = Math.Max(0, ClientSize.Height - top - (int)(PadBottom * s));
        Body.SetBounds(padX, top, w, Math.Min(bodyH, maxH));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = Ui.S(this);

        RectangleF card = new(0, 0, Width - 1, Height - (int)(2 * s));

        // 极淡的一层投影，让卡片"浮"在灰底上。只画在卡片外沿一圈，
        // 因为中间会被白色卡面盖住 —— 直接画在卡下面是看不出来的。
        Ui.Fill(g, Color.FromArgb(16, 22, 32, 54),
            new RectangleF(card.X, card.Y + 1.5f * s, card.Width, card.Height), Radius * s);
        Ui.Fill(g, Ui.Card, card, Radius * s);
        Ui.Stroke(g, Ui.Line, card, Radius * s, Math.Max(1f, s));

        using var capFont = new Font(Font, FontStyle.Bold);
        Ui.Text(g, Caption, capFont, Ui.Sub,
            new Rectangle((int)(PadX * s), (int)((PadTop - 2) * s), ClientSize.Width, (int)(CapH * s)));
    }
}

/// <summary>面板顶部那条状态带：左边一个状态点 + 大字状态，右边当前尺寸，第二行坐标。</summary>
internal sealed class StatusHeader : Control
{
    private const int H = 44;

    private string _state = "—";
    private string _pos = "—";
    private string _size = "—";
    private Color _dot = Ui.Dim;

    public StatusHeader()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
            | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
    }

    public void Update(string state, Color dot, string pos, string size)
    {
        bool changed = _state != state || _pos != pos || _size != size || _dot != dot;
        _state = state;
        _dot = dot;
        _pos = pos;
        _size = size;
        if (changed)
        {
            Invalidate();
        }
    }

    public override Size GetPreferredSize(Size proposed)
    {
        float s = Ui.S(this);
        return new Size(proposed.Width > 0 ? proposed.Width : ClientSize.Width, (int)(H * s));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = Ui.S(this);

        int dot = (int)(8 * s);
        int firstTop = (int)(2 * s);
        int firstH = (int)(26 * s);
        using (var dotBrush = new SolidBrush(_dot))
        {
            g.FillEllipse(dotBrush, new Rectangle((int)(2 * s), firstTop + (firstH - dot) / 2, dot, dot));
        }

        using var stateFont = new Font(Font.FontFamily, Font.Size + 1.5f, FontStyle.Bold, GraphicsUnit.Point);
        Ui.Text(g, _state, stateFont, Ui.Ink,
            new Rectangle((int)(18 * s), firstTop, Width - (int)(110 * s), firstH));

        using var smallFont = new Font(Font.FontFamily, Font.Size - 0.5f, FontStyle.Regular, GraphicsUnit.Point);
        Ui.Text(g, _size, smallFont, Ui.Sub,
            new Rectangle((int)(60 * s), firstTop, Width - (int)(62 * s), firstH), ContentAlignment.MiddleRight);

        Ui.Text(g, _pos, smallFont, Ui.Dim,
            new Rectangle((int)(18 * s), firstTop + firstH, Width - (int)(20 * s), (int)(16 * s)));
    }
}

/// <summary>一组开关行：左边文字，右边滑动开关，点整行都能切。</summary>
internal sealed class ToggleList : Control
{
    public const int RowH = 30;

    private readonly string[] _items;
    private readonly bool[] _on;
    private readonly float[] _anim;
    private readonly System.Windows.Forms.Timer _ticker = new() { Interval = 16 };
    private int _hot = -1;

    public event Action<int, bool>? Toggled;

    public ToggleList(string[] items)
    {
        _items = items;
        _on = new bool[items.Length];
        _anim = new float[items.Length];
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
            | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        _ticker.Tick += (_, _) => Animate();
    }

    public bool Get(int index) => _on[index];

    /// <summary>从外部回填状态。animate=false：同步刷新时不应该每 250ms 播一次动画。</summary>
    public void Set(int index, bool on, bool animate = false)
    {
        if (index < 0 || index >= _on.Length || _on[index] == on)
        {
            return;
        }

        _on[index] = on;
        if (!animate)
        {
            _anim[index] = on ? 1f : 0f;
        }
        else
        {
            _ticker.Start();
        }

        Invalidate();
    }

    private void Animate()
    {
        bool busy = false;
        for (int i = 0; i < _anim.Length; i++)
        {
            float target = _on[i] ? 1f : 0f;
            if (Math.Abs(_anim[i] - target) > 0.02f)
            {
                _anim[i] = Math.Clamp(_anim[i] + Math.Sign(target - _anim[i]) * 0.2f, 0f, 1f);
                busy = true;
            }
            else
            {
                _anim[i] = target;
            }
        }

        if (!busy)
        {
            _ticker.Stop();
        }

        Invalidate();
    }

    public override Size GetPreferredSize(Size proposed)
    {
        float s = Ui.S(this);
        return new Size(proposed.Width > 0 ? proposed.Width : ClientSize.Width, (int)(RowH * _items.Length * s));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = Ui.S(this);
        int rowH = (int)(RowH * s);

        for (int i = 0; i < _items.Length; i++)
        {
            int y = i * rowH;
            if (i == _hot)
            {
                Ui.Fill(g, Color.FromArgb(9, 20, 30, 60),
                    new RectangleF(0, y + 2 * s, Width, rowH - 4 * s), 8 * s);
            }

            Ui.Text(g, _items[i], Font, Ui.Ink,
                new Rectangle((int)(2 * s), y, Width - (int)(62 * s), rowH));
            DrawSwitch(g, s, i, y, rowH);
        }
    }

    private void DrawSwitch(Graphics g, float s, int index, int y, int rowH)
    {
        int tw = (int)(36 * s);
        int th = (int)(20 * s);
        int x = Width - tw - (int)(2 * s);
        int ty = y + (rowH - th) / 2;
        float a = _anim[index];

        Ui.Fill(g, Ui.Mix(Ui.TrackOff, Ui.Accent, a), new RectangleF(x, ty, tw, th), th / 2f);

        int knob = th - (int)(4 * s);
        int kx = x + (int)(2 * s) + (int)((tw - 4 * s - knob) * a);
        int ky = ty + (int)(2 * s);
        // 关态的白圆点在浅灰轨道上边界不清，垫一层 1px 的淡影把它"托"起来
        Ui.Fill(g, Color.FromArgb(26, 20, 30, 60),
            new RectangleF(kx, ky + s, knob, knob), knob / 2f);
        Ui.Fill(g, Color.White, new RectangleF(kx, ky, knob, knob), knob / 2f);
    }

    private int HitRow(int y)
    {
        float s = Ui.S(this);
        int row = (int)(y / (RowH * s));
        return row >= 0 && row < _items.Length ? row : -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int row = HitRow(e.Y);
        if (row != _hot)
        {
            _hot = row;
            Cursor = row >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hot >= 0)
        {
            _hot = -1;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        int row = HitRow(e.Y);
        if (row < 0)
        {
            return;
        }

        bool on = !_on[row];
        Set(row, on, animate: true);
        Toggled?.Invoke(row, on);
    }
}

/// <summary>分段选择器（大小五档用它）：一条凹槽里几个等宽的段，选中的那块是白色小卡片。</summary>
internal sealed class SegList : Control
{
    public const int H = 32;

    private readonly string[] _items;
    private int _selected = -1;
    private int _hot = -1;

    public event Action<int>? Changed;

    public SegList(string[] items)
    {
        _items = items;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
            | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
    }

    public int Selected => _selected;

    /// <summary>从外部回填选中项，不触发 Changed。</summary>
    public void SetSelected(int index)
    {
        if (_selected == index)
        {
            return;
        }

        _selected = index;
        Invalidate();
    }

    public override Size GetPreferredSize(Size proposed)
    {
        float s = Ui.S(this);
        return new Size(proposed.Width > 0 ? proposed.Width : ClientSize.Width, (int)(H * s));
    }

    private int HitIndex(int x)
    {
        float s = Ui.S(this);
        float inner = ClientSize.Width - 6 * s;
        float seg = inner / _items.Length;
        int index = (int)((x - 3 * s) / seg);
        return index >= 0 && index < _items.Length ? index : -1;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = Ui.S(this);

        int h = (int)(H * s);
        Ui.Fill(g, Ui.Track, new RectangleF(0, 0, Width, h), 10 * s);
        Ui.Stroke(g, Ui.TrackLine, new RectangleF(0, 0, Width, h), 10 * s, Math.Max(1f, s));

        float inner = Width - 6 * s;
        float seg = inner / _items.Length;
        for (int i = 0; i < _items.Length; i++)
        {
            RectangleF cell = new(3 * s + seg * i, 3 * s, seg, h - 6 * s);
            bool on = i == _selected;
            if (on)
            {
                Ui.Fill(g, Color.White, cell, 8 * s);
                Ui.Stroke(g, Ui.BtnLine, cell, 8 * s, Math.Max(1f, s));
                using var bold = new Font(Font, FontStyle.Bold);
                Ui.Text(g, _items[i], bold, Ui.Ink,
                    Rectangle.Round(cell), ContentAlignment.MiddleCenter);
            }
            else
            {
                Color color = i == _hot ? Ui.Ink : Ui.Sub;
                Ui.Text(g, _items[i], Font, color, Rectangle.Round(cell), ContentAlignment.MiddleCenter);
            }
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int index = HitIndex(e.X);
        Cursor = index >= 0 ? Cursors.Hand : Cursors.Default;
        if (index != _hot)
        {
            _hot = index;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hot >= 0)
        {
            _hot = -1;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        int index = HitIndex(e.X);
        if (index >= 0 && index != _selected)
        {
            _selected = index;
            Invalidate();
            Changed?.Invoke(index);
        }
    }
}

/// <summary>一组单选行（行动模式用它）：左边的圆环点一下整行都选中，选中行铺一层淡蓝。</summary>
internal sealed class ChoiceList : Control
{
    public const int RowH = 30;

    private readonly string[] _items;
    private int _selected = -1;
    private int _hot = -1;

    public event Action<int>? Changed;

    public ChoiceList(string[] items)
    {
        _items = items;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
            | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
    }

    public void SetSelected(int index)
    {
        if (_selected == index)
        {
            return;
        }

        _selected = index;
        Invalidate();
    }

    public override Size GetPreferredSize(Size proposed)
    {
        float s = Ui.S(this);
        return new Size(proposed.Width > 0 ? proposed.Width : ClientSize.Width, (int)(RowH * _items.Length * s));
    }

    private int HitRow(int y)
    {
        float s = Ui.S(this);
        int row = (int)(y / (RowH * s));
        return row >= 0 && row < _items.Length ? row : -1;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = Ui.S(this);
        int rowH = (int)(RowH * s);
        int ring = (int)(16 * s);

        for (int i = 0; i < _items.Length; i++)
        {
            int y = i * rowH;
            bool on = i == _selected;

            if (on)
            {
                Ui.Fill(g, Ui.AccentSoft, new RectangleF(0, y + 1, Width, rowH - 2), 8 * s);
            }
            else if (i == _hot)
            {
                Ui.Fill(g, Color.FromArgb(9, 20, 30, 60), new RectangleF(0, y + 1, Width, rowH - 2), 8 * s);
            }

            float cx = 10 * s;
            float cy = y + rowH / 2f - ring / 2f;
            RectangleF box = new(cx, cy, ring, ring);
            if (on)
            {
                Ui.Fill(g, Ui.Accent, box, ring / 2f);
                Ui.Fill(g, Color.White, new RectangleF(cx + 4.5f * s, cy + 4.5f * s, 7 * s, 7 * s), 3.5f * s);
            }
            else
            {
                Ui.Stroke(g, Color.FromArgb(196, 202, 212), box, ring / 2f, Math.Max(1.2f, 1.2f * s));
            }

            Ui.Text(g, _items[i], Font, on ? Ui.Ink : Ui.Sub,
                new Rectangle((int)(34 * s), y, Width - (int)(36 * s), rowH));
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int row = HitRow(e.Y);
        if (row != _hot)
        {
            _hot = row;
            Cursor = row >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hot >= 0)
        {
            _hot = -1;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        int row = HitRow(e.Y);
        if (row >= 0 && row != _selected)
        {
            _selected = row;
            Invalidate();
            Changed?.Invoke(row);
        }
    }
}

/// <summary>一排圆角按钮，放不下自动换行。最后一个按钮可以设成危险色（退出）。</summary>
internal sealed class ButtonBar : Control
{
    private const int BtnH = 28;
    private const float GapX = 8f;
    private const float GapY = 6f;

    private string[] _items;
    private RectangleF[] _rects = Array.Empty<RectangleF>();
    private int _measuredWidth = -1;
    private int _danger = -1;
    private int _hot = -1;
    private int _down = -1;

    public event Action<int>? Clicked;

    public ButtonBar(params string[] items)
    {
        _items = items;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
            | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
    }

    /// <summary>
    /// 换一批按钮（按 key 重建"表演一下"用：换了个不会爬墙的形象，这一项就不该还摆在那儿）。
    /// 顺手把悬停/按下状态清掉，免得停在已经不存在的按钮上。
    /// </summary>
    public void SetItems(params string[] items)
    {
        if (_items.Length == items.Length && _items.SequenceEqual(items))
        {
            return;
        }

        _items = items;
        _hot = -1;
        _down = -1;
        _measuredWidth = -1;
        Invalidate();
    }

    /// <summary>现在按钮有几项（点一下回调的下标范围）。</summary>
    public int Count => _items.Length;

    /// <summary>
    /// 固定列数（0 = 按内容宽度自动换行）。设成 3 时按钮等宽地排成 3 列，
    /// 比"自动换行"更整齐：五个按钮自动换行会排成 4 + 1，最后一行孤零零一个。
    /// </summary>
    public int Columns;

    /// <summary>把某一个按钮标成危险动作（红字红底）。-1 表示都不标。</summary>
    public void SetDanger(int index) => _danger = index;

    private float Measure(int width)
    {
        float s = Ui.S(this);
        float h = BtnH * s;
        float gapY = GapY * s;
        int cols = Columns > 0 ? Math.Min(Columns, Math.Max(1, _items.Length)) : 0;
        float colW = cols > 0 ? (width - (cols - 1) * GapX * s) / cols : 0;

        var list = new List<RectangleF>(_items.Length);
        float x = 0;
        float y = 0;
        int row = 0;
        int inRow = 0;

        foreach (string text in _items)
        {
            if (cols > 0)
            {
                if (inRow == cols)
                {
                    inRow = 0;
                    row++;
                }

                y = row * (h + gapY);
                list.Add(new RectangleF(inRow * (colW + GapX * s), y, colW, h));
                inRow++;
            }
            else
            {
                float w = TextRenderer.MeasureText(text, Font).Width + 24 * s;
                if (x > 0 && x + w > width)
                {
                    x = 0;
                    y += h + gapY;
                }

                list.Add(new RectangleF(x, y, w, h));
                x += w + GapX * s;
            }
        }

        _rects = list.ToArray();
        _measuredWidth = width;
        return cols > 0 ? row * (h + gapY) + h : y + h;
    }

    public override Size GetPreferredSize(Size proposed)
    {
        int w = proposed.Width > 0 ? proposed.Width : Math.Max(1, ClientSize.Width);
        return new Size(w, (int)Math.Ceiling(Measure(w)));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = Ui.S(this);

        if (_measuredWidth != Width)
        {
            Measure(Width);
        }

        for (int i = 0; i < _rects.Length; i++)
        {
            RectangleF r = _rects[i];
            bool danger = i == _danger;
            bool hover = i == _hot;
            bool press = i == _down;

            Color face = danger
                ? (press ? Ui.DangerHot : Ui.DangerSoft)
                : (press ? Ui.BtnDown : hover ? Ui.BtnHot : Ui.BtnFace);
            Color line = danger ? Color.FromArgb(242, 210, 207) : Ui.BtnLine;
            Color ink = danger ? Ui.Danger : Ui.Ink;

            Ui.Fill(g, face, r, 8 * s);
            Ui.Stroke(g, line, r, 8 * s, Math.Max(1f, s));
            Ui.Text(g, _items[i], Font, ink, Rectangle.Round(r), ContentAlignment.MiddleCenter);
        }
    }

    private int HitButton(Point p)
    {
        for (int i = 0; i < _rects.Length; i++)
        {
            if (_rects[i].Contains(p))
            {
                return i;
            }
        }

        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int index = HitButton(e.Location);
        if (index != _hot)
        {
            _hot = index;
            Cursor = index >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hot >= 0 || _down >= 0)
        {
            _hot = -1;
            _down = -1;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            _down = HitButton(e.Location);
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        int index = HitButton(e.Location);
        if (e.Button == MouseButtons.Left && index >= 0 && index == _down)
        {
            Clicked?.Invoke(index);
        }

        _down = -1;
        Invalidate();
    }
}

/// <summary>几行"标签 + 值"，值用等宽字体，数字跳变时不会左右抖。</summary>
internal sealed class InfoList : Control
{
    public const int RowH = 20;

    private readonly string[] _labels;
    private readonly string[] _values;

    public InfoList(params string[] labels)
    {
        _labels = labels;
        _values = new string[labels.Length];
        Array.Fill(_values, "—");
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
            | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
    }

    public void SetValue(int index, string value)
    {
        if (_values[index] == value)
        {
            return;
        }

        _values[index] = value;
        Invalidate();
    }

    public override Size GetPreferredSize(Size proposed)
    {
        float s = Ui.S(this);
        return new Size(proposed.Width > 0 ? proposed.Width : ClientSize.Width, (int)(RowH * _labels.Length * s));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        float s = Ui.S(this);
        int rowH = (int)(RowH * s);
        for (int i = 0; i < _labels.Length; i++)
        {
            int y = i * rowH;
            // 标签留空就当成一行脚注，值从最左边起排 —— 版本号这种一行说明不用摆成表单
            int labelW = _labels[i].Length == 0 ? 0 : (int)(48 * s);
            if (labelW > 0)
            {
                Ui.Text(g, _labels[i], Font, Ui.Sub,
                    new Rectangle((int)(2 * s), y, labelW, rowH));
            }

            Ui.Text(g, _values[i], Font, Ui.Dim,
                new Rectangle((int)(2 * s) + labelW, y, Width - (int)(4 * s) - labelW, rowH));
        }
    }
}


/// <summary>
/// 左侧分类导航：一列大条目（形象 / 外观 / 行为 / 台词 / 系统），选中的那条铺一块淡蓝圆角。
///
/// 为什么改成一列：功能一多，原来那种"从上往下一条条卡片"的排法只能越接越长，
/// 窗口要么高过屏幕、要么天天滚动条伺候。分类之后每一页只放一块内容，窗口也就成了正常比例。
/// </summary>
internal sealed class NavList : Control
{
    public const int ItemH = 42;
    private const int PadTop = 14;
    private const int PadX = 12;

    private string[] _items = Array.Empty<string>();
    private int _selected;
    private int _hot = -1;

    public event Action<int>? Selected;

    public NavList()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Ui.Card;
    }

    public void SetItems(params string[] items)
    {
        if (_items.SequenceEqual(items))
        {
            return;
        }

        _items = items;
        _hot = -1;
        Invalidate();
    }

    public void SetSelected(int index)
    {
        if (_selected == index || index < 0 || index >= _items.Length)
        {
            return;
        }

        _selected = index;
        Invalidate();
    }

    private int ItemTop(int index, float s) => (int)((PadTop + index * ItemH) * s);

    private int HitItem(int y)
    {
        float s = Ui.S(this);
        int idx = (int)((y - PadTop * s) / (ItemH * s));
        return idx >= 0 && idx < _items.Length ? idx : -1;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = Ui.S(this);

        g.Clear(Ui.Card);
        // 右侧一条细线，把导航和内容区分开（不画这条时两片浅色界线糊在一起）
        Ui.Fill(g, Ui.Line, new RectangleF(Width - Math.Max(1f, s), 0, Math.Max(1f, s), Height), 0);

        int padX = (int)(PadX * s);
        int itemH = (int)(ItemH * s);
        using var bold = new Font(Font, FontStyle.Bold);

        for (int i = 0; i < _items.Length; i++)
        {
            int y = ItemTop(i, s);
            var row = new RectangleF(padX, y + (int)(2 * s), Width - padX * 2, itemH - (int)(4 * s));
            bool on = i == _selected;

            if (on)
            {
                Ui.Fill(g, Ui.AccentSoft, row, 9 * s);
                // 左边一小条实色，眼睛不用找也知道现在停在哪一页
                Ui.Fill(g, Ui.Accent, new RectangleF(row.X + 4 * s, row.Y + 11 * s, 3.2f * s, row.Height - 22 * s), 1.6f * s);
            }
            else if (i == _hot)
            {
                Ui.Fill(g, Color.FromArgb(9, 20, 30, 60), row, 9 * s);
            }

            Ui.Text(g, _items[i], on ? bold : Font, on ? Ui.Accent : Ui.Ink,
                new Rectangle((int)((PadX + 18) * s), y, Width - (int)((PadX + 18) * s) - padX, itemH));
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int idx = HitItem(e.Y);
        if (idx != _hot)
        {
            _hot = idx;
            Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hot >= 0)
        {
            _hot = -1;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        int idx = HitItem(e.Y);
        if (idx >= 0 && idx != _selected)
        {
            _selected = idx;
            Invalidate();
            Selected?.Invoke(idx);
        }
    }
}

///
/// <summary>
/// 形象列表：一行一个形象，左边小头像、名字、版本号和来源，选中的那行铺淡蓝 + 右侧"使用中"。
///
/// 这里每行是一个圆角小圆头像 + 两行字，自绘比拼原生控件省事，也和面板其它控件的样式一致。
/// 头像的位图由 PetForm 管（它缓存、它释放），这里只负责画。
/// </summary>
internal sealed class SkinList : Control
{
    public const int RowH = 54;

    private List<SkinChoice> _items = new();
    private string _selectedId = "";
    private int _hot = -1;

    public event Action<string>? Picked;

    public SkinList()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
            | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
    }

    /// <summary>换一批数据。内容没变就只更新选中项，免得每 250 毫秒重画一遍。</summary>
    public void SetItems(IReadOnlyList<SkinChoice> items, string selectedId)
    {
        bool same = items.Count == _items.Count;
        if (same)
        {
            for (int i = 0; i < items.Count; i++)
            {
                SkinChoice a = items[i];
                SkinChoice b = _items[i];
                if (a.Id != b.Id || a.Name != b.Name || a.Version != b.Version
                    || a.Source != b.Source || !ReferenceEquals(a.Thumb, b.Thumb))
                {
                    same = false;
                    break;
                }
            }
        }

        if (!same)
        {
            _items = new List<SkinChoice>(items);
            _hot = -1;
            Invalidate();
        }

        SetSelected(selectedId);
    }

    public void SetSelected(string id)
    {
        if (_selectedId == id)
        {
            return;
        }

        _selectedId = id;
        Invalidate();
    }

    public override Size GetPreferredSize(Size proposed)
    {
        float s = Ui.S(this);
        int w = proposed.Width > 0 ? proposed.Width : Math.Max(1, ClientSize.Width);
        return new Size(w, (int)(RowH * Math.Max(1, _items.Count) * s));
    }

    private int HitRow(int y)
    {
        float s = Ui.S(this);
        int row = (int)(y / (RowH * s));
        return row >= 0 && row < _items.Count ? row : -1;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = Ui.S(this);

        if (_items.Count == 0)
        {
            Ui.Text(g, "没有找到形象包", Font, Ui.Dim, new Rectangle(0, 0, Width, (int)(RowH * s)));
            return;
        }

        int rowH = (int)(RowH * s);
        int thumb = (int)(40 * s);
        using var nameFont = new Font(Font, FontStyle.Bold);
        using var smallFont = new Font(Font.FontFamily, Font.Size - 0.5f, FontStyle.Regular, GraphicsUnit.Point);

        for (int i = 0; i < _items.Count; i++)
        {
            SkinChoice item = _items[i];
            int y = i * rowH;
            bool on = string.Equals(item.Id, _selectedId, StringComparison.OrdinalIgnoreCase);

            if (on)
            {
                Ui.Fill(g, Ui.AccentSoft, new RectangleF(0, y + 1, Width, rowH - 2), 9 * s);
            }
            else if (i == _hot)
            {
                Ui.Fill(g, Color.FromArgb(9, 20, 30, 60), new RectangleF(0, y + 1, Width, rowH - 2), 9 * s);
            }

            // 头像：圆角裁一张，没图就画个浅灰圆块占位
            int tx = (int)(8 * s);
            int ty = y + (rowH - thumb) / 2;
            var slot = new RectangleF(tx, ty, thumb, thumb);
            if (item.Thumb != null)
            {
                using GraphicsPath clip = Ui.Round(slot, 10 * s);
                GraphicsState state = g.Save();
                g.SetClip(clip);
                g.DrawImage(item.Thumb, slot);
                g.Restore(state);
            }
            else
            {
                Ui.Fill(g, Ui.Track, slot, 10 * s);
            }

            int textLeft = tx + thumb + (int)(12 * s);
            int right = (int)(10 * s);
            int versionW = (int)(60 * s);
            Ui.Text(g, item.Name, nameFont, on ? Ui.Ink : Ui.Ink,
                new Rectangle(textLeft, y + (int)(7 * s), Width - textLeft - right - versionW, (int)(20 * s)));
            Ui.Text(g, "v" + item.Version, smallFont, Ui.Sub,
                new Rectangle(Width - right - versionW, y + (int)(8 * s), versionW, (int)(18 * s)),
                ContentAlignment.MiddleRight);

            string sub = on ? item.Source + " · 使用中" : item.Source;
            Ui.Text(g, sub, smallFont, on ? Ui.Accent : Ui.Dim,
                new Rectangle(textLeft, y + (int)(27 * s), Width - textLeft - right, (int)(18 * s)));

            // 行与行之间一条极淡的分隔线，最后一行的下面不画
            if (i < _items.Count - 1)
            {
                Ui.Fill(g, Ui.Line, new RectangleF(textLeft, y + rowH - 1, Width - textLeft - right, Math.Max(1f, s)), 0);
            }
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int row = HitRow(e.Y);
        if (row != _hot)
        {
            _hot = row;
            Cursor = row >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hot >= 0)
        {
            _hot = -1;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        int row = HitRow(e.Y);
        if (row >= 0 && row < _items.Count)
        {
            Picked?.Invoke(_items[row].Id);
        }
    }
}
