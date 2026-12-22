using Drums.Core;

namespace Drums.App;

/// <param name="Bar">Такт с единицы, у отсчёта ноль и меньше.</param>
/// <param name="Beat">Доля с единицы.</param>
public sealed record MetronomePosition(int Bar, int Beat);

/// <summary>Отдаёт клики на выход заранее, поэтому занятость интерфейса на них не влияет.</summary>
public sealed class Metronome(IClock clock, IClickOutput output)
{
    private static readonly TimeSpan Ahead = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan Lead = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan TooLate = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan Period = TimeSpan.FromMilliseconds(20);

    private readonly Lock _gate = new();
    private Playing? _playing;

    private sealed record Playing(ClickTrack Track, Timeline Timeline, int Volume, double ScheduledTo);

    /// <summary>Нет, когда метроном стоит.</summary>
    public Timeline? Timeline
    {
        get
        {
            lock (_gate)
            {
                return _playing?.Timeline;
            }
        }
    }

    public MetronomePosition? Position
    {
        get
        {
            lock (_gate)
            {
                if (_playing is not { } playing)
                {
                    return null;
                }

                var time = playing.Track.Time;
                var tick = Math.Max(playing.Track.StartTick, playing.Timeline.TickAt(clock.Now));
                var bar = (int)Math.Floor(tick / time.BarTicks);
                return new MetronomePosition(bar + 1, (int)((tick - (bar * time.BarTicks)) * time.Unit / Lesson.TicksPerWhole) + 1);
            }
        }
    }

    /// <returns>Когда какая доля прозвучит.</returns>
    public Timeline Start(ClickTrack track, double tempo, int volume)
    {
        var timeline = Timeline.Start(clock.Now + Lead, track.StartTick, tempo);
        lock (_gate)
        {
            output.Cancel();
            _playing = new Playing(track, timeline, volume, track.StartTick);
        }

        Pump();
        return timeline;
    }

    /// <summary>Меняет темп, рисунок и громкость без остановки, начиная с ещё не отданных кликов.</summary>
    public void Change(ClickTrack track, double tempo, int volume)
    {
        lock (_gate)
        {
            if (_playing is { } playing)
            {
                _playing = playing with { Track = track, Volume = volume, Timeline = playing.Timeline.ChangeTempo(playing.ScheduledTo, tempo) };
            }
        }
    }

    /// <summary>
    /// Меняет темп с заданного места. Если оно уже прозвучало или за ним уже отданы клики в старом темпе,
    /// то с ближайшего следующего на <paramref name="every"/> дальше.
    /// </summary>
    /// <returns>Место, с которого действует темп, и новая связь мест со временем. Нет, если метроном стоит.</returns>
    public (double Tick, Timeline Timeline)? ChangeTempoFrom(double tick, double every, double tempo)
    {
        lock (_gate)
        {
            if (_playing is not { } playing)
            {
                return null;
            }

            // Клик на самом месте смены не мешает: его время от нового темпа не зависит.
            while (playing.Timeline.TimeOf(tick) <= clock.Now || playing.Track.Between(tick + 0.5, playing.ScheduledTo).Any())
            {
                tick += every;
            }

            _playing = playing with { Timeline = playing.Timeline.ChangeTempo(tick, tempo) };
            return (tick, _playing.Timeline);
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _playing = null;
            output.Cancel();
        }
    }

    /// <summary>Отдаёт на выход клики ближайшего будущего.</summary>
    public void Pump()
    {
        lock (_gate)
        {
            if (_playing is not { } playing)
            {
                return;
            }

            var now = clock.Now;
            var until = playing.Timeline.TickAt(now + Ahead);
            if (until <= playing.ScheduledTo)
            {
                return;
            }

            foreach (var click in playing.Track.Between(playing.ScheduledTo, until))
            {
                // После сна компьютера пропущенные клики не звучат пачкой.
                var at = playing.Timeline.TimeOf(click.Tick);
                if (at >= now - TooLate)
                {
                    output.Schedule(new TimedClick(at, click.Kind, playing.Volume));
                }
            }

            _playing = playing with { ScheduledTo = until };
        }
    }

    public async Task RunAsync(CancellationToken cancellation)
    {
        while (!cancellation.IsCancellationRequested)
        {
            Pump();
            await Task.Delay(Period, cancellation).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }
}
