using WolvenKit.Common;
using WolvenKit.RED4.Types;

namespace WolvenKit.RED4.CR2W;

/// <summary>One active lookup table per preview. Reload after archive or mod changes.</summary>
public sealed class ColorLutService(IArchiveManager archives)
{
    public const string DefaultPath = @"base\weather\24h_basic\luts\cp2077_gen_lut_nge_v017.xbm";

    private readonly object _gate = new();
    private (ResourcePath Path, bool Mods, ColorLut3D Table)? _active;

    public ColorLut3D? Load(ResourcePath path, bool includeMods = true, bool reload = false)
    {
        lock (_gate)
        {
            if (!reload && _active is { } cached && cached.Path.Equals(path) && cached.Mods == includeMods)
            {
                return cached.Table;
            }

            _active = null;
            if (archives.GetCR2WFile(path, includeMods, includeProject: false)?.RootChunk is not CBitmapTexture texture)
            {
                return null;
            }

            var table = ColorLut3D.FromTexture(texture);
            _active = (path, includeMods, table);
            return table;
        }
    }
}
