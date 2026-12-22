using System.Collections.Immutable;
using Drums.Core;

namespace Drums.App;

public sealed record NoteSummary(int Channel, int Note, int Hits, int MinVelocity, int MaxVelocity);

public sealed record ControlSummary(int Channel, int Controller, int Min, int Max, int Last);

/// <summary>Снимок монитора: последние сигналы и сводка по нотам и контроллерам.</summary>
public sealed record MonitorState(
    ImmutableList<DrumSignal> Recent,
    ImmutableSortedDictionary<(int Channel, int Note), NoteSummary> Notes,
    ImmutableSortedDictionary<(int Channel, int Controller), ControlSummary> Controls,
    bool IsConnected)
{
    public const int RecentLimit = 16;

    public static MonitorState Empty { get; } = new(
        [],
        ImmutableSortedDictionary<(int, int), NoteSummary>.Empty,
        ImmutableSortedDictionary<(int, int), ControlSummary>.Empty,
        IsConnected: true);

    public MonitorState Apply(DrumSignal signal)
    {
        var recent = Recent.Add(signal);
        var next = this with { Recent = recent.Count > RecentLimit ? recent.RemoveAt(0) : recent };

        return signal switch
        {
            NoteStruck hit => next with { Notes = Notes.SetItem((hit.Channel, hit.Note), Summarize(hit)) },
            ControlMoved move => next with { Controls = Controls.SetItem((move.Channel, move.Controller), Summarize(move)) },
            DeviceLost => next with { IsConnected = false },
            PadPressed or OtherMidi => next,
        };
    }

    private NoteSummary Summarize(NoteStruck hit) =>
        Notes.TryGetValue((hit.Channel, hit.Note), out var seen)
            ? seen with
            {
                Hits = seen.Hits + 1,
                MinVelocity = Math.Min(seen.MinVelocity, hit.Velocity),
                MaxVelocity = Math.Max(seen.MaxVelocity, hit.Velocity),
            }
            : new NoteSummary(hit.Channel, hit.Note, 1, hit.Velocity, hit.Velocity);

    private ControlSummary Summarize(ControlMoved move) =>
        Controls.TryGetValue((move.Channel, move.Controller), out var seen)
            ? seen with
            {
                Min = Math.Min(seen.Min, move.Value),
                Max = Math.Max(seen.Max, move.Value),
                Last = move.Value,
            }
            : new ControlSummary(move.Channel, move.Controller, move.Value, move.Value, move.Value);
}
