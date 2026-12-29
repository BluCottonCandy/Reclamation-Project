using System.IO;
using System.Linq;
using Robust.Shared.EntitySerialization;
using Robust.Shared.Map.Events;
using Robust.Shared.Prototypes;
using YamlDotNet.RepresentationModel;

namespace Content.Server._Reclamation.Bunkers;

public sealed partial class PersonalBunkerSystem
{
    [Dependency] private IPrototypeManager _bunkerPrototypes = default!;

    private string[]? _pendingRecovery;

    internal (EntityUid Map, EntityUid Grid) LoadBunkerSnapshot(string path, string key)
        => LoadBunkerSnapshot(path, key, BunkerSnapshotReferences.Parse(File.ReadAllText(path)));

    private (EntityUid Map, EntityUid Grid) LoadBunkerSnapshot(string path, string key, BunkerSnapshotReferences.Parsed parsed)
    {
        var missing = new Dictionary<string, int>();
        var removedIds = new Dictionary<string, string>();
        var links = new List<(string Parent, string Prototype)>();
        BeforeEntityReadEvent? migrations = null;
        var snapshot = BunkerSnapshotReferences.Clean(parsed, (id, entities) =>
        {
            var unknown = !string.IsNullOrWhiteSpace(id) && !_bunkerPrototypes.HasIndex<EntityPrototype>(id);
            if (unknown && migrations == null)
            {
                migrations = new BeforeEntityReadEvent();
                RaiseLocalEvent(migrations);
            }
            if (migrations?.RenamedPrototypes.ContainsKey(id) == true)
                unknown = false;
            if (unknown)
                missing[id] = missing.GetValueOrDefault(id) + entities.Children.Count;

            foreach (var entity in entities.Children.OfType<YamlMappingNode>())
            {
                if (unknown)
                    removedIds.Add(entity["uid"].ToString(), id);
                if (!entity.Children.TryGetValue("components", out var components) || components is not YamlSequenceNode list)
                    continue;
                // The engine instantiates retired entities before deleting them. Component
                // deltas without their prototype defaults can fail deserialization.
                for (var i = list.Children.Count - 1; i >= 0; i--)
                {
                    if (list.Children[i] is YamlMappingNode component
                        && component.Children.TryGetValue("type", out var type) && type.ToString() == "Transform")
                    {
                        if (component.Children.TryGetValue("parent", out var parent))
                            links.Add((parent.ToString(), id));
                    }
                    else if (unknown)
                        list.Children.RemoveAt(i);
                }
            }
            return unknown;
        });

        if (missing.Count > 0)
        {
            foreach (var (parent, childType) in links)
            {
                if (!missing.ContainsKey(childType) && removedIds.TryGetValue(parent, out var parentType))
                    throw new IOException($"Cannot remove {parentType} without losing {childType} in bunker {key}.");
            }

            BackupSnapshot(path);
            Log.Warning($"Bunker {key}: skipping missing prototypes " +
                        string.Join(", ", missing.Select(pair => $"{pair.Key} x{pair.Value}")) +
                        $"; original saved in recovery/{Path.GetFileName(path)}.");
        }

        using var reader = new StringReader(snapshot);
        // TryLoadGrid raises BeforeEntityRead synchronously. Never change global migrations.
        try
        {
            _pendingRecovery = missing.Count == 0 ? null : missing.Keys.ToArray();
            if (!_loader.TryLoadGrid(reader, Path.GetFileName(path), out var map, out var grid,
                    new DeserializationOptions { InitializeMaps = true }))
                throw new IOException("Bunker grid could not be loaded.");
            return (map.Value.Owner, grid.Value.Owner);
        }
        finally
        {
            _pendingRecovery = null;
        }
    }

    private void OnBunkerRead(BeforeEntityReadEvent ev)
    {
        if (_pendingRecovery is not { } recovery)
            return;
        _pendingRecovery = null;

        ev.DeletedPrototypes.UnionWith(recovery);
    }

    private static void BackupSnapshot(string path)
    {
        // Published snapshots have unique filenames. Keep backups outside the queue's
        // top-level *.yml cleanup and reuse the same copy for repeated admin visits.
        var folder = Path.Combine(Path.GetDirectoryName(path)!, "recovery");
        Directory.CreateDirectory(folder);
        var backup = Path.Combine(folder, Path.GetFileName(path));
        if (!File.Exists(backup))
        {
            var temp = backup + ".tmp";
            File.Copy(path, temp, true);
            File.Move(temp, backup);
        }
        else if (!File.ReadAllBytes(backup).AsSpan().SequenceEqual(File.ReadAllBytes(path)))
            throw new IOException("Existing bunker recovery backup differs from the snapshot.");
    }
}
