using System.Net;
using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Abuse;

/// <summary>
/// İstemci ağı anahtarı SMS/kota sınırlarının temelidir; sahte X-Forwarded-For ile sınır atlatılamamalıdır.
/// "X-Test-Remote-Ip" doğrudan bağlanan adresi taklit eder (üretimde Caddy'nin adresi).
/// </summary>
public class ClientNetworkTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static async Task<string> KeyAsync(ApiFactory factory, string? remote, string? forwardedFor)
    {
        var client = factory.CreateClient();
        if (remote is not null)
        {
            client.DefaultRequestHeaders.Add("X-Test-Remote-Ip", remote);
        }

        if (forwardedFor is not null)
        {
            client.DefaultRequestHeaders.Add("X-Forwarded-For", forwardedFor);
        }

        var json = await (await client.GetAsync("/probe/network")).ReadElementAsync();
        return json.GetProperty("key").GetString()!;
    }

    [Fact]
    public async Task Without_a_forwarded_header_the_direct_address_is_used() =>
        Assert.Equal("127.0.0.1/32", await KeyAsync(factory, null, null));

    [Fact]
    public async Task Trusted_loopback_proxy_forwarded_address_is_accepted() =>
        Assert.Equal("203.0.113.7/32", await KeyAsync(factory, null, "203.0.113.7"));

    [Theory]
    [InlineData("172.18.0.2")]      // Docker özel ağı (varsayılan güvenilen 172.16.0.0/12)
    [InlineData("172.31.255.254")]
    [InlineData("::1")]
    public async Task Default_trusted_proxy_networks_are_honored(string remote) =>
        Assert.Equal("203.0.113.7/32", await KeyAsync(factory, remote, "203.0.113.7"));

    [Theory]
    [InlineData("8.8.8.8")]          // genel internet
    [InlineData("10.0.0.5")]         // özel ama varsayılan listede değil
    [InlineData("172.32.0.1")]       // 172.16.0.0/12 dışında
    [InlineData("192.168.1.10")]
    public async Task Forwarded_header_from_an_untrusted_peer_is_ignored_so_it_cannot_be_spoofed(string remote) =>
        Assert.Equal($"{remote}/32", await KeyAsync(factory, remote, "1.2.3.4"));

    [Fact]
    public async Task A_client_cannot_prepend_fake_addresses_to_the_forwarded_chain() =>
        // Güvenilen vekil gerçek istemciyi SONA ekler; öndeki sahte adres (ForwardLimit=1) yok sayılır.
        Assert.Equal("203.0.113.7/32", await KeyAsync(factory, null, "1.1.1.1, 203.0.113.7"));

    [Fact]
    public async Task Ipv6_clients_are_keyed_by_their_64_bit_prefix()
    {
        var a = await KeyAsync(factory, null, "2001:db8:1:2:aaaa:bbbb:cccc:dddd");
        var b = await KeyAsync(factory, null, "2001:db8:1:2:1:2:3:4");
        var other = await KeyAsync(factory, null, "2001:db8:1:3::1");
        Assert.Equal("2001:db8:1:2::/64", a);
        Assert.Equal(a, b);
        Assert.NotEqual(a, other);
    }

    [Fact]
    public async Task Ipv4_mapped_ipv6_addresses_collapse_to_the_ipv4_key() =>
        Assert.Equal("203.0.113.7/32", await KeyAsync(factory, null, "::ffff:203.0.113.7"));

    [Fact]
    public async Task Garbage_forwarded_header_falls_back_to_the_direct_address() =>
        Assert.Equal("127.0.0.1/32", await KeyAsync(factory, null, "bu-bir-adres-degil"));

    [Fact]
    public async Task Explicit_known_proxies_replace_the_default_trust_list()
    {
        using var custom = new ConfiguredApiFactory("Testing", s => s["Proxy:KnownProxies:0"] = "10.1.1.1");
        Assert.Equal("203.0.113.7/32", await KeyAsync(custom, "10.1.1.1", "203.0.113.7"));
        // Varsayılan loopback güveni artık yok.
        Assert.Equal("127.0.0.1/32", await KeyAsync(custom, null, "203.0.113.7"));
    }

    [Fact]
    public async Task Known_networks_in_cidr_form_are_trusted()
    {
        using var custom = new ConfiguredApiFactory("Testing", s => s["Proxy:KnownNetworks:0"] = "10.0.0.0/8");
        Assert.Equal("203.0.113.7/32", await KeyAsync(custom, "10.20.30.40", "203.0.113.7"));
        Assert.Equal("11.0.0.1/32", await KeyAsync(custom, "11.0.0.1", "203.0.113.7"));
    }

    [Fact]
    public void Key_helpers_handle_missing_and_special_addresses()
    {
        Assert.Equal("unknown/0", ClientNetwork.KeyFor(null));
        Assert.Equal("::/64", ClientNetwork.KeyFor(IPAddress.IPv6Loopback));
        Assert.Equal("10.0.0.1/32", ClientNetwork.KeyFor(IPAddress.Parse("::ffff:10.0.0.1")));
        Assert.Equal("2001:db8::/64", ClientNetwork.KeyFor(IPAddress.Parse("2001:db8::1")));
    }
}
