using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Paperdoll.Core;

/// <summary>A look through a file people pass around before its YAML is read as a tree.</summary>
internal static class YamlLimits
{
    private const int MaxDepth = 64;

    /// <summary>
    /// Why the text must not be read as a tree, or null when it may be. Reading a tree goes one
    /// call deeper per level, and running out of stack cannot be caught, so a file nested
    /// thousands deep would close Paperdoll; aliases used as keys can make it take hours. The
    /// file's events are looked through instead, which takes no stack.
    /// </summary>
    /// <exception cref="YamlException">The text is not YAML.</exception>
    public static string? Problem(string text)
    {
        var parser = new Parser(new StringReader(text));
        var depth = 0;
        while (parser.MoveNext())
        {
            switch (parser.Current)
            {
                case MappingStart or SequenceStart when ++depth > MaxDepth:
                    return $"it nests more than {MaxDepth} levels deep.";
                case MappingEnd or SequenceEnd:
                    depth--;
                    break;
                case AnchorAlias:
                    return "it uses YAML aliases, which are not read.";
            }
        }
        return null;
    }
}
