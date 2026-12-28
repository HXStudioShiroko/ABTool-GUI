#nullable enable

using CUE4Parse_Conversion.Options;
using CUE4Parse.UE4.Assets.Exports.Texture;

namespace ABToolGui;

internal sealed partial class MainForm
{
    private ComboBox _cmbGame = null!;
    private ComboBox _cmbTexturePlatform = null!;
    private ComboBox _cmbTextureFormat = null!;
    private ComboBox _cmbMeshFormat = null!;
    private ComboBox _cmbNanite = null!;
    private TextBox _txtInput = null!;
    private TextBox _txtOutput = null!;
    private TextBox _txtUsmap = null!;
    private TextBox _txtNative = null!;
    private TextBox _txtFileFilter = null!;
    private CheckBox _chkRecursive = null!;
    private CheckBox _chkMaterials = null!;
    private CheckBox _chkMorph = null!;
    private CheckBox _chkAllMips = null!;
    private NumericUpDown _numThreads = null!;
    private NumericUpDown _numSample = null!;
    private DataGridView _dgvKeys = null!;
    private DataGridView _dgvFiles = null!;
    private Button _btnOpen = null!;
    private Button _btnExtract = null!;
    private Button _btnTextures = null!;
    private Button _btnMeshes = null!;
    private Button _btnAnims = null!;
    private Button _btnValidate = null!;
    private Button _btnCancel = null!;
    private Button _btnAddKey = null!;
    private Button _btnRemoveKey = null!;
    private Button _btnFilter = null!;
    private Label _lblFileCount = null!;
    private Label _lblStandardStatus = null!;
    private ProgressBar _progress = null!;

    private Control BuildStandardWorkspace()
    {
        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterDistance = 485,
            FixedPanel = FixedPanel.Panel1,
            BackColor = Color.FromArgb(225, 231, 240),
            IsSplitterFixed = false,
        };

        var left = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(4, 2, 8, 10),
            BackColor = _surface,
        };
        split.Panel1.Controls.Add(left);
        BuildStandardOptions(left);

        var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, BackColor = Color.White, Padding = new Padding(10, 2, 2, 2) };
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 16));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, BackColor = Color.White, Padding = new Padding(0, 0, 0, 2) };
        _btnOpen = PrimaryButton("打开资源库", 132);
        _btnExtract = SecondaryButton("安全解包", 112);
        _btnTextures = SecondaryButton("导出纹理", 112);
        _btnMeshes = SecondaryButton("导出网格", 112);
        _btnAnims = SecondaryButton("导出动画", 112);
        _btnValidate = SecondaryButton("抽样校验", 112);
        _btnCancel = SecondaryButton("取消", 76);
        _btnCancel.Enabled = false;
        toolbar.Controls.Add(_btnOpen);
        toolbar.Controls.Add(_btnExtract);
        toolbar.Controls.Add(_btnTextures);
        toolbar.Controls.Add(_btnMeshes);
        toolbar.Controls.Add(_btnAnims);
        toolbar.Controls.Add(_btnValidate);
        var sampleLabel = new Label { Text = "样本", AutoSize = true, ForeColor = _muted, Margin = new Padding(2, 10, 2, 0) };
        _numSample = new NumericUpDown { Minimum = 1, Maximum = 100000, Value = 100, Width = 72, Margin = new Padding(0, 7, 8, 0) };
        toolbar.Controls.Add(sampleLabel);
        toolbar.Controls.Add(_numSample);
        toolbar.Controls.Add(_btnCancel);

        _lblStandardStatus = new Label { Text = "未打开资源库", AutoSize = true, ForeColor = _muted, Margin = new Padding(0, 0, 0, 4) };
        _progress = new ProgressBar { Dock = DockStyle.Fill, Style = ProgressBarStyle.Continuous, Height = 14, Margin = new Padding(0, 0, 0, 8) };

        var inner = new TabControl { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 9.5f) };
        var filesPage = new TabPage("虚拟文件浏览") { BackColor = Color.White, Padding = new Padding(8) };
        var notesPage = new TabPage("GUI 修复与标准 UE 限制") { BackColor = Color.White, Padding = new Padding(8) };
        filesPage.Controls.Add(BuildFileBrowser());
        var notes = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            BackColor = Color.White,
            ForeColor = _ink,
            Font = new Font("Segoe UI", 10f),
            Text = CompatibilityNotes.StandardWorkspace,
        };
        notesPage.Controls.Add(notes);
        inner.TabPages.Add(filesPage);
        inner.TabPages.Add(notesPage);

        right.Controls.Add(toolbar, 0, 0);
        right.Controls.Add(_lblStandardStatus, 0, 1);
        right.Controls.Add(_progress, 0, 2);
        right.Controls.Add(inner, 0, 3);
        split.Panel2.Controls.Add(right);

        WireStandardEvents();
        _standardSplit = split;
        return split;
    }

    private void BuildStandardOptions(FlowLayoutPanel left)
    {
        // ① Paths
        var paths = Group("① 资源库与输出", 164);
        paths.Controls.Add(FieldLabel("资源目录（pak / utoc+ucas / 松散 uasset）", 16, 24));
        _txtInput = PathTextBox("选择包含 .pak 或 .utoc/.ucas 的目录…");
        PlacePathRow(paths, _txtInput, BrowseButton(() =>
        {
            string? selected = BrowseFolder("选择 Unreal Engine 资源目录", _txtInput.Text);
            if (selected is not null)
            {
                _txtInput.Text = selected;
                if (string.IsNullOrWhiteSpace(_txtOutput.Text)) _txtOutput.Text = selected.TrimEnd('\\', '/') + "_ABToolOut";
            }
        }), 46);
        paths.Controls.Add(FieldLabel("输出目录", 16, 78));
        _txtOutput = PathTextBox("选择或输入导出目录…");
        PlacePathRow(paths, _txtOutput, BrowseButton(() =>
        {
            string? selected = BrowseFolder("选择输出目录", _txtOutput.Text);
            if (selected is not null) _txtOutput.Text = selected;
        }), 100);
        _chkRecursive = new CheckBox { Text = "递归扫描子目录（pak、补丁 _P.pak、~mods、Global 等）", Checked = true, AutoSize = true, Location = new Point(16, 132), ForeColor = _ink };
        paths.Controls.Add(_chkRecursive);
        left.Controls.Add(paths);

        // ② Version / mappings
        var version = Group("② UE Profile 与 .usmap 映射", 142);
        version.Controls.Add(FieldLabel("版本配置（默认标准 UE，不是 ABI）", 16, 24));
        _cmbGame = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(16, 47), Width = 420 };
        _cmbGame.Items.AddRange(StandardUeBackend.GetStandardProfiles());
        if (_cmbGame.Items.Contains("GAME_UE5_4")) _cmbGame.SelectedItem = "GAME_UE5_4";
        else if (_cmbGame.Items.Count > 0) _cmbGame.SelectedIndex = 0;
        version.Controls.Add(_cmbGame);
        version.Controls.Add(FieldLabel("映射文件 .usmap（可选，Shipping 包通常需要）", 16, 80));
        _txtUsmap = PathTextBox("可选：选择匹配的 .usmap");
        PlacePathRow(version, _txtUsmap, BrowseButton(() =>
        {
            using var dialog = new OpenFileDialog { Title = "选择 .usmap 映射", Filter = "Usmap (*.usmap)|*.usmap|所有文件 (*.*)|*.*" };
            if (dialog.ShowDialog(this) == DialogResult.OK) _txtUsmap.Text = dialog.FileName;
        }), 103);
        left.Controls.Add(version);

        // ③ Keys
        var keys = Group("③ AES-256 密钥（可多组，按 Key GUID 提交）", 204);
        _dgvKeys = new DataGridView
        {
            Location = new Point(16, 25),
            Size = new Size(420, 116),
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            RowHeadersVisible = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            BackgroundColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            Font = new Font("Consolas", 9f),
        };
        _dgvKeys.Columns.Add(new DataGridViewTextBoxColumn { Name = "Guid", HeaderText = "Key GUID（可留空 = 全零 GUID）", FillWeight = 44 });
        _dgvKeys.Columns.Add(new DataGridViewTextBoxColumn { Name = "Key", HeaderText = "AES-256 Key（64 hex）", FillWeight = 56 });
        _dgvKeys.Rows.Add("", "");
        keys.Controls.Add(_dgvKeys);
        _btnAddKey = SmallButton("＋ 添加一行", 112);
        _btnAddKey.Location = new Point(16, 150);
        _btnAddKey.Width = 112;
        _btnAddKey.Height = 28;
        _btnRemoveKey = SmallButton("删除选中行", 112);
        _btnRemoveKey.Location = new Point(136, 150);
        _btnRemoveKey.Width = 112;
        _btnRemoveKey.Height = 28;
        var keyHint = new Label
        {
            Text = "AES 只用于 AES-256；标准工作区不会读取 AB_AES/AB_IDX，也不会做 SM4/^=0x93。",
            AutoSize = false,
            ForeColor = _muted,
            Location = new Point(255, 153),
            Size = new Size(188, 42),
            Font = new Font("Segoe UI", 8f),
        };
        keys.Controls.Add(_btnAddKey);
        keys.Controls.Add(_btnRemoveKey);
        keys.Controls.Add(keyHint);
        left.Controls.Add(keys);

        // ④ Export options
        var options = Group("④ 导出选项（标准工作区）", 252);
        options.Controls.Add(FieldLabel("纹理平台", 16, 26));
        _cmbTexturePlatform = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(128, 22), Width = 308 };
        _cmbTexturePlatform.Items.AddRange(Enum.GetNames<ETexturePlatform>());
        _cmbTexturePlatform.SelectedItem = nameof(ETexturePlatform.DesktopMobile);
        options.Controls.Add(_cmbTexturePlatform);
        options.Controls.Add(FieldLabel("纹理格式", 16, 54));
        _cmbTextureFormat = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(128, 50), Width = 308 };
        _cmbTextureFormat.Items.AddRange(Enum.GetNames<ETextureFormat>());
        _cmbTextureFormat.SelectedItem = nameof(ETextureFormat.Png);
        options.Controls.Add(_cmbTextureFormat);
        options.Controls.Add(FieldLabel("网格格式", 16, 82));
        _cmbMeshFormat = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(128, 78), Width = 308 };
        _cmbMeshFormat.Items.AddRange(Enum.GetNames<EMeshFormat>());
        _cmbMeshFormat.SelectedItem = nameof(EMeshFormat.Gltf2);
        options.Controls.Add(_cmbMeshFormat);
        options.Controls.Add(FieldLabel("Nanite 选项", 16, 110));
        _cmbNanite = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(128, 106), Width = 308 };
        _cmbNanite.Items.AddRange(Enum.GetNames<ENaniteMeshFormat>());
        _cmbNanite.SelectedItem = nameof(ENaniteMeshFormat.NoNanite);
        options.Controls.Add(_cmbNanite);
        _chkMaterials = new CheckBox { Text = "导出材质/贴图引用", Checked = true, AutoSize = true, Location = new Point(16, 140), ForeColor = _ink };
        _chkMorph = new CheckBox { Text = "导出 Morph Targets（Morph 默认开启）", Checked = true, AutoSize = true, Location = new Point(16, 168), ForeColor = _ink };
        _chkAllMips = new CheckBox { Text = "导出全部纹理 Mip（体积更大）", AutoSize = true, Location = new Point(16, 196), ForeColor = _ink };
        options.Controls.Add(_chkMaterials);
        options.Controls.Add(_chkMorph);
        options.Controls.Add(_chkAllMips);
        options.Controls.Add(FieldLabel("并行线程", 220, 208));
        _numThreads = new NumericUpDown { Minimum = 1, Maximum = 64, Value = Math.Clamp(Environment.ProcessorCount / 2, 1, 32), Width = 72, Location = new Point(293, 203) };
        options.Controls.Add(_numThreads);
        left.Controls.Add(options);

        // ⑤ Native libs
        var native = Group("⑤ 原生解压库目录", 94);
        _txtNative = PathTextBox("包含 zlib-ng2.dll 与 oodle-data-shared.dll 的目录…");
        _txtNative.Text = AppContext.BaseDirectory;
        PlacePathRow(native, _txtNative, BrowseButton(() =>
        {
            string? selected = BrowseFolder("选择原生解压库目录", _txtNative.Text);
            if (selected is not null) _txtNative.Text = selected;
        }), 28);
        var nativeHint = new Label { Text = "默认使用程序目录；显式按绝对路径初始化，避免 CUE4Parse 联网下载原生库。", AutoSize = true, ForeColor = _muted, Location = new Point(16, 60), Font = new Font("Segoe UI", 8f) };
        native.Controls.Add(nativeHint);
        left.Controls.Add(native);
    }

    private Control BuildFileBrowser()
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = Color.White };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var bar = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4, BackColor = Color.White, Margin = new Padding(0, 0, 0, 6) };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var lbl = new Label { Text = "路径过滤:", AutoSize = true, ForeColor = _muted, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 6, 0) };
        _txtFileFilter = new TextBox { Dock = DockStyle.Fill, PlaceholderText = "例如 /Game/Characters/ 或 .uasset；留空显示全部", Margin = new Padding(0, 2, 6, 2) };
        _btnFilter = SmallButton("筛选", 70);
        _btnFilter.Height = 28;
        _lblFileCount = new Label { Text = "0 个文件", AutoSize = true, ForeColor = _muted, Anchor = AnchorStyles.Right, Margin = new Padding(10, 4, 0, 0) };
        bar.Controls.Add(lbl, 0, 0);
        bar.Controls.Add(_txtFileFilter, 1, 0);
        bar.Controls.Add(_btnFilter, 2, 0);
        bar.Controls.Add(_lblFileCount, 3, 0);

        _dgvFiles = new DataGridView
        {
            Dock = DockStyle.Fill,
            VirtualMode = true,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            BackgroundColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            Font = new Font("Segoe UI", 9.5f),
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
        };
        _dgvFiles.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "虚拟路径", FillWeight = 76 });
        _dgvFiles.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "未压缩大小", FillWeight = 13 });
        _dgvFiles.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "扩展名", FillWeight = 11 });
        _dgvFiles.CellValueNeeded += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= _visibleFiles.Count) return;
            var file = _visibleFiles[e.RowIndex];
            e.Value = e.ColumnIndex switch
            {
                0 => file.Path,
                1 => FormatSize(Math.Max(0, file.Size)),
                2 => string.IsNullOrEmpty(file.Extension) ? "(none)" : file.Extension.ToLowerInvariant(),
                _ => string.Empty,
            };
        };
        layout.Controls.Add(bar, 0, 0);
        layout.Controls.Add(_dgvFiles, 0, 1);
        return layout;
    }

    private void WireStandardEvents()
    {
        _btnOpen.Click += async (_, _) => await OpenArchiveAsync();
        _btnExtract.Click += async (_, _) => await RunStandardAsync("安全解包", (s, l, c) => _backend.ExtractRaw(s, l, c));
        _btnTextures.Click += async (_, _) => await RunStandardAsync("导出纹理", (s, l, c) => _backend.ExportTextures(s, l, c));
        _btnMeshes.Click += async (_, _) => await RunStandardAsync("导出网格", (s, l, c) => _backend.ExportMeshes(s, l, c));
        _btnAnims.Click += async (_, _) => await RunStandardAsync("导出动画", (s, l, c) => _backend.ExportAnimations(s, l, c));
        _btnValidate.Click += async (_, _) => await RunStandardAsync("抽样校验", (s, l, c) => _backend.ValidateSample(s, (int)_numSample.Value, l, c), requireOutput: false);
        _btnCancel.Click += (_, _) =>
        {
            if (_cts is not null)
            {
                Log("[!] 用户请求取消当前操作…");
                _cts.Cancel();
            }
        };
        _btnAddKey.Click += (_, _) => _dgvKeys.Rows.Add("", "");
        _btnRemoveKey.Click += (_, _) =>
        {
            if (_dgvKeys.SelectedRows.Count > 0) _dgvKeys.Rows.RemoveAt(_dgvKeys.SelectedRows[0].Index);
            if (_dgvKeys.Rows.Count == 0) _dgvKeys.Rows.Add("", "");
        };
        _btnFilter.Click += (_, _) => RefreshFileGrid();
        _txtFileFilter.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                RefreshFileGrid();
            }
        };
        _cmbMeshFormat.SelectedIndexChanged += (_, _) =>
        {
            // ActorX is kept available for legacy animation exports; default standard mesh uses glTF2/UEFormat.
        };
    }

    private string? BrowseFolder(string title, string? initial)
    {
        using var dialog = new FolderBrowserDialog { Description = title, ShowNewFolderButton = true };
        if (!string.IsNullOrWhiteSpace(initial) && Directory.Exists(initial)) dialog.SelectedPath = initial;
        return dialog.ShowDialog(this) == DialogResult.OK ? dialog.SelectedPath : null;
    }

    private StandardUeSettings CollectSettings(bool requireOutput)
    {
        string input = _txtInput.Text.Trim().Trim('"');
        string output = _txtOutput.Text.Trim().Trim('"');
        if (input.Length == 0) throw new ArgumentException("请选择资源目录。");
        if (!Directory.Exists(input)) throw new DirectoryNotFoundException("资源目录不存在: " + input);
        if (requireOutput && output.Length == 0) throw new ArgumentException("请选择输出目录。");
        if (output.Length > 0)
        {
            try { output = Path.GetFullPath(output); }
            catch (Exception ex) { throw new ArgumentException("输出目录无效: " + ex.Message); }
        }

        var settings = new StandardUeSettings
        {
            InputDirectory = Path.GetFullPath(input),
            OutputDirectory = output,
            GameProfile = Convert.ToString(_cmbGame.SelectedItem) ?? "GAME_UE5_4",
            Recursive = _chkRecursive.Checked,
            UsmapPath = string.IsNullOrWhiteSpace(_txtUsmap.Text) ? null : _txtUsmap.Text.Trim().Trim('"'),
            NativeDirectory = _txtNative.Text.Trim().Trim('"'),
            TexturePlatform = (ETexturePlatform)Enum.Parse(typeof(ETexturePlatform), Convert.ToString(_cmbTexturePlatform.SelectedItem) ?? "DesktopMobile"),
            TextureFormat = (ETextureFormat)Enum.Parse(typeof(ETextureFormat), Convert.ToString(_cmbTextureFormat.SelectedItem) ?? "Png"),
            MeshFormat = (EMeshFormat)Enum.Parse(typeof(EMeshFormat), Convert.ToString(_cmbMeshFormat.SelectedItem) ?? "Gltf2"),
            NaniteFormat = (ENaniteMeshFormat)Enum.Parse(typeof(ENaniteMeshFormat), Convert.ToString(_cmbNanite.SelectedItem) ?? "NoNanite"),
            ExportMaterials = _chkMaterials.Checked,
            ExportMorphTargets = _chkMorph.Checked,
            ExportAllTextureMips = _chkAllMips.Checked,
            Threads = (int)_numThreads.Value,
            Keys = new List<AesKeyRow>(),
        };
        foreach (DataGridViewRow row in _dgvKeys.Rows)
        {
            if (row.IsNewRow) continue;
            string guid = Convert.ToString(row.Cells[0].Value)?.Trim() ?? string.Empty;
            string key = Convert.ToString(row.Cells[1].Value)?.Trim() ?? string.Empty;
            settings.Keys.Add(new AesKeyRow { GuidText = guid, KeyHex = key });
        }
        return settings;
    }

    private async Task OpenArchiveAsync()
    {
        if (_busy || _legacyBusy) return;
        StandardUeSettings settings;
        try { settings = CollectSettings(requireOutput: false); }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "参数不正确", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        CancellationToken token = _cts.Token;
        SetBusy(true, "正在扫描并挂载资源库…");
        try
        {
            await Task.Run(() => _backend.Open(settings, Log, token), token);
            RefreshFileGrid();
            Log("[*] 资源库打开成功：可在“虚拟文件浏览”中筛选，或直接执行安全解包/导出。");
            _lblStandardStatus.Text = "资源库已挂载：" + settings.InputDirectory;
        }
        catch (OperationCanceledException) { Log("[!] 打开操作已取消。"); }
        catch (Exception ex)
        {
            Log("[!] 打开失败: " + ex.GetType().Name + ": " + ex.Message);
            MessageBox.Show(this, ex.Message, "打开资源库失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { SetBusy(false, "就绪"); }
    }

    private async Task RunStandardAsync(string title, Action<StandardUeSettings, Action<string>, CancellationToken> operation, bool requireOutput = true)
    {
        if (_busy || _legacyBusy) return;
        if (!_backend.IsOpen)
        {
            MessageBox.Show(this, "请先点击“打开资源库”。", "尚未挂载", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        StandardUeSettings settings;
        try { settings = CollectSettings(requireOutput); }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "参数不正确", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        CancellationToken token = _cts.Token;
        SetBusy(true, title + " 运行中…");
        try
        {
            await Task.Run(() => operation(settings, Log, token), token);
            Log("[*] " + title + " 完成。");
        }
        catch (OperationCanceledException) { Log("[!] " + title + " 已取消（已写出的文件保留）。"); }
        catch (Exception ex)
        {
            Log("[!] " + title + " 失败: " + ex.GetType().Name + ": " + ex.Message);
            MessageBox.Show(this, ex.Message, title + "失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { SetBusy(false, "就绪"); }
    }

    private void RefreshFileGrid()
    {
        if (!_backend.IsOpen) return;
        try
        {
            _visibleFiles = _backend.GetFiles(_txtFileFilter.Text);
            _dgvFiles.RowCount = _visibleFiles.Count;
            _dgvFiles.Invalidate();
            _lblFileCount.Text = _visibleFiles.Count.ToString("N0") + " 个文件";
        }
        catch (Exception ex)
        {
            Log("[!] 读取文件列表失败: " + ex.Message);
        }
    }

    private void SetBusy(bool busy, string status)
    {
        _busy = busy;
        _progress.Style = busy ? ProgressBarStyle.Marquee : ProgressBarStyle.Continuous;
        _progress.MarqueeAnimationSpeed = busy ? 25 : 0;
        _btnOpen.Enabled = !busy && !_legacyBusy;
        _btnExtract.Enabled = !busy && !_legacyBusy;
        _btnTextures.Enabled = !busy && !_legacyBusy;
        _btnMeshes.Enabled = !busy && !_legacyBusy;
        _btnAnims.Enabled = !busy && !_legacyBusy;
        _btnValidate.Enabled = !busy && !_legacyBusy;
        _btnCancel.Enabled = busy;
        if (_btnRunLegacy is not null) _btnRunLegacy.Enabled = !busy && !_legacyBusy;
        _lblStandardStatus.Text = status;
        SetStatus(status);
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return bytes + " B";
        double kb = bytes / 1024.0;
        if (kb < 1024) return kb.ToString("F1") + " KB";
        double mb = kb / 1024.0;
        if (mb < 1024) return mb.ToString("F1") + " MB";
        return (mb / 1024.0).ToString("F2") + " GB";
    }
}
