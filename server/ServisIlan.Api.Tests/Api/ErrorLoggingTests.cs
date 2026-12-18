using System.Net;
using Microsoft.Extensions.Logging;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Api;

/// <summary>
/// GERÇEK PostgreSQL hatalarında günlük hacmi: istek başına TEK kayıt. Eskiden aynı hata için ExceptionHandlingMiddleware'in yanı sıra
/// EF Core da komut ve sorgu/kayıt hatasını Error + yığınla yazıyordu (istek başına 3 kayıt, ~12 KB). İstemcinin değerinden doğan
/// veritabanı hataları (NUL, uzun metin) 400 + yığınsız Warning olur; gerçek sunucu hatası Error + yığın olarak kalır.
/// Veritabanı gerektirir; veritabanı gerektirmeyen karşılığı <see cref="InputRobustnessTests"/>.
/// </summary>
public class ErrorLoggingTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient client = factory.CreateClient();

    private List<CapturedLog> Problems() => factory.Logs.Entries.Where(e => e.Level >= LogLevel.Warning).ToList();

    [Theory]
    [InlineData("/probe/db-nul", "22021")]
    [InlineData("/probe/db-too-long", "22001")]
    public async Task A_database_error_caused_by_the_clients_value_is_400_with_a_single_short_warning(string url, string state)
    {
        factory.Logs.Clear();
        using var response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("validation_error", (await response.ReadErrorAsync()).Code);

        var problem = Assert.Single(Problems());
        Assert.Equal(LogLevel.Warning, problem.Level);
        Assert.EndsWith(nameof(ExceptionHandlingMiddleware), problem.Category);
        Assert.Contains(state, problem.Message);
        Assert.DoesNotContain("   at ", problem.Message);
        Assert.DoesNotContain("SELECT", problem.Message);
    }

    [Fact]
    public async Task A_real_server_side_database_error_is_one_error_record_with_the_stack_and_no_ef_core_duplicates()
    {
        factory.Logs.Clear();
        using var response = await client.GetAsync("/probe/db-broken-sql");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("server_error", (await response.ReadErrorAsync()).Code);

        var problem = Assert.Single(Problems());
        Assert.Equal(LogLevel.Error, problem.Level);
        Assert.EndsWith(nameof(ExceptionHandlingMiddleware), problem.Category);
        Assert.Contains("PostgresException", problem.Message);
        Assert.Contains("42601", problem.Message);
        Assert.Contains("   at ", problem.Message);
        Assert.DoesNotContain(factory.Logs.Entries, e => e.Category.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) && e.Level >= LogLevel.Warning);
    }
}
