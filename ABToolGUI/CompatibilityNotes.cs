#nullable enable

namespace ABToolGui;

internal static class CompatibilityNotes
{
    public const string StandardWorkspace =
        "ABTool Studio 2.0 —— 标准 UE 工作区修复了什么\r\n" +
        "============================================================\r\n\r\n" +
        "【标准工作区采用独立的新后端，不调用原 Program.cs 的 ABI 分支】\r\n" +
        "1. 版本：默认标准 UE Profile（可选 GAME_UE4_x / GAME_UE5_x，示例默认 GAME_UE5_4，请按实际工程选择）；不会因为没设环境变量就按 ABI 解析。\r\n" +
        "2. 加密：AES-256 密钥由表格录入，可按任意 Key GUID 提交多组。标准工作区不读取 AB_AES/AB_IDX，不把 AES key 传给 SM4，不做 ^=0x93 索引解密。\r\n" +
        "3. 明文：标准解包不调用 TryDeAbi，.ini/.lua 不会被送进 ABI 解密器。\r\n" +
        "4. 映射：可选择 .usmap；挂载前设置 FileUsmapTypeMappingsProvider。未指定时会提示属性可能不完整。\r\n" +
        "5. 扫描：勾选“递归扫描子目录”（默认开启）→ SearchOption.AllDirectories；可挂载子目录分块/补丁/模组中的 pak。\r\n" +
        "6. 容器：使用 CUE4Parse 的 DefaultFileProvider，仓库源码显示其注册 .pak 与 .utoc 均走统一 VFS；界面会报告检测到的 IoStore 名称。\r\n" +
        "   注意：CUE4Parse 分支对特定新版 IoStore 的格式支持仍取决于该分支自身。\r\n" +
        "7. 原生库：启动标准资源库前显式按“原生解压库目录”的绝对路径初始化 zlib-ng2.dll 与 oodle-data-shared.dll，不依赖当前工作目录或自动联网下载。\r\n" +
        "8. 纹理：遍历包中实际的 UTexture 导出对象（不靠 T_ / Textures 名称白名单）；纹理平台、输出格式(PNG/JPEG/TGA/WebP)、是否导出全部 Mip 均可配置。\r\n" +
        "   该 CUE4Parse 分支的 ETexturePlatform 只有 DesktopMobile/XboxAndPlaystation4/NintendoSwitch/Playstation5，未提供独立的 Desktop/Android/iOS三选。\r\n" +
        "9. 网格：按实际 Export 类型筛选 UStaticMesh / USkinnedAsset，不再整包读入做 ASCII 标记搜索；Morph Targets 默认开启并可关；材质、平台、纹理格式、\r\n" +
        "   网格格式(Gltf2/UEFormat/USD/ActorX/Alembic)及 Nanite 模式(NoNanite/NaniteOnly/NaniteFirst/NaniteLast)可配置。\r\n" +
        "10. 输出安全：虚拟路径先折叠 .. 并清理每段非法字符；最终用 Path.GetFullPath + 输出根目录前缀校验。\r\n" +
        "   写入由锁串行化，避免多线程同名覆盖；写入前检查磁盘可用空间并保留 256MB 余量；记录每类失败原因到日志，不再静默吞掉。\r\n" +
        "11. 抽样校验：ExportMapLength==0 单独记为 emptyValid，不误判失败；同时记录 loaded/cannotDeserialize/failed 并提示是否加载 usmap。\r\n" +
        "12. 默认值：标准工作区默认资源/输出目录为空，不内置 E:\\AB\\ABDump 或 ABI 地图名；你必须显式选择路径。\r\n\r\n" +
        "【仍需明确的限制，未虚假修复】\r\n" +
        "A. 标准工作区当前提供：虚拟文件浏览、安全原始解包、纹理、网格（静态/骨骼/骨骼+静态）、动画、抽样校验。\r\n" +
        "   没有把原 map/mapall/exportlib/landgrid 的矩阵与地形算法盲搬过来；它们原样仅在“ABI/ABM原始引擎”页可用（只适合 ABI 现场）。\r\n" +
        "   因此 World Composition、StreamingLevel 偏移、Actor/组件父链、World Partition External Actors、SplineMesh/LevelInstance/PCG 等还尚未在新后端实现。\r\n" +
        "   原 map 路径的 Xf 矩阵顺序、非均匀缩放约定、单位/Z-up 与 GLB 对齐问题不在 GUI 中假装修复；做标准大世界必须先修这些底层算法。\r\n" +
        "B. 动画导出仍用 CUE4Parse 的 UAnimationAsset→ActorX 单段格式；Additive/PoseAsset/BlendSpace/AimOffset/ControlRig/AnimBlueprint/状态机等没有专门转换。\r\n" +
        "C. 暂无专门的音频 WAV/OGG、DataTable→CSV/JSON、.locres/.locmeta 本地化转换；raw extract 仍是 cooked 字节（.uasset/.uexp/.ubulk 等）。\r\n" +
        "D. 纹理支持取决于 CUE4Parse 的 UTexture 解码器；Texture2DArray/Cube/Volume/虚拟纹理等特殊类型的导出效果需用实际资产验证，不保证全部可用。\r\n" +
        "E. 这是 CUE4Parse 的 ABI 分支，其中标准 UE 新版本/私有加密修复可能滞后；若标准分支有更新 API，应将 StandardUeBackend 迁移到上游分支再编译。\r\n" +
        "F. 未实现自动猜 UE 版本或自动从包中恢复所有密钥；请使用与实际工程匹配的 Profile、usmap 与密钥表。\r\n\r\n" +
        "【ABI/ABM 页面】\r\n" +
        "“ABI / ABM 原始引擎（兼容）”页只是原 ABTool\\Program.cs 的 GUI 参数面板 + 输出重定向；模式和计算逻辑未改动。\r\n" +
        "它仍保留原 ABI 硬编码、单密钥语义、矩阵/地形 hack；不要用它处理标准 UE，除非你清楚每个模式在做什么。";
}
