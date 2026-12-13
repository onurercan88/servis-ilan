using System.Net;
using System.Net.Sockets;
using System.Text;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Api;

/// <summary>Ağ katmanı korumaları (gerçek Kestrel): parçalı (Content-Length'siz) gövdeler, başlık sınırı, sunucu başlığı.</summary>
public class KestrelLimitTests(KestrelApiFactory factory) : IClassFixture<KestrelApiFactory>
{
    private HttpClient Client() => factory.CreateDefaultClient();

    // Uzunluğu bilinmeyen akış: HttpClient "Transfer-Encoding: chunked" gönderir (Content-Length yok).
    private sealed class UnknownLengthContent(int bytes) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            var buffer = Encoding.ASCII.GetBytes(new string('a', 512));
            for (var written = 0; written < bytes; written += buffer.Length)
            {
                await stream.WriteAsync(buffer);
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    [Fact]
    public async Task Chunked_body_over_the_configured_json_limit_is_refused_with_the_contract_413()
    {
        using var content = new UnknownLengthContent(8 * 1024);
        content.Headers.TryAddWithoutValidation("Content-Type", "application/json");
        var response = await Client().PostAsync("/probe/size", content);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("too_large", (await response.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Chunked_body_under_the_limit_is_accepted()
    {
        using var content = new UnknownLengthContent(1024);
        content.Headers.TryAddWithoutValidation("Content-Type", "application/json");
        var response = await Client().PostAsync("/probe/size", content);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Declared_oversize_body_is_refused_without_reading_it()
    {
        var response = await Client().PostAsync("/probe/size", new ByteArrayContent(new byte[16 * 1024]));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("too_large", (await response.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Upload_endpoints_get_the_larger_upload_limit_even_for_chunked_bodies()
    {
        using var small = new UnknownLengthContent(64 * 1024);          // JSON sınırının (2 KB) çok üstünde, yükleme sınırının altında
        var ok = await Client().PostAsync("/probe/upload", small);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);

        using var huge = new UnknownLengthContent(5 * 1024 * 1024 + 80 * 1024);
        var tooBig = await Client().PostAsync("/probe/upload", huge);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooBig.StatusCode);
    }

    [Fact]
    public async Task Server_header_is_not_exposed()
    {
        var response = await Client().GetAsync("/probe/anonymous");
        Assert.False(response.Headers.Contains("Server"));
    }

    [Fact]
    public async Task Oversized_request_headers_are_rejected_by_the_server_before_the_application()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/probe/anonymous");
        request.Headers.TryAddWithoutValidation("X-Junk", new string('x', 40 * 1024));
        var response = await Client().SendAsync(request);
        Assert.Equal((HttpStatusCode)431, response.StatusCode);
    }

    [Fact]
    public async Task Real_connections_are_keyed_by_the_real_remote_address()
    {
        var json = await (await Client().GetAsync("/probe/network")).ReadElementAsync();
        Assert.Equal("127.0.0.1/32", json.GetProperty("key").GetString());
    }
}
