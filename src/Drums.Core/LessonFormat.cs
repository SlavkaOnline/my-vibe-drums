using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Drums.Core;

public sealed record LessonError(int Line, string Reason);

public sealed record ParsedLesson(Lesson Lesson);

public sealed record InvalidLesson(ImmutableList<LessonError> Errors);

public union LessonParse(ParsedLesson, InvalidLesson);

/// <summary>Чтение и запись текстового формата урока, описанного в docs/lesson-format.md.</summary>
public static partial class LessonFormat
{
    public const int MaxBars = 500;

    // Порядок строк при записи: сверху вниз, как на нотном стане.
    private static readonly ImmutableList<(string Code, Drum Drum, ImmutableList<Zone> Zones)> Rows =
    [
        ("C2", Drum.Crash2, [Zone.Main, Zone.Edge]),
        ("CR", Drum.Crash, [Zone.Main, Zone.Edge]),
        ("RD", Drum.Ride, [Zone.Main, Zone.Edge]),
        ("HH", Drum.HiHat, [Zone.Main, Zone.Edge]),
        ("T1", Drum.Tom1, [Zone.Main, Zone.Rim]),
        ("T2", Drum.Tom2, [Zone.Main, Zone.Rim]),
        ("SD", Drum.Snare, [Zone.Main, Zone.Rim]),
        ("FT", Drum.FloorTom, [Zone.Main, Zone.Rim]),
        ("BD", Drum.Kick, [Zone.Main]),
        ("HF", Drum.HiHatPedal, [Zone.Main]),
    ];

    private static readonly ImmutableList<(string Code, Grid Grid)> Grids =
    [
        ("8", Grid.Eighths), ("16", Grid.Sixteenths), ("8t", Grid.EighthTriplets), ("16t", Grid.SixteenthTriplets),
    ];

    /// <summary>Порядок одновременных нот в такте.</summary>
    internal static int RowOf(Drum drum) => Rows.FindIndex(row => row.Drum == drum);

    /// <param name="fallbackId">Идентификатор, если в тексте его нет.</param>
    public static LessonParse Parse(string text, string fallbackId) => new Reader(fallbackId).Read(text);

    public static string Write(Lesson lesson)
    {
        var text = new StringBuilder();
        Field("title", lesson.Title.ReplaceLineEndings(" "));
        Field("id", lesson.Id);
        Field("tempo", $"{lesson.Tempo}");
        Field("time", $"{lesson.Time.Beats}/{lesson.Time.Unit}");
        Field("strict-zones", lesson.StrictZones ? "true" : "false");
        if (lesson.Muting is { } muting)
        {
            Field("mute", $"{muting.Audible}/{muting.Silent}");
        }

        switch (lesson.Origin)
        {
            case Starter:
                Field("origin", "starter");
                break;
            case Generated generated:
                Field("origin", "generated");
                Field("source", generated.Source);
                Field("source-bars", generated.SourceBars);
                Field("reason", generated.Reason.ReplaceLineEndings(" "));
                Field("target-tempo", $"{generated.TargetTempo}");
                break;
        }

        for (var first = 0; first < lesson.Bars.Count;)
        {
            var bar = lesson.Bars[first];
            var last = first;
            while (last + 1 < lesson.Bars.Count && lesson.Bars[last + 1].SameAs(bar))
            {
                last++;
            }

            var range = first == last ? $"{first + 1}" : $"{first + 1}-{last + 1}";
            text.Append($"\n[{range}] grid: {Grids.Find(grid => grid.Grid == bar.Grid).Code}\n");
            WriteBar(text, lesson, bar);
            first = last + 1;
        }

        return text.ToString();

        void Field(string key, string value) => text.Append($"{key}: {value}\n");
    }

    private static void WriteBar(StringBuilder text, Lesson lesson, Bar bar)
    {
        var step = Lesson.TicksPerWhole / (int)bar.Grid;
        var group = lesson.Time is { Unit: 8, Beats: var beats } && beats % 3 == 0
            ? Lesson.TicksPerQuarter * 3 / 2
            : Lesson.TicksPerQuarter;

        var rows = bar.Notes
            .GroupBy(note => (note.Pad.Drum, note.Pad.Zone, Named: IsZoneNamed(lesson, note)))
            .Select(notes => (Row: Rows.FindIndex(row => row.Drum == notes.Key.Drum), notes.Key.Zone, notes.Key.Named, Notes: notes))
            .OrderBy(row => row.Row).ThenBy(row => row.Zone);
        foreach (var row in rows)
        {
            var name = Rows[row.Row].Code + (row.Named ? $".{row.Zone.ToString().ToLowerInvariant()}" : "");
            var strokes = row.Notes.ToDictionary(note => note.Tick, Symbol);
            text.Append($"{name,-8}|");
            for (var tick = 0; tick < lesson.Time.BarTicks; tick += step)
            {
                text.Append(tick % group == 0 ? " " : "").Append(strokes.GetValueOrDefault(tick, '-'));
            }

            text.Append(" |\n");
        }
    }

    private static bool IsZoneNamed(Lesson lesson, LessonNote note) =>
        note.Pad.Zone is not Zone.Main || (note.ZoneRequired && !lesson.StrictZones);

    private static char Symbol(LessonNote note) => (note.Pad.Opening, note.Stroke) switch
    {
        (Opening.Open, Stroke.Accent) => 'O',
        (Opening.Open, _) => 'o',
        (_, Stroke.Accent) => 'X',
        (_, Stroke.Ghost) => 'g',
        _ => 'x',
    };

    [GeneratedRegex(@"^\[\s*(\d{1,9})\s*(?:-\s*(\d{1,9})\s*)?\]\s*(?:grid:\s*(\S+))?$")]
    private static partial Regex BlockHeader();

    [GeneratedRegex(@"^([^\s|]+)\s*\|([^|]*)\|$")]
    private static partial Regex Row();

    [GeneratedRegex(@"^(\d{1,2})/(\d{1,2})$")]
    private static partial Regex Signature();

    private sealed class Reader(string fallbackId)
    {
        private static readonly ImmutableHashSet<string> Keys =
        [
            "title", "id", "tempo", "time", "grid", "strict-zones", "mute",
            "origin", "source", "source-bars", "reason", "target-tempo",
        ];

        private readonly Dictionary<string, (int Line, string Value)> _fields = [];
        private readonly ImmutableList<LessonError>.Builder _errors = ImmutableList.CreateBuilder<LessonError>();
        private readonly ImmutableList<Bar>.Builder _bars = ImmutableList.CreateBuilder<Bar>();

        public LessonParse Read(string text)
        {
            var lines = text.TrimEnd().ReplaceLineEndings("\n").Split('\n')
                .Select((line, index) => (Number: index + 1, Text: line.Trim()))
                .ToList();
            var meaningful = lines.Where(line => line.Text.Length > 0 && !line.Text.StartsWith('#')).ToList();
            var body = meaningful.FindIndex(line => line.Text.StartsWith('['));
            var header = body < 0 ? meaningful : meaningful[..body];

            header.ForEach(line => ReadField(line.Number, line.Text));
            var title = Text("title", required: true);
            var tempo = Tempo("tempo", required: true);
            var time = Time();
            var grid = _fields.TryGetValue("grid", out var field) ? ReadGrid(field.Line, field.Value) : Grid.Sixteenths;
            var strict = Flag("strict-zones");
            var muting = Mute();
            var origin = Origin();

            if (body < 0)
            {
                Error(lines[^1].Number, "в уроке нет ни одного такта");
            }
            else if (time is not null && grid is { } defaultGrid)
            {
                ReadBars(meaningful[body..], time, defaultGrid, strict);
            }

            return _errors.Count > 0
                ? new InvalidLesson([.. _errors.OrderBy(error => error.Line)])
                : new ParsedLesson(new Lesson(Text("id") is { Length: > 0 } id ? id : fallbackId, title, tempo, time!, strict, origin, _bars.ToImmutable()) { Muting = muting });
        }

        private void Error(int line, string reason) => _errors.Add(new LessonError(line, reason));

        private void ReadField(int line, string text)
        {
            var colon = text.IndexOf(':');
            if (colon < 0)
            {
                Error(line, "ожидается «поле: значение» или начало такта, например [1]");
                return;
            }

            var key = text[..colon].Trim();
            if (!Keys.Contains(key))
            {
                Error(line, $"неизвестное поле «{key}»");
            }
            else if (!_fields.TryAdd(key, (line, text[(colon + 1)..].Trim())))
            {
                Error(line, $"поле «{key}» указано дважды");
            }
        }

        private string Text(string key, bool required = false)
        {
            if (_fields.TryGetValue(key, out var field) && field.Value.Length > 0)
            {
                return field.Value;
            }

            if (required)
            {
                Error(field.Line > 0 ? field.Line : 1, $"не заполнено поле «{key}»");
            }

            return "";
        }

        private int Tempo(string key, bool required)
        {
            var text = Text(key, required);
            if (text.Length == 0)
            {
                return 0;
            }

            if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var tempo)
                && tempo is >= Lesson.MinTempo and <= Lesson.MaxTempo)
            {
                return tempo;
            }

            Error(_fields[key].Line, $"темп должен быть от {Lesson.MinTempo} до {Lesson.MaxTempo}, указано «{text}»");
            return 0;
        }

        private TimeSignature? Time()
        {
            var text = Text("time", required: true);
            if (text.Length == 0)
            {
                return null;
            }

            if (Signature().Match(text) is { Success: true } match
                && int.Parse(match.Groups[1].ValueSpan) is >= 1 and <= 16 and var beats
                && int.Parse(match.Groups[2].ValueSpan) is 4 or 8)
            {
                return new TimeSignature(beats, int.Parse(match.Groups[2].ValueSpan));
            }

            Error(_fields["time"].Line, $"размер записывается как 4/4 или 6/8, знаменатель 4 или 8, указано «{text}»");
            return null;
        }

        private Muting? Mute()
        {
            var text = Text("mute");
            if (text.Length == 0)
            {
                return null;
            }

            if (Signature().Match(text) is { Success: true } match
                && int.Parse(match.Groups[1].ValueSpan) is <= Muting.MaxBars and var audible
                && int.Parse(match.Groups[2].ValueSpan) is >= 1 and <= Muting.MaxBars and var silent)
            {
                return new Muting(audible, silent);
            }

            Error(_fields["mute"].Line, $"поле «mute» записывается как 1/1: такты с кликом и без него, до {Muting.MaxBars}. Указано «{text}»");
            return null;
        }

        private Grid? ReadGrid(int line, string text)
        {
            if (Grids.Find(grid => grid.Code == text) is { Code: not null } known)
            {
                return known.Grid;
            }

            Error(line, $"сетка может быть 8, 16, 8t или 16t, указано «{text}»");
            return null;
        }

        private bool Flag(string key)
        {
            var text = Text(key);
            if (text is not ("" or "true" or "false"))
            {
                Error(_fields[key].Line, $"поле «{key}» принимает true или false, указано «{text}»");
            }

            return text == "true";
        }

        private LessonOrigin Origin()
        {
            switch (Text("origin"))
            {
                case "" or "own":
                    return new Own();
                case "starter":
                    return new Starter();
                case "generated":
                    return new Generated(
                        Text("source", required: true),
                        Text("source-bars", required: true),
                        Text("reason", required: true),
                        Tempo("target-tempo", required: true));
                case var other:
                    Error(_fields["origin"].Line, $"происхождение может быть own, starter или generated, указано «{other}»");
                    return new Own();
            }
        }

        private void ReadBars(List<(int Number, string Text)> lines, TimeSignature time, Grid defaultGrid, bool strict)
        {
            var next = 1;
            for (var i = 0; i < lines.Count;)
            {
                var (number, text) = lines[i++];
                var rows = lines.Skip(i).TakeWhile(line => !line.Text.StartsWith('[')).ToList();
                i += rows.Count;

                if (BlockHeader().Match(text) is not { Success: true } header)
                {
                    Error(number, "такт записывается как [1], [1-3] или [4] grid: 8t");
                    continue;
                }

                var first = int.Parse(header.Groups[1].ValueSpan);
                var last = header.Groups[2].Success ? int.Parse(header.Groups[2].ValueSpan) : first;
                if (first != next)
                {
                    Error(number, $"ожидается такт {next}, указан {first}");
                }
                else if (last < first)
                {
                    Error(number, $"последний такт {last} меньше первого {first}");
                }
                else if (last > MaxBars)
                {
                    Error(number, $"в уроке может быть не больше {MaxBars} тактов");
                    return;
                }

                next = Math.Max(first, last) + 1;
                var grid = header.Groups[3].Success ? ReadGrid(number, header.Groups[3].Value) : defaultGrid;
                if (grid is not { } barGrid)
                {
                    continue;
                }

                if (time.Beats * (int)barGrid % time.Unit != 0)
                {
                    Error(number, $"такт {time.Beats}/{time.Unit} не делится на сетку {Grids.Find(g => g.Grid == barGrid).Code} нацело");
                    continue;
                }

                var bar = ReadBar(rows, time, barGrid, strict);
                _bars.AddRange(Enumerable.Repeat(bar, Math.Max(0, last - first + 1)));
            }
        }

        private Bar ReadBar(List<(int Number, string Text)> rows, TimeSignature time, Grid grid, bool strict)
        {
            var notes = new Dictionary<(int Tick, Drum Drum), LessonNote>();
            foreach (var (number, text) in rows)
            {
                if (Row().Match(text) is not { Success: true } match)
                {
                    Error(number, "строка барабана записывается как SD | x--- x--- |");
                    continue;
                }

                if (ReadRowName(match.Groups[1].Value) is not { } row)
                {
                    Error(number, $"неизвестный барабан или зона «{match.Groups[1].Value}»");
                    continue;
                }

                var cells = match.Groups[2].Value.Where(symbol => !char.IsWhiteSpace(symbol)).ToList();
                var expected = time.Beats * (int)grid / time.Unit;
                if (cells.Count != expected)
                {
                    Error(number, $"ожидается {expected} долей, указано {cells.Count}");
                    continue;
                }

                for (var cell = 0; cell < cells.Count; cell++)
                {
                    if (cells[cell] == '-')
                    {
                        continue;
                    }

                    if (ReadStroke(cells[cell]) is not { } stroke)
                    {
                        Error(number, $"неизвестный знак «{cells[cell]}», возможны - x X g o O");
                        break;
                    }

                    if (stroke.Open && row.Drum is not Drum.HiHat)
                    {
                        Error(number, "открытый удар «o» бывает только у хай-хэта");
                        break;
                    }

                    var tick = cell * (Lesson.TicksPerWhole / (int)grid);
                    var opening = row.Drum is Drum.HiHat ? (stroke.Open ? Opening.Open : Opening.Closed) : Opening.None;
                    var note = new LessonNote(tick, new Pad(row.Drum, row.Zone, opening), stroke.Stroke, strict || row.Named);
                    if (!notes.TryAdd((tick, row.Drum), note))
                    {
                        Error(number, $"две ноты одного барабана на одной доле ({cell + 1}-й)");
                        break;
                    }
                }
            }

            return new Bar(grid, [.. notes.Values.OrderBy(note => note.Tick).ThenBy(note => RowOf(note.Pad.Drum))]);
        }

        private static (Drum Drum, Zone Zone, bool Named)? ReadRowName(string name)
        {
            var parts = name.Split('.');
            if (parts.Length > 2 || Rows.Find(row => row.Code == parts[0]) is not { Code: not null } known)
            {
                return null;
            }

            if (parts.Length == 1)
            {
                return (known.Drum, Zone.Main, false);
            }

            var zone = known.Zones.FindIndex(candidate => candidate.ToString().ToLowerInvariant() == parts[1]);
            return zone < 0 ? null : (known.Drum, known.Zones[zone], true);
        }

        private static (Stroke Stroke, bool Open)? ReadStroke(char symbol) => symbol switch
        {
            'x' => (Stroke.Normal, false),
            'X' => (Stroke.Accent, false),
            'g' => (Stroke.Ghost, false),
            'o' => (Stroke.Normal, true),
            'O' => (Stroke.Accent, true),
            _ => null,
        };
    }
}
