using System.Net;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Moderation;

/// <summary>Yanlış yapılandırma açılışta yakalanır: uygulama açılmaz (diğer seçeneklerle aynı kural).</summary>
public class ModerationOptionsTests
{
    private static string AllMessages(Exception exception)
    {
        var parts = new List<string>();
        for (var current = exception; current is not null; current = current.InnerException!)
        {
            parts.Add(current.Message);
        }

        return string.Join(" | ", parts);
    }

    private static void AssertStartupFails(Action<IDictionary<string, string?>> configure, string expected)
    {
        using var factory = new ConfiguredApiFactory("Testing", configure);
        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        var text = AllMessages(exception);
        Assert.True(text.Contains(expected, StringComparison.Ordinal), $"'{expected}' bulunamadı. Mesaj: {text}");
    }

    [Theory]
    [InlineData("Abuse:Moderation:AdminSearchPerHour", "0")]
    [InlineData("Abuse:Moderation:AdminSearchQueryMaxLength", "0")]
    public void Moderation_limits_must_be_positive(string key, string value) =>
        AssertStartupFails(s => s[key] = value, key);

    [Theory]
    [InlineData("Notifications:ListMax", "0")]
    [InlineData("Notifications:ListMax", "5000")]
    [InlineData("Notifications:ExpiryLeadHours", "0")]
    [InlineData("Notifications:ExpiryLeadHours", "500")]
    [InlineData("Notifications:ExpiryJobIntervalMinutes", "0")]
    [InlineData("Notifications:ExpiryBatchSize", "0")]
    [InlineData("Notifications:RetentionDays", "-1")]
    [InlineData("Notifications:RetentionDays", "3")]
    public void Notification_settings_are_range_checked(string key, string value) =>
        AssertStartupFails(s => s[key] = value, key);

    [Fact]
    public async Task The_documented_defaults_start_fine()
    {
        using var factory = new ConfiguredApiFactory("Testing", _ => { });
        Assert.Equal(HttpStatusCode.NotFound, (await factory.CreateClient().GetAsync("/api/yok")).StatusCode);
    }
}
