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
/// 现在的样子：一个正常窗口（系统标题栏、能拖边缩放），左边一列分类，右边显示选中的那一页。
/// 以前是"从上往下一块块卡片"的单条，功能一多窗口就只能越接越长、还得靠滚动条；
/// 分类之后每页只放一页的内容，加新功能也只是多一页，不会再变成一条长条。
///
/// 以后加功能怎么改：
///   1. 在 PetForm 里加一个 internal 方法（例如 SetBark(bool on)）；
///   2. 在 BuildUi() 里给某一页 Card("分组名", 控件…) 开一块，控件从 ToggleList / SegList /
///      ChoiceList / ButtonBar 里挑一个，回调直接调第 1 步那个方法；要回填的状态写进 Sync()。
///   3. 真要开一整页新的：Pages 里加一项、NavList 里加一个字，两边按下标对齐。
/// 面板本身不认识任何业务逻辑，PetForm 也不引用面板 —— 加功能只碰这两个文件。
/// </summary>
public sealed class SettingsForm : Form
{
    // 逻辑像素（96 DPI 下的值）。这台机器系统缩放 125%，实际乘 1.25。
    private const int NavWidth = 186;
    private const int PadX = 18;
    private const int StatusH = 62;
    private const int DefaultW = 900;
    private const int DefaultH = 620;
    private const int MinW = 720;
    private const int MinH = 480;

    private readonly PetForm _pet;
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 250 };
    private readonly NavList _nav = new();
    private readonly Panel _host;
    private readonly StackPanel[] _pages;

    private readonly StatusHeader _status = new();
    private readonly SkinList _skins = new();
    private readonly InfoList _skinHint = new(string.Empty);
    private readonly SegList _scale;
    private readonly ToggleList _look;
    private readonly ChoiceList _roam;
    private readonly ToggleList _behave;
    private readonly ButtonBar _acts;
    private readonly ButtonBar _lines;
    private readonly InfoList _lineCount;
    private readonly ToggleList _system;
    private readonly ButtonBar _systemButtons;
    private readonly InfoList _version;

    /// <summary>「表演一下」当前摆的是哪几个动作（换形象后可能少掉爬墙 / 秋千，得整组重建）。</summary>
    private readonly List<string> _actKeys = new();

    /// <summary>台词编辑窗口。非模态、同一时间只开一个。</summary>
    private LinesForm? _linesWindow;

    private readonly (string Name, float Value)[] _presets;

    /// <summary>
    /// 初始化控件和"从外部同步回来"时置 true。
    /// 不让这些程序性的赋值走用户回调 —— 否则每 250 毫秒刷新一遍就等于每遍都点了一次开关。
    /// </summary>
    private bool _quiet;

    private int _page;
    private int _scroll;

    public SettingsForm(PetForm pet)
    {
        _pet = pet;
        _presets = pet.ScaleOptions;

        _scale = new SegList(_presets.Select(p => p.Name).ToArray());
        _look = new ToggleList(new[] { "始终置顶", "说话气泡" });
        _roam = new ChoiceList(new[] { "待在任务栏（安静散步）", "到处走走（整屏漫游）", "跟着鼠标走" });
        _behave = new ToggleList(new[] { "看向鼠标（转头 / 歪身）", "让它睡觉" });
        _acts = new ButtonBar("去爬屏幕边框", "去顶边荡秋千", "把它甩一下", "回到任务栏", "说句话");
        _acts.Columns = 3;
        _lines = new ButtonBar("编辑台词…", "恢复默认台词");
        _lines.Columns = 2;
        _lineCount = new InfoList("台词");
        _system = new ToggleList(new[] { "鼠标穿透（点不到它）", "开机自动启动" });
        _systemButtons = new ButtonBar("打开设置文件夹", "退出桌宠");
        _systemButtons.SetDanger(1);
        _version = new InfoList(string.Empty);

        // 用系统标题栏：面板以后是要经常开着的普通窗口，最小化 / 最大化 / 拖边缩放
        // 这些系统本来就给好了，自己再画一套反而少东西。
        FormBorderStyle = FormBorderStyle.Sizable;
        BackColor = Ui.Page;
        Text = "桌宠 · 控制面板";
        Font = new Font("Microsoft YaHei UI", 9f);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        ShowIcon = false;
        MaximizeBox = true;
        MinimizeBox = true;
        KeyPreview = true;
        // 桌宠自己是 TopMost，面板不置顶就会被它盖住 —— 调大小时看不见人物就很别扭
        TopMost = true;

        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

        float s0 = Math.Max(1f, DeviceDpi / 96f);
        ClientSize = new Size((int)Math.Round(DefaultW * s0), (int)Math.Round(DefaultH * s0));
        MinimumSize = new Size((int)Math.Round(MinW * s0), (int)Math.Round(MinH * s0));

        _pages = new[] { BuildSkinPage(), BuildLookPage(), BuildBehavePage(), BuildLinesPage(), BuildSystemPage() };

        _host = new Panel { BackColor = Ui.Page };
        Controls.Add(_host);
        Controls.Add(_status);
        Controls.Add(_nav);

        foreach (StackPanel page in _pages)
        {
            page.Visible = false;
            _host.Controls.Add(page);
        }

        _nav.SetItems("形象", "外观", "行为", "台词", "系统");
        _nav.Selected += SelectPage;
        _pages[0].Visible = true;

        Wire();

        _refresh.Tick += (_, _) => Sync();
        _refresh.Start();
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
        float s = Math.Max(1f, DeviceDpi / 96f);
        MinimumSize = new Size((int)Math.Round(MinW * s), (int)Math.Round(MinH * s));
        Relayout();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Relayout();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _refresh.Stop();
        _refresh.Dispose();
        base.OnFormClosed(e);
    }

    // ─────────────────────────── 界面 ───────────────────────────

    /// <summary>第 0 页：换形象（清单跟着 packs 里有什么走）。</summary>
    private StackPanel BuildSkinPage()
    {
        StackPanel page = NewPage();
        page.Controls.Add(Card("形象", _skins));
        page.Controls.Add(Card("怎么加新形象", _skinHint));
        return page;
    }

    /// <summary>第 1 页：大小和显示。</summary>
    private StackPanel BuildLookPage()
    {
        StackPanel page = NewPage();
        page.Controls.Add(Card("大小", _scale));
        page.Controls.Add(Card("显示", _look));
        return page;
    }

    /// <summary>第 2 页：它平时怎么动、以及手动让它表演一个。</summary>
    private StackPanel BuildBehavePage()
    {
        StackPanel page = NewPage();
        page.Controls.Add(Card("行动模式", _roam));
        page.Controls.Add(Card("小动作", _behave));
        page.Controls.Add(Card("表演一下（调试）", _acts));
        return page;
    }

    /// <summary>第 3 页：台词。</summary>
    private StackPanel BuildLinesPage()
    {
        StackPanel page = NewPage();
        page.Controls.Add(Card("台词", _lineCount, _lines));
        return page;
    }

    /// <summary>第 4 页：系统开关和版本。</summary>
    private StackPanel BuildSystemPage()
    {
        StackPanel page = NewPage();
        page.Controls.Add(Card("系统", _system));
        page.Controls.Add(Card("关于", _version, _systemButtons));
        return page;
    }

    private static StackPanel NewPage() => new() { Gap = 12, PadTop = 0, PadBottom = 12, BackColor = Ui.Page };

    private CardPanel Card(string caption, params Control[] content)
    {
        var card = new CardPanel { Caption = caption };
        foreach (Control control in content)
        {
            card.Body.Controls.Add(control);
        }

        return card;
    }

    /// <summary>切页：只显示选中的那一页，滚动条回到顶部（不然换到短页会停在半空中）。</summary>
    private void SelectPage(int index)
    {
        if (index < 0 || index >= _pages.Length || index == _page)
        {
            return;
        }

        _page = index;
        for (int i = 0; i < _pages.Length; i++)
        {
            _pages[i].Visible = i == index;
        }

        _nav.SetSelected(index);
        _scroll = 0;
        Relayout();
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

        // 形象列表：点一下就换。换失败 PetForm 会弹中文并保持原样，这里不用再判断
        _skins.Picked += id =>
        {
            if (!_quiet)
            {
                _pet.UseSkin(id);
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
            if (_quiet || index < 0 || index >= _actKeys.Count)
            {
                return;
            }

            _pet.RunAction(_actKeys[index]);
        };

        _lines.Clicked += index =>
        {
            if (index == 0)
            {
                OpenLinesEditor();
            }
            else
            {
                _pet.ResetLines();
                _linesWindow?.Reload();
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
    /// 排版：左边导航占满整高，右边从上到下是「状态条 + 当前这一页」。
    /// 窗口大小变了只重算这些框，不动控件本身。
    /// </summary>
    private void Relayout()
    {
        if (!IsHandleCreated || _pages == null)
        {
            return;
        }

        float s = Ui.S(this);
        int navW = Math.Min((int)Math.Round(NavWidth * s), Math.Max(1, ClientSize.Width / 2));
        int padX = (int)Math.Round(PadX * s);
        int statusH = (int)Math.Round(StatusH * s);

        _nav.SetBounds(0, 0, navW, ClientSize.Height);

        int contentW = Math.Max(1, ClientSize.Width - navW);
        _status.SetBounds(navW + padX, (int)(10 * s), Math.Max(1, contentW - padX * 2), statusH);

        int top = (int)(10 * s) + statusH;
        int hostH = Math.Max(1, ClientSize.Height - top - (int)(8 * s));
        _host.SetBounds(navW, top, contentW, hostH);

        int inner = Math.Max(1, contentW - padX * 2);
        StackPanel page = _pages[_page];
        int pageH = page.GetPreferredSize(new Size(inner, 0)).Height;
        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, pageH - hostH));
        page.SetBounds(padX, -_scroll, inner, pageH);
    }

    /// <summary>滚轮：当前这一页比窗口高时才滚。子控件的滚轮会冒泡到这里。</summary>
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        float s = Ui.S(this);
        int max = Math.Max(0, _pages[_page].Height - _host.ClientSize.Height);
        if (max == 0)
        {
            return;
        }

        int step = (int)(48 * s) * Math.Sign(e.Delta);
        int next = Math.Clamp(_scroll - step, 0, max);
        if (next != _scroll)
        {
            _scroll = next;
            _pages[_page].Top = -next;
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

            // 形象列表跟着 packs 里有什么走：刚丢进去的包，面板下一次刷新就会出现
            _skins.SetItems(_pet.SkinChoices(), _pet.SkinId);
            _skins.SetSelected(_pet.SkinId);
            _skinHint.SetValue(0, $"现在用的是「{_pet.CurrentSkinName}」。把形象包文件夹或 zip 丢进 exe 旁边的 packs 文件夹，这里就会多一行。");

            SyncActions();
            SyncLineSummary();

            // 换了形象：已经开着的台词窗口要跟着换成新形象的那一份，不然改的是上一个形象的台词
            if (_linesWindow is { IsDisposed: false } linesWindow && linesWindow.SkinId != _pet.SkinId)
            {
                linesWindow.Reload();
            }

            _version.SetValue(0, "v" + AppInfo.Version + " • .NET 9 / win-x64");
        }
        finally
        {
            _quiet = false;
        }
    }

    /// <summary>
    /// 按形象会哪些动作重建「表演一下」的按钮（3 列）。数量变了窗口高度也要重排，
    /// 所以只在清单真变了的时候动，不然每 250 毫秒都在抖一下。
    /// </summary>
    private void SyncActions()
    {
        List<(string Key, string Text)> actions = _pet.PerformanceActions();
        bool same = actions.Count == _actKeys.Count;
        if (same)
        {
            for (int i = 0; i < actions.Count; i++)
            {
                if (_actKeys[i] != actions[i].Key)
                {
                    same = false;
                    break;
                }
            }
        }

        if (!same)
        {
            _actKeys.Clear();
            foreach ((string key, string _) in actions)
            {
                _actKeys.Add(key);
            }

            _acts.SetItems(actions.Select(a => a.Text).ToArray());
            Relayout();
        }
    }

    /// <summary>台词卡片上那行摘要：说话用的是哪个形象、每一类各开了几条。</summary>
    private void SyncLineSummary()
    {
        SkinLines lines = _pet.LinesForEditing();
        _lineCount.SetValue(0, $"{_pet.CurrentSkinName} · " +
            $"待机 {On(lines.Idle)}/{lines.Idle.Count} · 摸头 {On(lines.Pat)}/{lines.Pat.Count} · " +
            $"戳一戳 {On(lines.Poke)}/{lines.Poke.Count}");

        static int On(List<LineEntry> list) => list.Count(l => l.On && !string.IsNullOrWhiteSpace(l.Text));
    }

    /// <summary>打开台词编辑器（非模态，同一时间只开一个）。</summary>
    internal void OpenLinesEditor()
    {
        if (_linesWindow is { IsDisposed: false })
        {
            _linesWindow.Activate();
            _linesWindow.Reload();
            return;
        }

        _linesWindow = new LinesForm(_pet);
        _linesWindow.FormClosed += (_, _) => _linesWindow = null;
        _linesWindow.Show();
    }

    /// <summary>开发用：直接把某一页翻出来（--panelshot 带页码时用）。</summary>
    internal void ShowPage(int index)
    {
        if (index < 0 || index >= _pages.Length || index == _page)
        {
            return;
        }

        SelectPage(index);
    }

    /// <summary>开发用：把台词编辑器画成一张 PNG（--lineshot）。</summary>
    public static void RenderLinesPreview(PetForm pet, string path) => LinesForm.RenderPreview(pet, path);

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
    public static void RenderPreview(PetForm pet, string path, int page = 0)
    {
        using var form = new SettingsForm(pet);
        form.Show();
        Application.DoEvents();
        form.ShowPage(page);
        form.Relayout();
        form.Sync();
        Application.DoEvents();

        using var bmp = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
        bmp.Save(path, ImageFormat.Png);
        form.Close();
    }
}
