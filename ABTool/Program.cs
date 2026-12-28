using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using CUE4Parse;
using CUE4Parse.Compression;
using CUE4Parse.Encryption.Aes;
using CUE4Parse.FileProvider;
using CUE4Parse.GameTypes.ABI.Encryption.SM4;
using CUE4Parse.UE4.Assets;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Animation;
using CUE4Parse.UE4.Assets.Exports.Engine;
using CUE4Parse.UE4.Assets.Exports.StaticMesh;
using CUE4Parse.UE4.Assets.Exports.Component.StaticMesh;
using CUE4Parse.UE4.Assets.Exports.Component.Landscape;
using CUE4Parse.UE4.Assets.Exports.Actor;
using CUE4Parse.UE4.Objects.Core.Math;
using CUE4Parse.UE4.Objects.Engine;
using CUE4Parse.UE4.Assets.Exports.Texture;
using CUE4Parse.UE4.Objects.Core.Misc;
using CUE4Parse.UE4.Readers;
using CUE4Parse.UE4.Versions;
using CUE4Parse_Conversion;
using CUE4Parse_Conversion.Options;
using CUE4Parse_Conversion.Textures;
using Newtonsoft.Json;
using Serilog;

namespace ABTool;

public static class Program
{
    private static Matrix4x4 RotatorMatrix(FRotator rot)
    {
        float p = rot.Pitch * MathF.PI / 180f, y = rot.Yaw * MathF.PI / 180f, r = rot.Roll * MathF.PI / 180f;
        float sp = MathF.Sin(p * 0.5f), cp = MathF.Cos(p * 0.5f);
        float sy = MathF.Sin(y * 0.5f), cy = MathF.Cos(y * 0.5f);
        float sr = MathF.Sin(r * 0.5f), cr = MathF.Cos(r * 0.5f);
        var q = new Quaternion(
            sr * cp * cy - cr * sp * sy,
            cr * sp * cy + sr * cp * sy,
            cr * cp * sy - sr * sp * cy,
            cr * cp * cy + sr * sp * sy);
        return Matrix4x4.CreateFromQuaternion(q);
    }

    private static Matrix4x4 MatrixFromFTransform(FTransform t)
    {
        var rot = t.Rotation.Rotator();
        var rt = new FRotationTranslationMatrix(rot, t.Translation);
        return new Matrix4x4(
            rt.M00 * t.Scale3D.X, rt.M01 * t.Scale3D.X, rt.M02 * t.Scale3D.X, 0f,
            rt.M10 * t.Scale3D.Y, rt.M11 * t.Scale3D.Y, rt.M12 * t.Scale3D.Y, 0f,
            rt.M20 * t.Scale3D.Z, rt.M21 * t.Scale3D.Z, rt.M22 * t.Scale3D.Z, 0f,
            rt.M30, rt.M31, rt.M32, 1f);
    }


    private static byte[]? DecompressLandscape(byte[] data)
    {
        if (data.Length < 10) return null;
        try
        {
            using var ms = new MemoryStream(data, 8, data.Length - 8);
            using var z = new System.IO.Compression.ZLibStream(ms, System.IO.Compression.CompressionMode.Decompress);
            using var outMs = new MemoryStream();
            z.CopyTo(outMs);
            return outMs.ToArray();
        }
        catch { return null; }
    }

    private static int FindHeightBlock(byte[] raw, int n)
    {
        int block = n * n * 2;
        if (raw.Length < block + 4096) return -1;
        int bestOff = -1;
        double bestScore = double.MaxValue;
        for (int off = 0; off + block <= raw.Length; off += 2048)
        {
            long diff = 0;
            long sum = 0, sum2 = 0;
            for (int j = 0; j < n; j++)
            {
                int row = off + j * n * 2;
                for (int i = 0; i < n - 1; i++)
                {
                    int a = BitConverter.ToUInt16(raw, row + i * 2);
                    int b = BitConverter.ToUInt16(raw, row + (i + 1) * 2);
                    diff += Math.Abs(a - b);
                    sum += a; sum2 += a * a;
                }
            }
            int cnt = n * (n - 1);
            double mean = (double)sum / cnt;
            double var = (double)sum2 / cnt - mean * mean;
            if (var < 100) continue;
            double score = (double)diff / cnt;
            if (score < bestScore) { bestScore = score; bestOff = off; }
        }
        return bestScore < 400 ? bestOff : -1;
    }

    private static Matrix4x4 ComposeMatrix(UStaticMeshComponent smc)
    {
        var loc = smc.GetOrDefault("RelativeLocation", new FVector());
        var rot = smc.GetOrDefault("RelativeRotation", new FRotator());
        var scl = smc.GetOrDefault("RelativeScale3D", new FVector(1, 1, 1));
        var rt = new FRotationTranslationMatrix(rot, loc);
        return new Matrix4x4(
            rt.M00 * scl.X, rt.M01 * scl.X, rt.M02 * scl.X, 0f,
            rt.M10 * scl.Y, rt.M11 * scl.Y, rt.M12 * scl.Y, 0f,
            rt.M20 * scl.Z, rt.M21 * scl.Z, rt.M22 * scl.Z, 0f,
            rt.M30, rt.M31, rt.M32, 1f);
    }


    private static readonly HashSet<string> PackageExt = new(StringComparer.OrdinalIgnoreCase) { "uasset", "umap", "upk" };
    private static readonly HashSet<string> PayloadExt = new(StringComparer.OrdinalIgnoreCase) { "uexp", "ubulk", "uptnl" };

    public static int Main(string[] args)
    {
        Log.Logger = new LoggerConfiguration().MinimumLevel.Warning().WriteTo.Console().CreateLogger();
        CUE4ParseLog.UseLogger(Log.Logger);

        var mode = args.Length > 0 ? args[0] : "stats";
        var dir = args.Length > 1 ? args[1] : @"E:\AB\ABDump\allpak\1";
        var outDir = args.Length > 2 ? args[2] : @"E:\AB\ABDump\allpak\2\Extracted";
        var threads = args.Length > 3 && int.TryParse(args[3], out var t) ? t : 6;

        if (mode == "pakinfo")
        {
            var file = args.Length > 1 ? args[1] : null;
            if (string.IsNullOrEmpty(file)) { Console.WriteLine("usage: pakinfo <pakfile>"); return 1; }
            var aesHex = Environment.GetEnvironmentVariable("AB_AES");
            var keyBytes = string.IsNullOrEmpty(aesHex) ? null : Convert.FromHexString(aesHex.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? aesHex[2..] : aesHex);
            foreach (var m in new[] { "None", "A", "B", "C", "D", "E", "F" })
            {
                try
                {
                    var ver2 = new VersionContainer(EGame.GAME_ArenaBreakoutMobile);
                    var ar2 = new FRandomAccessFileStreamArchive(file, ver2);
                    var reader = new CUE4Parse.UE4.Pak.PakFileReader(ar2);
                    var inf = reader.Info;
                    if (m == "None") Console.WriteLine($"Magic=0x{inf.Magic:X8} V={(int)inf.Version} Enc={inf.EncryptedIndex} Off={inf.IndexOffset} Size={inf.IndexSize} KeyGuid={inf.EncryptionKeyGuid} Methods=[{string.Join(",", inf.CompressionMethods)}]");
                    if (keyBytes == null) break;
                    var idxMode = Enum.Parse<CUE4Parse.GameTypes.ABI.Encryption.SM4.SM4Mode>(m, true);
                    reader.CustomEncryption = (byte[] bytes, int begin, int count, bool isIndex, CUE4Parse.UE4.VirtualFileSystem.IAesVfsReader r, object customData) =>
                    {
                        var o = new byte[count];
                        Array.Copy(bytes, begin, o, 0, count);
                        if (isIndex)
                            CUE4Parse.GameTypes.ABI.Encryption.SM4.Sm4Helper.Decrypt(ref o, keyBytes, idxMode, CUE4Parse.GameTypes.ABI.Encryption.SM4.SboxMode.None);
                        else
                            for (var i = 0; i < o.Length; i++) if (o[i] != 0 && o[i] != 0x93) o[i] ^= 0x93;
                        return o;
                    };
                    var dict = new CUE4Parse.FileProvider.Vfs.FileProviderDictionary();
                    reader.MountTo(dict, StringComparer.OrdinalIgnoreCase, null, null);
                    Console.WriteLine($"  mode {m}: OK files={dict.Count}");
                    foreach (var k in dict.Keys.Where(k => k.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)).Take(5)) Console.WriteLine("    MP4 " + k);
                }
                catch (Exception e) { Console.WriteLine($"  mode {m}: {e.GetType().Name}: {e.Message}"); }
            }
            return 0;
        }

        try { ZlibHelper.Initialize(); } catch (Exception e) { Console.WriteLine("[!] zlib init: " + e.Message); }
        try { OodleHelper.Initialize(); } catch (Exception e) { Console.WriteLine("[!] oodle init: " + e.Message); }

        var gameName = Environment.GetEnvironmentVariable("AB_GAME");
        var game = EGame.GAME_ArenaBreakoutMobile;
        if (!string.IsNullOrEmpty(gameName)) { try { game = Enum.Parse<EGame>(gameName, true); } catch { } }
        var ver = new VersionContainer(game);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Console.WriteLine($"[*] init {dir}");
        var provider = new DefaultFileProvider(dir, SearchOption.TopDirectoryOnly, ver);
        provider.Initialize();
        var aesEnv = Environment.GetEnvironmentVariable("AB_AES");
        if (!string.IsNullOrEmpty(aesEnv)) { try { provider.SubmitKey(new FGuid(), new FAesKey(aesEnv)); Console.WriteLine("[*] submitted AES key"); } catch (Exception e) { Console.WriteLine("[!] aes: " + e.Message); } }
        var idxEnv = Environment.GetEnvironmentVariable("AB_IDX");
        if (!string.IsNullOrEmpty(idxEnv) && !string.IsNullOrEmpty(aesEnv))
        {
            try
            {
                var keyBytes = Convert.FromHexString(aesEnv.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? aesEnv[2..] : aesEnv);
                var idxMode = Enum.Parse<CUE4Parse.GameTypes.ABI.Encryption.SM4.SM4Mode>(idxEnv, true);
                provider.CustomEncryption = (byte[] bytes, int begin, int count, bool isIndex, CUE4Parse.UE4.VirtualFileSystem.IAesVfsReader r, object customData) =>
                {
                    var o = new byte[count];
                    Array.Copy(bytes, begin, o, 0, count);
                    if (isIndex)
                        CUE4Parse.GameTypes.ABI.Encryption.SM4.Sm4Helper.Decrypt(ref o, keyBytes, idxMode, CUE4Parse.GameTypes.ABI.Encryption.SM4.SboxMode.None);
                    else
                        for (var i = 0; i < o.Length; i++) if (o[i] != 0 && o[i] != 0x93) o[i] ^= 0x93;
                    return o;
                };
                Console.WriteLine("[*] custom index decrypt mode=" + idxMode);
            }
            catch (Exception e) { Console.WriteLine("[!] idx: " + e.Message); }
        }
        var mounts = provider.Mount();
        Console.WriteLine($"[*] mounted {mounts} paks, vfs={provider.MountedVfs.Count}, files={provider.Files.Count}, {sw.Elapsed.TotalSeconds:F1}s");

        if (mode == "probe")
        {
            var name = args.Length > 2 ? args[2] : "ActMeshPreview.umap";
            var gf = provider.Files.Values.FirstOrDefault(f => f.Path.EndsWith(name, StringComparison.OrdinalIgnoreCase));
            if (gf == null) { Console.WriteLine("not found: " + name); return 1; }
            Console.WriteLine("file=" + gf.Path);
            if (!provider.TryLoadPackage(gf, out var probePkg)) { Console.WriteLine("load package failed"); return 1; }
            foreach (var ex in probePkg.GetExports())
            {
                Console.WriteLine($"EXPORT {ex.GetType().FullName} name={ex.Name} outer={ex.Outer?.Name}");
                try
                {
                    if (ex is UWorld w)
                    {
                        Console.WriteLine($"WORLD persistent={w.PersistentLevel} streaming={w.StreamingLevels?.Length ?? 0} extra={w.ExtraReferencedObjects?.Length ?? 0} comp={w.WorldComposition}");
                        try
                        {
                            if (w.WorldComposition != null && !w.WorldComposition.IsNull)
                            {
                                var comp = w.WorldComposition.Load<UWorldComposition>();
                                Console.WriteLine($"WORLDCOMP root={comp?.WorldRoot} tiles={comp?.Tiles?.Length ?? 0}");
                                if (comp?.Tiles != null)
                                    foreach (var tile in comp.Tiles.Take(15))
                                        Console.WriteLine($"   TILE pkg={tile.PackageName.Text} pos={tile.Info.Position.X},{tile.Info.Position.Y},{tile.Info.Position.Z} parent={tile.Info.ParentTilePackageName}");
                            }
                        }
                        catch (Exception ce) { Console.WriteLine("   comp err " + ce.Message); }
                        if (w.StreamingLevels != null)
                        {
                            foreach (var sl in w.StreamingLevels)
                            {
                                try
                                {
                                    var ls = sl.Load<ULevelStreaming>();
                                    Console.WriteLine($"   STREAM type={ls?.GetType().Name} name={ls?.Name} pkg={ls?.PackageName?.Text} world={ls?.WorldAsset?.AssetPathName.Text} xf={ls?.LevelTransform?.Translation}");
                                }
                                catch (Exception se) { Console.WriteLine("   stream err " + se.Message); }
                            }
                        }
                    }
                    if (ex is UStaticMeshComponent smc)
                    {
                        var idx = smc.GetStaticMesh();
                        UStaticMesh sm = null;
                        try { sm = idx.IsNull ? null : idx.Load<UStaticMesh>(); } catch (Exception le) { Console.WriteLine("   load mesh err: " + le.Message); }
                        Console.WriteLine("   SMC idx=" + idx + " isNull=" + idx.IsNull);
                        var loc = smc.GetOrDefault("RelativeLocation", new FVector());
                        var rot = smc.GetOrDefault("RelativeRotation", new FRotator());
                        var scl = smc.GetOrDefault("RelativeScale3D", new FVector(1, 1, 1));
                        Console.WriteLine($"   SMC mesh={(sm != null ? sm.GetPathName() : "null")} loc=({loc.X},{loc.Y},{loc.Z}) rot=({rot.Pitch},{rot.Yaw},{rot.Roll}) scale=({scl.X},{scl.Y},{scl.Z})");
                    }
                    foreach (var kv in ex.Properties)
                        Console.WriteLine($"   prop {kv.Name} type={kv.PropertyType} val={kv.Tag?.GetType().Name}");
                }
                catch (Exception pe) { Console.WriteLine("   props err " + pe.Message); }
            }
            return 0;
        }

        if (mode == "exportmesh")
        {
            var needle = args.Length > 2 ? args[2] : "SM_Env_Amy_Courtyard01_02";
            var outMeshDir = args.Length > 3 ? args[3] : Path.Combine(outDir, "meshtest");
            Directory.CreateDirectory(outMeshDir);
            var file = provider.Files.Values.FirstOrDefault(x => x.Path.EndsWith(needle + ".uasset", StringComparison.OrdinalIgnoreCase));
            if (file == null) { Console.WriteLine("uasset not found: " + needle); return 1; }
            Console.WriteLine("found " + file.Path);
            UStaticMesh mesh = null;
            try { mesh = provider.LoadPackageObject<UStaticMesh>(file.Path[..^".uasset".Length], Path.GetFileNameWithoutExtension(file.Path)); }
            catch (Exception e) { Console.WriteLine("load err: " + e); return 1; }
            Console.WriteLine("loaded mesh=" + (mesh?.GetPathName() ?? "null"));
            if (mesh == null) return 1;
            var opt = new ExportOptions(
                meshFormat: EMeshFormat.Gltf2,
                texturePlatform: ETexturePlatform.DesktopMobile,
                textureFormat: ETextureFormat.Png,
                exportMaterials: true,
                exportMorphTargets: false);
            var session = new ExportSession { MaxDegreeOfParallelism = 1 };
            session.Add(mesh);
            IReadOnlyList<ExportResult> res;
            try { res = session.RunAsync(outMeshDir, opt).GetAwaiter().GetResult(); }
            catch (Exception e) { Console.WriteLine("export err: " + e); return 1; }
            foreach (var r in res) Console.WriteLine($"export {r.ObjectPath}: success={r.Success} err={r.Error?.Message}");
            foreach (var f2 in Directory.GetFiles(outMeshDir, "*", SearchOption.AllDirectories)) Console.WriteLine("  out: " + f2 + " " + new FileInfo(f2).Length);
            return 0;
        }


        if (mode == "map")
        {
            var mapNeedles = (args.Length > 2 ? args[2] : "Amy_Courtyard_A_Indoors_Props.umap").Split(',', StringSplitOptions.RemoveEmptyEntries);
            var mapRoot = args.Length > 3 ? args[3] : @"E:\AB\MfuamMap";
            int instLimit = args.Length > 4 && int.TryParse(args[4], out var lm) ? lm : 0;
            var mapPkgs = new List<(string path, IPackage pkg)>();
            foreach (var mn in mapNeedles)
            {
                var mf = provider.Files.Values.FirstOrDefault(f => f.Path.EndsWith(mn.Trim(), StringComparison.OrdinalIgnoreCase));
                if (mf == null) { Console.WriteLine("umap not found: " + mn); continue; }
                Console.WriteLine("map=" + mf.Path);
                if (provider.TryLoadPackage(mf, out var pkg)) mapPkgs.Add((mf.Path, pkg));
                else Console.WriteLine("load map failed: " + mf.Path);
            }
            if (mapPkgs.Count == 0) return 1;
            var mapLabel = string.Join(" + ", mapPkgs.Select(p => p.path));

            var instances = new List<(string meshPath, Matrix4x4 m)>();
            var meshCache = new Dictionary<string, UStaticMesh>(StringComparer.OrdinalIgnoreCase);
            UStaticMesh LoadMesh(UStaticMeshComponent smc)
            {
                try
                {
                    var idx = smc.GetStaticMesh();
                    if (idx == null || idx.IsNull) return null;
                    var m = idx.Load<UStaticMesh>();
                    if (m != null) meshCache[m.GetPathName()] = m;
                    return m;
                }
                catch { return null; }
            }
            Matrix4x4 LocalMatrix(FRotator rot, FVector loc, FVector scl)
            {
                var q = new System.Numerics.Quaternion(rot.Pitch * 0f, 0f, 0f, 1f);
                // FRotator -> quaternion (UE convention)
                float p = rot.Pitch * MathF.PI / 180f, y = rot.Yaw * MathF.PI / 180f, r = rot.Roll * MathF.PI / 180f;
                float sp = MathF.Sin(p * 0.5f), cp = MathF.Cos(p * 0.5f);
                float sy = MathF.Sin(y * 0.5f), cy = MathF.Cos(y * 0.5f);
                float sr = MathF.Sin(r * 0.5f), cr = MathF.Cos(r * 0.5f);
                q = new System.Numerics.Quaternion(
                    sr * cp * cy - cr * sp * sy,
                    cr * sp * cy + sr * cp * sy,
                    cr * cp * sy - sr * sp * cy,
                    cr * cp * cy + sr * sp * sy);
                var sm = Matrix4x4.CreateScale(scl.X, scl.Y, scl.Z);
                var rm = Matrix4x4.CreateFromQuaternion(q);
                var tm = Matrix4x4.CreateTranslation(loc.X, loc.Y, loc.Z);
                return sm * rm * tm;
            }
            Matrix4x4 Xf(FTransform t) => LocalMatrix(new FRotator(0, 0, 0), t.Translation, t.Scale3D) * Matrix4x4.CreateFromQuaternion(new System.Numerics.Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W));

            foreach (var mapEntry in mapPkgs)
            foreach (var ex in mapEntry.pkg.GetExports())
            {
                if (ex is UInstancedStaticMeshComponent ismc)
                {
                    var mesh = LoadMesh(ismc);
                    if (mesh == null) continue;
                    var comp = LocalMatrix(ismc.GetOrDefault("RelativeRotation", new FRotator()), ismc.GetOrDefault("RelativeLocation", new FVector()), ismc.GetOrDefault("RelativeScale3D", new FVector(1, 1, 1)));
                    if (ismc.PerInstanceSMData != null)
                        foreach (var d in ismc.PerInstanceSMData)
                            instances.Add((mesh.GetPathName(), Xf(d.TransformData) * comp));
                }
                else if (ex is UStaticMeshComponent smc)
                {
                    var mesh = LoadMesh(smc);
                    if (mesh == null) continue;
                    var comp = LocalMatrix(smc.GetOrDefault("RelativeRotation", new FRotator()), smc.GetOrDefault("RelativeLocation", new FVector()), smc.GetOrDefault("RelativeScale3D", new FVector(1, 1, 1)));
                    instances.Add((mesh.GetPathName(), comp));
                }
            }
            if (instLimit > 0) instances = instances.Take(instLimit).ToList();
            Console.WriteLine($"instances={instances.Count} uniqueMeshes={instances.Select(i => i.meshPath).Distinct().Count()}");
            var modelsDir = Path.Combine(mapRoot, "assets", "models");
            Directory.CreateDirectory(modelsDir);
            var opt = new ExportOptions(meshFormat: EMeshFormat.Gltf2, texturePlatform: ETexturePlatform.DesktopMobile, textureFormat: ETextureFormat.Png, exportMaterials: true, exportMorphTargets: false);
            var fileMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int mi2 = 0;
            foreach (var mp in instances.Select(i => i.meshPath).Distinct())
            {
                if (!meshCache.TryGetValue(mp, out var mesh) || mesh == null) { Console.WriteLine("mesh not cached: " + mp); continue; }
                var tmp = Path.Combine(mapRoot, ".tmp_export", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tmp);
                try
                {
                    var session = new ExportSession { MaxDegreeOfParallelism = 1 };
                    session.Add(mesh);
                    session.RunAsync(tmp, opt).GetAwaiter().GetResult();
                    var glb = Directory.GetFiles(tmp, "*.glb", SearchOption.AllDirectories).FirstOrDefault();
                    if (glb != null)
                    {
                        var baseName = new string(mesh.Name.Select(ch => char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' ? ch : '_').ToArray());
                        var fname = baseName + "_" + (mi2++) + ".glb";
                        File.Copy(glb, Path.Combine(modelsDir, fname), true);
                        fileMap[mp] = fname;
                        Console.WriteLine($"exported {mesh.Name} -> {fname} ({new FileInfo(glb).Length} bytes)");
                    }
                }
                catch (Exception e) { Console.WriteLine("export fail " + mp + ": " + e.Message); }
                finally { try { Directory.Delete(tmp, true); } catch { } }
            }
            var scenePath = Path.Combine(mapRoot, "assets", "scene.json");
            var scene = new
            {
                map = mapLabel,
                units = "ue_cm_zup",
                models = fileMap.Select(kv => new { asset = kv.Key, file = "models/" + kv.Value }),
                instances = instances.Where(i => fileMap.ContainsKey(i.meshPath)).Select(i => new
                {
                    file = "models/" + fileMap[i.meshPath],
                    m = new[] { i.m.M11, i.m.M12, i.m.M13, i.m.M14, i.m.M21, i.m.M22, i.m.M23, i.m.M24, i.m.M31, i.m.M32, i.m.M33, i.m.M34, i.m.M41, i.m.M42, i.m.M43, i.m.M44 }
                })
            };
            File.WriteAllText(scenePath, Newtonsoft.Json.JsonConvert.SerializeObject(scene, Newtonsoft.Json.Formatting.Indented));
            Console.WriteLine("scene written: " + scenePath);
            return 0;
        }


        if (mode == "mapall")
        {
            var allRoot = args.Length > 3 ? args[3] : @"E:\AB\MfuamMap";
            int mapLimit = args.Length > 4 && int.TryParse(args[4], out var ml) ? ml : 0;
            var mapsDir = Path.Combine(allRoot, "assets", "maps");
            Directory.CreateDirectory(mapsDir);
            var umaps = provider.Files.Values.Where(f => f.Path.EndsWith(".umap", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f.Path, StringComparer.Ordinal).ToArray();
            if (mapLimit > 0) umaps = umaps.Take(mapLimit).ToArray();
            Console.WriteLine($"umaps={umaps.Length}");
            var uniqueMeshes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long totalInstances = 0;
            int done = 0, failed = 0;
            var swAll = System.Diagnostics.Stopwatch.StartNew();
            foreach (var mf in umaps)
            {
                try
                {
                    if (!provider.TryLoadPackage(mf, out var pkg)) { failed++; continue; }
                    var insts = new List<(string mesh, Matrix4x4 m)>();
                    foreach (var ex in pkg.GetExports())
                    {
                        if (ex is UInstancedStaticMeshComponent ismc)
                        {
                            UStaticMesh mesh = null;
                            try { var idx = ismc.GetStaticMesh(); if (idx != null && !idx.IsNull) mesh = idx.Load<UStaticMesh>(); } catch { }
                            if (mesh == null) continue;
                            var comp = ComposeMatrix(ismc);
                            if (ismc.PerInstanceSMData != null)
                                foreach (var d in ismc.PerInstanceSMData)
                                    insts.Add((mesh.GetPathName(), MatrixFromFTransform(d.TransformData) * comp));
                        }
                        else if (ex is UStaticMeshComponent smc)
                        {
                            UStaticMesh mesh = null;
                            try { var idx = smc.GetStaticMesh(); if (idx != null && !idx.IsNull) mesh = idx.Load<UStaticMesh>(); } catch { }
                            if (mesh == null) continue;
                            insts.Add((mesh.GetPathName(), ComposeMatrix(smc)));
                        }
                    }
                    if (insts.Count == 0) { done++; continue; }
                    foreach (var it in insts) uniqueMeshes.Add(it.mesh);
                    totalInstances += insts.Count;
                    var rel = mf.Path.Replace('\\', '/');
                    var safe = rel.Replace('/', '_').Replace(".umap", "");
                    var obj = new
                    {
                        map = mf.Path,
                        units = "ue_cm_zup",
                        instances = insts.Select(i => new
                        {
                            asset = i.mesh,
                            m = new[] { i.m.M11, i.m.M12, i.m.M13, i.m.M14, i.m.M21, i.m.M22, i.m.M23, i.m.M24, i.m.M31, i.m.M32, i.m.M33, i.m.M34, i.m.M41, i.m.M42, i.m.M43, i.m.M44 }
                        })
                    };
                    File.WriteAllText(Path.Combine(mapsDir, safe + ".json"), Newtonsoft.Json.JsonConvert.SerializeObject(obj, Newtonsoft.Json.Formatting.None));
                }
                catch { failed++; }
                done++;
                if ((done % 100) == 0)
                    Console.WriteLine($"  {done}/{umaps.Length} failed={failed} mapsWithGeo={Directory.GetFiles(mapsDir, "*.json").Length} uniqueMeshes={uniqueMeshes.Count} instances={totalInstances} {swAll.Elapsed.TotalMinutes:F1}min");
            }
            var index = new
            {
                maps = Directory.GetFiles(mapsDir, "*.json").Select(f => new { file = "maps/" + Path.GetFileName(f), map = f }).ToArray(),
                uniqueMeshes = uniqueMeshes.Count,
                instances = totalInstances
            };
            File.WriteAllText(Path.Combine(allRoot, "assets", "index.json"), Newtonsoft.Json.JsonConvert.SerializeObject(index, Newtonsoft.Json.Formatting.Indented));
            Console.WriteLine($"DONE maps={done} failed={failed} uniqueMeshes={uniqueMeshes.Count} instances={totalInstances} in {swAll.Elapsed.TotalMinutes:F1} min");
            return 0;
        }


        if (mode == "exportlib")
        {
            var mapsDir = args.Length > 2 ? args[2] : @"E:\AB\MfuamMap\assets\maps";
            var libRoot = args.Length > 3 ? args[3] : @"D:\MfuamMapLibrary";
            int budgetGB = args.Length > 4 && int.TryParse(args[4], out var bg) ? bg : 4;
            var modelsDir = Path.Combine(libRoot, "models");
            Directory.CreateDirectory(modelsDir);
            var assets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var mf in Directory.GetFiles(mapsDir, "*.json"))
            {
                try
                {
                    var jo = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(mf));
                    foreach (var inst in jo["instances"]) assets.Add((string)inst["asset"]);
                }
                catch { }
            }
            Console.WriteLine($"assets={assets.Count} libRoot={libRoot} budget={budgetGB}GB");
            var index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var existing = Path.Combine(libRoot, "index.json");
            if (File.Exists(existing))
            {
                try
                {
                    var o = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(existing));
                    foreach (var p in o.Properties()) index[p.Name] = (string)p.Value;
                    Console.WriteLine("resume index=" + index.Count);
                }
                catch { }
            }
            bool geomOnly = args.Length > 5 && args[5] == "geom";
            var opt = new ExportOptions(meshFormat: EMeshFormat.Gltf2, texturePlatform: ETexturePlatform.DesktopMobile, textureFormat: ETextureFormat.Png, exportMaterials: !geomOnly, exportMorphTargets: false);
            Console.WriteLine("exportMaterials=" + (!geomOnly));
            int done = 0, ok = 0, fail = 0;
            var sw2 = System.Diagnostics.Stopwatch.StartNew();
            foreach (var asset in assets)
            {
                if (index.ContainsKey(asset)) { done++; continue; }
                var drive = new DriveInfo(Path.GetPathRoot(libRoot)!);
                if (drive.AvailableFreeSpace < (long)budgetGB * 1073741824L + (2L << 30))
                {
                    Console.WriteLine($"STOP disk budget: free={drive.AvailableFreeSpace / 1073741824.0:F1}GB");
                    break;
                }
                try
                {
                    var dot = asset.LastIndexOf('.');
                    if (dot <= 0) { fail++; done++; continue; }
                    var pkg = asset[..dot];
                    var objName = asset[(dot + 1)..];
                    var mesh = provider.LoadPackageObject<UStaticMesh>(pkg, objName);
                    if (mesh == null) { fail++; done++; continue; }
                    var tmp = Path.Combine(libRoot, ".tmp", Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(tmp);
                    var session = new ExportSession { MaxDegreeOfParallelism = 1 };
                    session.Add(mesh);
                    session.RunAsync(tmp, opt).GetAwaiter().GetResult();
                    var glb = Directory.GetFiles(tmp, "*.glb", SearchOption.AllDirectories).FirstOrDefault();
                    if (glb != null)
                    {
                        var fname = Guid.NewGuid().ToString("N") + ".glb";
                        File.Copy(glb, Path.Combine(modelsDir, fname), true);
                        index[asset] = fname;
                        ok++;
                    }
                    Directory.Delete(tmp, true);
                }
                catch { fail++; }
                done++;
                if ((done % 50) == 0)
                    Console.WriteLine($"  {done}/{assets.Count} ok={ok} fail={fail} free={new DriveInfo(Path.GetPathRoot(libRoot)!).AvailableFreeSpace / 1073741824.0:F1}GB {sw2.Elapsed.TotalMinutes:F1}min");
                if ((done % 200) == 0)
                    File.WriteAllText(existing, Newtonsoft.Json.JsonConvert.SerializeObject(index, Newtonsoft.Json.Formatting.Indented));
            }
            File.WriteAllText(existing, Newtonsoft.Json.JsonConvert.SerializeObject(index, Newtonsoft.Json.Formatting.Indented));
            Console.WriteLine($"EXPORTLIB DONE done={done} ok={ok} fail={fail} index={index.Count}");
            return 0;
        }


        if (mode == "landscape")
        {
            var mapName = args.Length > 2 ? args[2] : "HeightMap_x1_y10.umap";
            var lsOut = args.Length > 3 ? args[3] : Path.Combine(outDir, "landscape");
            Directory.CreateDirectory(lsOut);
            var mf2 = provider.Files.Values.FirstOrDefault(f => f.Path.EndsWith(mapName, StringComparison.OrdinalIgnoreCase));
            if (mf2 == null) { Console.WriteLine("umap not found"); return 1; }
            if (!provider.TryLoadPackage(mf2, out var pkg2)) { Console.WriteLine("load failed"); return 1; }
            var opt2 = new ExportOptions(meshFormat: EMeshFormat.Gltf2, texturePlatform: ETexturePlatform.DesktopMobile, textureFormat: ETextureFormat.Png, exportMaterials: true, exportMorphTargets: false);
            int n = 0;
            foreach (var ex in pkg2.GetExports())
            {
                if (ex is ALandscapeProxy == false) continue;
                var session = new ExportSession { MaxDegreeOfParallelism = 1 };
                session.Add(ex);
                try { session.RunAsync(lsOut, opt2).GetAwaiter().GetResult(); n++; Console.WriteLine("landscape exported: " + ex.Name); }
                catch (Exception le) { Console.WriteLine("landscape fail: " + le.Message); }
            }
            foreach (var f in Directory.GetFiles(lsOut, "*.glb", SearchOption.AllDirectories)) Console.WriteLine("  " + f + " " + new FileInfo(f).Length);
            Console.WriteLine("landscapes=" + n);
            return 0;
        }


        if (mode == "world")
        {
            var mapName = args.Length > 2 ? args[2] : "Amy_Courtyard_A_Indoors_Props.umap";
            var wOut = args.Length > 3 ? args[3] : Path.Combine(outDir, "world");
            Directory.CreateDirectory(wOut);
            var wf = provider.Files.Values.FirstOrDefault(f => f.Path.EndsWith(mapName, StringComparison.OrdinalIgnoreCase));
            if (wf == null) { Console.WriteLine("umap not found"); return 1; }
            if (!provider.TryLoadPackage(wf, out var wpkg)) { Console.WriteLine("load failed"); return 1; }
            var world = wpkg.GetExports().OfType<UWorld>().FirstOrDefault();
            if (world == null) { Console.WriteLine("no UWorld export"); return 1; }
            Console.WriteLine("world=" + world.GetPathName());
            var wopt = new ExportOptions(meshFormat: EMeshFormat.USD, texturePlatform: ETexturePlatform.DesktopMobile, textureFormat: ETextureFormat.Png, exportMaterials: true, exportMorphTargets: false);
            var ws = new ExportSession { MaxDegreeOfParallelism = 1 };
            ws.Add(world);
            var wres = ws.RunAsync(wOut, wopt).GetAwaiter().GetResult();
            foreach (var r in wres) Console.WriteLine($"world export {r.ObjectPath}: {r.Success} {r.Error?.Message}");
            foreach (var f in Directory.GetFiles(wOut, "*.glb", SearchOption.AllDirectories)) Console.WriteLine("  " + f + " " + new FileInfo(f).Length);
            return 0;
        }


        if (mode == "landdump")
        {
            var mapName = args.Length > 2 ? args[2] : "HeightMap_x5_y9.umap";
            var lf = provider.Files.Values.FirstOrDefault(f => f.Path.EndsWith(mapName, StringComparison.OrdinalIgnoreCase));
            if (lf == null) { Console.WriteLine("umap not found"); return 1; }
            if (!provider.TryLoadPackage(lf, out var lpkg)) { Console.WriteLine("load failed"); return 1; }
            foreach (var ex in lpkg.GetExports())
            {
                if (ex is not ALandscapeProxy proxy) continue;
                var ploc = proxy.GetOrDefault("RelativeLocation", new CUE4Parse.UE4.Objects.Core.Math.FVector());
                var pscale = proxy.GetOrDefault("RelativeScale3D", new CUE4Parse.UE4.Objects.Core.Math.FVector(1,1,1));
                Console.WriteLine($"LANDSCAPE {proxy.Name} comps={proxy.LandscapeComponents.Length} sizeQuads={proxy.ComponentSizeQuads} subQuads={proxy.SubsectionSizeQuads} numSub={proxy.NumSubsections} loc=({ploc.X},{ploc.Y},{ploc.Z}) scale=({pscale.X},{pscale.Y},{pscale.Z})");
                foreach (var ci in proxy.LandscapeComponents)
                {
                    ULandscapeComponent? c = null;
                    try { c = ci.Load<ULandscapeComponent>(); } catch (Exception e) { Console.WriteLine("  comp load err " + e.Message); continue; }
                    if (c == null) { Console.WriteLine("  comp null"); continue; }
                    var pd = c.PlatformData;
                    Console.WriteLine($"  COMP {c.Name} sec=({c.SectionBaseX},{c.SectionBaseY}) sizeQuads={c.ComponentSizeQuads} sub={c.SubsectionSizeQuads} nsub={c.NumSubsections} scaleBias=({c.HeightmapScaleBias.X},{c.HeightmapScaleBias.Y},{c.HeightmapScaleBias.Z},{c.HeightmapScaleBias.W}) heightmap={(c.GetHeightmap()!=null)} platformData={(pd!=null)}");
                    if (pd != null)
                    {
                        var d = pd.CompressedLandscapeData;
                        Console.WriteLine($"    compressed len={d.Length} head={BitConverter.ToString(d.Take(16).ToArray())}");
                        try
                        {
                            using var ms = new MemoryStream(d);
                            using var z = new System.IO.Compression.ZLibStream(ms, System.IO.Compression.CompressionMode.Decompress);
                            using var outMs = new MemoryStream();
                            z.CopyTo(outMs);
                            var raw = outMs.ToArray();
                            Console.WriteLine($"    zlib ok len={raw.Length} head={BitConverter.ToString(raw.Take(32).ToArray())}");
                        }
                        catch (Exception ze)
                        {
                            try
                            {
                                using var ms2 = new MemoryStream(d, 8, d.Length - 8);
                                using var z2 = new System.IO.Compression.ZLibStream(ms2, System.IO.Compression.CompressionMode.Decompress);
                                using var outMs2 = new MemoryStream();
                                z2.CopyTo(outMs2);
                                var raw2 = outMs2.ToArray();
                                Console.WriteLine($"    zlib@8 ok len={raw2.Length} head={BitConverter.ToString(raw2.Take(32).ToArray())}");
                                var save = Path.Combine(@"E:\AB\MfuamMap", "land_raw_" + c.Name + ".bin");
                                File.WriteAllBytes(save, raw2);
                                Console.WriteLine("    saved " + save);
                            }
                            catch (Exception ze2) { Console.WriteLine("    zlib fail: " + ze.Message + " / @8: " + ze2.Message); }
                        }
                    }
                }
            }
            return 0;
        }


        if (mode == "landgrid")
        {
            var lout = args.Length > 2 ? args[2] : Path.Combine(outDir, "terrain");
            var filter = args.Length > 3 ? args[3] : "";
            Directory.CreateDirectory(lout);
            int files = 0, done = 0, fails = 0;
            foreach (var vf in provider.Files.Values)
            {
                if (!vf.Path.EndsWith(".umap", StringComparison.OrdinalIgnoreCase)) continue;
                if (!vf.Path.Contains("HeightMap_", StringComparison.OrdinalIgnoreCase)) continue;
                if (filter.Length > 0 && !vf.Path.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
                files++;
                if (!provider.TryLoadPackage(vf, out var gp)) { fails++; continue; }
                try
                {
                    var sb = new System.Text.StringBuilder();
                    int vi = 0, fi = 0, comps = 0;
                    foreach (var ex in gp.GetExports())
                    {
                        if (ex is not ALandscapeProxy lproxy) continue;
                        foreach (var ci in lproxy.LandscapeComponents)
                        {
                            ULandscapeComponent? c = null;
                            try { c = ci.Load<ULandscapeComponent>(); } catch { }
                            if (c?.PlatformData == null) continue;
                            var raw = DecompressLandscape(c.PlatformData.CompressedLandscapeData);
                            if (raw == null) continue;
                            int n = c.ComponentSizeQuads + 1;
                            int hoff = FindHeightBlock(raw, n);
                            if (hoff < 0) continue;
                            int baseIdx = vi + 1;
                            for (int j = 0; j < n; j++)
                                for (int i = 0; i < n; i++)
                                {
                                    int h = BitConverter.ToUInt16(raw, hoff + (j * n + i) * 2);
                                    float x = (c.SectionBaseX + i) * 100f;
                                    float z = (c.SectionBaseY + j) * 100f;
                                    float y = (h - 32768f) * 100f / 128f;
                                    sb.Append("v ").Append(x.ToString("F1")).Append(' ').Append(y.ToString("F1")).Append(' ').Append(z.ToString("F1")).Append('\n');
                                    vi++;
                                }
                            for (int j = 0; j < n - 1; j++)
                                for (int i = 0; i < n - 1; i++)
                                {
                                    int a = baseIdx + j * n + i, b = a + 1, cc = a + n, d = cc + 1;
                                    sb.Append("f ").Append(a).Append(' ').Append(cc).Append(' ').Append(b).Append('\n');
                                    sb.Append("f ").Append(b).Append(' ').Append(cc).Append(' ').Append(d).Append('\n');
                                    fi += 2;
                                }
                            comps++;
                        }
                    }
                    if (comps > 0)
                    {
                        var name = Path.GetFileNameWithoutExtension(vf.Path);
                        File.WriteAllText(Path.Combine(lout, name + ".obj"), sb.ToString());
                        done++;
                    }
                }
                catch (Exception ge) { fails++; Console.WriteLine("landgrid fail " + vf.Path + ": " + ge.Message); }
                if (files % 50 == 0) Console.WriteLine($"landgrid {files} done={done} fails={fails}");
            }
            Console.WriteLine($"LANDGRID DONE umaps={files} written={done} fails={fails}");
            return 0;
        }


        if (mode == "worldbatch")
        {
            var bOut = args.Length > 2 ? args[2] : Path.Combine(outDir, "worlds");
            var bFilter = args.Length > 3 ? args[3] : "GameMap/Release/Lake/";
            var bLimit = args.Length > 4 ? int.Parse(args[4]) : 0;
            Directory.CreateDirectory(bOut);
            int seen = 0, ok = 0, fail = 0;
            var bopt = new ExportOptions(meshFormat: EMeshFormat.USD, texturePlatform: ETexturePlatform.DesktopMobile, textureFormat: ETextureFormat.Png, exportMaterials: true, exportMorphTargets: false);
            foreach (var uf in provider.Files.Values)
            {
                if (!uf.Path.EndsWith(".umap", StringComparison.OrdinalIgnoreCase)) continue;
                if (!uf.Path.Contains(bFilter, StringComparison.OrdinalIgnoreCase)) continue;
                if (bLimit > 0 && seen >= bLimit) break;
                seen++;
                var name = Path.GetFileNameWithoutExtension(uf.Path);
                var wdir = Path.Combine(bOut, name);
                if (Directory.Exists(wdir) && Directory.GetFiles(wdir, "*.usda", SearchOption.AllDirectories).Length > 0) { ok++; continue; }
                try
                {
                    if (!provider.TryLoadPackage(uf, out var bp)) { fail++; continue; }
                    var bw = bp.GetExports().OfType<UWorld>().FirstOrDefault();
                    if (bw == null) { fail++; continue; }
                    Directory.CreateDirectory(wdir);
                    var bs = new ExportSession { MaxDegreeOfParallelism = 1 };
                    bs.Add(bw);
                    var res = bs.RunAsync(wdir, bopt).GetAwaiter().GetResult();
                    if (res.Any(r => !r.Success)) fail++; else ok++;
                }
                catch (Exception be) { fail++; Console.WriteLine("worldbatch fail " + name + ": " + be.Message); }
                if (seen % 10 == 0) Console.WriteLine($"worldbatch {seen} ok={ok} fail={fail} last={name}");
            }
            Console.WriteLine($"WORLDBATCH DONE seen={seen} ok={ok} fail={fail}");
            return 0;
        }

        if (mode == "stats")
        {
            var byExt = new ConcurrentDictionary<string, long[]>();
            long total = 0, cnt = 0;
            foreach (var f in provider.Files.Values)
            {
                var ext = f.Extension.ToLowerInvariant();
                var a = byExt.GetOrAdd(ext, _ => new long[2]);
                a[0] += f.Size; a[1]++;
                total += f.Size; cnt++;
            }
            Console.WriteLine($"[*] files={cnt} total uncompressed={total / 1048576.0:F1} MB");
            foreach (var kv in byExt.OrderByDescending(k => k.Value[0]).Take(40))
                Console.WriteLine($"   {kv.Key,-10} {kv.Value[1],8} files  {kv.Value[0] / 1048576.0,10:F1} MB");
            return 0;
        }

        if (mode == "list")
        {
            var outFile = args.Length > 2 ? args[2] : "list.tsv";
            using var w = new StreamWriter(outFile, false, new UTF8Encoding(false));
            w.WriteLine("path\tsize");
            foreach (var f in provider.Files.Values.OrderBy(x => x.Path, StringComparer.Ordinal))
                w.WriteLine($"{f.Path}\t{f.Size}");
            Console.WriteLine($"[*] wrote {provider.Files.Count} entries to {outFile}");
            return 0;
        }

        if (mode == "verify")
        {
            var sample = provider.Files.Values.Where(f => PackageExt.Contains(f.Extension)).OrderBy(_ => Random.Shared.Next()).Take(300).ToArray();
            int ok = 0, fail = 0;
            var errs = new ConcurrentQueue<string>();
            Parallel.ForEach(sample, new ParallelOptions { MaxDegreeOfParallelism = 4 }, f =>
            {
                try
                {
                    if (provider.TryLoadPackage(f, out var pkg) && pkg.ExportMapLength > 0) Interlocked.Increment(ref ok);
                    else Interlocked.Increment(ref fail);
                }
                catch (Exception e) { Interlocked.Increment(ref fail); if (errs.Count < 10) errs.Enqueue(f.Path + ": " + e.Message); }
            });
            Console.WriteLine($"[*] verify: ok={ok} fail={fail} of {sample.Length}");
            foreach (var e in errs) Console.WriteLine("   " + e);
            return 0;
        }

        Directory.CreateDirectory(outDir);
        long written = 0, writtenBytes = 0, errors = 0, skipped = 0;
        var errSamples = new ConcurrentQueue<string>();
        var extStat = new ConcurrentDictionary<string, long[]>();
        var manifest = new ConcurrentDictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var mapping = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var writtenPaths = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
        var flatMode = mode is "extractflat" or "pngflat";

        static string RootOf(string p)
        {
            try { return Path.GetPathRoot(Path.GetFullPath(p)) ?? "C:\\"; } catch { return "C:\\"; }
        }

        void WaitForSpace(long need, string root)
        {
            while (true)
            {
                long free = 0;
                try { free = new DriveInfo(root).AvailableFreeSpace; } catch { }
                if (free > need + (256L << 20)) return;
                Console.WriteLine($"[!] disk low on {root}: free={free / 1073741824.0:F2} GB, need={need / 1073741824.0:F2} GB, waiting 10s ...");
                Thread.Sleep(10000);
            }
        }

        void SaveFile(string path, byte[] data)
        {
            if (!writtenPaths.TryAdd(path, 0))
            {
                Interlocked.Increment(ref skipped);
                return;
            }
            var rel = path.Replace('\\', '/').TrimStart('/');
            if (flatMode)
            {
                var ext = Path.GetExtension(rel).TrimStart('.').ToLowerInvariant();
                if (ext.Length == 0) ext = "noext";
                var dir = Path.Combine(outDir, "." + ext);
                Directory.CreateDirectory(dir);
                var root = RootOf(dir);
                var name = Path.GetFileName(rel);
                var stem = Path.GetFileNameWithoutExtension(name);
                var dotExt = Path.GetExtension(name);
                string finalRel = null;
                for (var i = 0; i < 1000000; )
                {
                    var fn = i == 0 ? name : $"{stem}_{i}{dotExt}";
                    var cand = Path.Combine(dir, fn);
                    try
                    {
                        WaitForSpace(data.Length, root);
                        using var fs = new FileStream(cand, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20);
                        fs.Write(data, 0, data.Length);
                        finalRel = "." + ext + "/" + fn;
                        break;
                    }
                    catch (IOException ex)
                    {
                        var code = ex.HResult & 0xFFFF;
                        if (code is 112 or 39) { WaitForSpace(data.Length, root); continue; }
                        i++;
                    }
                }
                if (finalRel == null) throw new IOException("too many name collisions: " + name);
                Interlocked.Increment(ref written);
                Interlocked.Add(ref writtenBytes, data.Length);
                manifest[finalRel] = data.Length;
                mapping[finalRel] = path;
                var a = extStat.GetOrAdd(ext, _ => new long[2]);
                Interlocked.Add(ref a[0], data.Length);
                Interlocked.Increment(ref a[1]);
                return;
            }
            var full = Path.Combine(outDir, rel.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(full))
            {
                var fi = new FileInfo(full);
                if (fi.Length == data.Length) { Interlocked.Increment(ref skipped); manifest[rel] = data.Length; return; }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, data);
            Interlocked.Increment(ref written);
            Interlocked.Add(ref writtenBytes, data.Length);
            manifest[rel] = data.Length;
            var extN = Path.GetExtension(full).TrimStart('.').ToLowerInvariant();
            var aN = extStat.GetOrAdd(extN, _ => new long[2]);
            Interlocked.Add(ref aN[0], data.Length);
            Interlocked.Increment(ref aN[1]);
        }

        byte[] TryDeAbi(byte[] data, string ext)
        {
            try
            {
                if (ext is "uasset" or "umap" or "upk")
                {
                    if (data.Length >= 8)
                    {
                        var magic = BitConverter.ToUInt32(data, 0);
                        if (magic is 0x04000337 or 0x04000338 or 0x04000339 or 0x0400033A or
                            0x03000337 or 0x03000338 or 0x03000339 or 0x0300033A)
                            return ABIDecryption.AbiDecryptPackageSummary(data);
                    }
                }
                else if (ext == "lua") return ABIDecryption.AbiDecryptLua(data, EGame.GAME_ArenaBreakoutMobile);
                else if (ext == "ini") return ABIDecryption.AbiDecryptIni(data, EGame.GAME_ArenaBreakoutMobile);
            }
            catch (Exception e)
            {
                errSamples.Enqueue($"{ext}:{e.GetType().Name}:{e.Message}");
            }
            return data;
        }

        if (mode is "png" or "pngflat")
        {
            var pngFlat = mode == "pngflat";
            var maxMip = pngFlat && args.Length > 4 && int.TryParse(args[4], out var mm) ? mm : 0;
            var level = pngFlat && args.Length > 5 && int.TryParse(args[5], out var lv) ? lv : 9;
            var limit = pngFlat && args.Length > 6 && int.TryParse(args[6], out var lm) ? lm : 0;
            long maxBytes = !pngFlat && args.Length > 4 && long.TryParse(args[4], out var mb) ? mb : long.MaxValue;
            var filter = !pngFlat && args.Length > 5 ? args[5] : null;
            var opt = new ExportOptions(texturePlatform: ETexturePlatform.DesktopMobile, textureFormat: ETextureFormat.Png,
                exportHdrTexturesAsHdr: true, exportAllTextureMips: false, pngCompressionLevel: level);
            var seen = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
            var cand = provider.Files.Values.Where(f =>
            {
                if (!PackageExt.Contains(f.Extension)) return false;
                if (filter != null && !f.Path.Contains(filter, StringComparison.OrdinalIgnoreCase)) return false;
                var name = f.Name;
                return name.StartsWith("T_", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Texture", StringComparison.OrdinalIgnoreCase) ||
                       f.Path.Contains("/Textures/", StringComparison.OrdinalIgnoreCase);
            }).ToArray();
            if (limit > 0) cand = cand.Take(limit).ToArray();
            Console.WriteLine($"[*] texture candidates: {cand.Length} (maxMip={maxMip} level={level} flat={pngFlat})");
            long ok = 0, fail = 0, proc = 0;
            var po2 = new ParallelOptions { MaxDegreeOfParallelism = threads };
            var last = DateTime.UtcNow;
            Parallel.ForEach(cand, po2, f =>
            {
                try
                {
                    if (!provider.TryLoadPackage(f, out var pkg)) return;
                    var idx = 0;
                    foreach (var export in pkg.GetExports())
                    {
                        if (export is not UTexture tex) continue;
                        CTexture bmp = null;
                        try { bmp = maxMip > 0 ? tex.Decode(maxMip, opt) : tex.Decode(opt); } catch (Exception e) { Interlocked.Increment(ref fail); if (errSamples.Count < 100) errSamples.Enqueue($"{f.Path}:{tex.Name}:decode:{e.Message}"); continue; }
                        if (bmp == null) continue;
                        var bytes = bmp.Encode(opt, out var ext);
                        if (bytes == null || bytes.Length == 0) continue;
                        var hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(bytes));
                        if (!seen.TryAdd(hash, f.Path)) { Interlocked.Increment(ref skipped); continue; }
                        if (writtenBytes + bytes.Length > maxBytes) { Interlocked.Increment(ref skipped); continue; }
                        var dot = f.Path.LastIndexOf('.');
                        var basePath = dot >= 0 ? f.Path[..dot] : f.Path;
                        var suffix = idx == 0 ? "" : "_" + idx;
                        SaveFile($"{basePath}{suffix}.{ext}", bytes);
                        idx++;
                        Interlocked.Increment(ref ok);
                    }
                }
                catch (Exception e)
                {
                    Interlocked.Increment(ref fail);
                    if (errSamples.Count < 100) errSamples.Enqueue($"{f.Path}: {e.GetType().Name}: {e.Message}");
                }
                var n = Interlocked.Increment(ref proc);
                if ((n & 0x3F) == 0 && (DateTime.UtcNow - last).TotalSeconds >= 3)
                {
                    last = DateTime.UtcNow;
                    Console.WriteLine($"    png {n}/{cand.Length} ok={ok} fail={fail} {writtenBytes / 1048576.0:F0}MB");
                }
            });
            Console.WriteLine($"[*] PNG DONE images={ok} dup_or_budget_skipped={skipped} failed={fail} {writtenBytes / 1048576.0:F1}MB (budget {maxBytes / 1048576.0:F0}MB) in {sw.Elapsed.TotalMinutes:F1} min");
            foreach (var s in errSamples.Take(20)) Console.WriteLine("   " + s);
            return 0;
        }

        if (mode is "meshes" or "anims")
        {
            var isAnim = mode == "anims";
            var limit = args.Length > 4 && int.TryParse(args[4], out var lm2) ? lm2 : 0;
            var opt = new ExportOptions(
                meshFormat: isAnim ? EMeshFormat.ActorX : EMeshFormat.Gltf2,
                texturePlatform: ETexturePlatform.DesktopMobile,
                textureFormat: ETextureFormat.Png,
                exportMaterials: false,
                exportMorphTargets: false);
            var packages = provider.Files.Values.Where(f => PackageExt.Contains(f.Extension)).ToArray();
            var markers = isAnim
                ? new[] { "AnimSequence", "AnimMontage" }
                : new[] { "SkeletalMesh" };
            Console.WriteLine($"[*] scanning {packages.Length} uassets for {(isAnim ? "anim" : "skel")} ...");
            var cand = new ConcurrentBag<CUE4Parse.FileProvider.Objects.GameFile>();
            Parallel.ForEach(packages, new ParallelOptions { MaxDegreeOfParallelism = threads }, f =>
            {
                try
                {
                    var data = provider.SaveAsset(f);
                    foreach (var m in markers)
                    {
                        if (data.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(m)) >= 0) { cand.Add(f); break; }
                    }
                }
                catch { }
            });
            var list = cand.ToArray();
            if (limit > 0) list = list.Take(limit).ToArray();
            Console.WriteLine($"[*] {(isAnim ? "anim" : "mesh")} candidates: {list.Length} -> {outDir}");
            long ok2 = 0, fail2 = 0, proc2 = 0;
            var po3 = new ParallelOptions { MaxDegreeOfParallelism = threads };
            var last3 = DateTime.UtcNow;
            Parallel.ForEach(list, po3, f =>
            {
                try
                {
                    if (!provider.TryLoadPackage(f, out var pkg)) return;
                    var session = new ExportSession { MaxDegreeOfParallelism = 1 };
                    var added = 0;
                    foreach (var ex in pkg.GetExports())
                    {
                        if (isAnim)
                        {
                            if (ex is UAnimationAsset) { session.Add(ex); added++; }
                        }
                        else
                        {
                            if (ex is USkinnedAsset) { session.Add(ex); added++; }
                        }
                    }
                    if (added == 0) return;
                    var res = session.RunAsync(outDir, opt).GetAwaiter().GetResult();
                    foreach (var r in res)
                    {
                        if (r.Success) Interlocked.Increment(ref ok2);
                        else { Interlocked.Increment(ref fail2); if (errSamples.Count < 200) errSamples.Enqueue($"{r.ObjectPath}: {r.Error?.GetType().Name}: {r.Error?.Message}"); }
                    }
                }
                catch (Exception e)
                {
                    Interlocked.Increment(ref fail2);
                    if (errSamples.Count < 200) errSamples.Enqueue($"{f.Path}: {e.GetType().Name}: {e.Message}");
                }
                var n = Interlocked.Increment(ref proc2);
                if ((n & 0x1F) == 0 && (DateTime.UtcNow - last3).TotalSeconds >= 2)
                {
                    last3 = DateTime.UtcNow;
                    Console.WriteLine($"    {mode} {n}/{list.Length} ok={ok2} fail={fail2} {sw.Elapsed.TotalMinutes:F1}min");
                }
            });
            Console.WriteLine($"[*] {mode.ToUpper()} DONE exported={ok2} failed_pkgs={fail2} in {sw.Elapsed.TotalMinutes:F1} min");
            foreach (var s in errSamples.Take(20)) Console.WriteLine("   " + s);
            return 0;
        }

        var all = provider.Files.Values.ToArray();
        var primary = all.Where(f => PackageExt.Contains(f.Extension)).ToArray();
        var others = all.Where(f => !PackageExt.Contains(f.Extension) && !PayloadExt.Contains(f.Extension)).ToArray();
        Console.WriteLine($"[*] packages={primary.Length} others={others.Length} -> {outDir}");

        var po = new ParallelOptions { MaxDegreeOfParallelism = threads };
        long processed = 0;
        var lastReport = DateTime.UtcNow;

        Parallel.ForEach(primary, po, f =>
        {
            try
            {
                var dict = provider.SavePackage(f);
                foreach (var kv in dict)
                {
                    var ext = Path.GetExtension(kv.Key).TrimStart('.').ToLowerInvariant();
                    SaveFile(kv.Key, TryDeAbi(kv.Value, ext));
                }
            }
            catch (Exception e)
            {
                Interlocked.Increment(ref errors);
                if (errSamples.Count < 300) errSamples.Enqueue($"{f.Path}: {e.GetType().Name}: {e.Message}");
            }
            var n = Interlocked.Increment(ref processed);
            if ((n & 0x7F) == 0 && (DateTime.UtcNow - lastReport).TotalSeconds >= 3)
            {
                lastReport = DateTime.UtcNow;
                Console.WriteLine($"    pkg {n}/{primary.Length} written={written} skip={skipped} err={errors} {writtenBytes / 1048576.0:F0}MB");
            }
        });

        processed = 0;
        Parallel.ForEach(others, po, f =>
        {
            try
            {
                var data = provider.SaveAsset(f);
                SaveFile(f.Path, TryDeAbi(data, f.Extension));
            }
            catch (Exception e)
            {
                Interlocked.Increment(ref errors);
                if (errSamples.Count < 300) errSamples.Enqueue($"{f.Path}: {e.GetType().Name}: {e.Message}");
            }
            var n = Interlocked.Increment(ref processed);
            if ((n & 0x1FF) == 0)
                Console.WriteLine($"    other {n}/{others.Length} written={written} skip={skipped} err={errors} {writtenBytes / 1048576.0:F0}MB");
        });

        // fallback: payload files (uexp/ubulk/uptnl) whose package was not found, so they were never pulled in by SavePackage
        var payloads = all.Where(f => PayloadExt.Contains(f.Extension)).ToArray();
        processed = 0;
        Parallel.ForEach(payloads, po, f =>
        {
            try
            {
                SaveFile(f.Path, provider.SaveAsset(f));
            }
            catch (Exception e)
            {
                Interlocked.Increment(ref errors);
                if (errSamples.Count < 300) errSamples.Enqueue($"{f.Path}: {e.GetType().Name}: {e.Message}");
            }
            var n = Interlocked.Increment(ref processed);
            if ((n & 0x3FF) == 0)
                Console.WriteLine($"    payload {n}/{payloads.Length} written={written} skip={skipped} err={errors} {writtenBytes / 1048576.0:F0}MB");
        });

        Console.WriteLine($"[*] DONE written={written} skipped={skipped} errors={errors} bytes={writtenBytes / 1048576.0:F1}MB in {sw.Elapsed.TotalMinutes:F1} min");
        foreach (var kv in extStat.OrderByDescending(k => k.Value[1]).Take(30))
            Console.WriteLine($"   {kv.Key,-10} {kv.Value[1],8} files  {kv.Value[0] / 1048576.0,10:F1} MB");

        try
        {
            using var w = new StreamWriter(Path.Combine(outDir, "_manifest.tsv"), false, new UTF8Encoding(false));
            w.WriteLine("path\tsize");
            foreach (var kv in manifest.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
                w.WriteLine($"{kv.Key}\t{kv.Value}");
        }
        catch (Exception e) { Console.WriteLine("[!] manifest: " + e.Message); }

        if (flatMode && !mapping.IsEmpty)
        {
            try
            {
                using var w2 = new StreamWriter(Path.Combine(outDir, "_map.tsv"), false, new UTF8Encoding(false));
                w2.WriteLine("file\toriginal_path");
                foreach (var kv in mapping.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
                    w2.WriteLine($"{kv.Key}\t{kv.Value}");
            }
            catch (Exception e) { Console.WriteLine("[!] map: " + e.Message); }
        }

        if (!errSamples.IsEmpty)
        {
            Console.WriteLine("[!] error samples:");
            foreach (var s in errSamples.Take(40)) Console.WriteLine("   " + s);
        }
        return 0;
    }
}













