using Drums.App;
using SoundFlow.Abstracts;
using SoundFlow.Abstracts.Devices;
using SoundFlow.Backends.MiniAudio;
using SoundFlow.Backends.MiniAudio.Devices;
using SoundFlow.Enums;
using SoundFlow.Structs;

namespace Drums.Infrastructure;

/// <summary>Клик через звуковой выход компьютера, в том числе через USB-звук модуля.</summary>
internal sealed class AudioClickOutput : IClickOutput
{
    private const int PreferredRate = 48000;
    private static readonly TimeSpan WarmUp = TimeSpan.FromSeconds(2);

    private readonly MiniAudioEngine _engine;
    private readonly AudioPlaybackDevice _device;
    private readonly ClickMixer _mixer;

    private AudioClickOutput(IClock clock, MiniAudioEngine engine, DeviceInfo info)
    {
        // Родная частота карты: при пересчёте буферы приходят неровно.
        var rates = (info.SupportedDataFormats ?? []).Select(format => (int)format.SampleRate).Where(rate => rate is > 0 and <= PreferredRate);
        var format = new AudioFormat { Format = SampleFormat.F32, Channels = 2, SampleRate = rates.DefaultIfEmpty(PreferredRate).Max() };
        _engine = engine;
        _mixer = new ClickMixer(format.SampleRate);
        _device = engine.InitializePlaybackDevice(info, format, new MiniAudioDeviceConfig { PeriodSizeInMilliseconds = 5 });
        _device.MasterMixer.AddComponent(new Source(engine, format, _mixer, clock));
    }

    public string? Problem => _device.IsRunning ? null : "Звуковой выход остановился";

    public static IReadOnlyList<AudioOutput> List()
    {
        using var engine = new MiniAudioEngine();
        engine.UpdateAudioDevicesInfo();
        return [.. engine.PlaybackDevices.Select(device => new AudioOutput(device.Name, device.IsDefault))];
    }

    public static ClickOpening Open(IClock clock, string name)
    {
        var engine = new MiniAudioEngine();
        AudioClickOutput? output = null;
        try
        {
            engine.UpdateAudioDevicesInfo();
            var devices = engine.PlaybackDevices.Where(device => device.Name == name).ToList();
            if (devices.Count == 0)
            {
                engine.Dispose();
                return new ClickUnavailable($"Звуковой выход {name} не найден");
            }

            output = new AudioClickOutput(clock, engine, devices[0]);
            output._device.Start();
            if (SpinWait.SpinUntil(() => output._mixer.IsSteady, WarmUp))
            {
                return new ClickReady(output);
            }

            output.Dispose();
            return new ClickUnavailable($"Звуковой выход {name} не отвечает");
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // SoundFlow не описывает свои исключения, а без звука приложение должно работать.
            if (output is null)
            {
                engine.Dispose();
            }
            else
            {
                output.Dispose();
            }

            return new ClickUnavailable($"Звуковой выход {name} не открылся: {error.Message}");
        }
    }

    public void Schedule(TimedClick click) => _mixer.Schedule(click);

    public void Cancel() => _mixer.Cancel();

    public void Dispose()
    {
        _device.Dispose();
        _engine.Dispose();
    }

    private sealed class Source(AudioEngine engine, AudioFormat format, ClickMixer mixer, IClock clock) : SoundComponent(engine, format)
    {
        protected override void GenerateAudio(Span<float> buffer, int channels) => mixer.Render(buffer, channels, clock.Now);
    }
}
