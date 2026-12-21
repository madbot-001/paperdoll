using System.Text;
using System.Text.RegularExpressions;

namespace Paperdoll.Core.Locale;

/// <summary>
/// Message texts from the game's Fluent (<c>.ftl</c>) locale files, by message id. Only what
/// Paperdoll needs: plain messages and their attributes (<c>.name</c>), including values continued
/// on indented lines. Terms (<c>-name</c>) and comments are skipped; placeables such as
/// <c>{ $count }</c> are kept as written.
/// </summary>
public sealed partial class FluentStrings
{
    private readonly Dictionary<string, string> _messages = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _attributes = new(StringComparer.Ordinal);

    public int Count => _messages.Count;

    public string? this[string id] => _messages.GetValueOrDefault(id);

    /// <summary>The message's text, or the id itself when the fork has no such message.</summary>
    public string Get(string id) => _messages.GetValueOrDefault(id) ?? id;

    public void Add(string text)
    {
        string? id = null;
        string? attribute = null;
        var value = new StringBuilder();

        // Many of the forks' files start with a byte order mark, which would hide the first message.
        foreach (var raw in text.TrimStart('\uFEFF').Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Length > 0 && !char.IsWhiteSpace(raw[0]))
            {
                Finish();
                id = null;
                var match = MessageStart().Match(line);
                if (match.Success)
                {
                    id = match.Groups[1].Value;
                    value.Append(match.Groups[2].Value.Trim());
                }
            }
            else if (id != null && line.Length > 0)
            {
                var content = line.Trim();
                if (content.StartsWith('.'))
                {
                    var start = AttributeStart().Match(content);
                    if (start.Success)
                    {
                        // An attribute: the message's own value, if any, has ended.
                        Finish();
                        attribute = start.Groups[1].Value;
                        value.Append(start.Groups[2].Value.Trim());
                        continue;
                    }
                }
                if (value.Length > 0)
                    value.Append('\n');
                value.Append(content);
            }
        }
        Finish();

        // Stores what has been read as the message's value, or as the attribute's when one is open.
        void Finish()
        {
            if (id != null && value.Length > 0)
            {
                if (attribute == null)
                    _messages[id] = value.ToString();
                else
                    _attributes[$"{id}.{attribute}"] = value.ToString();
            }
            attribute = null;
            value.Clear();
        }
    }

    // "message-id = value"; terms start with "-" and do not match.
    [GeneratedRegex(@"^([A-Za-z][A-Za-z0-9_-]*)\s*=(.*)$")]
    private static partial Regex MessageStart();

    // ".attribute = value", inside a message.
    [GeneratedRegex(@"^\.([A-Za-z][A-Za-z0-9_-]*)\s*=(.*)$")]
    private static partial Regex AttributeStart();

    // A value that is only a reference to another message or attribute: "{ ent-Other.desc }".
    [GeneratedRegex(@"^\{\s*([A-Za-z][A-Za-z0-9_-]*)(?:\.([A-Za-z][A-Za-z0-9_-]*))?\s*\}$")]
    private static partial Regex Reference();

    /// <summary>
    /// An attribute of a message, such as <c>ent-Cap.desc</c> as <c>Attribute("ent-Cap", "desc")</c>;
    /// null when the fork has none. A value that only points at another message's value or
    /// attribute (<c>{ ent-Other.desc }</c>) gives what that holds.
    /// </summary>
    public string? Attribute(string id, string name)
    {
        var text = _attributes.GetValueOrDefault($"{id}.{name}");
        for (var depth = 0; text != null && depth < 4 && Reference().Match(text.Trim()) is { Success: true } reference; depth++)
        {
            text = reference.Groups[2].Success
                ? _attributes.GetValueOrDefault($"{reference.Groups[1].Value}.{reference.Groups[2].Value}")
                : _messages.GetValueOrDefault(reference.Groups[1].Value);
        }
        return text != null && Reference().IsMatch(text.Trim()) ? null : text;
    }
}
