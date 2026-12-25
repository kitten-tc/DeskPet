using System.Diagnostics;
using System.Drawing.Imaging;

namespace DeskPet;

/// <summary>
/// 控制面板：把右键菜单里那些开关搬进一个常驻窗口。
///
/// 为什么要它：调试时每次都要右键 → 找到「大小」→ 再点「小」，一个来回三轮；
/// 而且菜单是"点一下就关"，看不到它现在到底是走、是爬墙、还是卡在秋千上。
/// 面板里状态是实时刷的，动作按钮是一键触发的。
///
/// 外观全部自绘（见 SettingsUi.cs）：WinForms 原生控件的 3D 边框是 Windows 95 的审美，
/// 一屏 CheckBox + RadioButton + 灰按钮，怎么调间距都像调试工具。
/// 这里改成"浅灰底 + 白圆角卡片 + 分段选择器 + 滑动开关"，窗口本身也不要系统标题栏。
///
/// 以后加功能怎么改：
///   1. 在 PetForm 里加一个 internal 方法（例如 SetBark(bool on)）；
///   2. 在 BuildUi() 里 Card("分组名", 控件…) 开一块，控件从 ToggleList / SegList /
///      ChoiceList / ButtonBar 里挑一个，回调直接调第 1 步那个方法；要回填的状态写进 Sync()。
/// 面板本身不认识任何业务逻辑，PetForm 也不引用面板 —— 加功能只碰这两个文件。
/// </summary>
public sealed class SettingsForm : Form
{
    // 逻辑像素（96 DPI 下的值）。这台机器系统缩放 125%，实际乘 1.25。
    private const int PanelWidth = 404;
    private const int TitleH = 44;
    private const int PadX = 14;
    private const int TitleBtnW = 34;
    private const int TitleBtnH = 30;

    private readonly PetForm _pet;
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 250 };
    private readonly Panel _body;
    private readonly StackPanel _root;

    private readonly StatusHeader _status = new();
    private readonly SegList _scale;
    private readonly ToggleList _look;
    private readonly ChoiceList _roam;
    private readonly ToggleList _behave;
    private readonly ButtonBar _acts;
    private readonly ToggleList _system;
    private readonly ButtonBar _systemButtons;
    private readonly InfoList _version;

    private readonly (string Name, float Value)[] _presets;

    /// <summary>
    /// 初始化控件和"从外部同步回来"时置 true。
    /// 不让这些程序性的赋值走用户回调 —— 否则每 250 毫秒刷新一遍就等于每遍都点了一次开关。
    /// </summary>
    private bool _quiet;

    private int _hotTitle = -1;
    private bool _moving;
    private Point _moveFrom;
    private int _scroll;

    public SettingsForm(PetForm pet)
    {
        _pet = pet;
        _presets = pet.ScaleOptions;

        _scale = new SegList(_presets.Select(p => p.Name).ToArray());
        _look = new ToggleList(new[] { "始终置顶", "说话气泡" });
        _roam = new ChoiceList(new[] { "待在任务栏（安静散步）", "到处走走（整屏漫游）", "跟着鼠标走" });
        _behave = new ToggleList(new[] { "看向鼠标（转头 / 歪身）", "让它睡觉" });
        _acts = new ButtonBar("爬屏幕边框", "荡秋千", "甩一下", "回到任务栏", "说句话");
        _acts.Columns = 3;
        _system = new ToggleList(new[] { "鼠标穿透（点不到它）", "开机自动启动" });
        _systemButtons = new ButtonBar("打开设置文件夹", "退出桌宠");
        _systemButtons.SetDanger(1);
        _version = new InfoList(string.Empty);

        // 不要系统标题栏。原因不只是"好看"：系统标题栏的按钮是 Windows 自己的灰色方块，
        // 跟自绘的圆角卡片放一起就明显是两套东西。代价是自己实现拖动和最小化，成本很低。
        FormBorderStyle = FormBorderStyle.None;
        BackColor = Ui.Page;
        Text = "桌宠 · 控制面板";
        Font = new Font("Microsoft YaHei UI", 9f);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        ShowIcon = false;
        MaximizeBox = false;
        MinimizeBox = false;
        KeyPreview = true;
        // 桌宠自己是 TopMost，面板不置顶就会被它盖住 —— 调大小时看不见人物就很别扭
        TopMost = true;

        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

        _body = new Panel { BackColor = Ui.Page };
        Controls.Add(_body);

        _root = new StackPanel { Gap = 10, PadTop = 12, PadBottom = 12, BackColor = Ui.Page };
        _body.Controls.Add(_root);

        BuildUi();
        Wire();

        _refresh.Tick += (_, _) => Sync();
        _refresh.Start();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // 无边框窗口默认是直角。Win11 上让 DWM 按系统规范裁圆角；
        // Win10 上这个属性不认识，调用失败也不会有什么副作用。
        try
        {
            int round = 2; // DWMWCP_ROUND
            NativeMethods.DwmSetWindowAttribute(Handle, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */, ref round, sizeof(int));
        }
        catch
        {
            // 老系统 / 远程桌面里没有这个接口，直角也能用
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Relayout();
        Sync();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Relayout();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _refresh.Stop();
        _refresh.Dispose();
        base.OnFormClosed(e);
    }

    // ─────────────────────────── 界面 ───────────────────────────

    private void BuildUi()
    {
        // 最上面放状态：调试时眼睛基本只盯这几行，所以不给它套卡片，直接铺在页面底色上
        _root.Controls.Add(_status);

        _root.Controls.Add(Card("外观", _scale, _look));
        _root.Controls.Add(Card("行为", _roam, _behave));
        _root.Controls.Add(Card("表演一下（调试）", _acts));
        _root.Controls.Add(Card("系统", _system, _systemButtons, _version));
    }

    private CardPanel Card(string caption, params Control[] content)
    {
        var card = new CardPanel { Caption = caption };
        foreach (Control control in content)
        {
            card.Body.Controls.Add(control);
        }

        return card;
    }

    private void Wire()
    {
        // 面板上的每一次操作都只是调 PetForm 的 internal 方法 —— 和右键菜单调的是同一批，
        // 所以两边永远不会出现"面板改了、菜单没改"这种分叉。
        _scale.Changed += index =>
        {
            if (!_quiet)
            {
                _pet.SetScale(_presets[index].Value);
            }
        };

        _look.Toggled += (index, on) =>
        {
            if (_quiet)
            {
                return;
            }

            if (index == 0)
            {
                _pet.SetTopMost(on);
            }
            else
            {
                _pet.SetBubbles(on);
            }
        };

        _roam.Changed += index =>
        {
            if (!_quiet)
            {
                _pet.SetRoam((RoamMode)index);
            }
        };

        _behave.Toggled += (index, on) =>
        {
            if (_quiet)
            {
                return;
            }

            if (index == 0)
            {
                _pet.SetLookAtMouse(on);
            }
            else
            {
                _pet.SetSleep(on);
            }
        };

        _acts.Clicked += index =>
        {
            switch (index)
            {
                case 0:
                    _pet.ClimbNow();
                    break;
                case 1:
                    _pet.SwingNow();
                    break;
                case 2:
                    _pet.ThrowNow();
                    break;
                case 3:
                    _pet.ReturnToGround();
                    break;
                default:
                    _pet.SayRandomLine();
                    break;
            }
        };

        _system.Toggled += (index, on) =>
        {
            if (_quiet)
            {
                return;
            }

            if (index == 0)
            {
                _pet.SetClickThrough(on);
            }
            else
            {
                _pet.SetAutoStartEnabled(on);
            }
        };

        _systemButtons.Clicked += index =>
        {
            if (index == 0)
            {
                try
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", "\"" + PetSettings.DirectoryPath + "\"")
                    {
                        UseShellExecute = true
                    });
                }
                catch
                {
                    // 打不开资源管理器就算了，不是什么要命的事
                }
            }
            else
            {
                _pet.ExitApp();
            }
        };
    }

    /// <summary>
    /// 按内容算窗口高度。以前是写死 ClientSize=806 再靠滚动条兜，内容一改就得重新试数字；
    /// 现在内容多高窗口就多高，超过屏幕才允许滚动。
    /// </summary>
    private void Relayout()
    {
        float s = Ui.S(this);
        int width = (int)Math.Round(PanelWidth * s);
        int padX = (int)Math.Round(PadX * s);
        int inner = Math.Max(1, width - padX * 2);
        int titleH = (int)Math.Round(TitleH * s);

        int rootH = _root.GetPreferredSize(new Size(inner, 0)).Height;
        int maxBody = Math.Max((int)(220 * s), Screen.PrimaryScreen!.WorkingArea.Height - titleH - (int)(24 * s));
        int bodyH = Math.Min(rootH, maxBody);

        ClientSize = new Size(width, titleH + bodyH);
        _body.SetBounds(0, titleH, width, bodyH);

        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, rootH - bodyH));
        _root.SetBounds(padX, -_scroll, inner, rootH);
    }

    // ─────────────────────────── 绘制 ───────────────────────────

    private Rectangle TitleButtonRect(float s, int index)
    {
        int w = (int)(TitleBtnW * s);
        int h = (int)(TitleBtnH * s);
        // 从右往左：关闭、最小化，都离窗口边留一点，别贴着圆角
        int right = Width - (int)(10 * s) - (index + 1) * w - index * (int)(4 * s);
        return new Rectangle(right, (int)(7 * s), w, h);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Ui.Page);

        float s = Ui.S(this);
        int titleH = (int)(TitleH * s);

        // 标题左边一个小色点，纯装饰，让标题栏不至于空得像记事本
        int dot = (int)(7 * s);
        using (var dotBrush = new SolidBrush(Ui.Accent))
        {
            g.FillEllipse(dotBrush, new Rectangle((int)(PadX * s), (titleH - dot) / 2, dot, dot));
        }

        using var titleFont = new Font(Font.FontFamily, Font.Size + 1.5f, FontStyle.Bold, GraphicsUnit.Point);
        Ui.Text(g, "控制面板", titleFont, Ui.Ink,
            new Rectangle((int)((PadX + 14) * s), 0, Width, titleH));

        DrawTitleButton(g, s, TitleButtonRect(s, 0), _hotTitle == 0, false);
        DrawTitleButton(g, s, TitleButtonRect(s, 1), _hotTitle == 1, true);
    }

    private static void DrawTitleButton(Graphics g, float s, Rectangle r, bool hot, bool close)
    {
        if (hot)
        {
            Color back = close ? Color.FromArgb(226, 62, 48) : Color.FromArgb(226, 230, 238);
            Ui.Fill(g, back, r, 7 * s);
        }

        Color ink = hot && close ? Color.White : Ui.Ink;
        int cx = r.X + r.Width / 2;
        int cy = r.Y + r.Height / 2;
        int arm = (int)(5 * s);
        using var pen = new Pen(ink, Math.Max(1.2f, 1.2f * s));
        if (close)
        {
            g.DrawLine(pen, cx - arm, cy - arm, cx + arm, cy + arm);
            g.DrawLine(pen, cx + arm, cy - arm, cx - arm, cy + arm);
        }
        else
        {
            g.DrawLine(pen, cx - arm, cy, cx + arm, cy);
        }
    }

    // ─────────────────────────── 标题栏交互 ───────────────────────────

    private int HitTitleButton(Point p)
    {
        float s = Ui.S(this);
        for (int i = 0; i < 2; i++)
        {
            if (TitleButtonRect(s, i).Contains(p))
            {
                return i;
            }
        }

        return -1;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        int button = HitTitleButton(e.Location);
        if (button == 1)
        {
            Close();
            return;
        }

        if (button == 0)
        {
            WindowState = FormWindowState.Minimized;
            return;
        }

        if (e.Y < TitleH * Ui.S(this))
        {
            _moving = true;
            _moveFrom = e.Location;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        int hot = HitTitleButton(e.Location);
        if (e.Y < TitleH * Ui.S(this) && hot < 0)
        {
            hot = -1;
        }

        if (hot != _hotTitle)
        {
            _hotTitle = hot;
            Cursor = hot >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate(new Rectangle(0, 0, Width, (int)(TitleH * Ui.S(this))));
        }

        if (_moving)
        {
            // 用鼠标的屏幕坐标反算窗口位置，而不是累加 Location：
            // 累加会跟着窗口一起漂，鼠标稍微快一点窗口就追不上。
            Point now = Cursor.Position;
            Location = new Point(now.X - _moveFrom.X, now.Y - _moveFrom.Y);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _moving = false;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (!_moving && _hotTitle >= 0)
        {
            _hotTitle = -1;
            Cursor = Cursors.Default;
            Invalidate(new Rectangle(0, 0, Width, (int)(TitleH * Ui.S(this))));
        }
    }

    /// <summary>滚轮：内容比窗口高时才滚。子控件的滚轮会冒泡到这里。</summary>
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        float s = Ui.S(this);
        int max = Math.Max(0, _root.Height - _body.ClientSize.Height);
        if (max == 0)
        {
            return;
        }

        int step = (int)(36 * s) * Math.Sign(e.Delta);
        int next = Math.Clamp(_scroll - step, 0, max);
        if (next != _scroll)
        {
            _scroll = next;
            _root.Top = -next;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
        {
            Close();
        }
    }

    // ─────────────────────────── 刷新 ───────────────────────────

    /// <summary>
    /// 每秒 4 次把面板上的控件和真实状态对齐。
    /// 从右键菜单改了设置、或者人物自己换了个状态，面板要跟着变，否则会显示成旧值骗人。
    /// </summary>
    private void Sync()
    {
        if (IsDisposed)
        {
            return;
        }

        _quiet = true;
        try
        {
            PetBrain brain = _pet.Brain;
            PetSettings settings = _pet.Settings;

            _status.Update(
                StateText(brain.State),
                StateColor(brain.State),
                $"{brain.FootScreenX:0}, {brain.FootScreenY:0}",
                $"{ScaleName(settings.Scale)} {settings.Scale:0.##}× · 窗口 {brain.Width}×{brain.Height}");

            _look.Set(0, settings.TopMost);
            _look.Set(1, settings.ShowBubbles);
            _behave.Set(0, settings.LookAtMouse);
            _behave.Set(1, brain.State == PetState.Sleep);
            _system.Set(0, settings.ClickThrough);
            _system.Set(1, _pet.AutoStartEnabled());

            _roam.SetSelected((int)brain.Mode);

            int picked = -1;
            for (int i = 0; i < _presets.Length; i++)
            {
                if (Math.Abs(_presets[i].Value - settings.Scale) < 0.01f)
                {
                    picked = i;
                    break;
                }
            }

            _scale.SetSelected(picked);

            _version.SetValue(0, "v" + AppInfo.Version + " • .NET 9 / win-x64");
        }
        finally
        {
            _quiet = false;
        }
    }

    private static string StateText(PetState state) => state switch
    {
        PetState.Idle => "待机",
        PetState.Walk => "走路",
        PetState.Sleep => "睡觉",
        PetState.Jump => "跳一下",
        PetState.Happy => "开心",
        PetState.Dragged => "被拎起来",
        PetState.Climb => "爬墙",
        PetState.Swing => "荡秋千",
        _ => state.ToString()
    };

    private static Color StateColor(PetState state) => state switch
    {
        PetState.Walk or PetState.Jump or PetState.Happy => Ui.Accent,
        PetState.Climb => Color.FromArgb(120, 92, 214),
        PetState.Swing => Color.FromArgb(30, 160, 150),
        PetState.Dragged => Color.FromArgb(230, 140, 40),
        PetState.Sleep => Color.FromArgb(150, 157, 168),
        _ => Color.FromArgb(90, 196, 132)
    };

    private static string ScaleName(float scale) => scale switch
    {
        < 0.7f => "迷你",
        < 0.9f => "小",
        < 1.15f => "标准",
        < 1.5f => "大",
        _ => "巨型"
    };

    // ─────────────────────────── 预览 ───────────────────────────

    /// <summary>
    /// 把面板画成一张 PNG（不依赖屏幕截屏）。
    ///
    /// 为什么需要：桌宠全屏打游戏的时候 CopyFromScreen 只能抓到游戏画面，
    /// PrintWindow 对分层窗口又一片黑，改外观时根本没法核对效果。
    /// DrawToBitmap 走的是 WM_PRINT，自绘控件会把 OnPaint 的内容原样吐到这张位图上。
    /// 例：DeskPet.exe --panelshot 面板.png
    /// </summary>
    public static void RenderPreview(PetForm pet, string path)
    {
        using var form = new SettingsForm(pet);
        form.Show();
        Application.DoEvents();
        form.Relayout();
        form.Sync();
        Application.DoEvents();

        using var bmp = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
        bmp.Save(path, ImageFormat.Png);
        form.Close();
    }
}
