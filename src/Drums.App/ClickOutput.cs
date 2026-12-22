using Drums.Core;

namespace Drums.App;

/// <param name="At">Когда клик должен прозвучать, по <see cref="IClock"/>.</param>
/// <param name="Volume">От 0 до 100.</param>
public sealed record TimedClick(TimeSpan At, ClickKind Kind, int Volume);

/// <summary>Звук клика. Клики приходят заранее и по порядку, точное время обеспечивает реализация.</summary>
public interface IClickOutput : IDisposable
{
    /// <summary>Почему клик пропал, или null, если всё в порядке.</summary>
    string? Problem { get; }

    void Schedule(TimedClick click);

    /// <summary>Отменяет клики, которые ещё не прозвучали.</summary>
    void Cancel();
}

public sealed record AudioOutput(string Name, bool IsDefault);

public sealed record AudioClick(string Output);

public sealed record ModuleClick(string PortId, ModuleNote Note);

public union ClickTarget(AudioClick, ModuleClick);

public sealed record ClickReady(IClickOutput Output);

public sealed record ClickUnavailable(string Reason);

public union ClickOpening(ClickReady, ClickUnavailable);

public interface IClickOutputs
{
    IReadOnlyList<AudioOutput> AudioOutputs();

    ClickOpening Open(ClickTarget target);
}
