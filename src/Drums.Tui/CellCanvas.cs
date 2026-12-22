using System.Text;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace Drums.Tui;

public enum Tone { Normal, Dim, Good, Warning, Bad, Strong }

/// <summary>Кадр из клеток. Выводится целиком, поэтому не мерцает.</summary>
public sealed class CellCanvas(int width, int height) : Renderable, IEquatable<CellCanvas>
{
    private readonly (char Symbol, Tone Tone, bool Lit)[] _cells =
        [.. Enumerable.Repeat((' ', Tone.Normal, false), width * height)];

    public int Width => width;

    public int Height => height;

    public char this[int x, int y] => Contains(x, y) ? _cells[(y * width) + x].Symbol : ' ';

    /// <summary>Что не поместилось, обрезается.</summary>
    public void Put(int x, int y, char symbol, Tone tone = Tone.Normal)
    {
        if (Contains(x, y))
        {
            _cells[(y * width) + x] = (symbol, tone, _cells[(y * width) + x].Lit);
        }
    }

    public void Write(int x, int y, string text, Tone tone = Tone.Normal)
    {
        foreach (var (index, symbol) in text.Index())
        {
            Put(x + index, y, symbol, tone);
        }
    }

    /// <summary>Подсвечивает клетку, не меняя её содержимого.</summary>
    public void Light(int x, int y)
    {
        if (Contains(x, y))
        {
            _cells[(y * width) + x].Lit = true;
        }
    }

    public bool IsLitAt(int x, int y) => _cells[(y * width) + x].Lit;

    public Tone ToneAt(int x, int y) => _cells[(y * width) + x].Tone;

    public bool Equals(CellCanvas? other) =>
        other is not null && other.Width == Width && other.Height == Height && _cells.AsSpan().SequenceEqual(other._cells);

    public override bool Equals(object? obj) => Equals(obj as CellCanvas);

    public override int GetHashCode() => HashCode.Combine(Width, Height);

    public override string ToString() =>
        string.Join('\n', _cells.Chunk(Width).Select(row => new string([.. row.Select(cell => cell.Symbol)]).TrimEnd()));

    protected override IEnumerable<Segment> Render(RenderOptions options, int maxWidth)
    {
        for (var y = 0; y < Height; y++)
        {
            var row = _cells.AsMemory(y * Width, Math.Min(Width, maxWidth));
            for (var x = 0; x < row.Length;)
            {
                var (_, tone, lit) = row.Span[x];
                var text = new StringBuilder();
                for (; x < row.Length && row.Span[x].Tone == tone && row.Span[x].Lit == lit; x++)
                {
                    text.Append(row.Span[x].Symbol);
                }

                yield return new Segment(text.ToString(), StyleOf(tone, lit));
            }

            yield return Segment.LineBreak;
        }
    }

    protected override Measurement Measure(RenderOptions options, int maxWidth) => new(Math.Min(Width, maxWidth), Math.Min(Width, maxWidth));

    private bool Contains(int x, int y) => x >= 0 && x < width && y >= 0 && y < height;

    private static Style StyleOf(Tone tone, bool lit) => new(
        tone switch
        {
            Tone.Dim => Color.Grey,
            Tone.Good => Color.Green,
            Tone.Warning => Color.Yellow,
            Tone.Bad => Color.Red,
            _ => null,
        },
        lit ? Color.Blue : null,
        tone is Tone.Strong or Tone.Good or Tone.Warning or Tone.Bad ? Decoration.Bold : null);
}
