using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Media.Media3D;
using HelixToolkit.SharpDX.Core;
using HelixToolkit.Wpf.SharpDX;
using WolvenKit.App.Helpers;
using WolvenKit.App.Models;
using WolvenKit.App.Services;
using WolvenKit.RED4.Archive.Buffer;
using WolvenKit.RED4.Types;
using MeshGeometry3D = HelixToolkit.SharpDX.Core.MeshGeometry3D;

namespace WolvenKit.App.ViewModels.Documents;

/// <summary>
/// Static decals of a sector (worldStaticDecalNode): drawn as their decal, a textured plane through the middle of the
/// projection box, as the Blender add-on's plane mode does. Not baked into the surfaces under them yet: a decal whose
/// surface is above or below the middle of its box shows floating or hidden.
/// </summary>
public partial class RDTMeshViewModel
{
    /// <summary>A decal with no diffuse texture found: a faint magenta plane, so its place still shows.</summary>
    private static readonly SharpDX.Color4 s_decalFallbackColor = new(1f, 0f, 1f, 0.35f);

    /// <summary>One plane for all decals: game space X/Y from -0.5 to 0.5 at Z 0, in preview axes.</summary>
    private static MeshGeometry3D? s_decalPlane;

    private static MeshGeometry3D DecalPlane(bool horizontalFlip, bool verticalFlip)
    {
        // game (x, y, z) -> preview (x, z, -y); texture V runs down from the top of the image
        static SharpDX.Vector3 Preview(float x, float y) => new(x, 0f, -y);

        var positions = new Vector3Collection
        {
            Preview(-0.5f, -0.5f), Preview(0.5f, -0.5f), Preview(0.5f, 0.5f), Preview(-0.5f, 0.5f),
        };

        var uvs = new Vector2Collection();
        foreach (var (x, y) in new[] { (-0.5f, -0.5f), (0.5f, -0.5f), (0.5f, 0.5f), (-0.5f, 0.5f) })
        {
            var u = x + 0.5f;
            var v = y + 0.5f;
            if (horizontalFlip)
            {
                u = 1f - u;
            }

            if (verticalFlip)
            {
                v = 1f - v;
            }

            uvs.Add(new SharpDX.Vector2(u, 1f - v));
        }

        var normal = new SharpDX.Vector3(0f, 1f, 0f);
        return new MeshGeometry3D
        {
            Positions = positions,
            TextureCoordinates = uvs,
            Normals = new Vector3Collection { normal, normal, normal, normal },
            Indices = new IntCollection { 0, 2, 1, 0, 3, 2 },
        };
    }

    private void AddSectorDecal(List<Element3D> groups, string name, string typeStr, ulong handleIndex, string indexStr,
        worldNodeDataBuffer buffer, IReadOnlyList<ICompiledNodeInstanceSetupInfo> transforms, worldStaticDecalNode node)
    {
        bool horizontal = node.HorizontalFlip, vertical = node.VerticalFlip;
        var flipped = horizontal || vertical;
        var geometry = flipped ? DecalPlane(horizontal, vertical) : s_decalPlane ??= DecalPlane(false, false);

        var look = DecalLook(node.Material.DepotPath);
        var scale = node.DiffuseColorScale;
        var alpha = Math.Clamp((float)node.Alpha * look.Alpha, 0f, 1f);
        var color = look.Texture == ResourcePath.Empty
            ? s_decalFallbackColor
            : new SharpDX.Color4(look.Color.Red * (float)scale.Red, look.Color.Green * (float)scale.Green,
                look.Color.Blue * (float)scale.Blue, alpha);

        // one material per decal look, shared by its instances
        var materialName = $"sectordecal_{node.Material.DepotPath.GetRedHash():x16}_{color.GetHashCode():x8}";
        var material = SetupPBRMaterial(materialName);
        material.AlbedoColor = color;
        material.RoughnessFactor = 1f;
        material.MetallicFactor = 0f;
        if (look.Texture != ResourcePath.Empty)
        {
            LoadSectorDecalTexture(material, look.Texture);
        }

        var group = new MeshComponent()
        {
            Name = name,
            Text = name,
            WorldNodeIndex = $"{handleIndex}",
            WorldNodeType = typeStr,
            WorldNodeDataIndices = indexStr,
        };

        // node -> instance -> plane, as for meshes: a click on the plane picks the node (its grandparent)
        for (var i = 0; i < transforms.Count; i++)
        {
            var info = transforms[i];
            var instance = new MeshComponent()
            {
                Name = name + $"_instance_{i:D2}",
                Text = name + $"_instance_{i:D2}",
                DepotPath = node.Material.DepotPath,
                Transform = new MatrixTransform3D(SectorNodeMatrix(info)),
            };
            instance.Children.Add(new SubmeshComponent()
            {
                Name = name + "_decal",
                Text = name + "_decal",
                MaterialName = node.Material.DepotPath.GetResolvedText() ?? "decal",
                Geometry = geometry,
                Material = material,
                IsTransparent = true,
                CullMode = SharpDX.Direct3D11.CullMode.None,
            });
            group.Children.Add(instance);
            RegisterSectorPlacement(instance, buffer.IndexOf(info));
        }

        if (group.WorldNodeIndex == SelectedNodeIndex)
        {
            SelectedItem = group;
        }

        groups.Add(group);
    }

    /// <summary>What a decal material shows: its diffuse texture, color and alpha, from the .mi and the ones it is based on.</summary>
    private (ResourcePath Texture, (float Red, float Green, float Blue) Color, float Alpha) DecalLook(ResourcePath materialPath)
    {
        ResourcePath texture = ResourcePath.Empty;
        (float, float, float)? color = null;
        float? alpha = null;

        var current = materialPath == ResourcePath.Empty ? null : GetProjectOrDepotFile(materialPath)?.RootChunk as CMaterialInstance;
        var visited = new HashSet<ResourcePath> { materialPath };
        for (var depth = 0; current != null && depth < 8; depth++)
        {
            foreach (var pair in current.Values)
            {
                switch (pair.Key.GetResolvedText())
                {
                    case "DiffuseTexture" or "BaseColor" or "Diffuse" when texture == ResourcePath.Empty &&
                        pair.Value is IRedRef { DepotPath: var path } && path != ResourcePath.Empty:
                        texture = path;
                        break;
                    case "DiffuseColor" when color == null && pair.Value is CColor c:
                        color = ((byte)c.Red / 255f, (byte)c.Green / 255f, (byte)c.Blue / 255f);
                        break;
                    case "DiffuseAlpha" when alpha == null:
                        alpha = ReadFloat(pair.Value);
                        break;
                }
            }

            var next = current.BaseMaterial.DepotPath;
            current = next == ResourcePath.Empty || !visited.Add(next)
                ? null
                : GetProjectOrDepotFile(next)?.RootChunk as CMaterialInstance;
        }

        return (texture, color ?? (1f, 1f, 1f), alpha ?? 1f);
    }

    /// <summary>The decal's diffuse texture, read in the background and put on its material when ready.</summary>
    private void LoadSectorDecalTexture(PBRMaterial material, ResourcePath texture)
    {
        var png = Path.Combine(ISettingsManager.GetTemp_OBJPath(), $"sectordecal_{texture.GetRedHash():x16}_d.png");
        if (File.Exists(png))
        {
            ShowDecalTexture(material, png);
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                using var bmp = await LoadTextureAsBitmap(texture);
                if (bmp == null)
                {
                    return;
                }

                bmp.Save(png, ImageFormat.Png);
                DispatcherHelper.RunOnMainThread(() => ShowDecalTexture(material, png));
            }
            catch (Exception ex)
            {
                _loggerService.Warning($"Sector decal: texture {texture.GetResolvedText() ?? texture.ToString()} not shown: {ex.Message}");
            }
        });
    }

    private void ShowDecalTexture(PBRMaterial material, string png)
    {
        material.AlbedoMap = GetOrCreateTexture(png);
        material.RenderAlbedoMap = true;
    }
}
