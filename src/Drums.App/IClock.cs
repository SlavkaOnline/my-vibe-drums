namespace Drums.App;

/// <summary>Монотонные часы, общие для ударов, клика и ползунка.</summary>
public interface IClock
{
    TimeSpan Now { get; }
}
