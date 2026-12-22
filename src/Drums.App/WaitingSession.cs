using System.Collections.Immutable;
using Drums.Core;

namespace Drums.App;

/// <summary>Разбор нот без ритма: ползунок стоит, пока не сыграны все ноты одной доли.</summary>
public sealed class WaitingSession : IPracticeSession
{
    private static readonly TimeSpan Period = TimeSpan.FromMilliseconds(5);

    private readonly Lock _gate = new();
    private readonly Lesson _lesson;
    private readonly WaitForNotes _mode;
    private readonly int _tempo;
    private readonly DrumKit _kit;
    private readonly Score _start;
    private readonly int _firstTick;
    private readonly int _endTick;

    private IDrumInput _input;
    private HitFilter _filter;
    private PracticeStage _stage = new PlayingLesson();
    private Score _score;
    private ImmutableList<PassResult> _passes = [];
    private int _tick;
    private int? _pedal;

    // Последняя ошибка видна, пока игрок не сыграет верно. На место в уроке она не влияет.
    private (int Note, NoteResult Result)? _wrongNote;
    private PlayedHit? _wrongDrum;

    /// <summary>Вход закрывает тот, кто его открыл.</summary>
    public WaitingSession(IDrumInput input, Lesson lesson, WaitForNotes mode, int tempo, DrumKit kit, FilterSettings filter)
    {
        (_input, _lesson, _mode, _tempo, _kit) = (input, lesson, mode, tempo, kit);
        _filter = HitFilter.Start(filter);
        (_firstTick, _endTick) = (mode.FirstBar * lesson.Time.BarTicks, mode.EndBar * lesson.Time.BarTicks);
        _start = Score.Start(lesson, HitWindows.Of(HitLevel.Beginner), _ => TimeSpan.Zero);
        _score = _start;
        _tick = _firstTick;
        if (NextTick() is { } tick)
        {
            _tick = tick;
        }
        else
        {
            _stage = new Finished(Complete: true);
        }
    }

    public PracticeSnapshot Snapshot
    {
        get
        {
            lock (_gate)
            {
                var notes = _wrongNote is var (index, result) ? _score.Notes.SetItem(index, _score.Notes[index] with { Result = result }) : _score.Notes;
                return new PracticeSnapshot(_lesson, _tempo, _stage, _tick, _firstTick, _score with
                {
                    Notes = notes,
                    Extras = _wrongDrum is { } wrong ? [wrong] : [],
                })
                {
                    Pass = _stage is Finished && !_passes.IsEmpty ? _passes.Count - 1 : _passes.Count,
                    Passes = _passes,
                    Awaited = _stage is Finished ? [] : [.. Awaited().Select(note => note.Note.Note.Pad)],
                };
            }
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            Pump();
            if (_stage is PlayingLesson)
            {
                _stage = new Paused(null);
            }
        }
    }

    public void Resume(IDrumInput? input = null)
    {
        lock (_gate)
        {
            if (_stage is not Paused)
            {
                return;
            }

            _input = input ?? _input;

            // Сыгранное на паузе к уроку не относится.
            while (_input.Signals.TryRead(out var signal))
            {
                Follow(signal);
            }

            if (!_input.Signals.Completion.IsCompleted)
            {
                _stage = new PlayingLesson();
            }
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            Pump();
            if (_stage is Finished)
            {
                return;
            }

            _stage = new Finished(Complete: false);
            if (!_score.Extras.IsEmpty || _score.Notes.Exists(note => note.Result is not Pending))
            {
                ClosePass(isComplete: false);
            }
        }
    }

    public void Pump()
    {
        lock (_gate)
        {
            while (_stage is PlayingLesson && _input.Signals.TryRead(out var signal))
            {
                Follow(signal);
                switch (signal)
                {
                    case NoteStruck struck:
                        Judge(struck);
                        break;
                    case DeviceLost:
                        _stage = new Paused("Установка отключена");
                        break;
                }
            }
        }
    }

    public async Task RunAsync(CancellationToken cancellation)
    {
        while (!cancellation.IsCancellationRequested && Snapshot.Stage is not Finished)
        {
            Pump();
            await Task.Delay(Period, cancellation).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private void Follow(DrumSignal signal)
    {
        if (signal is ControlMoved move && move.Controller == _kit.Pedal?.Controller)
        {
            _pedal = move.Value;
        }
    }

    private void Judge(NoteStruck struck)
    {
        var played = _kit.Recognize(struck.Note, _pedal);
        (_filter, var verdict) = _filter.Check(struck, played);
        if (verdict is not HitPassed)
        {
            return;
        }

        var drum = played is KnownPad known ? known.Pad.Drum : (Drum?)null;
        var awaited = Awaited().Where(note => note.Note.Note.Pad.Drum == drum).ToList();
        if (played is not KnownPad { Pad: var pad } || awaited.Count == 0)
        {
            // Закрывая хай-хэт, ногой неизбежно играют и его педаль. Повтор уже сыгранного в этой доле ничему не мешает.
            if (drum is not Drum.HiHatPedal && !_score.Notes.Exists(note => note.Tick == _tick && note.Note.Pad.Drum == drum && note.Result is NoteHit))
            {
                Reject(struck, played, null);
            }

            return;
        }

        var (index, note) = awaited[0];
        if (note.Note.ZoneRequired && pad.Zone != note.Note.Pad.Zone && _kit.Pads.Values.Any(assigned => assigned.Drum == pad.Drum && assigned.Zone == note.Note.Pad.Zone))
        {
            Reject(struck, played, (index, new WrongZone(TimeSpan.Zero, pad)));
        }
        else if (note.Note.Pad.Opening is not Opening.None && pad.Opening is not Opening.None && pad.Opening != note.Note.Pad.Opening && CanPlay(note.Note.Pad.Opening))
        {
            Reject(struck, played, (index, new WrongOpening(TimeSpan.Zero, pad)));
        }
        else
        {
            Accept(index, note, new NoteHit(Timing.Perfect, TimeSpan.Zero, struck.Velocity, pad.Zone != note.Note.Pad.Zone));
        }
    }

    private bool CanPlay(Opening opening) =>
        _kit.Pads.Values.Any(pad => pad.Drum is Drum.HiHat && (pad.Opening == opening || pad.Opening is Opening.None));

    private void Accept(int index, ScoredNote note, NoteHit hit)
    {
        (_wrongNote, _wrongDrum) = (null, null);
        _score = _score with { Notes = _score.Notes.SetItem(index, note with { Result = hit }) };
        if (NextTick() is { } next)
        {
            _tick = next;
            return;
        }

        if (_passes.Count == _mode.Passes - 1)
        {
            _stage = new Finished(Complete: true);
            ClosePass(isComplete: true);
            return;
        }

        ClosePass(isComplete: true);
        _score = _start;
        _tick = NextTick() ?? _firstTick;
    }

    private void Reject(NoteStruck struck, Recognition played, (int Note, NoteResult Result)? wrongNote)
    {
        var hit = new PlayedHit(struck.At, _tick, played, struck.Velocity);
        _score = _score with { Extras = _score.Extras.Add(hit) };
        (_wrongNote, _wrongDrum) = (wrongNote, wrongNote is null ? hit : null);
    }

    private void ClosePass(bool isComplete) => _passes = _passes.Add(new PassResult(_passes.Count, _tempo, isComplete, IsJoined: false, _score with
    {
        Notes = _score.Notes.FindAll(note => note.Tick >= _firstTick && note.Tick < _endTick),
    }));

    /// <summary>Место следующих ожидаемых нот. Нет, если всё сыграно.</summary>
    private int? NextTick() => Playable().Select(note => (int?)note.Note.Tick).FirstOrDefault();

    private IEnumerable<(int Index, ScoredNote Note)> Awaited() => Playable().Where(note => note.Note.Tick == _tick);

    /// <summary>Барабанов, которых нет в настройке установки, ждать нельзя: их удар никогда не придёт.</summary>
    private IEnumerable<(int Index, ScoredNote Note)> Playable() => _score.Notes.Index().Where(note =>
        note.Item.Result is Pending && note.Item.Tick >= _firstTick && note.Item.Tick < _endTick
        && _kit.Pads.Values.Any(pad => pad.Drum == note.Item.Note.Pad.Drum));
}
