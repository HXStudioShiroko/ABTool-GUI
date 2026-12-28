#nullable enable

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using CUE4Parse.Compression;
using CUE4Parse.Encryption.Aes;
using CUE4Parse.FileProvider;
using CUE4Parse.FileProvider.Objects;
using CUE4Parse.MappingsProvider.Usmap;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Animation;
using CUE4Parse.UE4.Assets.Exports.Engine;
using CUE4Parse.UE4.Assets.Exports.StaticMesh;
using CUE4Parse.UE4.Assets.Exports.Texture;
using CUE4Parse.UE4.Objects.Core.Misc;
using CUE4Parse.UE4.Versions;
using CUE4Parse.UE4.VirtualFileSystem;
using CUE4Parse_Conversion;
using CUE4Parse_Conversion.Options;
using CUE4Parse_Conversion.Textures;

namespace ABToolGui;

/// <summary>
/// Standard Unreal Engine workspace backend. This deliberately does not call any code from
/// the ABI/ABM-specific legacy Program.cs and does not read ABI_* environment variables.
/// </summary>
internal sealed class StandardUeBackend : IDisposable
{
    private DefaultFileProvider? _provider;
    private readonly object _writeLock = new();
    private readonly HashSet<string> _writtenFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _manifest = new(StringComparer.Ordinal);
    private long _writtenBytes;
    private long _writtenCount;
    private long _skippedCount;

    public bool IsOpen => _provider is not null;

    public static string[] GetStandardProfiles()
    {
        return Enum.GetNames<EGame>()
            .Where(n => System.Text.RegularExpressions.Regex.IsMatch(n, @"^GAME_UE[345]_\d+$"))
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public void Open(StandardUeSettings settings, Action<string> log, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(settings.InputDirectory) || !Directory.Exists(settings.InputDirectory))
        {
            throw new DirectoryNotFoundException("资源目录不存在: " + settings.InputDirectory);
        }
        if (!Enum.TryParse<EGame>(settings.GameProfile, true, out EGame game))
        {
            throw new ArgumentException("无效的 UE 版本配置: " + settings.GameProfile);
        }
        if (!Enum.IsDefined(typeof(ETexturePlatform), settings.TexturePlatform))
        {
            throw new ArgumentException("无效的纹理平台: " + settings.TexturePlatform);
        }

        InitializeNativeLibraries(settings, log);

        var parseErrors = new List<string>();
        var keys = new List<KeyValuePair<FGuid, FAesKey>>();
        int rowNumber = 0;
        foreach (AesKeyRow row in settings.Keys)
        {
            rowNumber++;
            if (string.IsNullOrWhiteSpace(row.KeyHex))
            {
                continue;
            }
            try
            {
                string guidText = (row.GuidText ?? string.Empty).Trim();
                FGuid guid = new();
                if (guidText.Length > 0)
                {
                    if (!Guid.TryParse(guidText, out Guid parsed))
                    {
                        throw new FormatException("GUID 格式错误");
                    }
                    guid = parsed;
                }
                var key = new FAesKey(row.KeyHex.Trim());
                keys.Add(new KeyValuePair<FGuid, FAesKey>(guid, key));
            }
            catch (Exception ex)
            {
                parseErrors.Add("密钥表第 " + rowNumber + " 行无效: " + ex.Message);
            }
        }
        if (parseErrors.Count > 0)
        {
            throw new ArgumentException(string.Join(Environment.NewLine, parseErrors));
        }

        string? mappingPath = string.IsNullOrWhiteSpace(settings.UsmapPath) ? null : Path.GetFullPath(settings.UsmapPath);
        if (mappingPath is not null && !File.Exists(mappingPath))
        {
            throw new FileNotFoundException("找不到 .usmap 映射文件", mappingPath);
        }

        var search = settings.Recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        var provider = new DefaultFileProvider(settings.InputDirectory, search, new VersionContainer(game, settings.TexturePlatform), StringComparer.OrdinalIgnoreCase);
        try
        {
            if (mappingPath is not null)
            {
                log("[*] 加载 .usmap 映射: " + mappingPath);
                provider.MappingsContainer = new FileUsmapTypeMappingsProvider(mappingPath, StringComparer.OrdinalIgnoreCase);
            }
            else
            {
                log("[提示] 未指定 .usmap。Standard Shipping 包若属性为空/解析异常，请提供匹配的 usmap。");
            }

            log("[*] 扫描目录: " + settings.InputDirectory + " | " + (settings.Recursive ? "递归子目录" : "仅顶层") + " | Profile=" + game);
            provider.Initialize();
            ct.ThrowIfCancellationRequested();

            foreach (var pair in keys)
            {
                provider.SubmitKey(pair.Key, pair.Value);
            }
            if (keys.Count > 0)
            {
                log("[*] 已提交 " + keys.Count + " 组 AES 密钥（按 GUID 匹配，不再把密钥当 SM4 使用）。");
            }

            int mounted = provider.Mount();
            log("[*] 挂载完成: paks/containers=" + mounted + " | VFS=" + provider.MountedVfs.Count + " | effectiveFiles=" + GetEffectiveFiles(provider).Length + " (版本条目=" + provider.Files.Count + ")");
            foreach (IAesVfsReader vfs in provider.MountedVfs)
            {
                string encrypted = vfs.IsEncrypted ? " | encryptedFiles=" + vfs.EncryptedFileCount : string.Empty;
                log("    " + vfs.Name + " | " + vfs.Game + " | files=" + vfs.FileCount + encrypted);
            }
            if (provider.MountedVfs.Any(v => v.GetType().Name.Contains("IoStore", StringComparison.OrdinalIgnoreCase)))
            {
                log("[*] 检测到 IoStore (.utoc/.ucas) 容器；不是 pak-only 解析路径。");
            }

            _provider?.Dispose();
            _provider = provider;
            WriteSummary(provider, log);
        }
        catch
        {
            provider.Dispose();
            throw;
        }
    }

    private static void InitializeNativeLibraries(StandardUeSettings settings, Action<string> log)
    {
        string directory = string.IsNullOrWhiteSpace(settings.NativeDirectory) ? AppContext.BaseDirectory : settings.NativeDirectory!;
        string zlib = Path.Combine(directory, "zlib-ng2.dll");
        string oodle = Path.Combine(directory, "oodle-data-shared.dll");
        if (!File.Exists(zlib) || !File.Exists(oodle))
        {
            throw new FileNotFoundException("原生解压库不完整。需要同目录/指定目录中的 zlib-ng2.dll 与 oodle-data-shared.dll。目录: " + directory);
        }

        log("[*] 初始化原生解压库: " + directory);
        try
        {
            ZlibHelper.Initialize(zlib);
            OodleHelper.Initialize(oodle);
            log("    原生解压库就绪（zlib-ng2.dll / oodle-data-shared.dll）。");
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("原生解压库初始化失败: " + ex.Message, ex);
        }
    }

    private static void WriteSummary(DefaultFileProvider provider, Action<string> log)
    {
        GameFile[] all = GetEffectiveFiles(provider);
        int packages = 0, payloads = 0, other = 0;
        long total = 0;
        var extensions = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (GameFile file in all)
        {
            total += Math.Max(0, file.Size);
            if (file.IsUePackage) packages++;
            else if (file.IsUePackagePayload) payloads++;
            else other++;
            string ext = string.IsNullOrEmpty(file.Extension) ? "(none)" : file.Extension.ToLowerInvariant();
            extensions.TryGetValue(ext, out int count);
            extensions[ext] = count + 1;
        }
        log("[*] 资产统计: package=" + packages + " payload=" + payloads + " other=" + other + " totalSize=" + (total / 1048576.0).ToString("F1") + " MB");
        log("    扩展名 Top10: " + string.Join(", ", extensions.OrderByDescending(kv => kv.Value).Take(10).Select(kv => kv.Key + "=" + kv.Value)));
    }

    public IReadOnlyList<GameFile> GetFiles(string? filter)
    {
        DefaultFileProvider provider = RequireProvider();
        IEnumerable<GameFile> query = GetEffectiveFiles(provider);
        if (!string.IsNullOrWhiteSpace(filter))
        {
            string f = filter.Trim();
            query = query.Where(file => file.Path.Contains(f, StringComparison.OrdinalIgnoreCase));
        }
        return query.OrderBy(file => file.Path, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private DefaultFileProvider RequireProvider()
    {
        return _provider ?? throw new InvalidOperationException("请先在“标准 UE”页点击“打开资源库”。");
    }

    /// <summary>
    /// provider.Files enumerates every mounted version. The GUI should show each virtual
    /// path once, using the highest-priority version (the same one the indexer resolves).
    /// </summary>
    private static GameFile[] GetEffectiveFiles(DefaultFileProvider provider)
    {
        var seen = new HashSet<string>(provider.PathComparer);
        var files = new List<GameFile>();
        foreach (string key in provider.Files.Keys)
        {
            if (!seen.Add(key)) continue;
            if (provider.Files.TryGetValue(key, out GameFile? effective) && effective is not null && !effective.IsHidden)
            {
                files.Add(effective);
            }
        }
        return files.ToArray();
    }

    public void ExtractRaw(StandardUeSettings settings, Action<string> log, CancellationToken ct)
    {
        DefaultFileProvider provider = RequireProvider();
        string outDir = PrepareOutputRoot(settings.OutputDirectory);
        ResetWriteState();
        if (!Directory.Exists(outDir))
        {
            Directory.CreateDirectory(outDir);
        }

        var all = GetEffectiveFiles(provider);
        var primary = all.Where(f => f.IsUePackage).ToArray();
        var other = all.Where(f => !f.IsUePackage && !f.IsUePackagePayload).ToArray();
        var payload = all.Where(f => f.IsUePackagePayload).ToArray();
        long estimated = all.Sum(f => Math.Max(0, f.Size));
        long available = GetAvailableBytes(outDir);
        log("[*] 标准安全解包: packages=" + primary.Length + " other=" + other.Length + " payload=" + payload.Length + " | 预估=" + (estimated / 1048576.0).ToString("F1") + " MB | 目标盘可用=" + (available / 1048576.0).ToString("F1") + " MB");
        if (available > 0 && estimated > available - 268435456L)
        {
            log("[!] 预估写入量接近或超过可用空间；将在每次写入前继续检查，空间不足会中止对应文件。");
        }

        var errors = new ConcurrentQueue<string>();
        var po = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(settings.Threads, 1, 64), CancellationToken = ct };
        long done = 0;
        long total = all.Length;
        var progressLock = new object();
        DateTime lastLog = DateTime.MinValue;

        void Progress()
        {
            long n = Interlocked.Increment(ref done);
            lock (progressLock)
            {
                if ((DateTime.UtcNow - lastLog).TotalSeconds >= 1.0 || n == total)
                {
                    lastLog = DateTime.UtcNow;
                    log("    解包进度 " + n + "/" + total + " | written=" + Interlocked.Read(ref _writtenCount) + " skipped=" + Interlocked.Read(ref _skippedCount) + " errors=" + errors.Count + " bytes=" + (Interlocked.Read(ref _writtenBytes) / 1048576.0).ToString("F1") + " MB");
                }
            }
        }

        Parallel.ForEach(primary, po, file =>
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                IReadOnlyDictionary<string, byte[]> parts = provider.SavePackage(file);
                foreach (var part in parts)
                {
                    // No TryDeAbi here: standard .ini/.lua/payload are never sent to ABI decryptors.
                    SaveOutputBytes(outDir, part.Key, part.Value);
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                errors.Enqueue(file.Path + ": " + ex.GetType().Name + ": " + ex.Message);
            }
            Progress();
        });

        Parallel.ForEach(other, po, file =>
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                SaveOutputBytes(outDir, file.Path, provider.SaveAsset(file));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                errors.Enqueue(file.Path + ": " + ex.GetType().Name + ": " + ex.Message);
            }
            Progress();
        });

        Parallel.ForEach(payload, po, file =>
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                SaveOutputBytes(outDir, file.Path, provider.SaveAsset(file));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                errors.Enqueue(file.Path + ": " + ex.GetType().Name + ": " + ex.Message);
            }
            Progress();
        });

        WriteManifest(outDir);
        log("[*] 安全解包完成: written=" + Interlocked.Read(ref _writtenCount) + " skipped=" + Interlocked.Read(ref _skippedCount) + " errors=" + errors.Count + " bytes=" + (Interlocked.Read(ref _writtenBytes) / 1048576.0).ToString("F1") + " MB");
        foreach (string err in errors.Take(20)) log("    ERROR " + err);
    }

    public void ExportTextures(StandardUeSettings settings, Action<string> log, CancellationToken ct)
    {
        DefaultFileProvider provider = RequireProvider();
        string outDir = Path.Combine(PrepareOutputRoot(settings.OutputDirectory), "textures");
        Directory.CreateDirectory(outDir);
        ResetWriteState();
        var options = new ExportOptions(
            texturePlatform: settings.TexturePlatform,
            textureFormat: settings.TextureFormat,
            exportHdrTexturesAsHdr: true,
            exportAllTextureMips: settings.ExportAllTextureMips,
            exportMaterials: false,
            exportMorphTargets: false,
            pngCompressionLevel: 6);
        var candidates = GetEffectiveFiles(provider).Where(f => f.IsUePackage).OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        var seenHashes = new ConcurrentDictionary<string, byte>();
        var errors = new ConcurrentQueue<string>();
        long exported = 0, processed = 0;
        log("[*] 纹理导出：按 UTexture 实际导出类型扫描 " + candidates.Length + " 个主包（不依赖 T_/Textures 名称白名单），格式=" + settings.TextureFormat + "，平台=" + settings.TexturePlatform);
        Parallel.ForEach(candidates, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(settings.Threads, 1, 64), CancellationToken = ct }, file =>
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (!provider.TryLoadPackage(file, out var package))
                {
                    return;
                }
                int index = 0;
                foreach (UObject export in package.GetExports())
                {
                    ct.ThrowIfCancellationRequested();
                    if (export is not UTexture texture) continue;
                    try
                    {
                        CTexture? bitmap = texture.Decode(options, ct);
                        if (bitmap is null) continue;
                        byte[]? data = bitmap.Encode(options, out string ext, ct);
                        if (data is null || data.Length == 0) continue;
                        string hash = Convert.ToHexString(SHA1.HashData(data));
                        if (!seenHashes.TryAdd(hash, 0)) continue;
                        string basePath = index == 0 ? file.Path : file.Path + "_" + texture.Name;
                        SaveOutputBytes(outDir, basePath, data, forceExtension: ext);
                        index++;
                        Interlocked.Increment(ref exported);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        if (errors.Count < 100) errors.Enqueue(file.Path + "/" + texture.Name + ": " + ex.GetType().Name + ": " + ex.Message);
                    }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                if (errors.Count < 100) errors.Enqueue(file.Path + ": " + ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                long n = Interlocked.Increment(ref processed);
                if ((n & 0x3F) == 0) log("    纹理扫描 " + n + "/" + candidates.Length + " | exported=" + Interlocked.Read(ref exported) + " errors=" + errors.Count);
            }
        });
        log("[*] 纹理导出完成: images=" + exported + " bytes=" + (Interlocked.Read(ref _writtenBytes) / 1048576.0).ToString("F1") + " MB errors=" + errors.Count);
        foreach (string err in errors.Take(15)) log("    ERROR " + err);
    }

    public void ExportMeshes(StandardUeSettings settings, Action<string> log, CancellationToken ct)
    {
        DefaultFileProvider provider = RequireProvider();
        string outDir = Path.Combine(PrepareOutputRoot(settings.OutputDirectory), "meshes");
        Directory.CreateDirectory(outDir);
        var options = BuildMeshOptions(settings);
        var candidates = GetEffectiveFiles(provider).Where(f => f.IsUePackage).OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        var errors = new ConcurrentQueue<string>();
        long exportsOk = 0, exportsFail = 0, scanned = 0, packagesWithTargets = 0;
        log("[*] 网格导出: 扫描 " + candidates.Length + " 个主包（按 Export 实际类型，不读整包 ASCII 搜索）；格式=" + settings.MeshFormat + "，平台=" + settings.TexturePlatform + "，Morph=" + settings.ExportMorphTargets + "，材质=" + settings.ExportMaterials + "，Nanite=" + settings.NaniteFormat);
        Parallel.ForEach(candidates, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(settings.Threads, 1, 64), CancellationToken = ct }, file =>
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (!provider.TryLoadPackage(file, out var package)) return;
                List<UObject> targets = package.GetExports().Where(ex => ex is UStaticMesh || ex is USkinnedAsset).ToList();
                if (targets.Count == 0) return;
                Interlocked.Increment(ref packagesWithTargets);
                var session = new ExportSession { MaxDegreeOfParallelism = 1 };
                foreach (UObject target in targets) session.Add(target);
                IReadOnlyList<ExportResult> results = session.RunAsync(outDir, options, progress: null, ct).GetAwaiter().GetResult();
                foreach (ExportResult result in results)
                {
                    if (result.Success) Interlocked.Increment(ref exportsOk);
                    else
                    {
                        Interlocked.Increment(ref exportsFail);
                        if (errors.Count < 100) errors.Enqueue(result.ObjectPath + ": " + result.Error?.GetType().Name + ": " + result.Error?.Message);
                    }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Interlocked.Increment(ref exportsFail);
                if (errors.Count < 100) errors.Enqueue(file.Path + ": " + ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                long n = Interlocked.Increment(ref scanned);
                if ((n & 0x3F) == 0) log("    网格扫描 " + n + "/" + candidates.Length + " | assets=" + Interlocked.Read(ref packagesWithTargets) + " ok=" + Interlocked.Read(ref exportsOk) + " fail=" + exportsFail);
            }
        });
        log("[*] 网格导出完成: targetPackages=" + packagesWithTargets + " ok=" + exportsOk + " fail=" + exportsFail + " -> " + outDir);
        foreach (string err in errors.Take(15)) log("    ERROR " + err);
    }

    public void ExportAnimations(StandardUeSettings settings, Action<string> log, CancellationToken ct)
    {
        DefaultFileProvider provider = RequireProvider();
        string outDir = Path.Combine(PrepareOutputRoot(settings.OutputDirectory), "anims");
        Directory.CreateDirectory(outDir);
        var options = new ExportOptions(
            meshFormat: EMeshFormat.ActorX,
            texturePlatform: settings.TexturePlatform,
            textureFormat: settings.TextureFormat,
            exportMaterials: false,
            exportMorphTargets: false);
        var candidates = GetEffectiveFiles(provider).Where(f => f.IsUePackage).OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        var errors = new ConcurrentQueue<string>();
        long exportsOk = 0, exportsFail = 0, scanned = 0, packagesWithTargets = 0;
        log("[*] 动画导出: 实际类型扫描 UAnimationAsset → ActorX。仅覆盖 CUE4Parse 可导出的单段动画资产；不包含状态机/ControlRig 等蓝图逻辑。");
        Parallel.ForEach(candidates, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(settings.Threads, 1, 64), CancellationToken = ct }, file =>
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (!provider.TryLoadPackage(file, out var package)) return;
                List<UObject> targets = package.GetExports().Where(ex => ex is UAnimationAsset).ToList();
                if (targets.Count == 0) return;
                Interlocked.Increment(ref packagesWithTargets);
                var session = new ExportSession { MaxDegreeOfParallelism = 1 };
                foreach (UObject target in targets) session.Add(target);
                IReadOnlyList<ExportResult> results = session.RunAsync(outDir, options, progress: null, ct).GetAwaiter().GetResult();
                foreach (ExportResult result in results)
                {
                    if (result.Success) Interlocked.Increment(ref exportsOk);
                    else
                    {
                        Interlocked.Increment(ref exportsFail);
                        if (errors.Count < 100) errors.Enqueue(result.ObjectPath + ": " + result.Error?.GetType().Name + ": " + result.Error?.Message);
                    }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Interlocked.Increment(ref exportsFail);
                if (errors.Count < 100) errors.Enqueue(file.Path + ": " + ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                long n = Interlocked.Increment(ref scanned);
                if ((n & 0x3F) == 0) log("    动画扫描 " + n + "/" + candidates.Length + " | assets=" + Interlocked.Read(ref packagesWithTargets) + " ok=" + Interlocked.Read(ref exportsOk) + " fail=" + exportsFail);
            }
        });
        log("[*] 动画导出完成: targetPackages=" + packagesWithTargets + " ok=" + exportsOk + " fail=" + exportsFail + " -> " + outDir);
        foreach (string err in errors.Take(15)) log("    ERROR " + err);
    }

    public void ValidateSample(StandardUeSettings settings, int sampleCount, Action<string> log, CancellationToken ct)
    {
        DefaultFileProvider provider = RequireProvider();
        sampleCount = Math.Clamp(sampleCount, 1, 100000);
        var packages = GetEffectiveFiles(provider).Where(f => f.IsUePackage).OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        if (packages.Length == 0)
        {
            log("[!] 没有可校验的主包。");
            return;
        }
        GameFile[] sample = packages.Length <= sampleCount ? packages : packages.OrderBy(_ => Random.Shared.Next()).Take(sampleCount).ToArray();
        int loaded = 0, failed = 0, emptyValid = 0, populated = 0, cannotDeserialize = 0;
        var errors = new ConcurrentQueue<string>();
        log("[*] 抽样校验 " + sample.Length + " 个主包；空 ExportMap 将单独计为 empty，而不是失败。" + (provider.MappingsContainer is null ? " 注意：未加载 usmap，属性级正确性未验证。" : " 已加载 usmap。"));
        foreach (GameFile file in sample)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (!provider.TryLoadPackage(file, out var package))
                {
                    failed++;
                    if (errors.Count < 30) errors.Enqueue(file.Path + ": TryLoadPackage=false");
                    continue;
                }
                loaded++;
                if (!package.CanDeserialize)
                {
                    cannotDeserialize++;
                    if (errors.Count < 30) errors.Enqueue(file.Path + ": loaded but CanDeserialize=false");
                }
                if (package.ExportMapLength == 0) emptyValid++;
                else populated++;
            }
            catch (Exception ex)
            {
                failed++;
                if (errors.Count < 30) errors.Enqueue(file.Path + ": " + ex.GetType().Name + ": " + ex.Message);
            }
        }
        log("[*] 抽样结果: total=" + sample.Length + " loaded=" + loaded + " populated=" + populated + " emptyValid=" + emptyValid + " cannotDeserialize=" + cannotDeserialize + " failed=" + failed);
        foreach (string err in errors) log("    ERROR " + err);
    }

    private static ExportOptions BuildMeshOptions(StandardUeSettings settings)
    {
        return new ExportOptions(
            meshFormat: settings.MeshFormat,
            naniteMeshFormat: settings.NaniteFormat,
            texturePlatform: settings.TexturePlatform,
            textureFormat: settings.TextureFormat,
            exportHdrTexturesAsHdr: true,
            exportAllTextureMips: settings.ExportAllTextureMips,
            exportMaterials: settings.ExportMaterials,
            exportMorphTargets: settings.ExportMorphTargets);
    }

    private static string PrepareOutputRoot(string outputDirectory)
    {
        if (string.IsNullOrWhiteSpace(outputDirectory))
        {
            throw new ArgumentException("请先选择输出目录。");
        }
        return Path.GetFullPath(outputDirectory);
    }

    private void ResetWriteState()
    {
        lock (_writeLock)
        {
            _writtenFiles.Clear();
            _manifest.Clear();
            _writtenBytes = 0;
            _writtenCount = 0;
            _skippedCount = 0;
        }
    }

    /// <summary>Collapse .. segments and sanitize each virtual path segment before output.</summary>
    public static string NormalizeVirtualPath(string virtualPath)
    {
        string unified = virtualPath.Replace('\\', '/');
        var parts = new List<string>();
        foreach (string rawPart in unified.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            string part = rawPart;
            if (part == ".") continue;
            if (part == "..")
            {
                if (parts.Count > 0) parts.RemoveAt(parts.Count - 1);
                continue;
            }

            var clean = new StringBuilder(part.Length);
            foreach (char ch in part)
            {
                clean.Append(Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch);
            }
            string name = clean.ToString().TrimEnd('.', ' ');
            if (name.Length == 0) name = "_";
            string stem = Path.GetFileNameWithoutExtension(name);
            if (IsReservedDeviceName(stem)) name = "_" + name;
            parts.Add(name);
        }
        if (parts.Count == 0) throw new IOException("虚拟路径为空或无法规范化: " + virtualPath);
        return Path.Combine(parts.ToArray());
    }

    private static bool IsReservedDeviceName(string name)
    {
        return name.Equals("CON", StringComparison.OrdinalIgnoreCase) || name.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("AUX", StringComparison.OrdinalIgnoreCase) || name.Equals("NUL", StringComparison.OrdinalIgnoreCase) ||
               (name.Length == 4 && (name.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || name.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) && char.IsDigit(name[3]));
    }

    private void SaveOutputBytes(string outDir, string virtualPath, byte[] data, string? forceExtension = null)
    {
        string rel = NormalizeVirtualPath(virtualPath);
        if (!string.IsNullOrEmpty(forceExtension))
        {
            rel = Path.ChangeExtension(rel, forceExtension);
        }
        string root = Path.GetFullPath(outDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string rootWithSep = root + Path.DirectorySeparatorChar;
        string full = Path.GetFullPath(Path.Combine(root, rel));
        if (!full.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException("拒绝写出输出目录之外的路径: " + virtualPath);
        }

        lock (_writeLock)
        {
            if (_writtenFiles.Contains(full))
            {
                _skippedCount++;
                return;
            }
            if (File.Exists(full))
            {
                var existing = new FileInfo(full);
                if (existing.Length == data.Length)
                {
                    _writtenFiles.Add(full);
                    _manifest[rel] = data.Length;
                    _skippedCount++;
                    return;
                }
            }

            long available = GetAvailableBytes(root);
            const long reserveBytes = 268435456L; // keep at least 256 MB headroom
            if (available > 0 && data.Length > available - reserveBytes)
            {
                throw new IOException("目标磁盘可用空间不足（保留 256 MB 余量）。");
            }
            string? parent = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            using (var stream = new FileStream(full, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
            {
                stream.Write(data, 0, data.Length);
            }
            _writtenFiles.Add(full);
            _manifest[rel] = data.Length;
            _writtenBytes += data.Length;
            _writtenCount++;
        }
    }

    private void WriteManifest(string outDir)
    {
        string path = Path.Combine(outDir, "_manifest.tsv");
        using var writer = new StreamWriter(path, false, new UTF8Encoding(false));
        writer.WriteLine("path\tsize");
        foreach (var item in _manifest.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            writer.WriteLine(item.Key + "\t" + item.Value);
        }
    }

    private static long GetAvailableBytes(string path)
    {
        try
        {
            string? root = Path.GetPathRoot(Path.GetFullPath(path));
            return string.IsNullOrEmpty(root) ? 0 : new DriveInfo(root).AvailableFreeSpace;
        }
        catch
        {
            return 0;
        }
    }

    public void Dispose()
    {
        _provider?.Dispose();
        _provider = null;
    }
}
