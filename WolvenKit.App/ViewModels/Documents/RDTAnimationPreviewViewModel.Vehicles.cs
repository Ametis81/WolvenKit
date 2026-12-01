using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using appearanceAppearanceResource = WolvenKit.RED4.Types.appearanceAppearanceResource;
using ArchiveManagerScope = WolvenKit.Common.ArchiveManagerScope;
using entSkinnedMeshComponent = WolvenKit.RED4.Types.entSkinnedMeshComponent;
using RedPackage = WolvenKit.RED4.Archive.Buffer.RedPackage;

namespace WolvenKit.App.ViewModels.Documents;

/// <summary>
/// Vehicles' animations (doors, engines, guns, wheels...): their meshes are skinned to the vehicle's rig like a body, so
/// the same skinning shows them. The bodies are the appearances of the vehicle's .app files: for its own rig
/// (base\vehicles\special\av_zetatech_atlus\rig\..rig), the ones in base\vehicles\appearances named after it
/// (special\zetatech_atlus.app, zetatech_bombus__basic.app for av_zetatech_bombus) or in its own folder. A shared rig
/// (base_rig\..) has no vehicle of its own: its meshes are entered under Parts.
/// </summary>
public partial class RDTAnimationPreviewViewModel
{
    private const string VehiclesFolder = @"base\vehicles\";
    private const string VehicleAppearancesFolder = @"base\vehicles\appearances\";

    /// <summary>.app files read at most for one vehicle (each appearance is a body).</summary>
    private const int MaxVehicleApps = 4;

    /// <summary>Mesh names off at first on a vehicle: overlays and helpers that would cover the body in the preview.</summary>
    private static readonly string[] s_vehicleExtras = ["decal", "sticker", "light", "siren", "proxy", "shadow", "cutout", "_fx", "fx_"];

    /// <summary>A vehicle's rig: no deformation rig nor muscles.</summary>
    [ObservableProperty] private bool _isVehicle;

    private static bool IsVehicleRig(string? rigPath) =>
        rigPath?.StartsWith(VehiclesFolder, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>The vehicle of its own rig (base\vehicles\..\&lt;vehicle&gt;\rig\..rig -> base\vehicles\..\&lt;vehicle&gt;), else null.</summary>
    private static string? VehicleFolderOf(string rigPath)
    {
        var rigFolder = Path.GetDirectoryName(rigPath);
        return rigFolder is not null && Path.GetFileName(rigFolder).Equals("rig", StringComparison.OrdinalIgnoreCase)
            ? Path.GetDirectoryName(rigFolder)
            : null;
    }

    /// <summary>A part off at first: the flat feet variants, a vehicle's decals, lights, proxies...</summary>
    private static bool IsOptionalPart(string path)
    {
        if (s_optionalParts.Contains(path))
        {
            return true;
        }

        if (!path.StartsWith(VehiclesFolder, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var name = Path.GetFileNameWithoutExtension(path);
        return s_vehicleExtras.Any(e => name.Contains(e, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The vehicle's appearances as bodies (searched in the background, read here like every file).</summary>
    private async Task SetVehicleBodyAsync(string rigPath)
    {
        var folder = VehicleFolderOf(rigPath);
        var appPaths = new List<string>();
        if (folder is not null)
        {
            BodyStatus = "Looking for the vehicle's appearances...";
            try
            {
                appPaths = await Task.Run(() => VehicleAppPaths(folder));
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex);
            }
        }

        if (_disposed || _rigPath != rigPath || _body is not null)
        {
            return;
        }

        BodyPreset[] presets;
        try
        {
            presets = VehiclePresets(appPaths);
        }
        catch (Exception ex)
        {
            _loggerService.Error(ex);
            presets = [];
        }

        ApplyPresets(presets);
    }

    /// <summary>
    /// The vehicle's .app files (game, mods): in base\vehicles\appearances, the ones named after it (the vehicle's name
    /// without its type prefix, up to "__": av_zetatech_atlus -> zetatech_atlus.app, zetatech_atlus__basic.app), then
    /// the ones in its own folder.
    /// </summary>
    private List<string> VehicleAppPaths(string folder)
    {
        var prefix = folder.TrimEnd('\\') + @"\";
        var vehicle = Path.GetFileName(folder.TrimEnd('\\'));

        var named = AppsIn(VehicleAppearancesFolder)
            .Where(n => IsNamedAfter(vehicle, n))
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase);
        var own = AppsIn(prefix).OrderBy(n => n, StringComparer.OrdinalIgnoreCase);
        return named.Concat(own)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxVehicleApps)
            .ToList();

        IEnumerable<string> AppsIn(string path) =>
            _archiveManager.Search(path.ToLowerInvariant(), ArchiveManagerScope.Everywhere)
                .Select(f => f.FileName)
                .Where(n => n.StartsWith(path, StringComparison.OrdinalIgnoreCase) &&
                            n.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>zetatech_atlus.app or zetatech_atlus__basic.app for av_zetatech_atlus (the name, or its end after "_").</summary>
    private static bool IsNamedAfter(string vehicle, string appPath)
    {
        var name = Path.GetFileNameWithoutExtension(appPath);
        var cut = name.IndexOf("__", StringComparison.Ordinal);
        if (cut > 0)
        {
            name = name[..cut];
        }

        return name.Length > 0 &&
               (vehicle.Equals(name, StringComparison.OrdinalIgnoreCase) ||
                vehicle.EndsWith("_" + name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// One body per appearance: its skinned meshes (entSkinnedMeshComponent, entPhysicalSkinnedMeshComponent). The
    /// appearance named "default" first.
    /// </summary>
    private BodyPreset[] VehiclePresets(IReadOnlyList<string> appPaths)
    {
        var presets = new List<BodyPreset>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var appPath in appPaths)
        {
            if (Parent.GetFileFromDepotPathOrCache(appPath)?.RootChunk is not appearanceAppearanceResource app)
            {
                continue;
            }

            foreach (var handle in app.Appearances)
            {
                if (handle.Chunk is not { } definition || definition.CompiledData?.Data is not RedPackage package)
                {
                    continue;
                }

                var meshes = package.Chunks
                    .OfType<entSkinnedMeshComponent>()
                    .Select(c => c.Mesh.DepotPath.GetResolvedText())
                    .OfType<string>()
                    .Where(p => p.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                var preset = new BodyPreset(
                    appPaths.Count > 1
                        ? $"{Path.GetFileNameWithoutExtension(appPath)}: {definition.Name.GetResolvedText()}"
                        : definition.Name.GetResolvedText() ?? "?",
                    meshes);

                // the same meshes as another appearance: one entry is enough
                if (meshes.Length > 0 && seen.Add(preset.Paths))
                {
                    presets.Add(preset);
                }
            }
        }

        return
        [
            .. presets.Where(p => p.Name.EndsWith("default", StringComparison.OrdinalIgnoreCase)),
            .. presets.Where(p => !p.Name.EndsWith("default", StringComparison.OrdinalIgnoreCase)),
        ];
    }
}
