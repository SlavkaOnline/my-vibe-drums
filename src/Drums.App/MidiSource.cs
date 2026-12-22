using Drums.Core;

namespace Drums.App;

public sealed record SongRead(MidiSong Song);

public sealed record SongUnreadable(string Reason);

public union SongReading(SongRead, SongUnreadable);

public interface IMidiFiles
{
    SongReading Read(string path);
}
