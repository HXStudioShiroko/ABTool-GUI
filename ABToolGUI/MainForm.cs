#nullable enable

using System.Diagnostics;

namespace ABToolGui;

internal sealed partial class MainForm : Form
{
    private readonly StandardUeBackend _backend = new();
    private CancellationTokenSource? _cts;
    private bool _busy;
    private bool _legacyBusy;
    private IReadOnlyList<CUE4Parse.FileProvider.Objects.GameFile> _visibleFiles = Array.Empty<CUE4Parse.FileProvider.Objects.GameFile>();

    private readonly Color _ink = Color.FromArgb(24, 34, 52);
    private readonly Color _accent = Color.FromArgb(36, 99, 235);
    private readonly Color _surface = Color.FromArgb(246, 248, 252);
    private readonly Color _muted = Color.FromArgb(81, 96, 120);

    private TabControl _tabs = null!;
    private RichTextBox _txtLog = null!;
    private Label _lblGlobalStatus = null!;
    private SplitContainer _standardSplit = null!;

    public MainForm()
    {
        Text = "ABTool Studio 2.0 — Unreal Engine 资源工作台";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1480, 960);
        MinimumSize = new Size(1180, 760);
        BackColor = _surface;
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
        AutoScaleMode = AutoScaleMode.Dpi;
        KeyPreview = true;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = _surface };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 210));
        Controls.Add(root);

        root.Controls.Add(BuildHeader(), 0, 0);

        _tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(18, 8), Font = new Font("Segoe UI", 10f, FontStyle.Regular) };
        var tabStandard = new TabPage("标准 UE / 通用资源") { BackColor = Color.White, Padding = new Padding(10) };
        var tabLegacy = new TabPage("ABI / ABM 原始引擎（兼容）") { BackColor = Color.White, Padding = new Padding(10) };
        _tabs.TabPages.Add(tabStandard);
        _tabs.TabPages.Add(tabLegacy);
        tabStandard.Controls.Add(BuildStandardWorkspace());
        tabLegacy.Controls.Add(BuildLegacyWorkspace());
        root.Controls.Add(_tabs, 0, 1);

        root.Controls.Add(BuildLogPanel(), 0, 2);

        FormClosing += (_, _) =>
        {
            try { _cts?.Cancel(); } catch { }
            _backend.Dispose();
        };
        Shown += (_, _) =>
        {
            // Set the splitter after WinForms has docked the page; an early value is clamped
            // to the SplitContainer's small design-time width and would squeeze the options.
            if (_standardSplit is not null && _standardSplit.Width > 900)
            {
                _standardSplit.SplitterDistance = Math.Min(485, _standardSplit.Width - 500);
            }
            Log("ABTool Studio 2.0 已启动。标准 UE 工作区不会调用 ABI/ABM 的硬编码解密路径。");
            Log("先选择资源目录与 UE Profile，再点击“打开资源库”。");
        };
    }

    private Control BuildHeader()
    {
        var header = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(20, 31, 48), Padding = new Padding(24, 10, 24, 10) };
        var title = new Label
        {
            Text = "ABTool Studio",
            AutoSize = true,
            ForeColor = Color.White,
            Font = new Font("Segoe UI Semibold", 20f, FontStyle.Bold),
            Location = new Point(22, 8),
        };
        var subtitle = new Label
        {
            Text = "GUI 资源工作台  ·  标准 UE 独立后端（不默认按 ABI/ABM 解析）  ·  原 ABTool 以兼容页保留",
            AutoSize = true,
            ForeColor = Color.FromArgb(182, 200, 226),
            Font = new Font("Segoe UI", 9.5f),
            Location = new Point(26, 46),
        };
        var version = new Label
        {
            Text = "2.0.0  ·  WinForms / .NET 10",
            AutoSize = true,
            ForeColor = Color.FromArgb(154, 179, 212),
            Font = new Font("Segoe UI", 9f),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
        };
        version.Location = new Point(header.Width - version.PreferredWidth - 24, 28);
        header.Resize += (_, _) => version.Left = header.ClientSize.Width - version.PreferredWidth - 24;
        header.Controls.Add(title);
        header.Controls.Add(subtitle);
        header.Controls.Add(version);
        return header;
    }

    private Control BuildLogPanel()
    {
        var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 0, 12, 10), BackColor = _surface };
        var box = new GroupBox { Text = "运行日志", Dock = DockStyle.Fill, ForeColor = _ink, Padding = new Padding(10, 8, 10, 8) };
        var top = new Panel { Dock = DockStyle.Top, Height = 28 };
        _lblGlobalStatus = new Label { Text = "就绪", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = _muted };
        var btnClear = SmallButton("清空");
        btnClear.Dock = DockStyle.Right;
        btnClear.Click += (_, _) => _txtLog.Clear();
        var btnSave = SmallButton("保存日志");
        btnSave.Dock = DockStyle.Right;
        btnSave.Click += (_, _) => SaveLogDialog();
        top.Controls.Add(_lblGlobalStatus);
        top.Controls.Add(btnSave);
        top.Controls.Add(btnClear);
        _txtLog = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.FromArgb(17, 24, 39),
            ForeColor = Color.FromArgb(215, 228, 244),
            Font = new Font("Consolas", 9.5f),
            DetectUrls = false,
            WordWrap = false,
            ScrollBars = RichTextBoxScrollBars.Both,
        };
        box.Controls.Add(_txtLog);
        box.Controls.Add(top);
        panel.Controls.Add(box);
        return panel;
    }

    private void AppendRawLog(string text)
    {
        if (IsDisposed || string.IsNullOrEmpty(text)) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(new Action<string>(AppendRawLog), text); } catch { }
            return;
        }
        _txtLog.AppendText(text);
        _txtLog.SelectionStart = _txtLog.TextLength;
        _txtLog.ScrollToCaret();
    }

    private void Log(string message)
    {
        AppendRawLog("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message + Environment.NewLine);
    }

    private void SetStatus(string text)
    {
        if (InvokeRequired)
        {
            try { BeginInvoke(new Action<string>(SetStatus), text); } catch { }
            return;
        }
        _lblGlobalStatus.Text = text;
    }

    private void SaveLogDialog()
    {
        using var dialog = new SaveFileDialog
        {
            Title = "保存 ABTool Studio 日志",
            Filter = "文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*",
            FileName = "ABTool-log-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt",
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            try
            {
                File.WriteAllText(dialog.FileName, _txtLog.Text, new System.Text.UTF8Encoding(false));
                Log("日志已保存: " + dialog.FileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "保存日志失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    private Button SmallButton(string text, int width = 80)
    {
        return new Button
        {
            Text = text,
            Width = width,
            Height = 26,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            ForeColor = _ink,
            Cursor = Cursors.Hand,
            Margin = new Padding(4, 2, 0, 2),
        };
    }

    private Button PrimaryButton(string text, int width = 140)
    {
        var button = new Button
        {
            Text = text,
            Width = width,
            Height = 36,
            FlatStyle = FlatStyle.Flat,
            BackColor = _accent,
            ForeColor = Color.White,
            Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            FlatAppearance = { BorderSize = 0 },
            Margin = new Padding(0, 0, 8, 8),
        };
        return button;
    }

    private Button SecondaryButton(string text, int width = 140)
    {
        var button = new Button
        {
            Text = text,
            Width = width,
            Height = 36,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            ForeColor = _ink,
            Cursor = Cursors.Hand,
            FlatAppearance = { BorderColor = Color.FromArgb(192, 202, 220), BorderSize = 1 },
            Margin = new Padding(0, 0, 8, 8),
        };
        return button;
    }

    private GroupBox Group(string title, int height)
    {
        return new GroupBox
        {
            Text = title,
            Width = 455,
            Height = height,
            BackColor = Color.White,
            ForeColor = _ink,
            Margin = new Padding(0, 0, 0, 10),
            Padding = new Padding(12, 6, 12, 8),
        };
    }

    private Label FieldLabel(string text, int x, int y)
    {
        return new Label { Text = text, AutoSize = true, ForeColor = _muted, Location = new Point(x, y) };
    }

    private TextBox PathTextBox(string placeholder)
    {
        return new TextBox
        {
            PlaceholderText = placeholder,
            BorderStyle = BorderStyle.FixedSingle,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
        };
    }

    private Button BrowseButton(Action action)
    {
        var button = SmallButton("浏览…", 76);
        button.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        button.Click += (_, _) => action();
        return button;
    }

    private void PlacePathRow(Control parent, TextBox textBox, Button button, int y)
    {
        textBox.Location = new Point(16, y);
        textBox.Width = parent.ClientSize.Width - 126;
        button.Location = new Point(parent.ClientSize.Width - 100, y - 1);
        parent.Controls.Add(textBox);
        parent.Controls.Add(button);
    }
}
