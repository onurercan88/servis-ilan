using System.Text.RegularExpressions;
using ServisIlan.Api.Tests.Demo;

namespace ServisIlan.Api.Tests.Configuration;

/// <summary>
/// Testte koşulamayan dağıtım dosyalarının bilinen hataları geri gelmesin (Caddy burada çalıştırılamaz; metin denetlenir).
/// </summary>
public class DeploymentFilesTests
{
    private static string Read(params string[] parts) =>
        string.Join('\n', File.ReadAllLines(DemoTestSupport.RepoFile(parts)).Where(l => !l.TrimStart().StartsWith('#')));

    [Fact]
    public void The_Caddyfile_uses_no_response_only_header_operator_inside_reverse_proxy() =>
        // "header_down ?Alan" yapılandırma hatasıdır: Caddy hiç açılmaz.
        Assert.DoesNotMatch(@"header_(up|down)\s+\?", Read("server", "Caddyfile"));

    [Fact]
    public void The_access_log_redacts_search_parameters()
    {
        var caddyfile = Read("server", "Caddyfile");

        Assert.Matches(@"format\s+filter\s*\{\s*wrap\s+json\s+request>uri\s+query\s*\{", caddyfile);
        Assert.Matches(@"replace\s+query\s+REDACTED", caddyfile);   // yönetici araması: ad ya da telefon
        Assert.Matches(@"replace\s+q\s+REDACTED", caddyfile);       // herkese açık arama metni
    }

    [Fact]
    public void No_NuGet_reference_of_the_server_floats_between_the_pinned_Entity_Framework_packages()
    {
        var project = File.ReadAllText(DemoTestSupport.RepoFile("server", "ServisIlan.Api", "ServisIlan.Api.csproj"));

        var references = Regex.Matches(project, "PackageReference Include=\"(?<name>[^\"]*EntityFrameworkCore[^\"]*)\" Version=\"(?<version>[^\"]+)\"");

        Assert.Equal(4, references.Count);
        Assert.All(references, m => Assert.DoesNotContain("*", m.Groups["version"].Value));
    }
}
