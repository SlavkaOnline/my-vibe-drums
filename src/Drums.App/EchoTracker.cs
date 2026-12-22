using Drums.Core;

namespace Drums.App;

/// <summary>Запоминает отправленные модулю клики, чтобы не принять их возврат за удары.</summary>
public sealed class EchoTracker(IClickOutput output, ClickTarget target) : IClickOutput
{
    private readonly Lock _gate = new();
    private ClickEcho? _echo = target is ModuleClick module ? ClickEcho.For(module.Note) : null;

    public string? Problem => output.Problem;

    public bool IsEcho(NoteStruck hit)
    {
        lock (_gate)
        {
            if (_echo is null)
            {
                return false;
            }

            (_echo, var isEcho) = _echo.Check(hit);
            return isEcho;
        }
    }

    public void Schedule(TimedClick click)
    {
        lock (_gate)
        {
            _echo = _echo?.Add(click.At);
        }

        output.Schedule(click);
    }

    public void Cancel() => output.Cancel();

    public void Dispose() => output.Dispose();
}
