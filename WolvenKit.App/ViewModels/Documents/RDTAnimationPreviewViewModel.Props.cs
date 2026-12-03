using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using WolvenKit.RED4.Types;
using NMatrix = System.Numerics.Matrix4x4;
using NQuaternion = System.Numerics.Quaternion;
using NVector3 = System.Numerics.Vector3;

namespace WolvenKit.App.ViewModels.Documents;

/// <summary>
/// Props held or carried in the animation (a weapon, a bottle, a phone...), entered as "path @ bone rot X Y Z pos X Y Z".
/// The path is a mesh, or a prop's .ent: its meshes where its components put them (its slots, on its own rig's bones at
/// rest). The prop's root goes on the bone, as a scene attaches a prop to a performer's slot (AttachPropToPerformer:
/// WeaponRight / WeaponLeft, the slot on the bone of the same name); rot (degrees) and pos (meters) are a custom offset in
/// the game's axes, as the scene's customOffsetRot / customOffsetPos. Without a bone, the right hand's weapon slot.
/// Kept for the other animations and bodies of the tab.
/// </summary>
public partial class RDTAnimationPreviewViewModel
{
    /// <summary>The bones a prop goes on without one entered, the first the rig has.</summary>
    private static readonly string[] s_propBones = ["WeaponRight", "RightHand", "r_hand", "Hand_R"];

    /// <summary>"path @ bone rot X Y Z pos X Y Z; path; ..."</summary>
    [ObservableProperty] private string _propMeshes = "";

    partial void OnPropMeshesChanged(string value) => _ = BuildBodyAsync();

    /// <summary>The entered props' meshes, placed on their bones, and the entries that could not be used.</summary>
    private (List<(CMesh Mesh, bool IsFeet, (int Joint, NMatrix Local)[] Placements)> Props, List<string> Missing)
        PropMeshesFor(IReadOnlyDictionary<string, int> jointIndices)
    {
        var props = new List<(CMesh, bool, (int, NMatrix)[])>();
        var missing = new List<string>();
        var defaultBone = s_propBones.FirstOrDefault(jointIndices.ContainsKey);

        foreach (var entry in PropMeshes.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!TryParseProp(entry, defaultBone, out var path, out var bone, out var offset))
            {
                missing.Add($"{entry} (rot / pos take three numbers)");
                continue;
            }

            if (path.Length == 0)
            {
                continue;
            }

            var name = System.IO.Path.GetFileName(path);
            if (bone is null || !jointIndices.TryGetValue(bone, out var joint))
            {
                missing.Add($"{name} (no bone {bone ?? "for it"})");
                continue;
            }

            if (path.EndsWith(".ent", StringComparison.OrdinalIgnoreCase))
            {
                var placed = PropEntityMeshes(path);
                if (placed.Count == 0)
                {
                    missing.Add($"{name} (no meshes found in it)");
                }

                foreach (var (mesh, locals) in placed)
                {
                    props.Add((mesh, false, locals.Select(l => (joint, l * offset)).ToArray()));
                }

                continue;
            }

            if (FindMesh(path).Mesh is not { } single)
            {
                missing.Add(name);
                continue;
            }

            props.Add((single, false, [(joint, offset)]));
        }

        return (props, missing);
    }

    /// <summary>"path @ bone rot X Y Z pos X Y Z" (all but the path optional); false for a malformed rot / pos.</summary>
    private static bool TryParseProp(string entry, string? defaultBone, out string path, out string? bone, out NMatrix offset)
    {
        offset = NMatrix.Identity;

        // the path, then the rest: after '@', or from " rot " / " pos " when no bone is written
        var at = entry.LastIndexOf('@');
        string head;
        string tail;
        if (at >= 0)
        {
            head = entry[..at];
            tail = entry[(at + 1)..];
        }
        else
        {
            var start = new[] { " rot ", " pos " }
                .Select(k => entry.IndexOf(k, StringComparison.OrdinalIgnoreCase))
                .Where(i => i >= 0)
                .DefaultIfEmpty(entry.Length)
                .Min();
            head = entry[..start];
            tail = entry[start..];
        }

        path = head.Trim().Trim('"');
        var tokens = tail.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var index = 0;
        bone = defaultBone;
        if (tokens.Length > 0 && !IsKeyword(tokens[0]))
        {
            bone = tokens[0];
            index = 1;
        }

        var rotation = NVector3.Zero;
        var position = NVector3.Zero;
        while (index < tokens.Length)
        {
            if (!IsKeyword(tokens[index]) || index + 3 >= tokens.Length ||
                !TryNumber(tokens[index + 1], out var x) || !TryNumber(tokens[index + 2], out var y) ||
                !TryNumber(tokens[index + 3], out var z))
            {
                return false;
            }

            if (tokens[index].Equals("rot", StringComparison.OrdinalIgnoreCase))
            {
                rotation = new NVector3(x, y, z);
            }
            else
            {
                position = new NVector3(x, y, z);
            }

            index += 4;
        }

        // the game's X / Y / Z axes are the preview's X / -Z / Y; turned about X, then Y, then Z
        const float toRadians = MathF.PI / 180f;
        var turn = NQuaternion.CreateFromAxisAngle(NVector3.UnitX, rotation.X * toRadians) *
                   NQuaternion.CreateFromAxisAngle(-NVector3.UnitZ, rotation.Y * toRadians) *
                   NQuaternion.CreateFromAxisAngle(NVector3.UnitY, rotation.Z * toRadians);
        offset = NMatrix.CreateFromQuaternion(NQuaternion.Normalize(turn)) *
                 NMatrix.CreateTranslation(position.X, position.Z, -position.Y);
        return true;

        static bool IsKeyword(string token) =>
            token.Equals("rot", StringComparison.OrdinalIgnoreCase) || token.Equals("pos", StringComparison.OrdinalIgnoreCase);

        static bool TryNumber(string token, out float value) =>
            float.TryParse(token.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>A prop .ent's meshes, each where its components put it relative to the entity's root.</summary>
    private List<(CMesh Mesh, NMatrix[] Locals)> PropEntityMeshes(string entityPath)
    {
        var result = new List<(CMesh, NMatrix[])>();
        if (ReadEntity(entityPath) is not { } entity)
        {
            return result;
        }

        // its own components, and its default appearance's (an item's mesh is in its .app)
        var components = EntityComponents(entity);
        components.AddRange(DefaultAppearanceComponents(entity));
        var rest = new Dictionary<string, NMatrix>(StringComparer.OrdinalIgnoreCase);
        foreach (var animated in components.OfType<entAnimatedComponent>())
        {
            if (Parent.GetFileFromDepotPathOrCache(animated.Rig.DepotPath)?.RootChunk is animRig rig)
            {
                AddRestBones(rig, rest);
            }
        }

        var (meshes, placements) = AppearanceMeshes(components, EntitySlotComponents(entity), [], rest);
        foreach (var path in meshes)
        {
            if (FindMesh(path).Mesh is { } mesh)
            {
                result.Add((mesh, placements.TryGetValue(path, out var at)
                    ? at.Select(p => p.Local).ToArray()
                    : [NMatrix.Identity]));
            }
        }

        return result;
    }

    /// <summary>The components of the entity's default appearance (else its first one), from its .app.</summary>
    private List<entIComponent> DefaultAppearanceComponents(entEntityTemplate entity)
    {
        var wanted = entity.DefaultAppearance.GetResolvedText();
        var appearance = entity.Appearances.FirstOrDefault(a => a.Name.GetResolvedText() == wanted) ??
                         entity.Appearances.FirstOrDefault();
        if (appearance is null ||
            Parent.GetFileFromDepotPathOrCache(appearance.AppearanceResource.DepotPath)?.RootChunk is not appearanceAppearanceResource app)
        {
            return [];
        }

        var name = appearance.AppearanceName.GetResolvedText();
        var definition = app.Appearances.Select(h => h.Chunk).OfType<appearanceAppearanceDefinition>()
                             .FirstOrDefault(d => d.Name.GetResolvedText() == name) ??
                         app.Appearances.Select(h => h.Chunk).OfType<appearanceAppearanceDefinition>().FirstOrDefault();
        return definition is null
            ? []
            : AppearanceComponents(definition, new Dictionary<string, List<entIComponent>>(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// When the clip's workspot item events (animAnimEvent_WorkspotItem) equip or unequip an item: the props are shown
    /// only while held.
    /// </summary>
    private static IReadOnlyList<(double Time, bool Held)> PropChangesOf(animEventsContainer? container)
    {
        if (container is null)
        {
            return [];
        }

        var changes = new List<(double, bool)>();
        foreach (var item in container.Events.Select(h => h.Chunk).OfType<animAnimEvent_WorkspotItem>())
        {
            var time = (uint)item.StartFrame / FramesPerSecond;
            foreach (var action in item.Actions.Select(h => h.Chunk))
            {
                bool? held = action switch
                {
                    workEquipPropToSlotAction or workEquipItemToSlotAction or workEquipInventoryWeaponAction => true,
                    workUnequipPropAction or workUnequipItemAction or workUnequipFromSlotAction => false,
                    _ => null,
                };
                if (held is { } h)
                {
                    changes.Add((time, h));
                }
            }
        }

        return [.. changes.OrderBy(c => c.Item1)];
    }

    /// <summary>
    /// Whether the props are held at the time: as the last equip / unequip before it says; before the first one, the
    /// opposite of it (held until an unequip, not held until an equip); always without such events.
    /// </summary>
    private bool PropsHeldAt(double time)
    {
        if (SelectedClip is not { PropChanges: { Count: > 0 } changes })
        {
            return true;
        }

        var held = !changes[0].Held;
        foreach (var (at, isHeld) in changes)
        {
            if (at > time + 1e-6)
            {
                break;
            }

            held = isHeld;
        }

        return held;
    }

    /// <summary>Where a rig's bones are at rest, relative to its root, in the preview's axes.</summary>
    private static void AddRestBones(animRig rig, Dictionary<string, NMatrix> rest)
    {
        var world = new NMatrix[rig.BoneTransforms.Count];
        for (var i = 0; i < world.Length; i++)
        {
            var t = rig.BoneTransforms[i];
            var q = new NQuaternion(t.Rotation.I, t.Rotation.K, -t.Rotation.J, t.Rotation.R);
            q = q.LengthSquared() > 1e-8f ? NQuaternion.Normalize(q) : NQuaternion.Identity;
            var local = NMatrix.CreateFromQuaternion(q) *
                        NMatrix.CreateTranslation(t.Translation.X, t.Translation.Z, -t.Translation.Y);
            var parent = i < rig.BoneParentIndexes.Count ? (int)rig.BoneParentIndexes[i] : -1;
            world[i] = parent >= 0 && parent < i ? local * world[parent] : local;
            if (i < rig.BoneNames.Count && rig.BoneNames[i].GetResolvedText() is { Length: > 0 } name)
            {
                rest.TryAdd(name, world[i]);
            }
        }
    }
}
