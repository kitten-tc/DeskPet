namespace Packer;

public sealed class PackerForm : Form
{
    private readonly PackingService _service;

    private readonly Label _versionLabel = new();
    private readonly Label _prevLabel = new();
    private readonly TextBox _notesBox = new();
    private readonly TextBox _diffBox = new();
    private readonly TextBox _logBox = new();
    private readonly Button _packButton = new();
    private readonly Label _statusLabel = new();

    public PackerForm()
    {
        _service = new PackingService();

        Text = "桌宠打包工具";
        Width = 760;
        Height = 620;
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 9f);
        MinimumSize = new Size(680, 520);

        BuildUi();
        LoadInfo();
    }

    private void BuildUi()
    {
        // ── 顶部信息行 ──
        _versionLabel.Location = new Point(16, 14);
        _versionLabel.AutoSize = true;
        _versionLabel.Font = new Font(Font, FontStyle.Bold);
        Controls.Add(_versionLabel);

        _prevLabel.Location = new Point(16, 40);
        _prevLabel.AutoSize = true;
        Controls.Add(_prevLabel);

        // ── 手写更新说明 ──
        var notesTitle = new Label
        {
            Text = "本次更新说明（手写，会原样写进包里的《更新公告.txt》）：",
            Location = new Point(16, 70),
            AutoSize = true
        };
        Controls.Add(notesTitle);

        _notesBox.Location = new Point(16, 92);
        _notesBox.Width = 712;
        _notesBox.Height = 64;
        _notesBox.Multiline = true;
        _notesBox.ScrollBars = ScrollBars.Vertical;
        _notesBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _notesBox.PlaceholderText = "例：· 修了走路滑行的问题\n· 新加了坐姿秋千动画";
        Controls.Add(_notesBox);

        // ── 自动对比清单 ──
        var diffTitle = new Label
        {
            Text = "自动对比清单（和上一版快照比对，只读）：",
            Location = new Point(16, 166),
            AutoSize = true
        };
        Controls.Add(diffTitle);

        _diffBox.Location = new Point(16, 188);
        _diffBox.Width = 712;
        _diffBox.Height = 110;
        _diffBox.Multiline = true;
        _diffBox.ReadOnly = true;
        _diffBox.ScrollBars = ScrollBars.Vertical;
        _diffBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        Controls.Add(_diffBox);

        // ── 打包日志 ──
        var logTitle = new Label
        {
            Text = "打包日志：",
            Location = new Point(16, 308),
            AutoSize = true
        };
        Controls.Add(logTitle);

        _logBox.Location = new Point(16, 330);
        _logBox.Width = 712;
        _logBox.Height = 180;
        _logBox.Multiline = true;
        _logBox.ReadOnly = true;
        _logBox.ScrollBars = ScrollBars.Vertical;
        _logBox.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        Controls.Add(_logBox);

        // ── 底部按钮 ──
        _packButton.Text = "开始打包";
        _packButton.Location = new Point(16, 522);
        _packButton.Width = 120;
        _packButton.Height = 30;
        _packButton.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        _packButton.Click += OnPackClick;
        Controls.Add(_packButton);

        _statusLabel.Location = new Point(150, 528);
        _statusLabel.AutoSize = true;
        _statusLabel.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        Controls.Add(_statusLabel);
    }

    private void LoadInfo()
    {
        try
        {
            string version = _service.ReadVersion();
            _versionLabel.Text = $"当前版本：v{version}";

            var previous = _service.LoadPrevious(version);
            _prevLabel.Text = previous is null
                ? "上次快照：无（本次是首次打包）"
                : $"上次快照：v{previous.Version}（{previous.CreatedAt}）";

            var current = SourceSnapshot.Build(_service.ProjectDir, version);
            var diff = DiffResult.Compare(current, previous);
            _diffBox.Text = PackingService.DiffToText(diff);
        }
        catch (Exception ex)
        {
            _statusLabel.Text = "读取工程信息失败：" + ex.Message;
        }
    }

    private async void OnPackClick(object? sender, EventArgs e)
    {
        _packButton.Enabled = false;
        _statusLabel.Text = "打包中…";
        _logBox.Clear();

        try
        {
            var outcome = await Task.Run(
                () => _service.PackAsync(_notesBox.Text, Log, CancellationToken.None));

            _statusLabel.Text = $"完成：{outcome.ZipPath}";
            MessageBox.Show(
                $"打包完成\n版本 v{outcome.Version}\n\n{outcome.ZipPath}",
                "打包工具",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);

            LoadInfo();
        }
        catch (Exception ex)
        {
            _statusLabel.Text = "打包失败";
            MessageBox.Show(ex.Message, "打包失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _packButton.Enabled = true;
        }
    }

    private void Log(string line)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => Log(line));
            return;
        }

        _logBox.AppendText(line + Environment.NewLine);
    }
}
