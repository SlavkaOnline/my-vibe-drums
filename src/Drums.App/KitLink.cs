namespace Drums.App;

public sealed record KitMissing(string Reason);

public union KitLink(Connected, KitMissing)
{
    /// <summary>Подключается к установке, которую запомнила настройка.</summary>
    public static KitLink Open(IDrumInputs inputs, string? device)
    {
        var port = device is null ? null : KitNames.Closest(inputs.List(), port => port.Name, device);
        if (port is null)
        {
            return new KitMissing("Установка не подключена. Включите модуль, проверьте кабель и нажмите пробел ещё раз.");
        }

        return inputs.Connect(port.Id) switch
        {
            Connected connected => connected,
            PortUnavailable unavailable => new KitMissing($"Не удалось открыть {port.Name}: {unavailable.Reason}"),
            PortNotFound => new KitMissing($"Устройство {port.Name} уже отключено"),
        };
    }
}
