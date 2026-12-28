using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using QRCoder;

namespace Drums.Web;

/// <summary>Ссылки, по которым открывается страница.</summary>
public static class WebLinks
{
    public static string To(string host, int port, WebKey key) => $"http://{host}:{port}/?key={key.Value}";

    /// <summary>Что напечатать при запуске.</summary>
    /// <param name="address">Адрес в домашней сети. Нет, если сети нет.</param>
    /// <param name="name">Имя компьютера в домашней сети.</param>
    public static string Greeting(WebOptions options, int port, WebKey key, IPAddress? address, string? name)
    {
        var here = $"На этом компьютере:  {To("localhost", port, key)}";
        const string stop = "Ctrl+C - закончить. Терминальную версию на это время закройте.";
        if (options.IsLocal)
        {
            return $"{here}\n\n{stop}";
        }

        if (address is null)
        {
            return $"{here}\n\nСеть не найдена: подключите компьютер к Wi-Fi, чтобы открыть страницу на планшете.\n\n{stop}";
        }

        var link = To($"{address}", port, key);
        var byName = name is null ? "" : $"\nИли по имени:         {To(name, port, key)}";
        return $"{Qr(link)}\nНа iPad или iPhone:   {link}{byName}\n{here}\n\nУстройства должны быть в одной сети. {stop}";
    }

    /// <summary>Адрес в той сети, через которую компьютер выходит наружу.</summary>
    public static IPAddress? HomeAddress() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(card => card.OperationalStatus is OperationalStatus.Up && card.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
        .Select(card => card.GetIPProperties())
        .OrderBy(card => card.GatewayAddresses.Any(gateway => gateway.Address.AddressFamily is AddressFamily.InterNetwork) ? 0 : 1)
        .SelectMany(card => card.UnicastAddresses)
        .Select(found => found.Address)
        .FirstOrDefault(address => address.AddressFamily is AddressFamily.InterNetwork && !IPAddress.IsLoopback(address));

    /// <summary>Имя, которое не меняется вместе с адресом. На Mac оно может отличаться от имени узла.</summary>
    public static string? HomeName()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return $"{Environment.MachineName}.local";
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo("/usr/sbin/scutil", ["--get", "LocalHostName"]) { RedirectStandardOutput = true });
            var name = process?.StandardOutput.ReadToEnd().Trim();
            return string.IsNullOrEmpty(name) ? null : $"{name}.local";
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException)
        {
            return null;
        }
    }

    private static string Qr(string link)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(link, QRCodeGenerator.ECCLevel.L);
        using var code = new AsciiQRCode(data);
        return code.GetGraphicSmall();
    }
}
