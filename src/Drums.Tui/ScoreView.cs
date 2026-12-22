using Drums.App;
using Drums.Core;

namespace Drums.Tui;

/// <summary>Рисует ноты урока в клетках: стан, рёбра, ползунок и результаты ударов.</summary>
public sealed class ScoreView(ScoreLayout layout, ScoreGlyphs glyphs)
{
    // Строки сверху вниз: открытие, акцент и тройки, рёбра рук, стан, ребро ног, счёт.
    private const int OpenRow = 0;
    private const int AccentRow = 1;
    private const int BeamRow = 2;
    private const int SecondBeamRow = 3;
    private const int StaffRow = 4 - Staff.Top;
    private const int LowBeamRow = StaffRow + Staff.Bottom + 1;
    private const int CountRow = LowBeamRow + 1;
    public const int SystemHeight = CountRow + 1;

    private const int LegendWidth = 9;
    private const int TimeWidth = 3;
    private const int HandsRestPlace = 3;
    private const int FeetRestPlace = 7;

    private (int First, int End) _picked;

    // Второй крэш стоит в строке второго ребра, поэтому подписан, только когда есть в уроке.
    private readonly bool _hasSecondCrash = layout.Bars.Any(bar =>
        bar.Hands.Chords.Any(chord => chord.Heads.Any(head => head.Place == Staff.PlaceOf(Drum.Crash2))));

    /// <summary>Ширина, в которую помещается самый длинный такт.</summary>
    public int MinWidth(bool legend) => Left(legend) + layout.Bars.Max(BarWidth) + 1;

    /// <summary>
    /// Рисует ноты начиная со строки <paramref name="top"/>. Если по высоте помещаются два стана, они меняются
    /// по очереди: пока играется один, на другом уже видно продолжение. Иначе текущий такт всегда слева.
    /// </summary>
    /// <param name="score">Результаты ударов, если урок уже запускали.</param>
    /// <param name="cursor">Место ползунка от начала урока.</param>
    /// <param name="first">Первый показываемый такт.</param>
    /// <param name="end">Такт сразу за последним.</param>
    /// <param name="isLoop">За последним тактом снова идёт первый.</param>
    /// <param name="picked">Такты, выбранные для повтора: номера с нуля, второй не входит.</param>
    public void Draw(CellCanvas canvas, int top, int height, bool legend, Score? score, double cursor, int first, int end, bool isLoop, (int First, int End) picked = default)
    {
        _picked = picked;
        var current = Math.Clamp((int)(cursor / layout.Time.BarTicks), first, end - 1);
        if (height < 2 * SystemHeight)
        {
            DrawSystem(canvas, top, current, end, isLoop ? first : null, legend, score, cursor);
            return;
        }

        var systems = Systems(canvas.Width, legend, first, end);
        var playing = systems.FindIndex(system => current < system.End);
        var other = playing + 1 < systems.Count ? playing + 1 : isLoop && systems.Count > 1 ? 0 : playing - 1;

        // При нечётном числе строк первая и последняя заняли бы одно место.
        var row = playing % 2;
        var otherRow = 1 - row;
        DrawSystem(canvas, top + (row * SystemHeight), systems[playing].Start, systems[playing].End, null, legend, score, cursor);
        if (other >= 0)
        {
            DrawSystem(canvas, top + (otherRow * SystemHeight), systems[other].Start, systems[other].End, null, legend, score, cursor);
        }
    }

    /// <summary>Делит показываемые такты на строки.</summary>
    private List<(int Start, int End)> Systems(int width, bool legend, int first, int last)
    {
        var systems = new List<(int Start, int End)>();
        for (var start = first; start < last;)
        {
            var end = start;
            var used = Left(legend) + 1;
            while (end < last && (end == start || used + BarWidth(layout.Bars[end]) <= width))
            {
                used += BarWidth(layout.Bars[end++]);
            }

            systems.Add((start, end));
            start = end;
        }

        return systems;
    }

    /// <param name="next">Такт, с которого всё повторится после <paramref name="end"/>.</param>
    private void DrawSystem(CellCanvas canvas, int top, int start, int end, int? next, bool legend, Score? score, double cursor)
    {
        if (legend)
        {
            foreach (var drum in _hasSecondCrash ? Staff.Drums : Staff.Drums.Remove(Drum.Crash2))
            {
                canvas.Write(0, top + StaffRow + Staff.PlaceOf(drum), DrumNames.Short(drum), Tone.Dim);
            }
        }

        var x = Left(legend) - TimeWidth;
        DrawLines(canvas, top, x, TimeWidth);
        canvas.Write(x, top + StaffRow + 2, $"{layout.Time.Beats}", Tone.Strong);
        canvas.Write(x, top + StaffRow + 6, $"{layout.Time.Unit}", Tone.Strong);
        x += TimeWidth;

        for (var bar = start; bar < end && x < canvas.Width; bar++)
        {
            DrawBar(canvas, top, x, bar, score);
            DrawCursorAndExtras(canvas, top, x, bar, score, cursor);
            LightPicked(canvas, top, x, bar);
            x += BarWidth(layout.Bars[bar]);
        }

        DrawBarLine(canvas, top, x, end == layout.Bars.Count || next is not null ? glyphs.EndLine : glyphs.BarLine);

        // Начало следующего прохода видно заранее и ещё без результатов.
        while (next is { } first && x < canvas.Width)
        {
            for (var bar = first; bar < end && x < canvas.Width; bar++)
            {
                DrawBar(canvas, top, x, bar, score: null);
                if (bar == first)
                {
                    DrawBarLine(canvas, top, x, glyphs.EndLine);
                }

                x += BarWidth(layout.Bars[bar]);
            }
        }
    }

    private void DrawBar(CellCanvas canvas, int top, int x, int index, Score? score)
    {
        var bar = layout.Bars[index];
        DrawLines(canvas, top, x, BarWidth(bar));
        DrawBarLine(canvas, top, x, glyphs.BarLine);
        canvas.Write(x, top + OpenRow, $"{index + 1}", Tone.Dim);

        foreach (var count in bar.Counts)
        {
            canvas.Write(x + Column(bar, count.Tick), top + CountRow, count.Text, Tone.Dim);
        }

        // Ноги рисуются первыми, чтобы их паузы не закрыли головки рук.
        DrawVoice(canvas, top, x, bar, bar.Feet, isUp: false, score);
        DrawVoice(canvas, top, x, bar, bar.Hands, isUp: true, score);
    }

    private void DrawVoice(CellCanvas canvas, int top, int x, ScoreBar bar, Voice voice, bool isUp, Score? score)
    {
        foreach (var rest in voice.Rests)
        {
            var column = rest.Value is RestValue.Bar ? x + (BarWidth(bar) / 2) : x + Column(bar, rest.Tick);
            DrawRest(canvas, top + StaffRow + (isUp ? HandsRestPlace : FeetRestPlace), column, rest.Value);
        }

        foreach (var triplet in voice.Triplets)
        {
            canvas.Put(x + Column(bar, (triplet.From + triplet.To - bar.Step) / 2.0), top + AccentRow, '3', Tone.Dim);
        }

        foreach (var (position, chord) in voice.Chords.Index())
        {
            DrawStem(canvas, top, x, bar, voice, position, isUp);
            foreach (var head in chord.Heads)
            {
                DrawHead(canvas, top, x + Column(bar, chord.Tick), head, score?.Notes[head.Note].Result ?? new Pending());
            }

            if (chord.IsDotted)
            {
                canvas.Put(x + Column(bar, chord.Tick) + 2, top + StaffRow + chord.Heads[0].Place, glyphs.Dot);
            }
        }
    }

    private void DrawStem(CellCanvas canvas, int top, int x, ScoreBar bar, Voice voice, int position, bool isUp)
    {
        var chord = voice.Chords[position];
        var column = x + Column(bar, chord.Tick);
        var (from, to) = isUp ? (SecondBeamRow, StaffRow + chord.Heads[^1].Place) : (StaffRow + chord.Heads[0].Place, LowBeamRow);
        for (var row = from; row < to; row++)
        {
            canvas.Put(column, top + row, Staff.IsLine(row - StaffRow) ? glyphs.StemOnLine : glyphs.Stem);
        }

        if (chord.Flags == 0)
        {
            return;
        }

        var previous = position > 0 && voice.Chords[position - 1] is var before && before.Beam == chord.Beam && chord.Beam is not null ? before : null;
        var next = position + 1 < voice.Chords.Count && voice.Chords[position + 1] is var after && after.Beam == chord.Beam && chord.Beam is not null ? after : null;

        // Без соседа ребро превращается в короткий хвост вправо.
        var joints = isUp ? (glyphs.BeamStart, glyphs.BeamMiddle, glyphs.BeamEnd) : (glyphs.LowStart, glyphs.LowMiddle, glyphs.LowEnd);
        DrawBeam(canvas, top + (isUp ? BeamRow : LowBeamRow), x, bar, chord, previous is not null, next, joints);
        if (chord.Flags > 1)
        {
            var row = top + (isUp ? SecondBeamRow : LowBeamRow - 1);
            var joinsPrevious = previous?.Flags > 1;
            var joinsNext = next?.Flags > 1 ? next : null;
            if (previous is not null && !joinsPrevious && joinsNext is null)
            {
                canvas.Put(column - 1, row, glyphs.Beam);
                canvas.Put(column, row, glyphs.SecondEnd);
            }
            else
            {
                DrawBeam(canvas, row, x, bar, chord, joinsPrevious, joinsNext, (glyphs.SecondStart, glyphs.SecondMiddle, glyphs.SecondEnd));
            }
        }
    }

    private void DrawBeam(CellCanvas canvas, int row, int x, ScoreBar bar, Chord chord, bool hasPrevious, Chord? next, (char Start, char Middle, char End) joints)
    {
        var from = x + Column(bar, chord.Tick);
        var isTail = !hasPrevious && next is null;
        var to = next is not null ? x + Column(bar, next.Tick) : isTail ? from + 2 : from + 1;
        for (var column = from + 1; column < to; column++)
        {
            canvas.Put(column, row, glyphs.Beam);
        }

        canvas.Put(from, row, !hasPrevious ? joints.Start : next is null ? joints.End : joints.Middle);
    }

    private void DrawHead(CellCanvas canvas, int top, int column, Head head, NoteResult result)
    {
        var row = top + StaffRow + head.Place;
        var (tone, mark) = Mark(result);
        if (head.Place == Staff.Top)
        {
            // Добавочная линейка.
            canvas.Put(column - 1, row, glyphs.Line);
            canvas.Put(column + 1, row, glyphs.Line);
        }

        if (head.Stroke is Stroke.Ghost)
        {
            canvas.Put(column - 1, row, '(');
            canvas.Put(column + 1, row, ')');
        }

        var symbol = head.Shape switch { HeadShape.Oval => glyphs.Oval, HeadShape.Cross => glyphs.Cross, _ => glyphs.EdgeCross };
        canvas.Put(column, row, symbol, tone);
        if (mark is { } sign)
        {
            canvas.Put(column + 1, row, sign, tone);
        }

        if (head.IsOpen)
        {
            canvas.Put(column, top + OpenRow, glyphs.Open);
        }

        if (head.Stroke is Stroke.Accent)
        {
            canvas.Put(column, top + AccentRow, glyphs.Accent);
        }
    }

    private (Tone Tone, char? Sign) Mark(NoteResult result) => result switch
    {
        Pending => (Tone.Strong, null),
        NoteHit { Timing: Timing.Early } => (Tone.Warning, glyphs.Early),
        NoteHit { Timing: Timing.Late } => (Tone.Warning, glyphs.Late),
        NoteHit => (Tone.Good, glyphs.Perfect),
        WrongZone or WrongOpening or WrongDrum or Missed => (Tone.Bad, glyphs.Wrong),
    };

    private void DrawRest(CellCanvas canvas, int row, int column, RestValue value)
    {
        switch (value)
        {
            case RestValue.Bar:
                canvas.Write(column - 1, row - 1, new string(glyphs.BarRest, 3));
                break;
            case RestValue.Quarter:
                canvas.Put(column, row, glyphs.QuarterRest);
                break;
            case RestValue.Sixteenth:
                canvas.Put(column, row, glyphs.EighthRest);
                canvas.Put(column, row + 1, glyphs.EighthRest);
                break;
            default:
                canvas.Put(column, row, glyphs.EighthRest);
                break;
        }
    }

    private void DrawCursorAndExtras(CellCanvas canvas, int top, int x, int index, Score? score, double cursor)
    {
        var bar = layout.Bars[index];
        var barTicks = layout.Time.BarTicks;
        foreach (var extra in score?.Extras ?? [])
        {
            var tick = extra.Tick - (index * barTicks);
            if (tick >= 0 ? tick >= barTicks : index > 0)
            {
                continue;
            }

            // Лишний удар рядом с нотой не должен её закрыть.
            var row = extra.Pad is KnownPad known ? StaffRow + Staff.PlaceOf(known.Pad.Drum) : LowBeamRow;
            var column = x + Column(bar, Math.Max(0, tick));
            while (canvas[column, top + row] is var taken && taken != ' ' && taken != glyphs.Line && taken != glyphs.Stem && taken != glyphs.StemOnLine
                && column < x + BarWidth(bar) - 1)
            {
                column++;
            }

            canvas.Put(column, top + row, glyphs.Extra, Tone.Bad);
        }

        var place = cursor - (index * barTicks);
        var isLast = index == layout.Bars.Count - 1;
        if (place >= 0 && (place < barTicks || (isLast && place <= barTicks)))
        {
            var column = x + Column(bar, Math.Min(place, barTicks - 0.01));
            canvas.Put(column, top + OpenRow, glyphs.Cursor, Tone.Strong);
            for (var row = OpenRow; row <= CountRow; row++)
            {
                canvas.Light(column, top + row);
            }
        }
    }

    /// <summary>Подсвечивает номер и счёт выбранного такта, ноты остаются как есть.</summary>
    private void LightPicked(CellCanvas canvas, int top, int x, int index)
    {
        if (index < _picked.First || index >= _picked.End)
        {
            return;
        }

        for (var column = x; column < x + BarWidth(layout.Bars[index]); column++)
        {
            canvas.Light(column, top + OpenRow);
            canvas.Light(column, top + CountRow);
        }
    }

    private void DrawLines(CellCanvas canvas, int top, int x, int width)
    {
        for (var place = 0; place <= 8; place += 2)
        {
            canvas.Write(x, top + StaffRow + place, new string(glyphs.Line, width), Tone.Dim);
        }
    }

    private void DrawBarLine(CellCanvas canvas, int top, int x, char symbol)
    {
        for (var place = 0; place <= 8; place++)
        {
            canvas.Put(x, top + StaffRow + place, symbol, Tone.Dim);
        }
    }

    private static int Left(bool legend) => (legend ? LegendWidth : 0) + TimeWidth;

    private int BarWidth(ScoreBar bar) => 2 + (layout.Time.BarTicks / bar.Step * CellsPerStep(bar));

    private static int Column(ScoreBar bar, double tick) => 2 + (int)(tick * CellsPerStep(bar) / bar.Step);

    private static int CellsPerStep(ScoreBar bar) => bar.Step >= 4 ? 4 : 3;
}
