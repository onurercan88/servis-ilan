using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using ServisIlan.Api.Data;

namespace ServisIlan.Api.Tests.Infrastructure;

/// <summary>İstekler için konan kısa komut zaman aşımı açılıştaki migration'lara uygulanmaz.</summary>
public class MigrationTimeoutTests
{
    private sealed class Recorder : DbCommandInterceptor
    {
        public ConcurrentBag<int> Timeouts { get; } = [];

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.CommandSource == CommandSource.Migrations)
            {
                Timeouts.Add(command.CommandTimeout);
            }

            return new(result);
        }
    }

    private sealed class RecordingFactory : ApiFactory
    {
        public Recorder Recorder { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.ConfigureDbContext<AppDbContext>(o => o.AddInterceptors(Recorder)));
        }
    }

    [Fact]
    public async Task Startup_migrations_get_ten_minutes_while_requests_keep_the_short_timeout()
    {
        using var factory = new RecordingFactory();
        _ = factory.CreateClient();

        Assert.NotEmpty(factory.Recorder.Timeouts);
        Assert.All(factory.Recorder.Timeouts, seconds => Assert.Equal(600, seconds));
        Assert.Equal(5, await factory.WithDbAsync(db => Task.FromResult(db.Database.GetCommandTimeout())));
    }
}
