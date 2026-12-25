using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Microsoft.Win32;

namespace DeskPet;

/// <summary>
/// 桌宠主窗口：把「大脑」（PetBrain）、「骨架」（PetRig）和「画师」（SpritePainter）串起来，
/// 并负责鼠标拖拽、点击互动、右键菜单、托盘图标、设置保存。
/// </summary>
public sealed class PetForm : LayeredWindow
{
    // 台词都在这里，想换直接改数组即可。
    private static readonly string[] IdleLines =
    {
        "嗯？在忙吗",
        "我就站在这儿，不吵你",
        "今天的桌面还算干净嘛",
        "记得起来走两步，坐久了腰疼",
        "别一直盯着我看，我会不好意思的",
        "有点无聊…陪我说句话吧",
        "喝水提醒：现在就是好时机",
        "偷偷说一句：你其实很厉害",
        "要不要休息一小会儿",
        "工作再忙也要按时吃饭呀",
        "我刚刚是不是走得有点快",
        "窗外的光看起来不错",
        "有需要就喊我一声",
        "今天也陪着你",
        "鼠标好忙呀，我看得眼睛都花了",
        "嘿嘿，我在偷看你工作"
    };

    private static readonly string[] PatLines =
    {
        "嘿嘿…好舒服",
        "再摸一下嘛",
        "唔…头发要乱啦",
        "被摸头了，开心",
        "诶嘿…今天也元气满满"
    };

    private static readonly string[] PokeLines =
    {
        "嗯？怎么啦",
        "我在我在",
        "诶嘿，被你发现了",
        "别戳啦，有点痒",
        "要陪我说说话吗"
    };

    private static readonly string[] PickLines =
    {
        "哇啊——",
        "放我下来啦",
        "要飞起来了！",
        "嘿，轻一点嘛"
    };

    private static readonly string[] ThrowLines =
    {
        "哇啊啊——飞出去了！",
        "慢、慢一点！",
        "天旋地转……",
        "我、我会飞？"
    };

    private static readonly (string Name, float Value)[] ScalePresets =
    {
        ("迷你", 0.6f),
        ("小", 0.8f),
        ("标准", 1.0f),
        ("大", 1.3f),
        ("巨型", 1.7f)
    };

    private readonly PetSettings _settings;
    private readonly PetBrain _brain = new();
    private readonly PetRig _rig = new();
    private readonly System.Windows.Forms.Timer _frameTimer = new() { Interval = 33 };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Random _random = new();

    private ContextMenuStrip _menu = null!;
    private NotifyIcon _tray = null!;
    private Icon? _trayIcon;
    private ToolStripMenuItem _sleepItem = null!;
    private ToolStripMenuItem _topMostItem = null!;
    private ToolStripMenuItem _clickThroughItem = null!;
    private ToolStripMenuItem _autoStartItem = null!;
    private ToolStripMenuItem _bubbleItem = null!;
    private ToolStripMenuItem _lookItem = null!;
    private ToolStripMenuItem _modeGroundItem = null!;
    private ToolStripMenuItem _modeFreeItem = null!;
    private ToolStripMenuItem _modeChaseItem = null!;
    private ToolStripMenuItem[] _scaleItems = Array.Empty<ToolStripMenuItem>();

    private SpeechBubble? _bubble;

    /// <summary>控制面板。非模态，同一时间只开一个：再点一次就把已经开着的那个提到前面。</summary>
    private SettingsForm? _panel;

    private bool _pressed;
    private bool _dragging;
    private bool _pressOnHead;
    private Point _pressStart;
    private Point _dragOffset;

    /// <summary>光标此刻是不是停在头顶上（摸头中）。</summary>
    private bool _patHover;

    /// <summary>这一趟摸头已经在头顶范围里累计滑了多少物理像素。</summary>
    private float _patStroke;

    /// <summary>上一帧的光标位置，用来算上面那个累计位移。</summary>
    private Point? _patLastCursor;

    /// <summary>最近一次算出来的头顶判定框，只给调试日志看。</summary>
    private string _patBoxDebug = "-";

    /// <summary>累计滑动多少像素才算"摸了一下"。18 px 大约是手轻轻摸过半个脑袋的距离。</summary>
    private const float PatStrokeDistance = 18f;

    /// <summary>单帧位移超过它就不算"手摸"，是光标瞬移 / 甩鼠标。120 DPI 下约 4 毫米。</summary>
    private const float PatJumpLimit = 60f;

    /// <summary>上一句摸头台词的时间点，避免鼠标在脑袋上蹭来蹭去就一直说话。</summary>
    private double _lastPatLineAt = -10;

    /// <summary>拖动中光标最近 0.16 秒的轨迹，用来算松手时的甩出速度。</summary>
    private readonly Queue<(double At, Point Pt)> _dragSamples = new();

    private double _lastTick;
    private float _dpiScale = 1f;
    private float _chatCountdown = 70f;

    // 只有设置环境变量 DESKPET_DEBUG=1 才写诊断日志；正常使用完全不碰文件。
    private static readonly bool DebugEnabled = Environment.GetEnvironmentVariable("DESKPET_DEBUG") == "1";
    private double _nextDebugAt;

    public PetForm()
    {
        _settings = PetSettings.Load();
        _settings.Scale = Math.Clamp(_settings.Scale, 0.5f, 2f);
        _rig.Enabled = _settings.LookAtMouse;

        Text = "桌宠";
        Name = "PetForm";
        TopMost = _settings.TopMost;
        ClickThrough = _settings.ClickThrough;
        SetStyle(ControlStyles.StandardDoubleClick, true);

        BuildMenu();
        ApplySize(initial: true);
        _brain.SetMode(_settings.Roam);
        BuildTrayIcon();

        _frameTimer.Tick += OnFrame;
        DpiChanged += (_, _) => ApplySize(initial: false);
        HookDemoIfAsked();
    }

    /// <summary>
    /// 调试用：设环境变量 DESKPET_DEMO=swing|climb|throw 后启动，两秒后自动表演一次。
    /// 光是随机触发的话很难正好蹲到动作，实机截图全靠它。
    /// </summary>
    private void HookDemoIfAsked()
    {
        string demo = (Environment.GetEnvironmentVariable("DESKPET_DEMO") ?? string.Empty).Trim().ToLowerInvariant();
        if (demo.Length == 0)
        {
            return;
        }

        var timer = new System.Windows.Forms.Timer { Interval = 2000 };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            timer.Dispose();
            switch (demo)
            {
                case "swing":
                    _brain.BeginSwing(6f);
                    break;
                case "climb":
                    _brain.StartClimbTo(_brain.FootScreenX > _brain.ScreenArea.Left + _brain.ScreenArea.Width * 0.5f ? 1 : -1,
                        _brain.ScreenArea.Top + _brain.CharacterHeight * 0.10f);
                    break;
                case "throw":
                    _brain.BeginDrag();
                    _brain.EndDrag(1150f, -820f);
                    break;
            }
        };
        timer.Start();
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _lastTick = _clock.Elapsed.TotalSeconds;
        _frameTimer.Start();
        RenderFrame();
        Say("我来啦～右键有菜单，按住我可以拎走");
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);

        if (Visible)
        {
            _lastTick = _clock.Elapsed.TotalSeconds;
            _frameTimer.Start();
            if (IsHandleCreated)
            {
                RenderFrame();
            }
        }
        else
        {
            _frameTimer.Stop();
        }
    }

    protected override void OnRender(Graphics g, int width, int height)
    {
        PetRenderer.Render(g, width, height, _brain, _rig);
    }

    // ─────────────────────────── 每一帧 ───────────────────────────

    private void OnFrame(object? sender, EventArgs e)
    {
        double now = _clock.Elapsed.TotalSeconds;
        float dt = (float)(now - _lastTick);
        _lastTick = now;

        if (dt <= 0f)
        {
            return;
        }

        if (dt > 0.1f)
        {
            dt = 0.1f;
        }

        Point cursor = Cursor.Position;

        if (_dragging)
        {
            _brain.X = cursor.X - _dragOffset.X;
            _brain.Y = cursor.Y - _dragOffset.Y;
            RememberDragSample(cursor);
        }

        var foot = new Point((int)_brain.FootScreenX, (int)_brain.FootScreenY);
        Screen screen = Screen.FromPoint(foot);
        _brain.ScreenArea = screen.WorkingArea;

        // 摸头要在 Update 之前判：Update 里会用"续到什么时候"把 Patted 过期掉，
        // 先续上再更新，鼠标停在头顶上的这段时间就是一帧都不掉。
        UpdatePatHover(cursor);

        _brain.Update(dt, cursor);

        // 骨架在大脑之后更新：它吃的就是大脑刚算出来的转身目标、视线和落点
        _rig.Enabled = _settings.LookAtMouse;
        _rig.Update(dt, _brain);

        MoveTo((int)Math.Round(_brain.X), (int)Math.Round(_brain.Y));
        RenderFrame();
        FollowBubble();
        DebugTick(now, cursor);

        _chatCountdown -= dt;
        if (_chatCountdown <= 0f)
        {
            _chatCountdown = 55f + (float)_random.NextDouble() * 75f;
            if (_brain.State is not (PetState.Sleep or PetState.Dragged) && _brain.Mode != RoamMode.Chase)
            {
                SayRandom();
            }
        }
    }

    private void DebugTick(double now, Point cursor)    {
        if (!DebugEnabled || now < _nextDebugAt)
        {
            return;
        }

        _nextDebugAt = now + 0.5;
        try
        {
            string path = Environment.GetEnvironmentVariable("DESKPET_DEBUG_LOG")
                ?? Path.Combine(Path.GetTempPath(), "DeskPetDebug.log");
            Screen s = Screen.FromPoint(new Point((int)_brain.FootScreenX, (int)_brain.FootScreenY));
            string line =
                $"{DateTime.Now:HH:mm:ss.fff} t={now:F2} state={_brain.State} mode={_brain.Mode} " +
                $"X={_brain.X:F1} Y={_brain.Y:F1} W={_brain.Width} H={_brain.Height} dpi={DeviceDpi} " +
                $"area={_brain.ScreenArea} screen={s.Bounds} work={s.WorkingArea} " +
                $"left={Left} top={Top} size={Width}x{Height} cursor={cursor} " +
                $"walk=({_brain.MoveDirX:F2},{_brain.MoveDirY:F2}) turn={_rig.Turn:F2} back={_rig.Back:F2} " +
                $"pat={(int)(_brain.Patted ? 1 : 0)} stroke={_patStroke:F0} " +
                $"hb={_patBoxDebug}";
            File.AppendAllText(path, line + Environment.NewLine);
        }
        catch
        {
            // 诊断日志失败不影响桌宠
        }
    }

    // ─────────────────────────── 鼠标交互 ───────────────────────────

    /// <summary>
    /// 摸头：光标在头顶那一块里**滑动**够一段才算摸上（不是"点"，也不是"停着不动"）。
    ///
    /// 为什么要求滑动：原来只要光标落进判定框就触发，鼠标顺手从人物头上划过去、
    /// 甚至只是停在头顶发呆，它都会闭眼歪头，太容易误触。现在要真的"摸"一下。
    ///
    /// 用全局光标位置，不用 OnMouseMove：人物窗口只有 200~250 宽，鼠标停在头顶那撮呆毛
    /// 旁边时往往已经在窗口外（那里是透明的），靠窗口消息根本收不到。
    ///
    /// 一摸上就**打断**它手上的事：走路、发呆、跳、睡觉都会被打断（见 PetBrain.CanPat）；
    /// 只有被拎着、爬边框、荡秋千、还在空中不打断——那几种会让人停在半空。
    /// </summary>
    private void UpdatePatHover(Point cursor)
    {
        Rectangle box = PetRenderer.HeadHitBox(
            Width, Height, PetRenderer.HeadTopWindowY(Height, _brain, _rig));
        box.Offset(Left, Top);
        bool inside = box.Contains(cursor);
        _patBoxDebug = $"[{box.Left},{box.Top},{box.Right},{box.Bottom}]{(inside ? "IN" : "out")}";

        // 在头顶范围里累计"手滑了多远"。
        // 单帧位移超过 PatJumpLimit 的不算：切窗口、猛甩鼠标、光标瞬移都会一步跨很远，
        // 那不是"摸"，算进去就变成"光标路过就闭眼"。
        if (inside)
        {
            if (_patLastCursor is { } last)
            {
                float dx = cursor.X - last.X;
                float dy = cursor.Y - last.Y;
                float step = MathF.Sqrt(dx * dx + dy * dy);
                if (step <= PatJumpLimit)
                {
                    _patStroke += step;
                }
            }

            _patLastCursor = cursor;
        }
        else
        {
            // 离开就清零：下次还得重新摸一下，而不是"回到头上就自动闭眼"
            _patStroke = 0f;
            _patLastCursor = null;
        }

        bool wantPat = inside
            && (_brain.Patted || _patStroke >= PatStrokeDistance)
            && !_dragging && !_pressed && !_menu.Visible
            && _brain.CanPat;

        if (wantPat)
        {
            if (!_patHover)
            {
                _patHover = true;
                OnPatStart();
            }

            // 每帧续一次时限（0.35 秒），鼠标一走开就自然淡出，不用靠某个事件收尾
            _brain.PatHover();
            return;
        }

        _patHover = false;
    }

    /// <summary>刚被摸上的那一下：偶尔说一句，鼠标在脑袋上蹭来蹭去不会一直念台词。</summary>
    private void OnPatStart()
    {
        double now = _clock.Elapsed.TotalSeconds;
        if (now - _lastPatLineAt < 7.0)
        {
            return;
        }

        if (_random.NextDouble() < 0.45)
        {
            _lastPatLineAt = now;
            Say(PatRandom());
        }
    }

    /// <summary>
    /// 记下拖动过程里光标的最近几个位置。松手时用这段轨迹算"甩出去"的速度——
    /// 只看最后两点噪声太大，取最近 0.12 秒的位移更像人甩东西的手感。
    /// </summary>
    private void RememberDragSample(Point cursor)
    {
        _dragSamples.Enqueue((_clock.Elapsed.TotalSeconds, cursor));
        while (_dragSamples.Count > 1 && _clock.Elapsed.TotalSeconds - _dragSamples.Peek().At > 0.16)
        {
            _dragSamples.Dequeue();
        }

        while (_dragSamples.Count > 8)
        {
            _dragSamples.Dequeue();
        }
    }

    /// <summary>松手瞬间的抛物线初速（物理像素/秒）。</summary>
    private (float Vx, float Vy) DragThrowVelocity()
    {
        if (_dragSamples.Count < 2)
        {
            return (0f, 0f);
        }

        (double At, Point Pt) first = _dragSamples.Peek();
        (double At, Point Pt) last = _dragSamples.Last();
        double dt = last.At - first.At;
        if (dt < 0.012)
        {
            return (0f, 0f);
        }

        return (
            (float)((last.Pt.X - first.Pt.X) / dt),
            (float)((last.Pt.Y - first.Pt.Y) / dt));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        if (e.Button == MouseButtons.Right)
        {
            _menu.Show(Cursor.Position);
            return;
        }

        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        if (e.Clicks >= 2)
        {
            _pressed = false;
            _dragging = false;
            _brain.Poke(Cursor.Position, 1.5f);
            SayRandom(force: true);
            return;
        }

        _pressed = true;
        _dragging = false;
        _pressStart = Cursor.Position;
        _dragOffset = new Point(Cursor.Position.X - Left, Cursor.Position.Y - Top);
        _pressOnHead = e.Y < Height * PetRenderer.CenterRatio;
        _brain.ResetIdle();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (!_pressed || _dragging)
        {
            return;
        }

        int dx = Math.Abs(Cursor.Position.X - _pressStart.X);
        int dy = Math.Abs(Cursor.Position.Y - _pressStart.Y);

        if (dx + dy > 4)
        {
            _dragging = true;
            Capture = true;
            _brain.BeginDrag();
            if (_random.NextDouble() < 0.6)
            {
                Say(PickRandom(PickLines));
            }
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        if (e.Button != MouseButtons.Left || !_pressed)
        {
            return;
        }

        _pressed = false;
        Capture = false;

        if (_dragging)
        {
            _dragging = false;
            var (vx, vy) = DragThrowVelocity();
            _dragSamples.Clear();
            _brain.EndDrag(vx, vy);
            if (MathF.Abs(vx) + MathF.Abs(vy) > 420f && _random.NextDouble() < 0.7)
            {
                Say(PickRandom(ThrowLines));
            }

            return;
        }

        if (_brain.State == PetState.Sleep)
        {
            _brain.Wake();
            Say("唔…我醒啦");
        }
        else if (_pressOnHead)
        {
            // 点上半身 = 摸头
            _brain.Poke(Cursor.Position, 1.5f);
            if (_random.NextDouble() < 0.75)
            {
                Say(PatRandom());
            }
        }
        else
        {
            // 点身体下半部分 = 戳一戳
            _brain.Poke(Cursor.Position, 0.95f);
            if (_random.NextDouble() < 0.55)
            {
                Say(PokeRandom());
            }
        }
    }

    // ─────────────────────────── 说话 ───────────────────────────

    /// <summary>
    /// 气泡的缩放只跟 DPI 走，再让角色大小轻微影响（0.85~1.2 封顶）。
    /// 以前直接乘 _settings.Scale，切到巨型档字号翻倍，气泡比脑袋还大，糊在脸上。
    /// </summary>
    private float BubbleScale => _dpiScale * Math.Clamp(_settings.Scale, 0.85f, 1.2f);

    /// <summary>气泡尾巴尖要指的位置：人物头顶的实际位置（跟着跳、颠、挤压一起动）。</summary>
    private Point BubbleAnchor => new(
        Left + Width / 2,
        Top + (int)Math.Round(PetRenderer.HeadTopWindowY(Height, _brain, _rig)));

    private void Say(string text, bool force = false)
    {
        if (!_settings.ShowBubbles && !force)
        {
            return;
        }

        _bubble ??= new SpeechBubble();
        _bubble.ShowText(text, BubbleScale, BubbleAnchor);
    }

    private void SayRandom(bool force = false)
    {
        Say(PickRandom(IdleLines), force);
    }

    private string PickRandom(string[] lines)
    {
        return lines[_random.Next(lines.Length)];
    }

    private string PatRandom() => PickRandom(PatLines);

    private string PokeRandom() => PickRandom(PokeLines);

    private void FollowBubble()
    {
        if (_bubble == null || !_bubble.Visible)
        {
            return;
        }

        _bubble.AnchorTo(BubbleAnchor);
    }

    private void HideBubble()
    {
        _bubble?.HideBubble();
    }

    // ─────────────────────────── 大小 / 位置 ───────────────────────────

    private void ApplySize(bool initial, float anchorCenterX = float.NaN, float anchorFootY = float.NaN)
    {
        if (!initial && float.IsNaN(anchorCenterX))
        {
            anchorCenterX = _brain.FootScreenX;
            anchorFootY = _brain.FootScreenY;
        }

        _dpiScale = DeviceDpi / 96f;
        float factor = _settings.Scale * _dpiScale;
        int width = Math.Max(40, (int)Math.Round(PetRenderer.CanvasWidth * factor));
        int height = Math.Max(60, (int)Math.Round(PetRenderer.CanvasHeight * factor));

        ClientSize = new Size(width, height);
        EnsureSurface(width, height);

        _brain.Width = width;
        _brain.Height = height;
        // 速度跟着大小 / DPI 缩放，迷你时不会慢得像慢动作，巨型时也不会像飞
        // 110 是配着侧身序列帧调的：原来 56 时一轮只挪半个身位，腿在大步迈、人却慢慢飘，滑得很明显
        _brain.WalkSpeed = 110f * factor;
        _brain.ChaseSpeed = 185f * factor;

        if (initial)
        {
            Rectangle area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
            _brain.ScreenArea = area;

            if (_settings.X >= 0f && _settings.Y >= 0f)
            {
                float maxX = Math.Max(area.Left, area.Right - width);
                float maxY = Math.Max(area.Top, area.Bottom - height * PetRenderer.BaselineRatio);
                _brain.X = Math.Clamp(_settings.X, area.Left, maxX);
                _brain.Y = Math.Clamp(_settings.Y, area.Top, maxY);
            }
            else
            {
                _brain.X = area.Right - width - 60f * factor;
                _brain.Y = area.Bottom - height * PetRenderer.BaselineRatio;
            }
        }
        else if (!float.IsNaN(anchorCenterX))
        {
            _brain.X = anchorCenterX - width / 2f;
            _brain.Y = anchorFootY - height * PetRenderer.BaselineRatio;
            if (_brain.Mode == RoamMode.Ground && _brain.State != PetState.Dragged && !_brain.Airborne)
            {
                _brain.Y = _brain.ScreenArea.Bottom - height * PetRenderer.BaselineRatio;
            }
        }

        MoveTo((int)Math.Round(_brain.X), (int)Math.Round(_brain.Y));

        if (IsHandleCreated)
        {
            RenderFrame();
            _bubble?.Rescale(BubbleScale);
            FollowBubble();
        }
    }

    internal void ApplyScalePreset(float value)
    {
        float anchorCenterX = _brain.FootScreenX;
        float anchorFootY = _brain.FootScreenY;

        _settings.Scale = value;
        ApplySize(initial: false, anchorCenterX, anchorFootY);
        UpdateMenuChecks();
        Say("这样的大小合适吗？", force: true);
    }

    // ─────────────────── 对外接口（控制面板 / 以后的功能） ───────────────────
    //
    // 这一层是故意的：菜单项和面板都只调这些方法，逻辑只有一份。
    // 加新功能时"业务"写在这里，"界面"在 SettingsForm 里加一行，菜单想加也能直接复用。

    internal PetSettings Settings => _settings;

    internal PetBrain Brain => _brain;

    internal (string Name, float Value)[] ScaleOptions => ScalePresets;

    internal void SetScale(float value) => ApplyScalePreset(value);

    internal void SetRoam(RoamMode mode) => SetRoamMode(mode);

    internal void SetLookAtMouse(bool on)
    {
        _settings.LookAtMouse = on;
        _rig.Enabled = on;
        UpdateMenuChecks();
    }

    internal void SetBubbles(bool on)
    {
        _settings.ShowBubbles = on;
        if (!on)
        {
            HideBubble();
        }

        UpdateMenuChecks();
    }

    internal void SetTopMost(bool on)
    {
        _settings.TopMost = on;
        TopMost = on;
        UpdateMenuChecks();
    }

    internal void SetClickThrough(bool on)
    {
        _settings.ClickThrough = on;
        ClickThrough = on;
        UpdateMenuChecks();
    }

    internal void SetAutoStartEnabled(bool on)
    {
        SetAutoStart(on);
        _settings.AutoStart = on;
        UpdateMenuChecks();
    }

    internal bool AutoStartEnabled() => IsAutoStartEnabled();

    internal void SetSleep(bool on)
    {
        if (on == (_brain.State == PetState.Sleep))
        {
            return;
        }

        if (on)
        {
            _brain.Sleep(40f);
            Say("那我先睡一会儿…", force: true);
        }
        else
        {
            _brain.Wake();
            Say("唔…我醒啦", force: true);
        }
    }

    internal void ClimbNow()
    {
        int side = _brain.FootScreenX > _brain.ScreenArea.Left + _brain.ScreenArea.Width * 0.5f ? 1 : -1;
        // 先走过去，不许"传送"到屏幕边上
        _brain.StartClimbTo(side, _brain.ScreenArea.Top + _brain.CharacterHeight * 0.10f);
    }

    internal void SwingNow() => _brain.BeginSwing(6f);

    internal void ThrowNow()
    {
        _brain.BeginDrag();
        _brain.EndDrag((_random.Next(2) == 0 ? -1f : 1f) * 1150f, -820f);
    }

    internal void ReturnToGround() => SetRoamMode(RoamMode.Ground);

    internal void SayRandomLine() => SayRandom(force: true);

    /// <summary>开发用：让桌宠按指定文案说一句（--say 验证气泡位置时用）。</summary>
    internal void SayLine(string text) => Say(text, force: true);

    internal void ExitApp() => Quit();

    /// <summary>打开（或提到前面）控制面板。</summary>
    internal void OpenPanel()
    {
        if (_panel is { IsDisposed: false })
        {
            if (_panel.WindowState == FormWindowState.Minimized)
            {
                _panel.WindowState = FormWindowState.Normal;
            }

            _panel.Activate();
            return;
        }

        _panel = new SettingsForm(this);
        _panel.FormClosed += (_, _) =>
        {
            _panel = null;
            UpdateMenuChecks();
        };
        _panel.Show();
    }

    // ─────────────────────────── 菜单 ───────────────────────────

    private static ToolStripMenuItem CreateItem(string text, Action action)
    {
        var item = new ToolStripMenuItem(text);
        item.Click += (_, _) => action();
        return item;
    }

    private void BuildMenu()
    {
        _menu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            Font = new Font("Microsoft YaHei UI", 9f)
        };
        _menu.Opening += (_, _) => UpdateMenuChecks();

        // 放在最上面：调试时九成时间都在这块面板上，不该还要在菜单里往下找
        _menu.Items.Add(CreateItem("控制面板…", OpenPanel));
        _menu.Items.Add(new ToolStripSeparator());

        _menu.Items.Add(CreateItem("说句话", () => SayRandom(force: true)));
        _menu.Items.Add(new ToolStripSeparator());

        var modeMenu = new ToolStripMenuItem("行动模式");
        _modeGroundItem = CreateModeItem("待在任务栏（安静散步）", RoamMode.Ground);
        _modeFreeItem = CreateModeItem("到处走走（整屏漫游）", RoamMode.Free);
        _modeChaseItem = CreateModeItem("跟着鼠标走", RoamMode.Chase);
        modeMenu.DropDownItems.Add(_modeGroundItem);
        modeMenu.DropDownItems.Add(_modeFreeItem);
        modeMenu.DropDownItems.Add(_modeChaseItem);
        _menu.Items.Add(modeMenu);

        _lookItem = CreateItem("看向鼠标（转头 / 歪身）", () => SetLookAtMouse(!_settings.LookAtMouse));
        _menu.Items.Add(_lookItem);

        _sleepItem = CreateItem("让它睡觉", ToggleSleep);
        _menu.Items.Add(_sleepItem);

        // 爬墙和荡秋千平时是随机触发的，这两个菜单项是"立刻来一次"，方便看效果
        var actionMenu = new ToolStripMenuItem("表演一下");
        actionMenu.DropDownItems.Add(CreateItem("去爬屏幕边框", ClimbNow));
        actionMenu.DropDownItems.Add(CreateItem("去顶边荡秋千", SwingNow));
        actionMenu.DropDownItems.Add(CreateItem("把它甩一下", ThrowNow));
        _menu.Items.Add(actionMenu);

        var scaleMenu = new ToolStripMenuItem("大小");
        _scaleItems = new ToolStripMenuItem[ScalePresets.Length];
        for (int i = 0; i < ScalePresets.Length; i++)
        {
            float value = ScalePresets[i].Value;
            var item = new ToolStripMenuItem(ScalePresets[i].Name);
            item.Click += (_, _) => ApplyScalePreset(value);
            _scaleItems[i] = item;
            scaleMenu.DropDownItems.Add(item);
        }

        _menu.Items.Add(scaleMenu);
        _menu.Items.Add(new ToolStripSeparator());

        _bubbleItem = CreateItem("说话气泡", () => SetBubbles(!_settings.ShowBubbles));
        _menu.Items.Add(_bubbleItem);

        _topMostItem = CreateItem("始终置顶", () => SetTopMost(!_settings.TopMost));
        _menu.Items.Add(_topMostItem);

        _clickThroughItem = CreateItem("鼠标穿透（点不到它）", () => SetClickThrough(!_settings.ClickThrough));
        _menu.Items.Add(_clickThroughItem);

        _autoStartItem = CreateItem("开机自动启动", () => SetAutoStartEnabled(!IsAutoStartEnabled()));
        _menu.Items.Add(_autoStartItem);

        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(CreateItem("藏到托盘", ToggleVisible));
        _menu.Items.Add(CreateItem("关于", ShowAbout));
        _menu.Items.Add(CreateItem("退出", Quit));

        // 菜单最底下固定挂一行版本号：对方截图就能确认跑的是不是同一版，不用再猜。
        // 纯展示项，Enabled = false 变灰，避免被当成可点功能
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(new ToolStripMenuItem("v" + AppInfo.Version) { Enabled = false });
    }

    private ToolStripMenuItem CreateModeItem(string text, RoamMode mode)
    {
        return CreateItem(text, () => SetRoamMode(mode));
    }

    private void SetRoamMode(RoamMode mode)
    {
        if (_brain.Mode == mode)
        {
            return;
        }

        _settings.Roam = mode;
        _brain.SetMode(mode);
        UpdateMenuChecks();

        Say(mode switch
        {
            RoamMode.Free => "我去随便逛逛～",
            RoamMode.Chase => "好呀，我跟着你！",
            _ => "好啦，我回任务栏待着"
        }, force: true);
    }

    private void UpdateMenuChecks()
    {
        if (_sleepItem != null)
        {
            _sleepItem.Text = _brain.State == PetState.Sleep ? "叫醒它" : "让它睡觉";
        }

        if (_bubbleItem != null)
        {
            _bubbleItem.Checked = _settings.ShowBubbles;
        }

        if (_lookItem != null)
        {
            _lookItem.Checked = _settings.LookAtMouse;
        }

        if (_modeGroundItem != null)
        {
            _modeGroundItem.Checked = _brain.Mode == RoamMode.Ground;
            _modeFreeItem.Checked = _brain.Mode == RoamMode.Free;
            _modeChaseItem.Checked = _brain.Mode == RoamMode.Chase;
        }

        if (_topMostItem != null)
        {
            _topMostItem.Checked = _settings.TopMost;
        }

        if (_clickThroughItem != null)
        {
            _clickThroughItem.Checked = _settings.ClickThrough;
        }

        if (_autoStartItem != null)
        {
            _autoStartItem.Checked = IsAutoStartEnabled();
        }

        for (int i = 0; i < _scaleItems.Length; i++)
        {
            _scaleItems[i].Checked = Math.Abs(ScalePresets[i].Value - _settings.Scale) < 0.01f;
        }
    }

    // ─────────────────────────── 动作 ───────────────────────────

    private void ToggleSleep()
    {
        if (_brain.State == PetState.Sleep)
        {
            _brain.Wake();
            Say("唔…我醒啦", force: true);
        }
        else
        {
            _brain.Sleep(40f);
            Say("那我先睡一会儿…", force: true);
        }
    }

    private void ShowAbout()
    {
        MessageBox.Show(
            "桌宠 v" + AppInfo.Version + "\n\n" +
            "· 左键按住拖动它，松手会掉回地面\n" +
            "· 点上半身是摸头，点下半身是戳一戳；双击会说话\n" +
            "· 它会转头、歪身看向鼠标；右键「行动模式」可以选：\n" +
            "   待在任务栏 / 到处走走 / 跟着鼠标走\n" +
            "· 右键还有大小、睡觉、气泡、置顶、鼠标穿透、开机自启\n" +
            "· 命令行运行 DeskPet.exe --version 会直接打印版本号\n\n" +
            "立绘：assets\\oc4\\ 下的四视图；台词：PetForm.cs 的 IdleLines 等数组。",
            "关于桌宠",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    private void Quit()
    {
        SaveSettings();
        Close();
    }

    private void SaveSettings()
    {
        if (_brain.Width > 0)
        {
            _settings.X = _brain.X;
            _settings.Y = _brain.Y;
        }

        _settings.Save();
    }

    // ─────────────────────────── 托盘 ───────────────────────────

    private void BuildTrayIcon()
    {
        Icon icon = CreateTrayIcon();
        _trayIcon = icon;
        _tray = new NotifyIcon
        {
            Icon = icon,
            Text = "桌宠",
            Visible = true,
            ContextMenuStrip = _menu
        };
        _tray.DoubleClick += (_, _) => ToggleVisible();
    }

    private static Icon CreateTrayIcon()
    {
        using var bitmap = new Bitmap(32, 32, PixelFormat.Format32bppPArgb);
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(SpriteAssets.Instance.HeadThumb, new RectangleF(1f, 0f, 30f, 30f));
        }

        IntPtr handle = bitmap.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(handle).Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(handle);
        }
    }

    private void ToggleVisible()
    {
        if (Visible)
        {
            HideBubble();
            Hide();
        }
        else
        {
            Show();
            RenderFrame();
        }
    }

    // ─────────────────────────── 开机自启 ───────────────────────────

    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private static bool IsAutoStartEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        return key?.GetValue("DeskPet") != null;
    }

    private static void SetAutoStart(bool enabled)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        if (key == null)
        {
            return;
        }

        if (enabled)
        {
            key.SetValue("DeskPet", $"\"{Application.ExecutablePath}\"");
        }
        else
        {
            key.DeleteValue("DeskPet", throwOnMissingValue: false);
        }
    }

    // ─────────────────────────── 收尾 ───────────────────────────

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        SaveSettings();
        _frameTimer.Stop();

        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }

        _trayIcon?.Dispose();
        _menu?.Dispose();
        _bubble?.Close();
        _bubble?.Dispose();

        // 面板是独立窗口，不关掉会在主窗体退出后留一个空壳
        if (_panel is { IsDisposed: false })
        {
            _panel.Close();
        }

        base.OnFormClosing(e);
    }
}
