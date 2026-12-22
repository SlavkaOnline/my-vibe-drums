using Melanchall.DryWetMidi.Common;
using Melanchall.DryWetMidi.Core;
using Melanchall.DryWetMidi.Multimedia;

namespace Drums.IntegrationTests;

/// <summary>Виртуальная установка: события проходят через настоящий MIDI-драйвер системы.</summary>
internal sealed class VirtualDrumKit : IDisposable
{
    private static readonly FourBitNumber DrumChannel = (FourBitNumber)9;
    private readonly TaskCompletionSource _noticed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly VirtualDevice _device;

    public VirtualDrumKit()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Виртуальное MIDI-устройство проверяется только на macOS");
        Name = $"drums-test-{Guid.NewGuid():N}";
        EndpointsWatcher.Instance.EndpointAdded += OnEndpointAdded;
        _device = VirtualDevice.Create(Name);
    }

    public string Name { get; }

    public void Strike(int note, int velocity = 100)
    {
        Send(new NoteOnEvent((SevenBitNumber)note, (SevenBitNumber)velocity) { Channel = DrumChannel });
        Send(new NoteOffEvent((SevenBitNumber)note, (SevenBitNumber)0) { Channel = DrumChannel });
    }

    public void MovePedal(int value) =>
        Send(new ControlChangeEvent((SevenBitNumber)4, (SevenBitNumber)value) { Channel = DrumChannel });

    public void Send(MidiEvent midiEvent) => _device.OutputEndpoint.SendEvent(midiEvent);

    /// <summary>
    /// Отключает установку. Сначала ждёт, пока система её заметит: устройство,
    /// исчезнувшее раньше, наблюдатель не считает отключённым.
    /// </summary>
    public async Task UnplugAsync()
    {
        await _noticed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Dispose();
    }

    public void Dispose()
    {
        EndpointsWatcher.Instance.EndpointAdded -= OnEndpointAdded;
        _device.Dispose();
    }

    private void OnEndpointAdded(object? sender, EndpointAddedRemovedEventArgs args)
    {
        try
        {
            if (args.Endpoint is InputEndpoint && args.Endpoint.Name == Name)
            {
                _noticed.TrySetResult();
            }
        }
        catch (MidiException)
        {
            // Установка соседнего теста уже исчезла. Исключение отсюда остановило бы наблюдатель для всех.
        }
    }
}
