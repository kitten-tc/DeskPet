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
    // 台词原来写在这里（IdleLines / PatLines / PokeLines / PickLines / ThrowLines）。
    // v2.8 起搬去了 LineLibrary：形象包可以自带一套台词，用户也能在界面上改，
    // 三者优先级是「用户改过的 → 包里的 → 程序默认」，程序默认就是原来那几组原文。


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
    private ToolStripMenuItem _skinMenu = null!;

    /// <summary>「表演一下」里的爬墙 / 秋千：形象包没带这两个动作就整项藏起来。</summary>
    private ToolStripMenuItem _climbItem = null!;

    private ToolStripMenuItem _swingItem = null!;

    private string _skinId = "builtin";

    private SpeechBubble? _bubble;

    /// <summary>控制面板要的小头像，按形象 id 缓存。</summary>
    private readonly Dictionary<string, Bitmap?> _skinThumbs = new();

    /// <summary>换包之后被顶下来的旧头像，留到关程序一起释放。</summary>
    private readonly List<Bitmap?> _retiredThumbs = new();

    /// <summary>上一次给面板的形象清单指纹：包没变就不重建列表、不重读头像。</summary>
    private string _skinChoicesKey = "";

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

        // 先认形象、再单词条/托盘/窗口：后面几样都要用形象里的尺寸
        LoadSkinOnStartup();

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

        // 包里坏了几个，等界面出来再说一声，不挡启动
        if (IsHandleCreated)
        {
            BeginInvoke(new Action(ReportBrokenPacks));
        }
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
        _pressOnHead = e.Y < Height * PetRenderer.BodySplitRatio;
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
                Say(PickLineRandom());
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
                Say(ThrowLineRandom());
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

        // 空白台词不弹气泡：某一类台词被全关掉时不该出现一个空框
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        _bubble ??= new SpeechBubble();

        // 气泡的样子跟着当前形象走（字体/颜色/圆角/弹出方式/停留多久），包里没写就是原来那套白卡片
        _bubble.ApplyStyle(SkinCatalog.Current.Bubble);
        _bubble.ShowText(text, BubbleScale, BubbleAnchor);
    }

    /// <summary>
    /// 当前形象实际会说的台词：用户在界面上改过的 → 包自带的 → 程序默认，逐类回落。
    /// </summary>
    private SkinLines CurrentLines => LineLibrary.Effective(SkinCatalog.Current, _settings);

    private void SayRandom(bool force = false)
    {
        // 一类台词被用户全关掉时，就干脆不说，而不是硬塞一句
        if (PickRandom(LineLibrary.Speakable(CurrentLines.Idle)) is { Length: > 0 } line)
        {
            Say(line, force);
        }
    }

    private string PickRandom(List<string> lines)
    {
        return lines.Count == 0 ? string.Empty : lines[_random.Next(lines.Count)];
    }

    private string PatRandom() => PickRandom(LineLibrary.Speakable(CurrentLines.Pat));

    private string PokeRandom() => PickRandom(LineLibrary.Speakable(CurrentLines.Poke));

    private string PickLineRandom() => PickRandom(LineLibrary.Speakable(CurrentLines.Pick));

    private string ThrowLineRandom() => PickRandom(LineLibrary.Speakable(CurrentLines.Throw));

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

    // ─────────────────────────── 形象 ───────────────────────────

    /// <summary>没选过形象时优先用的自带包（不在就退回内置，两套图一样，看不出区别）。</summary>
    private const string DefaultPackId = "银瞳";

    /// <summary>启动时按设置里的形象读一遍；读不出来就退回内置，绝不能因为包坏了起不来。</summary>
    private void LoadSkinOnStartup()
    {
        string? want = _settings.Skin;
        if (string.IsNullOrWhiteSpace(want))
        {
            // 第一次跑、或者还没选过：packs 里有自带的默认包就用它
            List<PackEntry> packs = SkinCatalog.Discover();
            PackEntry? preset = packs.FirstOrDefault(p =>
                p.Usable && string.Equals(p.Id, DefaultPackId, StringComparison.OrdinalIgnoreCase));
            want = preset?.Id;
        }

        SkinDefinition skin = SkinCatalog.Resolve(want);
        if (TryApplySkin(skin))
        {
            _skinId = skin.Id;

            // 设置里记着某个包，但它已经被删了 / 名字改了：内存里改回内置，等下次换形象再落盘
            // （启动阶段不主动写设置文件，免得把窗口坐标这些还没就位的值写回去）
            if (skin.IsBuiltIn && !string.IsNullOrWhiteSpace(_settings.Skin))
            {
                _settings.Skin = null;
            }

            return;
        }

        _skinId = "builtin";
        _settings.Skin = null;
        TryApplySkin(SkinCatalog.BuiltIn());
    }

    /// <summary>
    /// 换形象：先体检、再把一整套图读进来，**都成功了才替换**。
    /// 读不进来就弹一句中文，原来那套图和参数一点没动 —— 不会白一下、也不会卡在半个形象上。
    /// </summary>
    private bool TryApplySkin(SkinDefinition skin)
    {
        string? problem = null;

        // 外部包先体检：少几张、放错文件夹、尺寸不对，都说清楚再拒绝，别等画出来才发现是歪的
        if (!skin.IsBuiltIn && skin.Directory != null)
        {
            List<string> problems = PackValidator.Check(skin);
            if (problems.Count > 0)
            {
                string detail = string.Join("\n", problems.Take(4).Select(p => "· " + p));
                if (problems.Count > 4)
                {
                    detail += "\n…另外还有 " + (problems.Count - 4) + " 处";
                }

                problem = detail;
            }
        }

        SpriteAssets? fresh = null;
        if (problem == null)
        {
            try
            {
                fresh = SpriteAssets.Load(skin);
            }
            catch (Exception ex)
            {
                problem = ex.Message;
            }
        }

        if (fresh == null)
        {
            MessageBox.Show(
                "这个形象包用不了：\n\n" + problem + "\n\n先继续用原来的形象。",
                "桌宠",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return false;
        }

        // 到这儿图已经全部读进内存了，替换只是换个指针，屏幕上不会出现半张图
        SkinCatalog.SetCurrent(skin);
        SpriteAssets.Adopt(fresh);

        // 新形象会哪些动作，立刻同步给大脑和界面：不会爬到一半发现没有爬墙帧
        SyncCapabilities();
        return true;
    }

    /// <summary>
    /// 把"这个形象会不会爬墙 / 荡秋千"告诉大脑和菜单。
    /// 判断依据是真正读进来的帧数，不是 skin.json 里写了什么 —— 写了图没带等于不会。
    /// </summary>
    private void SyncCapabilities()
    {
        SpriteAssets art = SpriteAssets.Instance;
        _brain.CanClimb = art.HasAction("climb");
        _brain.CanSwing = art.HasAction("sit");

        // 正挂在墙上的时候换形象、新形象又不会爬：直接松手落下，别用不存在的帧继续挂在墙上
        if (!_brain.CanClimb && _brain.State == PetState.Climb)
        {
            _brain.DropFromWall();
        }

        UpdateMenuChecks();
    }

    /// <summary>换一个形象（右键菜单和控制面板都走这里）。</summary>
    internal void UseSkin(string id) => SwitchSkin(id, remember: true);

    /// <summary>
    /// 真正干活的换形象。<paramref name="remember"/> = false 时不写设置文件，
    /// 给"来回换 N 次测内存"那种压力测试用，免得把用户选的形象改掉。
    /// </summary>
    internal bool SwitchSkin(string id, bool remember)
    {
        if (string.Equals(id, _skinId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        SkinDefinition skin = SkinCatalog.Resolve(id);
        if (!TryApplySkin(skin))
        {
            return false;
        }

        _skinId = skin.Id;
        if (remember)
        {
            _settings.Skin = skin.IsBuiltIn ? null : skin.Id;
            // 走 SaveSettings：顺便把当前位置记上，别用内存里那份旧的坐标把桌宠挪回原位
            SaveSettings();
        }

        // 换形象了：托盘头像跟着换

        RefreshTrayIcon();
        if (IsHandleCreated)
        {
            RenderFrame();
        }

        if (remember)
        {
            Say("换好啦，我现在是「" + skin.Name + "」", force: true);
        }

        return true;
    }

    /// <summary>现在用的是哪个形象（外部包的 id，内置是 "builtin"）。</summary>
    internal string SkinId => _skinId;

    /// <summary>
    /// 控制面板要的形象清单：内置 + packs 里所有能用的包（坏包不进清单）。
    /// 小头像按 id 缓存，包没变就不会反复读图；换掉的那几个旧头像留到关程序再释放，
    /// 免得面板正拿着它画的时候被销毁。
    /// </summary>
    internal List<SkinChoice> SkinChoices()
    {
        List<PackEntry> packs = SkinCatalog.Discover().Where(p => p.Usable).ToList();
        string key = string.Join("|", packs.Select(p => p.Id + "@" + p.SourcePath + "#" + p.Skin!.Version + "#" + p.Name));

        if (key != _skinChoicesKey)
        {
            foreach (Bitmap? old in _skinThumbs.Values)
            {
                _retiredThumbs.Add(old);
            }

            _skinThumbs.Clear();
            _skinChoicesKey = key;
        }

        var list = new List<SkinChoice>
        {
            new("builtin", "内置形象", AppInfo.Version, "跟着程序走", ThumbFor("builtin", null))
        };

        foreach (PackEntry entry in packs)
        {
            list.Add(new SkinChoice(
                entry.Id,
                entry.Name,
                entry.Skin!.Version,
                entry.IsZip ? "zip 包" : "文件夹包",
                ThumbFor(entry.Id, entry.Skin)));
        }

        return list;
    }

    private Bitmap? ThumbFor(string id, SkinDefinition? skin)
    {
        if (_skinThumbs.TryGetValue(id, out Bitmap? cached))
        {
            return cached;
        }

        Bitmap? thumb = SpriteAssets.Thumbnail(skin ?? SkinCatalog.BuiltIn(), (int)(44 * Ui.S(this)));
        _skinThumbs[id] = thumb;
        return thumb;
    }

    /// <summary>右键菜单里的「形象」：每次打开都重新扫一遍 packs（含 zip），刚丢进去的包不用重启。</summary>
    private void FillSkinMenu()
    {
        while (_skinMenu.DropDownItems.Count > 0)
        {
            ToolStripItem old = _skinMenu.DropDownItems[0];
            _skinMenu.DropDownItems.RemoveAt(0);
            old.Dispose();
        }

        var builtIn = new ToolStripMenuItem("内置形象（跟着 exe 走）")
        {
            Checked = _skinId == "builtin"
        };
        builtIn.Click += (_, _) => UseSkin("builtin");
        _skinMenu.DropDownItems.Add(builtIn);

        // 只列真正能用的包：包里没有的、坏了的，菜单里一个都不出现（坏了会在启动时单独提醒一次）
        // force：刚丢进 packs 的包要立刻出现在菜单里，不能等缓存过期
        List<PackEntry> packs = SkinCatalog.Discover(force: true).Where(p => p.Usable).ToList();
        if (packs.Count == 0)
        {
            _skinMenu.DropDownItems.Add(new ToolStripSeparator());
            _skinMenu.DropDownItems.Add(new ToolStripMenuItem("（把形象包文件夹或 zip 丢进 exe 旁边的 packs）") { Enabled = false });
            return;
        }

        _skinMenu.DropDownItems.Add(new ToolStripSeparator());
        foreach (PackEntry entry in packs)
        {
            string id = entry.Id;
            var item = new ToolStripMenuItem(entry.DisplayName)
            {
                Checked = string.Equals(id, _skinId, StringComparison.OrdinalIgnoreCase),
                ToolTipText = entry.SourcePath
            };
            item.Click += (_, _) => UseSkin(id);
            _skinMenu.DropDownItems.Add(item);
        }
    }

    /// <summary>
    /// 启动时报一次"packs 里有包用不了"。只报一次，弹在桌宠出来之后，不挡启动。
    /// </summary>
    private void ReportBrokenPacks()
    {
        List<PackEntry> broken = SkinCatalog.Discover()
            .Where(p => !p.Usable && !string.IsNullOrWhiteSpace(p.Error))
            .ToList();
        if (broken.Count == 0)
        {
            return;
        }

        var text = new System.Text.StringBuilder();
        text.AppendLine("packs 里有 " + broken.Count + " 个形象包用不了，先继续用原来的形象：");
        foreach (PackEntry entry in broken.Take(3))
        {
            text.AppendLine();
            text.AppendLine("· " + entry.DisplayName);
            text.AppendLine("  " + entry.Error);
        }

        if (broken.Count > 3)
        {
            text.AppendLine();
            text.AppendLine("…另外还有 " + (broken.Count - 3) + " 个");
        }

        MessageBox.Show(text.ToString(), "桌宠", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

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
        if (!_brain.CanClimb)
        {
            return;
        }

        int side = _brain.FootScreenX > _brain.ScreenArea.Left + _brain.ScreenArea.Width * 0.5f ? 1 : -1;
        // 先走过去，不许"传送"到屏幕边上
        _brain.StartClimbTo(side, _brain.ScreenArea.Top + _brain.CharacterHeight * 0.10f);
    }

    internal void SwingNow()
    {
        if (_brain.CanSwing)
        {
            _brain.BeginSwing(6f);
        }
    }

    /// <summary>
    /// 「表演一下」这一组动作的清单：key + 显示文字。形象包没带爬墙 / 秋千，这里就不给这两项，
    /// 右键菜单和控制面板共用这一份，才不会出现"菜单里没了、面板里还能点"的情况。
    /// </summary>
    internal List<(string Key, string Text)> PerformanceActions()
    {
        var list = new List<(string, string)>();
        if (_brain.CanClimb)
        {
            list.Add(("climb", "去爬屏幕边框"));
        }

        if (_brain.CanSwing)
        {
            list.Add(("swing", "去顶边荡秋千"));
        }

        list.Add(("throw", "把它甩一下"));
        list.Add(("ground", "回到任务栏"));
        list.Add(("say", "说句话"));
        return list;
    }

    /// <summary>按 key 跑一个「表演一下」的动作（面板按钮统一走这里）。</summary>
    internal void RunAction(string key)
    {
        switch (key)
        {
            case "climb":
                ClimbNow();
                break;
            case "swing":
                SwingNow();
                break;
            case "throw":
                ThrowNow();
                break;
            case "ground":
                ReturnToGround();
                break;
            case "say":
                SayRandomLine();
                break;
        }
    }

    internal void ThrowNow()
    {
        _brain.BeginDrag();
        _brain.EndDrag((_random.Next(2) == 0 ? -1f : 1f) * 1150f, -820f);
    }

    internal void ReturnToGround() => SetRoamMode(RoamMode.Ground);

    internal void SayRandomLine() => SayRandom(force: true);

    /// <summary>开发用：让桌宠按指定文案说一句（--say 验证气泡位置时用）。</summary>
    internal void SayLine(string text) => Say(text, force: true);

    // ─────────────────────────── 台词 ───────────────────────────

    /// <summary>当前形象现在实际会说的台词（已经按"用户改过 → 包里 → 默认"合过，编辑器拿这份当底稿）。</summary>
    internal SkinLines LinesForEditing() => CurrentLines.Clone();

    /// <summary>当前形象的名字，台词编辑器标题上用。</summary>
    internal string CurrentSkinName => SkinCatalog.Current.Name;

    /// <summary>
    /// 改完台词存下来：写进设置文件里"这个形象"的那一格，立刻生效（下一次说话就按新的），
    /// 重启后还在。不写回形象包的 skin.json —— 那是用户的文件，程序不该偷偷改它。
    /// </summary>
    internal void ApplyLines(SkinLines lines)
    {
        _settings.Lines ??= new Dictionary<string, SkinLines>();
        _settings.Lines[_skinId] = lines.Clone();
        SaveSettings();
    }

    /// <summary>一键恢复默认：把用户改过的那份丢掉，回到"包里的 → 程序默认"。</summary>
    internal void ResetLines()
    {
        if (_settings.Lines?.Remove(_skinId) == true)
        {
            SaveSettings();
        }
    }

    /// <summary>导出台词成一个 json 文件（方便备份、发给别人、或者直接塞进形象包里）。</summary>
    internal void ExportLines(string path)
    {
        // 中文原样写出去，不转成 \uXXXX：导出的文件是给人看、给人改的
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(
            CurrentLines,
            new System.Text.Json.JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }));
    }

    /// <summary>导入台词文件；格式不对就原样抛给调用方去提示，不会半路改掉现在的台词。</summary>
    internal SkinLines ImportLines(string path)
    {
        SkinLines? loaded = System.Text.Json.JsonSerializer.Deserialize<SkinLines>(File.ReadAllText(path));
        if (loaded == null || loaded.IsEmpty)
        {
            throw new InvalidDataException("这个文件里没有能用的台词。");
        }

        return loaded;
    }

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

    /// <summary>
    /// 开发用：把真正的右键菜单弹出来、停住一会儿再截整屏存成 PNG（--skin-menu）。
    /// 只为了核对菜单里到底列了哪些形象、哪一项带勾，正常使用不会走到这里。
    /// </summary>
    internal void ShowMenuPreview(string shotPath, int holdMs)
    {
        Rectangle screen = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1280, 720);
        UpdateMenuChecks();

        // 菜单是弹出窗口，进程不在前台时可能根本不显示（自检脚本里会时有时无），先把自己顶到前台
        if (!Visible)
        {
            Show();
        }

        Activate();
        _menu.Show(new Point(Math.Max(20, screen.Right - 560), Math.Max(20, screen.Bottom - 700)));

        // 顺带把「形象」子菜单展开，截图里就能一眼看到列了哪些形象、当前是哪一个
        FillSkinMenu();
        _skinMenu?.ShowDropDown();

        // 「表演一下」也展开一次：只有真正弹开过，ToolStripItem.Visible 才读得出真值
        // （没展开时所有子项一律报 false，看不出是被藏了还是没显示）
        foreach (ToolStripItem top in _menu.Items)
        {
            if (top is ToolStripMenuItem { Text: "表演一下" } actions)
            {
                actions.ShowDropDown();
            }
        }

        // 截图会受"窗口有没有抢到前台"影响，时有时无；再落一份同样的清单文本，内容一定能核对
        try
        {
            var lines = new List<string> { "形象菜单：" };
            if (_skinMenu != null)
            {
                foreach (ToolStripItem item in _skinMenu.DropDownItems)
                {
                    bool on = item is ToolStripMenuItem mi && mi.Checked;
                    lines.Add((on ? "  [x] " : "  [ ] ") + item.Text);
                }
            }

            lines.Add("当前：" + (_skinId ?? "builtin"));

            // 「表演一下」里到底摆着哪几项：形象包没带爬墙/秋千时这两项应该是看不见的。
            // 菜单没真正弹开时 ToolStripItem.Visible 读回来的值不可靠，
            // 所以这里如实报"这个形象会不会"以及菜单项被设成了什么。
            lines.Add("动作能力：爬墙=" + (_brain.CanClimb ? "有" : "没有") +
                      "，秋千=" + (_brain.CanSwing ? "有" : "没有"));
            foreach (ToolStripItem top in _menu.Items)
            {
                if (top is ToolStripMenuItem { Text: "表演一下" } actions)
                {
                    lines.Add("表演一下：");
                    foreach (ToolStripItem item in actions.DropDownItems)
                    {
                        lines.Add("  " + item.Text + "（菜单项可见=" + item.Visible + "）");
                    }
                }
            }
            File.WriteAllLines(Path.ChangeExtension(shotPath, ".txt"), lines);
        }
        catch
        {
            // 自检产物写不出来不影响程序本身
        }

        long end = Environment.TickCount64 + Math.Max(300, holdMs);
        while (Environment.TickCount64 < end)
        {
            Application.DoEvents();
            Thread.Sleep(30);
        }

        using var bmp = new Bitmap(screen.Width, screen.Height);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.CopyFromScreen(0, 0, 0, 0, bmp.Size);
        }

        bmp.Save(shotPath, ImageFormat.Png);
        _menu.Close();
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
            ShowItemToolTips = true,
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

        // 爬墙和荡秋千平时是随机触发的，这两个菜单项是"立刻来一次"，方便看效果。
        // 形象包没带这两个动作时整项藏起来（见 UpdateMenuChecks），不然点了它只会站着不动。
        var actionMenu = new ToolStripMenuItem("表演一下");
        _climbItem = CreateItem("去爬屏幕边框", ClimbNow);
        _swingItem = CreateItem("去顶边荡秋千", SwingNow);
        actionMenu.DropDownItems.Add(_climbItem);
        actionMenu.DropDownItems.Add(_swingItem);
        actionMenu.DropDownItems.Add(CreateItem("把它甩一下", ThrowNow));
        actionMenu.DropDownOpening += (_, _) => UpdateMenuChecks();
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

        _skinMenu = new ToolStripMenuItem("形象");
        _skinMenu.DropDownOpening += (_, _) => FillSkinMenu();
        _menu.Items.Add(_skinMenu);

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

        // 形象包没带爬墙 / 秋千：菜单里直接不出现这两项（不是变灰，是看不见）
        if (_climbItem != null)
        {
            _climbItem.Visible = _brain.CanClimb;
        }

        if (_swingItem != null)
        {
            _swingItem.Visible = _brain.CanSwing;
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
            "形象：右键「形象」可以换；把形象包文件夹或者 zip 丢进 exe 旁边的 packs 文件夹，菜单里就会有。\n" +
            "行为：爬墙、荡秋千、待机、摸头这些动作由形象包自己带；包里没带的，菜单里就不出现。\n" +
            "台词和气泡：控制面板「台词」里可以改、试说、导出导入、一键恢复默认，气泡的字体颜色也跟着包走。",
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

    /// <summary>换形象后托盘上那个小头像也得跟着换。</summary>
    private void RefreshTrayIcon()
    {
        if (_tray == null)
        {
            return;
        }

        Icon icon = CreateTrayIcon();
        Icon? old = _trayIcon;
        _tray.Icon = icon;
        _trayIcon = icon;
        old?.Dispose();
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

        // 形象列表里的小头像（含被换下来的旧的）
        foreach (Bitmap? thumb in _skinThumbs.Values)
        {
            thumb?.Dispose();
        }

        _skinThumbs.Clear();
        foreach (Bitmap? retired in _retiredThumbs)
        {
            retired?.Dispose();
        }

        _retiredThumbs.Clear();

        base.OnFormClosing(e);
    }
}
