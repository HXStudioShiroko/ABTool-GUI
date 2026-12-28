#nullable enable

using System.Text;

namespace ABToolGui;

internal sealed partial class MainForm
{
    private sealed record LegacyModeSpec(string Mode, string Description, string[] Fields, string[] Defaults);

    private readonly LegacyModeSpec[] _legacySpecs =
    {
        new("pakinfo", "读取单个 pak 头/索引；原 Program.cs 固定按 ABI 版本，并可用 AB_AES 试探 SM4 索引。仅适合 ABI/ABM 旧现场。", new[] { "pak 文件（必填）" }, new[] { "" }),
        new("stats", "统计 pak 虚拟文件数、未压缩总大小与扩展名分布（原实现）。", new[] { "pak 目录（留空默认 E:\\AB\\ABDump\\allpak\\1）" }, new[] { "" }),
        new("list", "导出虚拟文件清单 TSV（原实现）。", new[] { "pak 目录（留空默认）", "输出 TSV（留空默认 list.tsv）" }, new[] { "", "" }),
        new("verify", "随机抽 300 个主包做原版加载校验（ExportMapLength>0）。", new[] { "pak 目录（留空默认）" }, new[] { "" }),
        new("probe", "查看指定包的 Export、属性、World/StreamingLevels/StaticMeshComponent。", new[] { "pak 目录（留空默认）", "包名片段（留空默认 ActMeshPreview.umap）" }, new[] { "", "" }),
        new("exportmesh", "导出单个 UStaticMesh 为 glTF2/GLB；原实现固定 DesktopMobile、Morph=false。", new[] { "pak 目录", "网格名（留空默认 SM_Env_Amy_Courtyard01_02）", "输出目录（建议显式给出）" }, new[] { "", "", "" }),
        new("map", "原 ABI 地图导出：组件变换/矩阵为旧实现，标准 UE 大世界会错位。", new[] { "pak 目录", "地图名或逗号列表", "输出根目录（默认 E:\\AB\\MfuamMap）", "实例上限（0=不限）" }, new[] { "", "", "", "" }),
        new("mapall", "原 ABI 全地图矩阵扫描；不处理 World Composition/Streaming/父子链。", new[] { "pak 目录", "args[2]占位（可填 -）", "输出根目录（默认 E:\\AB\\MfuamMap）", "地图上限（0=不限）" }, new[] { "", "-", "", "" }),
        new("exportlib", "原 ABI 批量网格库导出（支持 index.json 续跑与空间保护）。", new[] { "pak 目录", "maps 目录（默认 E:\\AB\\MfuamMap\\assets\\maps）", "模型库根目录（默认 D:\\MfuamMapLibrary）", "预留 GB（默认 4）", "geom（留空或写 geom）" }, new[] { "", "", "", "", "" }),
        new("landscape", "原 ABI ALandscapeProxy 地形导出（glTF2/PNG）。", new[] { "pak 目录", "地图名（默认 HeightMap_x1_y10.umap）", "输出目录（建议显式给出）" }, new[] { "", "", "" }),
        new("world", "原 ABI 单个 UWorld → USD。", new[] { "pak 目录", "地图名（默认 Amy_Courtyard_A_Indoors_Props.umap）", "输出目录（建议显式给出）" }, new[] { "", "", "" }),
        new("worldbatch", "原 ABI 批量 UWorld → USD。", new[] { "pak 目录", "输出目录（留空走默认）", "路径过滤（默认 GameMap/Release/Lake/）", "数量上限（0=不限）" }, new[] { "", "", "", "" }),
        new("landdump", "原 ABI 地形高度块解压调试，固定写到 E:\\AB\\MfuamMap。", new[] { "pak 目录", "地图名（默认 HeightMap_x5_y9.umap）" }, new[] { "", "" }),
        new("landgrid", "原 ABI 地形高度块 heuristic → OBJ；没有应用 Landscape 变换（标准 UE 不适用）。", new[] { "pak 目录", "输出目录（默认 outDir\\terrain）", "路径过滤（可空）" }, new[] { "", "", "" }),
        new("png", "原 ABI 纹理 PNG 导出：名称白名单筛选、DesktopMobile 固定、SHA1 去重。", new[] { "pak 目录", "输出目录", "线程数（默认6）", "最大字节数（可空）", "路径过滤（可空）" }, new[] { "", "", "", "", "" }),
        new("pngflat", "原 ABI 纹理 PNG 扁平化导出，按扩展名分目录。", new[] { "pak 目录", "输出目录", "线程数（默认6）", "最大 Mip（默认0）", "压缩级别（默认9）", "候选数量上限（默认0）" }, new[] { "", "", "", "", "", "" }),
        new("meshes", "原 ABI 骨骼网格导出（整包 ASCII 扫描 SkeletalMesh → glTF2，Morph=false）。", new[] { "pak 目录", "输出目录", "线程数（默认6）", "数量上限（默认0）" }, new[] { "", "", "", "" }),
        new("anims", "原 ABI 动画导出（整包 ASCII 扫描 AnimSequence/AnimMontage → ActorX）。", new[] { "pak 目录", "输出目录", "线程数（默认6）", "数量上限（默认0）" }, new[] { "", "", "", "" }),
        new("extract", "原 ABI 默认全量提取，保持相对目录并带 ABI 特别解密；标准 UE 请改用“标准 UE”页安全解包。", new[] { "pak 目录", "输出目录", "线程数（默认6）" }, new[] { "", "", "" }),
        new("extractflat", "原 ABI 全量提取，按扩展名扁平存放并写 _map.tsv。", new[] { "pak 目录", "输出目录", "线程数（默认6）" }, new[] { "", "", "" }),
    };

    private ComboBox _cmbLegacyMode = null!;
    private Label _lblLegacyDesc = null!;
    private TableLayoutPanel _legacyFields = null!;
    private TextBox[] _legacyInputs = null!;
    private Label[] _legacyLabels = null!;
    private Button _btnRunLegacy = null!;

    private Control BuildLegacyWorkspace()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(18, 12, 18, 12), BackColor = Color.White };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 104));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var warning = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            Height = 70,
            BackColor = Color.FromArgb(255, 248, 225),
            ForeColor = Color.FromArgb(120, 76, 8),
            BorderStyle = BorderStyle.FixedSingle,
            Padding = new Padding(14, 10, 14, 10),
            Font = new Font("Segoe UI", 10f),
            Text = "ABI / ABM 旧引擎（仅兼容）\r\n这里只是原 ABTool\\Program.cs 的图形参数面板：仍使用 ABI 默认版本、AB_AES/AB_IDX 旧语义、ABI 地形/矩阵 hack。\r\n标准 UE 请使用左侧“标准 UE / 通用资源”工作区。",
            Margin = new Padding(0, 0, 0, 12),
        };
        root.Controls.Add(warning, 0, 0);

        var modeBar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
        var modeLabel = new Label { Text = "原 Program.cs 模式：", AutoSize = true, ForeColor = _ink, Margin = new Padding(0, 8, 8, 0) };
        _cmbLegacyMode = new ComboBox { Width = 250, DropDownStyle = ComboBoxStyle.DropDownList };
        foreach (LegacyModeSpec spec in _legacySpecs) _cmbLegacyMode.Items.Add(spec.Mode);
        _cmbLegacyMode.SelectedIndex = 0;
        modeBar.Controls.Add(modeLabel);
        modeBar.Controls.Add(_cmbLegacyMode);
        root.Controls.Add(modeBar, 0, 1);

        _lblLegacyDesc = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            ForeColor = _ink,
            BackColor = Color.FromArgb(246, 248, 252),
            BorderStyle = BorderStyle.FixedSingle,
            Padding = new Padding(12, 8, 12, 8),
            Font = new Font("Segoe UI", 9.5f),
            Margin = new Padding(0, 0, 0, 10),
        };
        root.Controls.Add(_lblLegacyDesc, 0, 2);

        var paramsBox = new GroupBox { Text = "位置参数（留空尾部表示省略该参数；原代码会使用其默认值）", Dock = DockStyle.Fill, ForeColor = _ink, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        _legacyFields = new TableLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, ColumnCount = 2, BackColor = Color.White, Padding = new Padding(4, 6, 4, 4) };
        _legacyFields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 390));
        _legacyFields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _legacyInputs = new TextBox[6];
        _legacyLabels = new Label[6];
        for (int i = 0; i < 6; i++)
        {
            _legacyFields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _legacyLabels[i] = new Label { AutoSize = true, ForeColor = _muted, Anchor = AnchorStyles.Left, Margin = new Padding(0, 7, 10, 8) };
            _legacyInputs[i] = new TextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, 4, 0, 6), Font = new Font("Consolas", 9.5f) };
            _legacyFields.Controls.Add(_legacyLabels[i], 0, i);
            _legacyFields.Controls.Add(_legacyInputs[i], 1, i);
        }
        paramsBox.Controls.Add(_legacyFields);
        root.Controls.Add(paramsBox, 0, 3);

        var runBar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, BackColor = Color.White, Margin = new Padding(0, 10, 0, 0) };
        _btnRunLegacy = PrimaryButton("运行原 ABTool 模式", 190);
        _btnRunLegacy.BackColor = Color.FromArgb(133, 77, 14);
        runBar.Controls.Add(_btnRunLegacy);
        var hint = new Label { Text = "输出重定向到下方日志；运行期间不能再执行其他操作。", AutoSize = true, ForeColor = _muted, Margin = new Padding(6, 10, 0, 0) };
        runBar.Controls.Add(hint);
        root.Controls.Add(runBar, 0, 4);

        _cmbLegacyMode.SelectedIndexChanged += (_, _) => ApplyLegacySpec();
        _btnRunLegacy.Click += async (_, _) => await RunLegacyAsync();
        ApplyLegacySpec();
        return root;
    }

    private void ApplyLegacySpec()
    {
        int index = _cmbLegacyMode.SelectedIndex;
        if (index < 0 || index >= _legacySpecs.Length) return;
        LegacyModeSpec spec = _legacySpecs[index];
        _lblLegacyDesc.Text = spec.Description;
        for (int i = 0; i < _legacyInputs.Length; i++)
        {
            bool visible = i < spec.Fields.Length;
            _legacyLabels[i].Visible = visible;
            _legacyInputs[i].Visible = visible;
            if (!visible) continue;
            _legacyLabels[i].Text = "args[" + (i + 1) + "]  " + spec.Fields[i];
            _legacyInputs[i].Text = i < spec.Defaults.Length ? spec.Defaults[i] : string.Empty;
            _legacyInputs[i].PlaceholderText = "留空使用原程序默认值";
        }
    }

    private async Task RunLegacyAsync()
    {
        if (_busy || _legacyBusy) return;
        int index = _cmbLegacyMode.SelectedIndex;
        if (index < 0) return;
        LegacyModeSpec spec = _legacySpecs[index];
        int lastPresent = -1;
        for (int i = 0; i < spec.Fields.Length; i++)
        {
            if (!string.IsNullOrWhiteSpace(_legacyInputs[i].Text)) lastPresent = i;
        }
        var args = new List<string> { spec.Mode };
        for (int i = 0; i <= lastPresent; i++) args.Add(_legacyInputs[i].Text.Trim());

        SetLegacyBusy(true, "原 ABI 引擎运行中: " + spec.Mode);
        Log("[旧引擎] 开始 mode=" + spec.Mode + " args=[" + string.Join(" | ", args.Skip(1)) + "]");
        try
        {
            await Task.Run(() =>
            {
                TextWriter originalOut = Console.Out;
                TextWriter originalErr = Console.Error;
                var writer = new LogTextWriter(AppendRawLog);
                Console.SetOut(writer);
                Console.SetError(writer);
                try
                {
                    int code = global::ABTool.Program.Main(args.ToArray());
                    writer.WriteLine("[旧引擎] 退出码=" + code);
                }
                catch (Exception ex)
                {
                    writer.WriteLine("[旧引擎异常] " + ex.GetType().Name + ": " + ex.Message);
                }
                finally
                {
                    Console.SetOut(originalOut);
                    Console.SetError(originalErr);
                }
            });
        }
        finally
        {
            SetLegacyBusy(false, "就绪");
        }
    }

    private void SetLegacyBusy(bool busy, string status)
    {
        _legacyBusy = busy;
        _btnRunLegacy.Enabled = !busy && !_busy;
        _btnOpen.Enabled = !busy && !_busy;
        _btnExtract.Enabled = !busy && !_busy;
        _btnTextures.Enabled = !busy && !_busy;
        _btnMeshes.Enabled = !busy && !_busy;
        _btnAnims.Enabled = !busy && !_busy;
        _btnValidate.Enabled = !busy && !_busy;
        _btnCancel.Enabled = _busy;
        _progress.MarqueeAnimationSpeed = busy ? 25 : 0;
        _progress.Style = busy ? ProgressBarStyle.Marquee : ProgressBarStyle.Continuous;
        SetStatus(status);
    }

    private sealed class LogTextWriter : TextWriter
    {
        private readonly Action<string> _sink;
        public LogTextWriter(Action<string> sink) { _sink = sink; }
        public override Encoding Encoding => Encoding.UTF8;
        public override void Write(char value) => _sink(value.ToString());
        public override void Write(string? value) { if (value is not null) _sink(value); }
        public override void WriteLine(string? value) => _sink((value ?? string.Empty) + Environment.NewLine);
    }
}
