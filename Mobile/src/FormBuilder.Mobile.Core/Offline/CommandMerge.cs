using System.Text.Json.Nodes;

namespace FormBuilder.Mobile.Core.Offline;

// The C# copy of mergeCommands in Frontend/forms/src/app/lib/merge-commands.ts, for forms that are
// not open. Both are tested against testdata/merge-commands.json, so change them together.
public static class CommandMerge
{
    public sealed record Result(List<StoredCommand> Pending, int StoredThrough, Dictionary<int, int> Seqs);

    // Puts `incoming`, the stored commands after the ones this phone knew, before the unsent ones.
    // Those get new seqs, so an answer sent later wins, as if people had taken turns.
    public static Result Merge(IReadOnlyList<StoredCommand> unsent, int storedThrough, IReadOnlyList<StoredCommand> incoming)
    {
        var last = incoming.Count > 0 ? incoming[^1].Seq : storedThrough;
        // A lost response: the server has some of the unsent commands already.
        var arrived = new Dictionary<string, int>();
        foreach (var c in incoming) arrived[c.Key] = c.Seq;

        var seqs = new Dictionary<int, int>();
        var pending = new List<StoredCommand>();
        foreach (var c in unsent)
        {
            var isStored = arrived.TryGetValue(c.Key, out var seq);
            if (!isStored) seq = last + 1 + pending.Count;
            if (seq != c.Seq) seqs[c.Seq] = seq;
            if (!isStored) pending.Add(c with { Seq = seq });
        }
        return new([.. pending.Select(c => Retarget(c, seqs))], last, seqs);
    }

    private static StoredCommand Retarget(StoredCommand c, Dictionary<int, int> seqs) => c.Command switch
    {
        "JumpTo" when c.Payload["toSeq"]?.GetValue<int>() is { } to && seqs.TryGetValue(to, out var moved) =>
            c with { Payload = new JsonObject { ["toSeq"] = moved } },
        // Two people opened an empty form. A second StartForm would reset the answers.
        "StartForm" when c.Seq > 0 => c with { Command = "OpenForm", Payload = [] },
        _ => c,
    };
}
