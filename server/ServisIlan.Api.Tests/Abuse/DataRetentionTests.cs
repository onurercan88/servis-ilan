using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Files;
using ServisIlan.Api.Infrastructure.Maintenance;
using ServisIlan.Api.Infrastructure.Options;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Abuse;

/// <summary>Bakım işi eski kayıtları siler, yenilerine dokunmaz. Zaman TestClock'tan gelir.</summary>
public class DataRetentionTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Old_rows_are_deleted_and_recent_rows_are_kept()
    {
        var now = factory.Clock.GetUtcNow();
        var (userId, _) = await factory.SeedUserAsync();
        var marker = Guid.NewGuid().ToString("N");

        await factory.WithDbAsync(async db =>
        {
            db.SmsSendLogs.AddRange(
                new SmsSendLog { PhoneHash = marker + "old", Network = "n", CreatedAt = now - TimeSpan.FromDays(8), Result = SmsSendResult.Sent },
                new SmsSendLog { PhoneHash = marker + "new", Network = "n", CreatedAt = now - TimeSpan.FromDays(6), Result = SmsSendResult.Sent });
            db.OtpChallenges.AddRange(
                new OtpChallenge { Phone = "5000000011", CodeHash = new byte[32], CreatedAt = now - TimeSpan.FromDays(3), ExpiresAt = now - TimeSpan.FromDays(2) },
                new OtpChallenge { Phone = "5000000012", CodeHash = new byte[32], CreatedAt = now - TimeSpan.FromHours(2), ExpiresAt = now - TimeSpan.FromHours(1) });
            db.AuthTokens.AddRange(
                new AuthToken { TokenHash = TokenCodec.Hash(TokenCodec.Generate()), UserId = userId, CreatedAt = now - TimeSpan.FromDays(200), LastUsedAt = now - TimeSpan.FromDays(100), ExpiresAt = now - TimeSpan.FromDays(31) },
                new AuthToken { TokenHash = TokenCodec.Hash(TokenCodec.Generate()), UserId = userId, CreatedAt = now - TimeSpan.FromDays(200), LastUsedAt = now - TimeSpan.FromDays(100), ExpiresAt = now + TimeSpan.FromDays(10), RevokedAt = now - TimeSpan.FromDays(40) },
                new AuthToken { TokenHash = TokenCodec.Hash(TokenCodec.Generate()), UserId = userId, CreatedAt = now - TimeSpan.FromDays(40), LastUsedAt = now, ExpiresAt = now - TimeSpan.FromDays(5) });
            db.UsageCounters.AddRange(
                new UsageCounter { Bucket = "t", Subject = marker + "old", WindowStart = now.AddDays(-3), Count = 1, ExpiresAt = now.AddDays(-2) },
                new UsageCounter { Bucket = "t", Subject = marker + "new", WindowStart = now, Count = 1, ExpiresAt = now.AddDays(1) });
            await db.SaveChangesAsync();
        });

        RetentionReport report;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            report = await scope.ServiceProvider.GetRequiredService<DataRetentionJob>().RunAsync(CancellationToken.None);
        }

        Assert.Equal(1, report.SmsLogs);
        Assert.Equal(1, report.OtpChallenges);
        Assert.Equal(2, report.AuthTokens);
        Assert.Equal(1, report.UsageCounters);

        await factory.WithDbAsync(async db =>
        {
            Assert.False(await db.SmsSendLogs.AnyAsync(l => l.PhoneHash == marker + "old"));
            Assert.True(await db.SmsSendLogs.AnyAsync(l => l.PhoneHash == marker + "new"));
            Assert.False(await db.OtpChallenges.AnyAsync(c => c.Phone == "5000000011"));
            Assert.True(await db.OtpChallenges.AnyAsync(c => c.Phone == "5000000012"));
            Assert.False(await db.UsageCounters.AnyAsync(c => c.Subject == marker + "old"));
            Assert.True(await db.UsageCounters.AnyAsync(c => c.Subject == marker + "new"));
            // Süresi 5 gün önce dolan anahtar 30 günlük saklama içinde: durur. Aktif kullanıcının anahtarı da.
            Assert.True(await db.AuthTokens.AnyAsync(t => t.UserId == userId && t.ExpiresAt == now - TimeSpan.FromDays(5)));
        });
    }

    private async Task<RetentionReport> RunJobAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<DataRetentionJob>().RunAsync(CancellationToken.None);
    }

    private string WriteUploadFile(out string name)
    {
        name = UploadFileNames.Create(".jpg");
        Directory.CreateDirectory(factory.UploadsPath);
        var path = Path.Combine(factory.UploadsPath, name);
        File.WriteAllBytes(path, [1, 2, 3]);
        return path;
    }

    [Fact]
    public async Task Leftovers_of_deleted_accounts_are_swept_including_files_on_disk_and_active_accounts_are_untouched()
    {
        var now = factory.Clock.GetUtcNow();
        var (deletedId, _) = await factory.SeedUserAsync(status: UserStatus.Deleted);
        var (activeId, _) = await factory.SeedUserAsync();
        var deletedFile = WriteUploadFile(out var deletedName);
        var activeFile = WriteUploadFile(out var activeName);

        var orphanListing = TestData.NewListing(deletedId, "Silinmiş Sahip");
        var keptListing = TestData.NewListing(activeId, "Etkin Sahip");
        await factory.WithDbAsync(async db =>
        {
            db.Listings.AddRange(orphanListing, keptListing);
            await db.SaveChangesAsync();
            db.Favorites.AddRange(
                new Favorite { UserId = deletedId, ListingId = keptListing.Id, CreatedAt = now },
                new Favorite { UserId = activeId, ListingId = keptListing.Id, CreatedAt = now });
            db.SavedSearches.AddRange(
                new SavedSearch { UserId = deletedId, Criteria = "{\"q\":\"a\"}", CreatedAt = now },
                new SavedSearch { UserId = activeId, Criteria = "{\"q\":\"b\"}", CreatedAt = now });
            // 450 bildirim: dilimli silme (dilim 200) birden çok turda biter.
            db.Notifications.AddRange(Enumerable.Range(0, 450).Select(i =>
                new Notification { UserId = deletedId, Type = NotificationType.NewListing, Title = "Yeni ilan", Body = "Kadıköy", CreatedAt = now }));
            db.Notifications.Add(new Notification { UserId = activeId, Type = NotificationType.NewListing, Title = "Yeni ilan", Body = "Kadıköy", CreatedAt = now });
            db.UploadedFiles.AddRange(
                new UploadedFile { FileName = deletedName, OwnerId = deletedId, SizeBytes = 3, ContentType = "image/jpeg", CreatedAt = now, AttachedAt = now },
                new UploadedFile { FileName = activeName, OwnerId = activeId, SizeBytes = 3, ContentType = "image/jpeg", CreatedAt = now, AttachedAt = now });
            await db.SaveChangesAsync();
        });

        var report = await RunJobAsync();

        // 1 ilan + 1 favori + 1 kayıtlı arama + 450 bildirim + 1 dosya kaydı.
        Assert.Equal(1 + 1 + 1 + 450 + 1, report.DeletedUserLeftovers);
        await factory.WithDbAsync(async db =>
        {
            Assert.False(await db.Listings.AnyAsync(l => l.OwnerId == deletedId));
            Assert.False(await db.Favorites.AnyAsync(f => f.UserId == deletedId));
            Assert.False(await db.SavedSearches.AnyAsync(s => s.UserId == deletedId));
            Assert.False(await db.Notifications.AnyAsync(n => n.UserId == deletedId));
            Assert.False(await db.UploadedFiles.AnyAsync(f => f.OwnerId == deletedId));

            Assert.True(await db.Listings.AnyAsync(l => l.Id == keptListing.Id));
            Assert.True(await db.Favorites.AnyAsync(f => f.UserId == activeId));
            Assert.True(await db.SavedSearches.AnyAsync(s => s.UserId == activeId));
            Assert.True(await db.Notifications.AnyAsync(n => n.UserId == activeId));
            Assert.True(await db.UploadedFiles.AnyAsync(f => f.FileName == activeName));
        });
        Assert.False(File.Exists(deletedFile));
        Assert.True(File.Exists(activeFile));

        // İkinci tur yapacak iş bulamaz.
        Assert.Equal(0, (await RunJobAsync()).DeletedUserLeftovers);
    }

    [Fact]
    public async Task Report_notes_of_deleted_reporters_are_blanked_only_after_the_retention_period_and_the_report_itself_stays()
    {
        var now = factory.Clock.GetUtcNow();
        var (ownerId, _) = await factory.SeedUserAsync();
        var (reporterId, _) = await factory.SeedUserAsync();
        // Her şikâyet ayrı ilanda: (ilan, şikâyetçi) benzersizliği ve CASCADE karışmasın.
        var listings = Enumerable.Range(0, 5).Select(_ => TestData.NewListing(ownerId, "Şikâyetli")).ToList();
        var oldUnresolved = new ListingReport { ListingId = listings[0].Id, ReporterId = null, Reason = ReportReason.Spam, Note = "eski ve açık", CreatedAt = now - TimeSpan.FromDays(100) };
        var recentlyResolved = new ListingReport { ListingId = listings[1].Id, ReporterId = null, Reason = ReportReason.Spam, Note = "yakın zamanda kapandı", CreatedAt = now - TimeSpan.FromDays(100), ResolvedAt = now - TimeSpan.FromDays(5) };
        var recent = new ListingReport { ListingId = listings[2].Id, ReporterId = null, Reason = ReportReason.Spam, Note = "yeni", CreatedAt = now - TimeSpan.FromDays(5) };
        var reporterAlive = new ListingReport { ListingId = listings[3].Id, ReporterId = reporterId, Reason = ReportReason.Spam, Note = "şikâyetçi hesabı duruyor", CreatedAt = now - TimeSpan.FromDays(100) };
        var longResolved = new ListingReport { ListingId = listings[4].Id, ReporterId = null, Reason = ReportReason.Fraud, Note = "uzun önce kapandı", CreatedAt = now - TimeSpan.FromDays(200), ResolvedAt = now - TimeSpan.FromDays(91) };
        await factory.WithDbAsync(async db =>
        {
            db.Listings.AddRange(listings);
            await db.SaveChangesAsync();
            db.ListingReports.AddRange(oldUnresolved, recentlyResolved, recent, reporterAlive, longResolved);
            await db.SaveChangesAsync();
        });

        var report = await RunJobAsync();

        Assert.Equal(2, report.ReportNotes);
        await factory.WithDbAsync(async db =>
        {
            async Task<ListingReport> Row(ListingReport r) => await db.ListingReports.AsNoTracking().SingleAsync(x => x.Id == r.Id);
            Assert.Equal("", (await Row(oldUnresolved)).Note);
            Assert.Equal("", (await Row(longResolved)).Note);
            Assert.Equal("yakın zamanda kapandı", (await Row(recentlyResolved)).Note);
            Assert.Equal("yeni", (await Row(recent)).Note);
            Assert.Equal("şikâyetçi hesabı duruyor", (await Row(reporterAlive)).Note);
            // Şikâyetin kendisi, sebebi ve çözüm zamanı yerinde.
            var blanked = await Row(longResolved);
            Assert.Equal(ReportReason.Fraud, blanked.Reason);
            Assert.Equal(longResolved.ResolvedAt, blanked.ResolvedAt);
            Assert.Null(blanked.ReporterId);
        });
        Assert.Equal(0, (await RunJobAsync()).ReportNotes);
    }

    [Fact]
    public async Task Audit_logs_older_than_the_retention_period_are_deleted_in_slices_and_newer_ones_are_kept()
    {
        var now = factory.Clock.GetUtcNow();
        var marker = "test.retention." + Guid.NewGuid().ToString("N")[..8];
        await factory.WithDbAsync(async db =>
        {
            // 450 eski kayıt: dilimli silme (dilim 200) birden çok turda biter.
            db.AuditLogs.AddRange(Enumerable.Range(0, 450).Select(i =>
                new AuditLog { Action = marker, TargetType = "test", At = now - TimeSpan.FromDays(366) - TimeSpan.FromMinutes(i) }));
            db.AuditLogs.AddRange(
                new AuditLog { Action = marker + ".kept", TargetType = "test", At = now - TimeSpan.FromDays(364) },
                new AuditLog { Action = marker + ".kept", TargetType = "test", At = now - TimeSpan.FromDays(1) });
            await db.SaveChangesAsync();
        });

        var report = await RunJobAsync();

        Assert.Equal(450, report.AuditLogs);
        await factory.WithDbAsync(async db =>
        {
            Assert.Equal(0, await db.AuditLogs.CountAsync(a => a.Action == marker));
            Assert.Equal(2, await db.AuditLogs.CountAsync(a => a.Action == marker + ".kept"));
        });
    }

    [Fact]
    public async Task Block_rows_that_come_from_or_point_at_a_deleted_account_are_swept_in_slices_and_other_blocks_are_kept()
    {
        var now = factory.Clock.GetUtcNow();
        var (deletedBlocker, _) = await factory.SeedUserAsync(status: UserStatus.Deleted);
        var (active, _) = await factory.SeedUserAsync();
        var (other, _) = await factory.SeedUserAsync();
        // 205 silinmiş hesap: dilim (200) aşılır, birden çok turda biter. Hepsi etkin hesap tarafından engellenmiş (hedef silinmiş).
        var gone = Enumerable.Range(0, 205)
            .Select(_ => new User { Phone = "", Role = UserRole.Driver, Status = UserStatus.Deleted, CreatedAt = now, DeletedAt = now })
            .ToList();
        await factory.WithDbAsync(async db =>
        {
            db.Users.AddRange(gone);
            await db.SaveChangesAsync();
            db.UserBlocks.AddRange(gone.Select(g => new UserBlock { BlockerId = active, BlockedId = g.Id, CreatedAt = now }));
            db.UserBlocks.Add(new UserBlock { BlockerId = deletedBlocker, BlockedId = other, CreatedAt = now });   // silinmiş hesaptan çıkan
            db.UserBlocks.Add(new UserBlock { BlockerId = active, BlockedId = other, CreatedAt = now });           // etkin -> etkin: kalır
            await db.SaveChangesAsync();
        });

        var report = await RunJobAsync();

        Assert.True(report.DeletedUserLeftovers >= 206, report.DeletedUserLeftovers.ToString());
        await factory.WithDbAsync(async db =>
        {
            Assert.Equal(0, await db.UserBlocks.CountAsync(b => b.Blocker!.Status == UserStatus.Deleted || b.Blocked!.Status == UserStatus.Deleted));
            Assert.True(await db.UserBlocks.AnyAsync(b => b.BlockerId == active && b.BlockedId == other));
        });
        Assert.Equal(0, (await RunJobAsync()).DeletedUserLeftovers);
    }

    [Fact]
    public async Task The_reporter_identity_of_a_deleted_account_is_removed_from_its_reports_and_the_old_note_is_blanked_in_the_same_run()
    {
        var now = factory.Clock.GetUtcNow();
        var (ownerId, _) = await factory.SeedUserAsync();
        var (deletedReporter, _) = await factory.SeedUserAsync(status: UserStatus.Deleted);
        var (aliveReporter, _) = await factory.SeedUserAsync();
        var listings = Enumerable.Range(0, 3).Select(_ => TestData.NewListing(ownerId, "Şikâyetli")).ToList();
        // Silme kilidinden kaçıp silinmiş hesabın kimliğiyle yazılmış iki şikâyet (biri saklama süresini aşmış, biri yeni) ve etkin hesabın şikâyeti.
        var oldOrphan = new ListingReport { ListingId = listings[0].Id, ReporterId = deletedReporter, Reason = ReportReason.Spam, Note = "eski not", CreatedAt = now - TimeSpan.FromDays(100) };
        var newOrphan = new ListingReport { ListingId = listings[1].Id, ReporterId = deletedReporter, Reason = ReportReason.Fraud, Note = "yeni not", CreatedAt = now - TimeSpan.FromDays(5) };
        var alive = new ListingReport { ListingId = listings[2].Id, ReporterId = aliveReporter, Reason = ReportReason.Spam, Note = "etkin şikâyetçi", CreatedAt = now - TimeSpan.FromDays(100) };
        await factory.WithDbAsync(async db =>
        {
            db.Listings.AddRange(listings);
            await db.SaveChangesAsync();
            db.ListingReports.AddRange(oldOrphan, newOrphan, alive);
            await db.SaveChangesAsync();
        });

        var report = await RunJobAsync();

        Assert.True(report.DeletedUserLeftovers >= 2, report.DeletedUserLeftovers.ToString());
        Assert.Equal(1, report.ReportNotes);
        await factory.WithDbAsync(async db =>
        {
            async Task<ListingReport> Row(ListingReport r) => await db.ListingReports.AsNoTracking().SingleAsync(x => x.Id == r.Id);
            var old = await Row(oldOrphan);
            Assert.Null(old.ReporterId);
            Assert.Equal("", old.Note);                      // süre dolmuş: aynı turda notu da boşaldı
            Assert.Equal(ReportReason.Spam, old.Reason);     // şikâyetin kendisi kanıt olarak kalır
            var fresh = await Row(newOrphan);
            Assert.Null(fresh.ReporterId);
            Assert.Equal("yeni not", fresh.Note);            // süre dolmadı: not şimdilik durur
            var kept = await Row(alive);
            Assert.Equal(aliveReporter, kept.ReporterId);
            Assert.Equal("etkin şikâyetçi", kept.Note);
        });
        Assert.Equal(0, (await RunJobAsync()).DeletedUserLeftovers);
    }

    [Fact]
    public async Task Personal_fields_that_reappear_on_a_deleted_accounts_user_row_are_blanked_and_clean_rows_are_not_written()
    {
        var now = factory.Clock.GetUtcNow();
        var refilled = new User
        {
            Phone = "5329998877", Role = UserRole.Driver, Status = UserStatus.Deleted, StaffRole = StaffRole.Admin,
            FullName = "Silinmiş Kişi", Province = "Ankara", District = "Çankaya", PhotoUrl = "https://x.test/uploads/a.jpg",
            CreatedAt = now, DeletedAt = now, LastLoginAt = now, PrivacyConsentAt = now,
        };
        var onlyLogin = new User { Phone = "", Role = UserRole.Company, Status = UserStatus.Deleted, CreatedAt = now, DeletedAt = now, LastLoginAt = now };
        var clean = new User { Phone = "", Role = UserRole.Driver, Status = UserStatus.Deleted, CreatedAt = now, DeletedAt = now };
        var (activeId, _) = await factory.SeedUserAsync(fullName: "Etkin Kişi");
        await factory.WithDbAsync(async db =>
        {
            db.Users.AddRange(refilled, onlyLogin, clean);
            await db.SaveChangesAsync();
        });
        // Zaten boş satıra dokunulmamalı: satır sürümü (xmin) değişmez.
        var cleanVersionBefore = await factory.ScalarAsync<string>($"SELECT xmin::text FROM users WHERE id = '{clean.Id}'");

        var report = await RunJobAsync();

        Assert.True(report.DeletedUserRows >= 2, report.DeletedUserRows.ToString());
        await factory.WithDbAsync(async db =>
        {
            foreach (var id in new[] { refilled.Id, onlyLogin.Id, clean.Id })
            {
                var row = await db.Users.AsNoTracking().SingleAsync(u => u.Id == id);
                Assert.Equal(UserStatus.Deleted, row.Status);
                Assert.Equal(now, row.DeletedAt);                // silinme zamanı korunur
                Assert.Equal("", row.Phone);
                Assert.Equal("", row.FullName);
                Assert.Equal("", row.Province);
                Assert.Equal("", row.District);
                Assert.Null(row.PhotoUrl);
                Assert.Equal(StaffRole.None, row.StaffRole);
                Assert.Null(row.LastLoginAt);
                Assert.Null(row.PrivacyConsentAt);
            }

            var active = await db.Users.AsNoTracking().SingleAsync(u => u.Id == activeId);
            Assert.Equal("Etkin Kişi", active.FullName);
            Assert.Equal(UserStatus.Active, active.Status);
        });
        Assert.Equal(cleanVersionBefore, await factory.ScalarAsync<string>($"SELECT xmin::text FROM users WHERE id = '{clean.Id}'"));
        Assert.Equal(0, (await RunJobAsync()).DeletedUserRows);
    }

    /// <summary>Dosya silmesi her zaman hata veren depo: bir adımın hatasının sonraki adımları engellemediğini göstermek içindir.</summary>
    private sealed class FailingFileStore : IFileStore
    {
        public Task SaveAsync(string fileName, ReadOnlyMemory<byte> content, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Stream? OpenRead(string fileName) => null;

        public Task DeleteAsync(string fileName, CancellationToken cancellationToken = default) => throw new IOException("disk hatası");

        public IReadOnlyList<StoredFile> List() => [];

        public long? AvailableBytes() => null;

        public int DeleteTemporaryOlderThan(DateTimeOffset cutoff) => 0;
    }

    [Fact]
    public async Task A_failing_step_is_logged_and_the_steps_after_it_still_run_including_the_old_unsliced_deletions()
    {
        var now = factory.Clock.GetUtcNow();
        var marker = Guid.NewGuid().ToString("N");
        var (deletedId, _) = await factory.SeedUserAsync(status: UserStatus.Deleted);
        var fileName = UploadFileNames.Create(".jpg");
        var listing = TestData.NewListing(deletedId, "Silinmiş Sahip");
        await factory.WithDbAsync(async db =>
        {
            db.Listings.Add(listing);
            await db.SaveChangesAsync();
            db.UploadedFiles.Add(new UploadedFile { FileName = fileName, OwnerId = deletedId, SizeBytes = 3, ContentType = "image/jpeg", CreatedAt = now, AttachedAt = now });
            db.Notifications.AddRange(Enumerable.Range(0, 3).Select(_ =>
                new Notification { UserId = deletedId, Type = NotificationType.NewListing, Title = "Yeni ilan", Body = "Kadıköy", CreatedAt = now }));
            db.SmsSendLogs.Add(new SmsSendLog { PhoneHash = marker + "old", Network = "n", CreatedAt = now - TimeSpan.FromDays(8), Result = SmsSendResult.Sent });
            await db.SaveChangesAsync();
        });
        factory.Logs.Clear();

        RetentionReport report;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var sp = scope.ServiceProvider;
            var job = new DataRetentionJob(
                sp.GetRequiredService<AppDbContext>(),
                sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<IOptions<AbuseOptions>>(),
                sp.GetRequiredService<IOptions<RetentionOptions>>(),
                new FailingFileStore(),
                sp.GetRequiredService<ILogger<DataRetentionJob>>());
            report = await job.RunAsync(CancellationToken.None);   // fırlatmaz
        }

        // Dosya adımı düştü ve günlüğe Error olarak yazıldı; kayıt durur (sonraki tur yeniden dener).
        var error = Assert.Single(factory.Logs.Entries, e => e.Level >= LogLevel.Error);
        Assert.EndsWith(nameof(DataRetentionJob), error.Category);
        Assert.Contains("silinmiş hesap dosyaları", error.Message);
        Assert.Contains("disk hatası", error.Message);
        // Ama sonraki adımlar çalıştı: ilan, bildirim ve en sondaki eski dilimsiz SMS günlüğü silmesi.
        Assert.Equal(1 + 3, report.DeletedUserLeftovers);
        Assert.True(report.SmsLogs >= 1);
        await factory.WithDbAsync(async db =>
        {
            Assert.False(await db.Listings.AnyAsync(l => l.Id == listing.Id));
            Assert.False(await db.Notifications.AnyAsync(n => n.UserId == deletedId));
            Assert.False(await db.SmsSendLogs.AnyAsync(l => l.PhoneHash == marker + "old"));
            Assert.True(await db.UploadedFiles.AnyAsync(f => f.FileName == fileName));
        });

        // Sonraki tur (çalışan depoyla) takılan adımı tamamlar.
        Assert.Equal(1, (await RunJobAsync()).DeletedUserLeftovers);
        Assert.False(await factory.WithDbAsync(db => db.UploadedFiles.AnyAsync(f => f.FileName == fileName)));
    }

    [Fact]
    public async Task Cancellation_is_not_swallowed_by_the_step_isolation()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var job = scope.ServiceProvider.GetRequiredService<DataRetentionJob>();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => job.RunAsync(new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task Running_twice_is_harmless()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var job = scope.ServiceProvider.GetRequiredService<DataRetentionJob>();
        await job.RunAsync(CancellationToken.None);
        var second = await job.RunAsync(CancellationToken.None);
        Assert.Equal(new RetentionReport(0, 0, 0, 0), second);
    }

    [Fact]
    public async Task Background_service_is_registered_but_disabled_in_tests_so_it_cannot_race_with_them()
    {
        var hosted = factory.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>();
        Assert.Contains(hosted, h => h is DataRetentionService);
        var options = factory.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<ServisIlan.Api.Infrastructure.Options.MaintenanceOptions>>();
        Assert.False(options.Value.Enabled);
        await Task.CompletedTask;
    }
}

/// <summary>Retention:AuditLogDays ve Retention:ReportNoteDays 0 iken denetim kayıtları ve şikâyet notları hiç dokunulmaz.</summary>
public class RetentionOffApiFactory : ApiFactory
{
    protected override void ConfigureSettings(IDictionary<string, string?> settings)
    {
        base.ConfigureSettings(settings);
        settings["Retention:AuditLogDays"] = "0";
        settings["Retention:ReportNoteDays"] = "0";
    }
}

public class DataRetentionDisabledTests(RetentionOffApiFactory factory) : IClassFixture<RetentionOffApiFactory>
{
    [Fact]
    public async Task With_both_retention_settings_at_zero_old_audit_logs_and_report_notes_are_kept()
    {
        var now = factory.Clock.GetUtcNow();
        var (ownerId, _) = await factory.SeedUserAsync();
        var listing = TestData.NewListing(ownerId, "Şikâyetli");
        var report = new ListingReport { ListingId = listing.Id, ReporterId = null, Reason = ReportReason.Spam, Note = "çok eski not", CreatedAt = now - TimeSpan.FromDays(1000) };
        await factory.WithDbAsync(async db =>
        {
            db.Listings.Add(listing);
            await db.SaveChangesAsync();
            db.ListingReports.Add(report);
            db.AuditLogs.Add(new AuditLog { Action = "test.retention.off", TargetType = "test", At = now - TimeSpan.FromDays(2000) });
            await db.SaveChangesAsync();
        });

        await using var scope = factory.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<DataRetentionJob>().RunAsync(CancellationToken.None);

        Assert.Equal(0, result.AuditLogs);
        Assert.Equal(0, result.ReportNotes);
        await factory.WithDbAsync(async db =>
        {
            Assert.True(await db.AuditLogs.AnyAsync(a => a.Action == "test.retention.off"));
            Assert.Equal("çok eski not", (await db.ListingReports.AsNoTracking().SingleAsync(r => r.Id == report.Id)).Note);
        });
    }
}
