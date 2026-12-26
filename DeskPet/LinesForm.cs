using System.Drawing.Imaging;

namespace DeskPet;

/// <summary>
/// 台词编辑器：给"这个形象会说什么"一个能改的地方。
///
/// 为什么要单独一个窗口：台词有三类（待机碎碎念、被摸头、被戳），
/// 每类都是一串可开关的句子，塞进控制面板那张卡片会变成一堵墙。
///
/// 两条硬要求决定了界面长这样：
/// 1. "默认简单模式，只显示这条台词 / 要不要说" —— 所以默认每个类就是"一句话 + 一个开关"，
///    没有任何多余的按钮；想加删排序就切右上角"进阶模式"。
/// 2. "改完立刻生效、重启还在" —— 每次改动都直接写进设置文件里"这个形象"的那一格
///    （PetForm.ApplyLines），不点保存、不写回形象包。
///
/// 外观沿用控制面板那套自绘控件，不开系统标题栏，和主面板看起来是一家的。
/// </summary>
public sealed class LinesForm : Form
{
    private const int PanelWidth = 400;
    private const int TitleH = 44;
    private const int PadX = 14;

    private readonly PetForm _pet;
    private readonly Panel _body;
    private readonly StackPanel _root;

    private readonly SegList _mode;
    private readonly SegList _tab;
    private readonly LineEditorList _idle = new();
    private readonly LineEditorList _pat = new();
    private readonly LineEditorList _poke = new();
    private CardPanel _idleCard = null!;
    private CardPanel _patCard = null!;
    private CardPanel _pokeCard = null!;
    private readonly TextBox _edit;
    private readonly EditHost _editBox;
    private readonly ButtonBar _extra;
    private readonly ButtonBar _bottom;

    /// <summary>正在编辑哪一类（0 待机 / 1 摸头 / 2 戳一戳）。跟着"最后点的那一行"走。</summary>
    private int _category;

    /// <summary>当前改的就是这一份，每次改动都直接落盘。</summary>
    private SkinLines _lines = new();

    /// <summary>程序性回填时置 true，别把回填当成用户输入。</summary>
    private bool _quiet;

    private int _hotTitle = -1;
    private bool _moving;
    private Point _moveFrom;
    private int _scroll;

    public LinesForm(PetForm pet)
    {
        _pet = pet;

        _mode = new SegList(new[] { "简单模式", "进阶模式" });
        _mode.SetSelected(0); // 默认简单模式：只显示"这条台词 / 要不要说"

        // 三类台词分页看，不叠在一起：叠起来待机 16 句就会把窗口顶到屏幕外面
        _tab = new SegList(new[] { "待机时会说", "被摸头时说", "被戳一戳时说" });
        _tab.SetSelected(0);
        _editBox = new EditHost { BackColor = Ui.Card, Padding = new Padding(10, 2, 6, 2) };
        _edit = new TextBox
        {
            BorderStyle = BorderStyle.None,
            Font = new Font("Microsoft YaHei UI", 10f),
            BackColor = Ui.Card,
            ForeColor = Ui.Ink,
            Dock = DockStyle.Fill
        };
        _editBox.Controls.Add(_edit);
        _editBox.Paint += (_, e) =>
        {
            float s = Ui.S(_editBox);
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            Ui.Stroke(e.Graphics, Ui.TrackLine, new RectangleF(0.5f, 0.5f, _editBox.Width - 1f, _editBox.Height - 1f), 8 * s, Math.Max(1f, s));
        };

        _extra = new ButtonBar("新增一条", "删除这条", "上移", "下移");
        _extra.Columns = 4;

        _bottom = new ButtonBar("试说", "导出…", "导入…", "恢复默认");
        _bottom.Columns = 4;
        _bottom.SetDanger(3);

        FormBorderStyle = FormBorderStyle.None;
        BackColor = Ui.Page;
        Text = "桌宠 · 台词";
        Font = new Font("Microsoft YaHei UI", 9f);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        ShowIcon = false;
        MaximizeBox = false;
        MinimizeBox = false;
        KeyPreview = true;
        TopMost = true;

        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

        _body = new Panel { BackColor = Ui.Page };
        Controls.Add(_body);

        _root = new StackPanel { Gap = 10, PadTop = 12, PadBottom = 12, BackColor = Ui.Page };
        _body.Controls.Add(_root);

        BuildUi();
        Wire();
        Reload();
    }

    // ─────────────────────────── 界面 ───────────────────────────

    private void BuildUi()
    {
        _root.Controls.Add(Card("说话方式", _mode));
        _root.Controls.Add(Card("改哪一类", _tab));

        _idleCard = Card("待机时会说", _idle);
        _patCard = Card("被摸头时说", _pat);
        _pokeCard = Card("被戳一戳时说", _poke);
        _root.Controls.Add(_idleCard);
        _root.Controls.Add(_patCard);
        _root.Controls.Add(_pokeCard);

        _root.Controls.Add(Card("改这句话", _editBox, _extra));
        _root.Controls.Add(Card("备份 / 试听", _bottom));
        ShowCategory(0);
    }

    /// <summary>只显示当前这一类的那张卡片（另外两张藏起来，窗口高度才装得下）。</summary>
    private void ShowCategory(int category)
    {
        _idleCard.Visible = category == 0;
        _patCard.Visible = category == 1;
        _pokeCard.Visible = category == 2;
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
        _mode.Changed += index =>
        {
            if (_quiet)
            {
                return;
            }

            // 简单模式只留"这条台词 / 要不要说"；进阶模式多出新增、删除、上移、下移
            _extra.Visible = index == 1;
            Relayout();
        };

        _idle.Picked += i => Pick(0, i);
        _pat.Picked += i => Pick(1, i);
        _poke.Picked += i => Pick(2, i);

        _tab.Changed += index =>
        {
            if (_quiet)
            {
                return;
            }

            List<LineEntry> list = Category(_lines, index);
            Pick(index, list.Count > 0 ? 0 : -1);
            Relayout();
        };

        _idle.Toggled += (i, on) => Toggle(0, i, on);
        _pat.Toggled += (i, on) => Toggle(1, i, on);
        _poke.Toggled += (i, on) => Toggle(2, i, on);

        _edit.TextChanged += (_, _) =>
        {
            if (_quiet)
            {
                return;
            }

            LineEntry? entry = Current;
            if (entry == null || entry.Text == _edit.Text)
            {
                return;
            }

            entry.Text = _edit.Text;
            Save();
            ActiveList()?.Invalidate();
        };

        _extra.Clicked += index =>
        {
            SkinLines lines = _lines;
            List<LineEntry> list = Category(lines, _category);
            switch (index)
            {
                case 0:
                    list.Add(new LineEntry("新的一句台词"));
                    Pick(_category, list.Count - 1);
                    break;
                case 1:
                    if (Current != null)
                    {
                        list.RemoveAt(CurrentIndex());
                        Pick(_category, Math.Min(CurrentIndex(), list.Count - 1));
                    }

                    break;
                case 2:
                    MoveLine(-1);
                    break;
                case 3:
                    MoveLine(1);
                    break;
            }

            Save();
            Reload();
        };

        _bottom.Clicked += index =>
        {
            switch (index)
            {
                case 0:
                    if (Current is { Text.Length: > 0 } entry)
                    {
                        _pet.SayLine(entry.Text);
                    }

                    break;
                case 1:
                    Export();
                    break;
                case 2:
                    Import();
                    break;
                case 3:
                    _pet.ResetLines();
                    Reload();
                    break;
            }
        };
    }

    /// <summary>这个窗口里正编的是哪个形象的台词（控制面板发现换形象了就拿它比对）。</summary>
    public string SkinId => _pet.SkinId;

    /// <summary>从 PetForm 重新读一份台词（打开时、别处恢复默认后、导入后）。</summary>
    internal void Reload()
    {
        _quiet = true;
        try
        {
            _lines = _pet.LinesForEditing();
            _idle.SetItems(_lines.Idle, -1);
            _pat.SetItems(_lines.Pat, -1);
            _poke.SetItems(_lines.Poke, -1);
            _category = 0;
            Pick(0, _lines.Idle.Count > 0 ? 0 : -1);
            _extra.Visible = _mode.Selected == 1;
        }
        finally
        {
            _quiet = false;
        }

        Relayout();
    }

    private List<LineEntry> Category(SkinLines lines, int category) => category switch
    {
        1 => lines.Pat,
        2 => lines.Poke,
        _ => lines.Idle
    };

    private LineEditorList? ActiveList() => _category switch
    {
        1 => _pat,
        2 => _poke,
        _ => _idle
    };

    private int CurrentIndex() => ActiveList()?.SelectedIndex ?? -1;

    private LineEntry? Current
    {
        get
        {
            List<LineEntry> list = Category(_lines, _category);
            int i = CurrentIndex();
            return i >= 0 && i < list.Count ? list[i] : null;
        }
    }

    private void Pick(int category, int index)
    {
        _category = category;
        _quiet = true;
        try
        {
            _tab.SetSelected(category);
            ShowCategory(category);
            _idle.Select(category == 0 ? index : -1);
            _pat.Select(category == 1 ? index : -1);
            _poke.Select(category == 2 ? index : -1);
            _edit.Text = Current?.Text ?? string.Empty;
        }
        finally
        {
            _quiet = false;
        }
    }

    private void Toggle(int category, int index, bool on)
    {
        List<LineEntry> list = Category(_lines, category);
        if (index < 0 || index >= list.Count)
        {
            return;
        }

        list[index].On = on;
        Save();
    }

    private void MoveLine(int delta)
    {
        List<LineEntry> list = Category(_lines, _category);
        int i = CurrentIndex();
        int j = i + delta;
        if (i < 0 || j < 0 || j >= list.Count)
        {
            return;
        }

        (list[i], list[j]) = (list[j], list[i]);
        Pick(_category, j);
    }

    /// <summary>每改一个字就存一次：不用点保存，关掉窗口也不会丢，重启还在。</summary>
    private void Save() => _pet.ApplyLines(_lines);

    private void Export()
    {
        using var dialog = new SaveFileDialog
        {
            Title = "把台词导出成一个文件",
            Filter = "台词文件 (*.json)|*.json",
            FileName = _pet.CurrentSkinName + "-台词.json"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            _pet.ExportLines(dialog.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show("导出没成功：\n" + ex.Message, "桌宠", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void Import()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "挑一个台词文件",
            Filter = "台词文件 (*.json)|*.json|所有文件 (*.*)|*.*"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            SkinLines loaded = _pet.ImportLines(dialog.FileName);
            _pet.ApplyLines(loaded);
            Reload();
        }
        catch (Exception ex)
        {
            MessageBox.Show("这个文件读不了：\n" + ex.Message + "\n\n还按原来的台词说。", "桌宠",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    // ─────────────────────────── 布局 ───────────────────────────

    internal void Relayout()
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

    // ─────────────────────────── 标题栏 ───────────────────────────

    private Rectangle TitleButtonRect(float s, int index)
    {
        int w = (int)(34 * s);
        int h = (int)(30 * s);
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

        int dot = (int)(7 * s);
        using (var dotBrush = new SolidBrush(Ui.Accent))
        {
            g.FillEllipse(dotBrush, new Rectangle((int)(PadX * s), (titleH - dot) / 2, dot, dot));
        }

        using var titleFont = new Font(Font.FontFamily, Font.Size + 1.5f, FontStyle.Bold, GraphicsUnit.Point);
        Ui.Text(g, "台词 · " + _pet.CurrentSkinName, titleFont, Ui.Ink,
            new Rectangle((int)((PadX + 14) * s), 0, Width, titleH));

        DrawTitleButton(g, s, TitleButtonRect(s, 0), _hotTitle == 0);
    }

    private static void DrawTitleButton(Graphics g, float s, Rectangle r, bool hot)
    {
        if (hot)
        {
            Ui.Fill(g, Color.FromArgb(226, 62, 48), r, 7 * s);
        }

        Color ink = hot ? Color.White : Ui.Ink;
        int cx = r.X + r.Width / 2;
        int cy = r.Y + r.Height / 2;
        int arm = (int)(5 * s);
        using var pen = new Pen(ink, Math.Max(1.2f, 1.2f * s));
        g.DrawLine(pen, cx - arm, cy - arm, cx + arm, cy + arm);
        g.DrawLine(pen, cx + arm, cy - arm, cx - arm, cy + arm);
    }

    private int HitTitleButton(Point p) => TitleButtonRect(Ui.S(this), 0).Contains(p) ? 0 : -1;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        if (HitTitleButton(e.Location) == 0)
        {
            Close();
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
        if (hot != _hotTitle)
        {
            _hotTitle = hot;
            Cursor = hot >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate(new Rectangle(0, 0, Width, (int)(TitleH * Ui.S(this))));
        }

        if (_moving)
        {
            Point now = Cursor.Position;
            Location = new Point(now.X - _moveFrom.X, now.Y - _moveFrom.Y);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _moving = false;
    }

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

    /// <summary>开发用：把台词窗口画成一张 PNG（--lineshot），用来核对界面没排歪。</summary>
    public static void RenderPreview(PetForm pet, string path)
    {
        using var form = new LinesForm(pet);
        form.Show();
        Application.DoEvents();
        form.Relayout();
        Application.DoEvents();

        using var bmp = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
        bmp.Save(path, ImageFormat.Png);
        form.Close();
    }
}

/// <summary>
/// 「改这句话」那个输入框的外壳：只做两件事 —— 画一圈圆角边框、告诉排版"我要多高"。
/// 普通 Panel 自动算高度会把里面 Dock 满的输入框算成 0，整张卡片就塌成一条标题。
/// </summary>
internal sealed class EditHost : Panel
{
    public override Size GetPreferredSize(Size proposed)
    {
        float s = Ui.S(this);
        int w = proposed.Width > 0 ? proposed.Width : Math.Max(1, ClientSize.Width);
        return new Size(w, (int)(38 * s));
    }
}

/// <summary>
/// 一组台词的行列表：左边一个开关（要不要说），右边一句台词。
///
/// 为什么不用 CheckedListBox：它每行只有一行小字、开关画成勾选框，和面板里那排滑动开关不是一套；
/// 而且它不能"点行选中、再去下面输入框改"。
/// 这里行高固定，点左边 24 像素是开关，点别处是选中（选中行铺淡蓝，下面输入框跟着换字）。
/// </summary>
internal sealed class LineEditorList : Control
{
    public const int RowH = 34;

    /// <summary>最多同时显示几行，多的用滚轮翻。银瞳待机有 16 句，全摊开会把窗口顶到屏幕外。</summary>
    private const int MaxVisibleRows = 8;

    private List<LineEntry> _items = new();
    private int _selected = -1;
    private int _hot = -1;

    /// <summary>第一行显示的是第几条（滚轮翻页用）。</summary>
    private int _first;

    /// <summary>选中某一行（参数是行号，-1 表示没有选中）。</summary>
    public event Action<int>? Picked;

    /// <summary>拨了某一行的开关（行号, 开/关）。</summary>
    public event Action<int, bool>? Toggled;

    public LineEditorList()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
            | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
    }

    public int SelectedIndex => _selected;

    public void SetItems(List<LineEntry> items, int selected)
    {
        _items = items;
        _first = 0;
        _selected = selected >= 0 && selected < items.Count ? selected : -1;
        Invalidate();
    }

    public void Select(int index)
    {
        int next = index >= 0 && index < _items.Count ? index : -1;
        if (next == _selected)
        {
            return;
        }

        _selected = next;
        EnsureVisible();
        Invalidate();
    }

    private int VisibleRows => Math.Min(Math.Max(1, _items.Count), MaxVisibleRows);

    private void EnsureVisible()
    {
        if (_selected < 0)
        {
            return;
        }

        if (_selected < _first)
        {
            _first = _selected;
        }
        else if (_selected >= _first + VisibleRows)
        {
            _first = _selected - VisibleRows + 1;
        }

        _first = Math.Clamp(_first, 0, Math.Max(0, _items.Count - VisibleRows));
    }

    public override Size GetPreferredSize(Size proposed)
    {
        float s = Ui.S(this);
        int w = proposed.Width > 0 ? proposed.Width : Math.Max(1, ClientSize.Width);
        return new Size(w, (int)(VisibleRows * RowH * s + 4 * s));
    }

    /// <summary>行高按 DPI 缩放；鼠标位置换算成"第几条"（含滚动偏移）。</summary>
    private int RowAt(Point p)
    {
        float s = Ui.S(this);
        int row = (int)(p.Y / (RowH * s)) + _first;
        return row >= 0 && row < _items.Count ? row : -1;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);

        int maxFirst = Math.Max(0, _items.Count - VisibleRows);
        if (maxFirst == 0)
        {
            return;
        }

        int next = Math.Clamp(_first - Math.Sign(e.Delta) * 3, 0, maxFirst);
        if (next != _first)
        {
            _first = next;
            _hot = -1;
            Invalidate();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int hot = RowAt(e.Location);
        if (hot != _hot)
        {
            _hot = hot;
            Cursor = hot >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hot >= 0)
        {
            _hot = -1;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        int index = RowAt(e.Location);
        if (index < 0)
        {
            return;
        }

        float s = Ui.S(this);
        if (e.X < 30 * s)
        {
            // 点左边就是拨开关
            Toggled?.Invoke(index, !_items[index].On);
            Invalidate();
            return;
        }

        Select(index);
        Picked?.Invoke(index);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        float s = Ui.S(this);
        int rowH = (int)(RowH * s);

        if (_items.Count == 0)
        {
            Ui.Text(g, "（这一类现在没有台词，切到进阶模式可以新增）", Font, Ui.Dim,
                new Rectangle((int)(4 * s), 0, Width - (int)(8 * s), rowH));
            return;
        }

        int last = Math.Min(_items.Count, _first + VisibleRows);
        for (int i = _first; i < last; i++)
        {
            int y = (i - _first) * rowH;
            var row = new Rectangle(0, y, Width, rowH - (int)(2 * s));
            bool selected = i == _selected;

            if (selected)
            {
                Ui.Fill(g, Ui.AccentSoft, new RectangleF(row.X, row.Y, row.Width, row.Height), 8 * s);
            }
            else if (i == _hot)
            {
                Ui.Fill(g, Ui.BtnHot, new RectangleF(row.X, row.Y, row.Width, row.Height), 8 * s);
            }

            // 开关：16×16 的小方块，开是蓝底白勾，关是灰框
            var box = new RectangleF(8 * s, y + (rowH - 16 * s) / 2f, 16 * s, 16 * s);
            LineEntry entry = _items[i];
            if (entry.On)
            {
                Ui.Fill(g, Ui.Accent, box, 5 * s);
                using var pen = new Pen(Color.White, Math.Max(1.4f, 1.6f * s))
                {
                    StartCap = System.Drawing.Drawing2D.LineCap.Round,
                    EndCap = System.Drawing.Drawing2D.LineCap.Round
                };
                g.DrawLines(pen, new[]
                {
                    new PointF(box.X + 4 * s, box.Y + 8.2f * s),
                    new PointF(box.X + 6.8f * s, box.Y + 11f * s),
                    new PointF(box.X + 12 * s, box.Y + 5f * s)
                });
            }
            else
            {
                Ui.Stroke(g, Ui.TrackOff, box, 5 * s, Math.Max(1f, 1.2f * s));
            }

            string text = string.IsNullOrWhiteSpace(entry.Text) ? "（空）" : entry.Text;
            Color ink = entry.On ? Ui.Ink : Ui.Dim;
            Ui.TextClip(g, text, Font, ink,
                new Rectangle((int)(32 * s), y, Width - (int)(38 * s), rowH - (int)(2 * s)));
        }
    }
}
