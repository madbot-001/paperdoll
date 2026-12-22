using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Paperdoll.Core.Prototypes;

/// <summary>A prototype file's path and contents.</summary>
public sealed record PrototypeSource(string Path, byte[] Contents);

/// <summary>Something wrong with a prototype file; the rest still loads.</summary>
public sealed record LoadProblem(string Path, string Message);

/// <summary>One prototype as written in its file, before its parents are applied.</summary>
public sealed record Prototype(string Kind, string Id, string Path, YamlMappingNode Node)
{
    public IReadOnlyList<string> Parents { get; } = ReadParents(Node);

    public bool Abstract => Node.Children.TryGetValue(new YamlScalarNode("abstract"), out var value)
        && value is YamlScalarNode { Value: "true" or "True" };

    private static IReadOnlyList<string> ReadParents(YamlMappingNode node)
    {
        if (!node.Children.TryGetValue(new YamlScalarNode("parent"), out var parent))
            return [];
        return parent switch
        {
            YamlScalarNode scalar when !string.IsNullOrEmpty(scalar.Value) => [scalar.Value],
            YamlSequenceNode sequence => sequence.Children.OfType<YamlScalarNode>().Select(s => s.Value!).ToList(),
            _ => [],
        };
    }
}

/// <summary>
/// Every prototype in a fork's <c>Resources/Prototypes</c>, by kind and id, with parents applied
/// the way the game applies them (<see cref="Inheritance"/>).
/// </summary>
public sealed class PrototypeIndex
{
    private readonly Dictionary<(string Kind, string Id), Prototype> _prototypes;
    private readonly ConcurrentDictionary<(string Kind, string Id), YamlMappingNode> _resolved = new();
    private readonly ConditionalWeakTable<YamlMappingNode, HashSet<(string Component, string Field)>> _nullFields = new();

    // Held while a prototype is resolved the first time; entered again for its parents.
    private readonly object _resolving = new();

    private readonly HashSet<(string Kind, string Id)> _patched;

    private PrototypeIndex(Dictionary<(string, string), Prototype> prototypes, HashSet<(string, string)> patched, List<LoadProblem> problems)
    {
        _prototypes = prototypes;
        _patched = patched;
        Problems = problems;
    }

    public IReadOnlyList<LoadProblem> Problems { get; }

    public int Count => _prototypes.Count;

    public static PrototypeIndex Load(IEnumerable<PrototypeSource> sources)
    {
        var parsed = sources
            .Where(s => s.Path.EndsWith(".yml", StringComparison.OrdinalIgnoreCase))
            .AsParallel().AsOrdered()
            .Select(Parse)
            .ToList();

        var prototypes = new Dictionary<(string, string), Prototype>();
        var patched = new HashSet<(string, string)>();
        var problems = new List<LoadProblem>();
        foreach (var (found, fileProblems) in parsed)
        {
            problems.AddRange(fileProblems);
            foreach (var proto in found)
            {
                // The game refuses to start with two prototypes of one kind and id, except where a
                // fork has the engine merge a second as a patch (Starlight's PartialPrototypes).
                // Patches cannot be read yet: keep the first and note the second.
                if (prototypes.TryAdd((proto.Kind, proto.Id), proto))
                    continue;
                patched.Add((proto.Kind, proto.Id));
                problems.Add(new LoadProblem(proto.Path, $"Duplicate {proto.Kind} {proto.Id}, also in {prototypes[(proto.Kind, proto.Id)].Path}."));
            }
        }
        return new PrototypeIndex(prototypes, patched, problems);
    }

    private static (List<Prototype>, List<LoadProblem>) Parse(PrototypeSource source)
    {
        var found = new List<Prototype>();
        var problems = new List<LoadProblem>();
        try
        {
            // StreamReader drops a byte order mark, which some prototype files have.
            using var reader = new StreamReader(new MemoryStream(source.Contents), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var yaml = new YamlStream();
            yaml.Load(reader);

            foreach (var document in yaml.Documents)
            {
                if (document.RootNode is not YamlSequenceNode root)
                    continue;
                foreach (var item in root.Children.OfType<YamlMappingNode>())
                {
                    if (Scalar(item, "type") is { } kind && Scalar(item, "id") is { } id)
                        found.Add(new Prototype(kind, id, source.Path, item));
                }
            }
        }
        catch (Exception e) when (e is YamlDotNet.Core.YamlException or InvalidOperationException)
        {
            problems.Add(new LoadProblem(source.Path, e.Message));
        }
        return (found, problems);
    }

    internal static string? Scalar(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(new YamlScalarNode(key), out var value) && value is YamlScalarNode scalar
            ? scalar.Value
            : null;

    public bool TryGet(string kind, string id, out Prototype prototype) =>
        _prototypes.TryGetValue((kind, id), out prototype!);

    /// <summary>Whether the fork changes this prototype with a second one, so what it holds here may not be all the game has.</summary>
    public bool IsPatched(string kind, string id) => _patched.Contains((kind, id));

    public IEnumerable<Prototype> OfKind(string kind) =>
        _prototypes.Values.Where(p => p.Kind == kind);

    /// <summary>
    /// The prototype with its parents applied, or null if there is no such prototype.
    /// Missing parents are skipped, as a broken reference in one fork file should not hide the rest.
    /// </summary>
    public YamlMappingNode? Resolve(string kind, string id) => Resolve(kind, id, []);

    private YamlMappingNode? Resolve(string kind, string id, HashSet<string> visiting)
    {
        if (_resolved.TryGetValue((kind, id), out var done))
            return done;
        // One first resolve at a time: RemoveNulls edits nodes that prototypes share, so a resolve
        // running beside another could lose the nulls it records, or fail on a changing node.
        lock (_resolving)
            return ResolveFirst(kind, id, visiting);
    }

    private YamlMappingNode? ResolveFirst(string kind, string id, HashSet<string> visiting)
    {
        if (_resolved.TryGetValue((kind, id), out var done))
            return done;
        if (!_prototypes.TryGetValue((kind, id), out var proto))
            return null;
        if (!visiting.Add(id))
            return proto.Node; // a parent loop; the game rejects these

        var node = proto.Node;
        var nulls = new HashSet<(string Component, string Field)>();
        foreach (var parentId in proto.Parents)
        {
            if (Resolve(kind, parentId, visiting) is not { } parent)
                continue;
            // A parent's null comes down unless the child or a parent applied before wrote the field.
            if (_nullFields.TryGetValue(parent, out var inherited))
                nulls.UnionWith(inherited.Where(n => !Written(node, n.Component, n.Field)));
            node = Inheritance.Apply(kind, parent, node);
        }

        visiting.Remove(id);
        if (kind == "entity")
        {
            foreach (var component in Components(node))
            {
                if (Scalar(component, "type") is not { } type)
                    continue;
                foreach (var (key, value) in component.Children)
                {
                    if (key is YamlScalarNode { Value: { } field } && value is YamlScalarNode scalar && IsNull(scalar))
                        nulls.Add((type, field));
                }
            }
        }
        RemoveNulls(node);
        if (nulls.Count > 0)
            _nullFields.AddOrUpdate(node, nulls);
        return _resolved[(kind, id)] = node;
    }

    /// <summary>
    /// Whether a resolved entity's component field reads as null in the game: written so in the
    /// prototype or a parent it inherits the field from. <see cref="Resolve(string, string)"/>
    /// leaves such fields out, which for most fields is the same as not written; this tells the two
    /// apart for a nullable field whose default is not null.
    /// </summary>
    public bool WrittenNull(YamlMappingNode resolved, string component, string field) =>
        _nullFields.TryGetValue(resolved, out var nulls) && nulls.Contains((component, field));

    /// <summary>
    /// A scalar the engine reads as null (RobustToolbox/Robust.Shared/Serialization/Markdown/Value/ValueDataNode.cs,
    /// CalculateIsNullValue): not quoted, and either "null" in any case or blank without a tag.
    /// "~" is not null there, though <see cref="RemoveNulls"/> drops it.
    /// </summary>
    public static bool IsNull(YamlScalarNode scalar) =>
        scalar.Style is not (ScalarStyle.DoubleQuoted or ScalarStyle.SingleQuoted)
        && (string.Equals(scalar.Value?.Trim(), "null", StringComparison.OrdinalIgnoreCase)
            || (string.IsNullOrWhiteSpace(scalar.Value) && scalar.Tag.IsEmpty));

    private static IEnumerable<YamlMappingNode> Components(YamlMappingNode entity) =>
        entity.Children.TryGetValue(new YamlScalarNode("components"), out var list) && list is YamlSequenceNode sequence
            ? sequence.Children.OfType<YamlMappingNode>()
            : [];

    private static bool Written(YamlMappingNode entity, string component, string field) =>
        Components(entity).Any(c => Scalar(c, "type") == component && c.Children.ContainsKey(new YamlScalarNode(field)));

    /// <summary>
    /// Drops fields written as a bare <c>null</c> (or <c>~</c>), which the game reads as no value:
    /// Delta-V's <c>groupWhitelist: null</c> lifts a restriction rather than naming a group called
    /// "null". This runs after merging, so a child's null still overrides its parent's value.
    /// </summary>
    private static void RemoveNulls(YamlNode node)
    {
        switch (node)
        {
            case YamlMappingNode map:
                foreach (var (key, value) in map.Children.ToList())
                {
                    if (value is YamlScalarNode { Style: ScalarStyle.Plain or ScalarStyle.Any, Value: "null" or "~" } scalar && scalar.Tag.IsEmpty)
                        map.Children.Remove(key);
                    else
                        RemoveNulls(value);
                }
                break;
            case YamlSequenceNode seq:
                foreach (var item in seq.Children)
                    RemoveNulls(item);
                break;
        }
    }
}
