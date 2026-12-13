using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Audit;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Features;

public class AuditExtensionsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Audit_is_written_with_the_business_change_in_one_save_with_camelCase_json_detail()
    {
        var (actorId, _) = await factory.SeedUserAsync(staffRole: StaffRole.Admin);
        var targetId = Guid.NewGuid();

        await factory.WithDbAsync(async db =>
        {
            db.Audit(factory.Clock, actorId, "listing.reject", "listing", targetId, new { Reason = "Eksik bilgi", PreviousStatus = ModerationStatus.Pending });
            await db.SaveChangesAsync();
        });

        var row = await factory.WithDbAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.TargetId == targetId.ToString()));
        Assert.Equal(actorId, row.ActorId);
        Assert.Equal("listing.reject", row.Action);
        Assert.Equal("listing", row.TargetType);
        Assert.Equal(factory.Clock.GetUtcNow(), row.At);
        using var detail = JsonDocument.Parse(row.Detail!);
        Assert.Equal("Eksik bilgi", detail.RootElement.GetProperty("reason").GetString());
        Assert.Equal("pending", detail.RootElement.GetProperty("previousStatus").GetString());
    }

    [Fact]
    public async Task Audit_is_not_saved_until_the_caller_saves_so_it_rolls_back_with_the_change()
    {
        var marker = Guid.NewGuid();
        await factory.WithDbAsync(db =>
        {
            db.Audit(factory.Clock, null, "user.test", "user", marker);
            return Task.CompletedTask;     // SaveChanges çağrılmadı
        });
        Assert.False(await factory.WithDbAsync(db => db.AuditLogs.AnyAsync(a => a.TargetId == marker.ToString())));
    }

    [Fact]
    public async Task System_actions_have_no_actor_and_no_detail()
    {
        var marker = Guid.NewGuid();
        await factory.WithDbAsync(async db =>
        {
            db.Audit(factory.Clock, null, "admin.assigned", "user", marker);
            await db.SaveChangesAsync();
        });
        var row = await factory.WithDbAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.TargetId == marker.ToString()));
        Assert.Null(row.ActorId);
        Assert.Null(row.Detail);
    }

    [Fact]
    public async Task Oversized_detail_is_replaced_by_a_marker_rather_than_stored()
    {
        var marker = Guid.NewGuid();
        await factory.WithDbAsync(async db =>
        {
            db.Audit(factory.Clock, null, "user.test", "user", marker, new { blob = new string('x', 10_000) });
            await db.SaveChangesAsync();
        });
        var row = await factory.WithDbAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.TargetId == marker.ToString()));
        // jsonb boşlukları normalleştirir; içeriği ayrıştırarak karşılaştır.
        using var detail = JsonDocument.Parse(row.Detail!);
        Assert.True(detail.RootElement.GetProperty("truncated").GetBoolean());
    }

    [Theory]
    [InlineData("", "listing")]
    [InlineData("listing.approve", "")]
    public async Task Missing_action_or_target_type_is_a_programming_error(string action, string targetType)
    {
        await factory.WithDbAsync(db =>
        {
            Assert.ThrowsAny<ArgumentException>(() => db.Audit(factory.Clock, null, action, targetType));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Too_long_names_are_rejected_before_they_hit_the_database()
    {
        await factory.WithDbAsync(db =>
        {
            Assert.Throws<ArgumentException>(() => db.Audit(factory.Clock, null, new string('a', 81), "user"));
            Assert.Throws<ArgumentException>(() => db.Audit(factory.Clock, null, "user.test", new string('a', 41)));
            Assert.Throws<ArgumentException>(() => db.Audit(factory.Clock, null, "user.test", "user", new string('1', 65)));
            return Task.CompletedTask;
        });
    }
}
