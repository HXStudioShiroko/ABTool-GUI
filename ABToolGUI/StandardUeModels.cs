#nullable enable

using CUE4Parse_Conversion.Options;
using CUE4Parse.UE4.Assets.Exports.Texture;

namespace ABToolGui;

internal sealed class AesKeyRow
{
    public string GuidText { get; set; } = string.Empty;
    public string KeyHex { get; set; } = string.Empty;
}

internal sealed class StandardUeSettings
{
    public string InputDirectory { get; set; } = string.Empty;
    public string OutputDirectory { get; set; } = string.Empty;
    public string GameProfile { get; set; } = "GAME_UE5_4";
    public bool Recursive { get; set; } = true;
    public string? UsmapPath { get; set; }
    public string NativeDirectory { get; set; } = AppContext.BaseDirectory;
    public List<AesKeyRow> Keys { get; set; } = new();
    public ETexturePlatform TexturePlatform { get; set; } = ETexturePlatform.DesktopMobile;
    public ETextureFormat TextureFormat { get; set; } = ETextureFormat.Png;
    public EMeshFormat MeshFormat { get; set; } = EMeshFormat.Gltf2;
    public ENaniteMeshFormat NaniteFormat { get; set; } = ENaniteMeshFormat.NoNanite;
    public bool ExportMaterials { get; set; } = true;
    public bool ExportMorphTargets { get; set; } = true;
    public bool ExportAllTextureMips { get; set; }
    public int Threads { get; set; } = 4;
}
