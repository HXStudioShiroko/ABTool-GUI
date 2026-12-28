# ABTool Studio 2.0（GUI）

ABTool Studio 是一个 Windows 桌面图形程序（WinForms / .NET 10），不再使用终端提示符或命令行交互。
它把两类用途分开：

1. **标准 UE / 通用资源**：独立的新后端，直接调用 CUE4Parse，不执行原 `ABTool\Program.cs` 中的 ABI/ABM 硬编码分支。
2. **ABI / ABM 原始引擎（兼容）**：只把原 `Program.cs` 的 20 个旧模式包装为图形参数面板并重定向输出，算法未改动，适合原 ABI 现场。

> 默认打开的是“标准 UE / 通用资源”页，不再默认按 ABI 解析。

## 启动与界面

双击 `dist\ABToolGUI.exe`，或安装后双击开始菜单/桌面 `ABTool Studio`。

- 顶部为程序标题与版本。
- 左侧从上到下是资源库/输出目录、UE Profile/usmap、多组 AES 密钥、纹理/网格导出选项、原生解压库目录。
- 右侧是操作按钮、状态/进度条，以及“虚拟文件浏览”和“GUI 修复与标准 UE 限制”两个结果页。
- 底部是实时日志，可清空或另存为文本。
- 所有耗时操作在后台任务中运行；打开资源库后可取消后续导出（已写入的文件保留）。

## 标准 UE 工作区怎么用

1. 选择“资源目录”（包含 `.pak` 或 `.utoc/.ucas` 的目录，也支持松散 uasset 的目录）。
2. 选择输出目录。勾选“递归扫描子目录”（默认开启，能扫描分块/补丁/模组子目录）。
3. 选择 UE Profile（`GAME_UE4_x` / `GAME_UE5_x`）。默认示例是 `GAME_UE5_4`，请按实际工程版本改选。
4. 若为 Shipping/stripped 包，选择匹配的 `.usmap` 映射；否则界面会提示属性可能不完整。
5. 如需 AES-256：在“密钥表”中为每条密钥填写 64 位十六进制 Key，并填写对应的 Key GUID（留空表示全零 GUID）。可添加任意多行，按 GUID 分别提交。
   - 标准工作区**不读取** `AB_AES`、`AB_IDX`、`AB_GAME` 环境变量；
   - **不会**把 AES Key 当作 SM4 Key；**不会**启用 `^= 0x93` 或 ABI SM4 索引解密；
   - **不会**把 `.ini/.lua` 送进 `ABIDecryption.AbiDecryptIni/Lua`。
6. 原生解压库目录默认为程序所在目录，必须包含 `zlib-ng2.dll` 与 `oodle-data-shared.dll`；界面会显式用绝对路径预加载它们，不依赖当前工作目录，也不会在缺少时自动联网下载。
7. 点击“打开资源库”。成功后可以：

### 功能按钮

| 按钮 | 行为 |
|---|---|
| 打开资源库 | 递归/顶层按设置扫描；支持目录中的 `.pak` 和 CUE4Parse DefaultFileProvider 可识别的 `.utoc`（IoStore）。报告挂载的 VFS、文件数与类型统计。 |
| 安全解包 | 解 `uasset/umap/upk` 主包并保存其他资源/payload；不再调用 ABI 去壳。保持相对目录，写 `_manifest.tsv`。 |
| 导出纹理 | 扫描包的实际 `UTexture` 导出对象（不再仅凭 `T_`/`Texture` 名称）；平台、格式、全部 Mip 可选；SHA1 去重后输出到 `<输出>\textures`。 |
| 导出网格 | 扫描实际 `UStaticMesh`/`USkinnedAsset` 导出；格式、Nanite、材质、Morph Targets、平台可配置；输出到 `<输出>\meshes`。**Morph Targets 默认开启**。 |
| 导出动画 | 实际 `UAnimationAsset` → ActorX，输出到 `<输出>\anims`；只覆盖 CUE4Parse 能导出的单段资产。 |
| 抽样校验 | 抽样加载主包；`ExportMapLength==0` 记为 `emptyValid` 而非失败，并区分 populated/cannotDeserialize/failed。 |
| 取消 | 取消标准页后台导出；已写出的文件保留。原 ABI 旧引擎不支持安全取消。 |

“虚拟文件浏览”页支持按路径子串过滤，显示虚拟路径、未压缩大小、扩展名；点击“筛选”或按回车即可刷新。

## 针对你列出的 Program.cs 问题的处理

### 标准 UE 页已处理

- **版本默认 ABI** → 独立后端，默认标准 UE Profile，由界面明确选择，不受 `AB_GAME` 影响。
- **pakinfo 硬编码 ABI / pak-only** → 标准页“打开资源库”使用统一 Provider；仓库源码显示它同时注册 `.pak` 与 `.utoc`，并报告检测到的 IoStore VFS。旧的 `pakinfo` 模式只在 ABI 兼容页保留。
- **AB_AES 双语义** → 标准页不接受环境变量，只用图形表格的 AES-256 Key+GUID；SM4 只存在于未改动的旧引擎页。
- **只提交零 GUID** → 密钥表支持多组 Key GUID，分别 `SubmitKey`。
- **TryDeAbi 破坏标准 ini/lua** → 标准安全解包没有调用 ABI 解密；明文原样保存。
- **没有 usmap** → 映射输入框 + `FileUsmapTypeMappingsProvider`，在挂载前设置；未选时明确提示。
- **TopDirectoryOnly** → 默认递归；可手动取消勾选。
- **Oodle/Zlib 路径与自动下载** → 随发布目录提供并显式绝对路径预加载；缺失则报错，不联网。
- **IoStore 诊断** → 统一 Provider 可注册 UTOC；日志列出 VFS 并在类型名含 IoStore 时提示；底层支持仍取决于当前 CUE4Parse 分支。
- **贴图/网格选项写死** → 纹理平台、纹理格式(PNG/JPEG/TGA/WebP)、全部 Mip、网格格式(Gltf2/UEFormat/USD/ActorX/Alembic)、Nanite 模式、材质、Morph Targets 在 UI 中可配置。Morph 默认开启。
- **名称白名单漏纹理** → 标准纹理导出按实际 `UTexture` 类型，不靠命名。
- **整包读入 ASCII 搜索** → 标准网格/动画按 Export 实际类型筛选，不读整包做字符串扫描。
- **verify 误判空包** → `emptyValid` 单列，同时区分 `cannotDeserialize`。
- **重叠/补丁 pak 的同名版本** → `FileProviderDictionary.Values` 会枚举所有版本；标准页按虚拟路径去重并取索引器解析出的最高优先级版本，浏览/解包/导出不会重复处理同名旧版本。
- **路径穿越/并发覆盖/磁盘写满** → 虚拟路径折叠 `../`、清理非法字符和保留设备名，`GetFullPath` 后校验输出根前缀；锁串行写，重名跳过；每次写前检查可用空间并保留 256 MB；错误写日志不静默吞。
- **ABI 现场默认路径** → 标准页输入/输出默认空白，必须显式选择。只有原 ABI 参数面板的提示中说明旧默认值。

### 未在标准新后端实现 / 仍需注意

- 标准页没有重写地图/场景/地形导出：World Composition、StreamingLevel 偏移、Actor/组件父链、World Partition External Actors、SplineMesh/LevelInstance/PCG、材质/坐标约定等仍是未解决领域；**不要用 ABI 页的 map 模式处理标准大世界**，它会继续产生原来那些错位。GUI 的“修复与限制”页也明确写出。
- `Xf`/`ComposeMatrix` 的行列与缩放问题原样保留在旧引擎，标准页没有复用这些函数，也没有假称修复。
- 动画仅 ActorX 单段数据，不涵盖 AnimBlueprint/状态机/ControlRig/BlendSpace/AimOffset/PoseAsset 等。
- 暂无音频解码、本地化 locres、DataTable→CSV/JSON 转换；raw 解包仍是 cooked 字节。
- 该工程引用的 CUE4Parse 仍是带 ABI 魔改的分支；新后端避开 ABI 类型，但标准 UE 新版本修复仍取决于上游/分支。要彻底脱钩，应把 `StandardUeBackend.cs` 迁到标准上游 CUE4Parse。
- 没有真实标准 UE 测试包可用于端到端资产正确性验收；自动化已验证的是 GUI 构造、配置/挂载空资源库、多密钥提交、路径安全规则、空档案导出不崩溃。实际游戏资产需你选对版本/usmap/密钥后验证。
- 未对未签名 exe 做代码签名，SmartScreen 仍可能对“未知发布者”提示；安装包内为框架依赖轻量 WinForms（使用本机 .NET 10 Windows Desktop Runtime）。

## ABI / ABM 原始引擎（兼容）页

这是原 `ABTool\Program.cs` 的 GUI 外壳：选择原 20 个模式之一，动态显示对应位置参数（args[1]...），点按钮执行，Console 输出转到 GUI 日志。
它通过源码链接直接编译原 `Program.cs` 并调用 `ABTool.Program.Main(args)`；原文件未修改，原 ABI 行为（包括其缺陷）完全保留。
只应在明确处理 ABI/ABM 且了解其限制时使用。标准 UE 请留在第一页。

## 安装包与便携运行

- `dist\ABTool-Studio-Setup-2.0.0.msi`：WiX v3.14 制作的 x64 安装程序，安装到 `C:\Program Files\ABTool Studio`，创建桌面/开始菜单 `ABTool Studio` 快捷方式，可从“应用和功能”卸载。
- `dist` 是轻量的**框架依赖**发布：需要本机 .NET 10 Windows Desktop Runtime（本机已安装）。直接把整个 `dist` 目录拷走运行，不能只拷 `ABToolGUI.exe`。
- MSI 由 `heat` 自动收集 publish 全部 DLL/原生库/README；卸载由 MSI 管理。
- 重新构建：在 `ABToolGUI` 目录运行

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build-installer.ps1
```

输出到 `artifacts\publish` 中间目录，最终文件复制到 `dist`，并生成 `dist\SHA256SUMS.txt`。

## 源码编码

本工程新增的 `.cs` 源码与 README 使用 **GB18030（代码页 54936）** 保存；`ABToolGUI.csproj` 含 `<CodePage>54936</CodePage>`。
链接的原 `ABTool\Program.cs` 是纯 ASCII，兼容该编译选项；原工程未修改。WinForms 界面使用的运行时字符串会按 Unicode 正常显示中文。

## 工程结构

```text
ABToolGUI\
  ABToolGUI.csproj                   net10.0-windows WinForms；引用 CUE4Parse；链接原 ABTool Program.cs
  Program.cs                        Gui 入口（STA、PerMonitorV2 DPI）
  MainForm.cs                       窗体、日志、主题与公共布局
  MainForm.Standard.cs              标准 UE GUI：配置面板、按钮、虚拟文件浏览
  MainForm.Legacy.cs                ABI 原始引擎参数面板 + Console 输出重定向
  StandardUeBackend.cs              标准后端：挂载/解包/纹理/网格/动画/校验
  StandardUeModels.cs               标准后端选项
  CompatibilityNotes.cs             界面中的修复/限制说明
  README.md                         GB18030 说明
  installer\ABToolStudio.Installer.wxs
  build-installer.ps1
  dist\                             ABToolGUI.exe + 依赖 + MSI + SHA256SUMS.txt
```

---

## GitHub 源码仓库 / 从源码构建

本仓库是独立可构建的 ABTool GUI 源码仓库。

- 项目目录：`ABToolGUI/`；
- `ABTool/`：原 ABTool 引擎 `Program.cs` 与离线解压所需原生库；
- `CUE4Parse/`：构建所需的本地修改版依赖（仅保留构建必需目录）；
- `patches/CUE4Parse-local-changes.patch`：相对上游基线 `9537d2c` 的本地改动；
- 详细用法见下方项目 README，第三方组件说明见 `THIRD-PARTY-NOTICES.md`。

要求 Windows、.NET 10 SDK。安装包还需要 WiX Toolset v3.14。

``powershell
dotnet build .\ABToolGUI\ABToolGUI.csproj -c Release
powershell -NoProfile -ExecutionPolicy Bypass -File .\ABToolGUI\build-installer.ps1
`` 

构建产物 `bin/`、`obj/`、`artifacts/`、`dist/` 不提交到 Git；安装包在本仓库 Releases 提供。GitHub 源码副本中的 C# 与 README 为 UTF-8（本地 GB18030 原件保持不动）。
