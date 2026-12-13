using System.Net;
using System.Net.Sockets;

namespace ServisIlan.Api.Infrastructure.Abuse;

/// <summary>
/// İsteği yapan istemcinin ağı. Gerçek IP, ForwardedHeaders ara katmanı tarafından yalnızca GÜVENİLEN
/// vekilden (Proxy:KnownProxies / KnownNetworks) gelen X-Forwarded-For ile belirlenir; başka kaynaktan
/// gelen başlık sahtedir ve yok sayılır. Anahtar: IPv4 için /32, IPv6 için /64 öneki (bir IPv6 kullanıcısı
/// kendi /64 aralığında adresi serbestçe değiştirebildiği için tek adres sayılmaz).
/// </summary>
public interface IClientNetwork
{
    IPAddress? Address { get; }

    /// <summary>Örn. "203.0.113.7/32" ya da "2001:db8:1:2::/64"; adres yoksa "unknown/0".</summary>
    string Key { get; }
}

public static class ClientNetwork
{
    public const string Unknown = "unknown/0";

    public static IPAddress? AddressOf(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;
        return address is { IsIPv4MappedToIPv6: true } ? address.MapToIPv4() : address;
    }

    public static string KeyFor(IPAddress? address)
    {
        if (address is null)
        {
            return Unknown;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return $"{address}/32";
        }

        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, bytes.Length - 8);
        return $"{new IPAddress(bytes)}/64";
    }

    public static string KeyOf(HttpContext context) => KeyFor(AddressOf(context));
}

internal sealed class HttpClientNetwork(IHttpContextAccessor accessor) : IClientNetwork
{
    public IPAddress? Address => accessor.HttpContext is { } context ? ClientNetwork.AddressOf(context) : null;

    public string Key => ClientNetwork.KeyFor(Address);
}
