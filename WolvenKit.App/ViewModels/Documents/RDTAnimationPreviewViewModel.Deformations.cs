using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using animAnimGraph = WolvenKit.RED4.Types.animAnimGraph;
using animAnimNode_Base = WolvenKit.RED4.Types.animAnimNode_Base;
using animAnimNode_OnePoseInput = WolvenKit.RED4.Types.animAnimNode_OnePoseInput;
using animAnimNode_Output = WolvenKit.RED4.Types.animAnimNode_Output;
using animAnimNode_StackTransformsExtender = WolvenKit.RED4.Types.animAnimNode_StackTransformsExtender;
using animPoseLink = WolvenKit.RED4.Types.animPoseLink;
using QsTransform = WolvenKit.RED4.Types.QsTransform;

namespace WolvenKit.App.ViewModels.Documents;

/// <summary>
/// The deformation graph: how the game moves the muscle, roll and corrective bones from the animated skeleton (the
/// entity's "deformations" component, &lt;rig&gt;_deformations.animgraph next to &lt;rig&gt;_deformations.rig).
/// </summary>
public partial class RDTAnimationPreviewViewModel
{
    private DeformationGraph? _deformationGraph;
    private string? _deformationGraphPath;

    /// <summary>
    /// The deformation graph beside the rig's deformation rig (for the player rigs woman_base's / man_base's, which
    /// player_wa_tpp.ent uses too); read once per path. Null without one.
    /// </summary>
    private DeformationGraph? LoadDeformationGraph(DeformationRig rig)
    {
        foreach (var (folder, rigName, subfolders) in DeformationSources())
        {
            if (folder.Equals(PlayerRigs, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var subfolder in subfolders)
            {
                var path = Path.Combine(folder, subfolder, rigName + "_deformations.animgraph");
                if (path == _deformationGraphPath)
                {
                    return _deformationGraph;
                }

                try
                {
                    if (Parent.GetFileFromDepotPathOrCache(path)?.RootChunk is not animAnimGraph graph)
                    {
                        continue;
                    }

                    _deformationGraphPath = path;
                    _deformationGraph = DeformationGraph.Read(graph, rig.Parents.Keys.Concat(rig.Parents.Values));
                    return _deformationGraph;
                }
                catch (Exception ex)
                {
                    _loggerService.Error(ex);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// A deformation graph's nodes in the order the game runs them, and the transforms it adds to the skeleton.
    /// The graph is one chain of nodes (each one's input is the pose the one before made), from the output back.
    /// </summary>
    internal sealed class DeformationGraph
    {
        /// <summary>The nodes, first to last.</summary>
        public List<animAnimNode_Base> Nodes { get; } = [];

        /// <summary>
        /// The transforms the graph adds (StackTransformsExtender: aim, start / end and other helper points that the
        /// rig does not have), with their parent and their pose relative to it.
        /// </summary>
        public List<(string Name, string Parent, QsTransform Local)> AddedTransforms { get; } = [];

        /// <summary>Added transforms whose parent is neither a rig bone nor added before them.</summary>
        public List<string> UnresolvedParents { get; } = [];

        /// <summary>Whether the chain ended at a node without an input pose before the start of the graph.</summary>
        public bool IsComplete { get; private set; }

        public string Summary
        {
            get
            {
                var counts = Nodes
                    .GroupBy(n => n.GetType().Name.Replace("animAnimNode_", ""))
                    .OrderByDescending(g => g.Count())
                    .Select(g => $"{g.Key} {g.Count()}");
                var summary = $"Deformation graph: {Nodes.Count} nodes ({string.Join(", ", counts)}), " +
                              $"{AddedTransforms.Count} added transforms";
                if (UnresolvedParents.Count > 0)
                {
                    summary += $", {UnresolvedParents.Count} without a known parent";
                }

                return IsComplete ? summary : summary + " · the chain of nodes breaks off";
            }
        }

        /// <summary>
        /// The node's input pose: most nodes have it from animAnimNode_OnePoseInput, the end nodes of segments
        /// (SkipPerformanceModeEnd, LODEnd, ...) declare their own inputLink.
        /// </summary>
        private static animAnimNode_Base? InputOf(animAnimNode_Base node) =>
            node is animAnimNode_OnePoseInput withInput
                ? withInput.InputLink?.Node.Chunk
                : (node.GetType().GetProperty("InputLink")?.GetValue(node) as animPoseLink)?.Node.Chunk;

        public static DeformationGraph Read(animAnimGraph graph, IEnumerable<string> rigBones)
        {
            var result = new DeformationGraph();
            var root = graph.RootNode.Chunk;
            var output = root?.Nodes.Select(h => h.Chunk).OfType<animAnimNode_Output>().FirstOrDefault();

            // from the output back to the first node: each node's input pose
            var seen = new HashSet<animAnimNode_Base>(ReferenceEqualityComparer.Instance);
            var node = output?.Node?.Node.Chunk;
            while (node is not null && seen.Add(node))
            {
                result.Nodes.Add(node);
                node = InputOf(node);
            }

            // the first node is the reference pose; the chain breaking off before it would leave nodes out
            result.IsComplete = result.Nodes.Count > 0 &&
                                result.Nodes[^1].GetType().Name == "animAnimNode_ReferencePoseTerminator";

            result.Nodes.Reverse();
            if (output is not null)
            {
                result.Nodes.Add(output);
            }

            var known = new HashSet<string>(rigBones, StringComparer.OrdinalIgnoreCase);
            foreach (var extender in result.Nodes.OfType<animAnimNode_StackTransformsExtender>())
            {
                foreach (var info in extender.TransformInfos)
                {
                    var name = info.Name.GetResolvedText() ?? "";
                    var parent = info.ParentName.GetResolvedText() ?? "";
                    if (!known.Contains(parent))
                    {
                        result.UnresolvedParents.Add(name);
                    }

                    known.Add(name);
                    result.AddedTransforms.Add((name, parent, info.ReferenceTransformLs));
                }
            }

            return result;
        }
    }
}
