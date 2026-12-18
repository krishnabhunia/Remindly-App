using System.Text.Json;
using System.Text.Json.Nodes;

namespace Remindly.Core;

/// <summary>
/// Reverses only fields changed by one command. Later edits to other fields survive and a conflicting later
/// edit to the same field is never overwritten. The caller stamps an Undo as a fresh synchronized edit.
/// Patch contents exist only in memory; an unchanged record is returned without cloning its collections.
/// </summary>
public sealed class VoiceRecordPatch<T> where T : class
{
    private readonly JsonObject _before;
    private readonly JsonObject _after;
    private readonly string[] _fields;

    public VoiceRecordPatch(T before, T after)
    {
        _before = Object(before);
        _after = Object(after);
        _fields = _before.Select(p => p.Key).Union(_after.Select(p => p.Key))
            .Where(k => k != "updatedAt" && !JsonNode.DeepEquals(_before[k], _after[k])).ToArray();
    }

    public bool HasChanges => _fields.Length != 0;

    public T Undo(T current, out bool conflict)
    {
        var value = Object(current);
        conflict = false;
        if (!_fields.Contains("deletedAt") && !JsonNode.DeepEquals(value["deletedAt"], _after["deletedAt"]))
        {
            conflict = true;
            return current;
        }
        bool changed = false;
        foreach (var field in _fields)
        {
            if (JsonNode.DeepEquals(value[field], _after[field]))
            {
                value[field] = _before[field]?.DeepClone();
                changed = true;
            }
            else if (!JsonNode.DeepEquals(value[field], _before[field])) conflict = true;
        }
        return changed ? value.Deserialize<T>(Json.Options) ?? current : current;
    }

    public static bool SameValue(T a, T b)
    {
        var left = Object(a);
        var right = Object(b);
        left.Remove("updatedAt"); right.Remove("updatedAt");
        return JsonNode.DeepEquals(left, right);
    }

    private static JsonObject Object(T value) =>
        JsonSerializer.SerializeToNode(value, Json.Options) as JsonObject
        ?? throw new InvalidOperationException("A record could not be read.");
}
