using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Data;

/// <summary>Şema ve veri modeli: adlandırma, kısıtlar, silme davranışları, eşzamanlılık, jsonb/dizi/enum eşlemeleri.</summary>
public class DatabaseModelTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static string? SqlState(Exception exception) =>
        (exception as PostgresException ?? exception.InnerException as PostgresException)?.SqlState;

    [Fact]
    public async Task Migrations_are_all_applied_and_the_model_has_no_pending_changes()
    {
        await factory.WithDbAsync(async db =>
        {
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            Assert.Equal(["Initial", "AuthFeatures", "ListingFeatures", "ModerationFeatures", "ReviewSightings", "ReportResolutionAndUserBlocks", "SavedSearches"], (await db.Database.GetAppliedMigrationsAsync()).Select(m => m[(m.IndexOf('_') + 1)..]).ToArray());
            // Modelde değişiklik yapıp migration eklemeyi unutmak burada kırılır.
            Assert.False(db.Database.HasPendingModelChanges());
        });
    }

    [Fact]
    public async Task All_expected_tables_exist()
    {
        var tables = await factory.StringsAsync("SELECT table_name FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE'");
        string[] expected =
        [
            "users", "companies", "vehicles", "driver_profiles", "hostess_profiles", "listings", "favorites", "notifications",
            "listing_reports", "otp_challenges", "auth_tokens", "audit_logs", "uploaded_files", "sms_send_logs", "usage_counters",
            "review_sightings",
        ];
        foreach (var table in expected)
        {
            Assert.Contains(table, tables);
        }
    }

    [Fact]
    public async Task Every_table_column_index_and_constraint_name_is_snake_case()
    {
        var bad = new List<string>();
        var snake = new System.Text.RegularExpressions.Regex("^[a-z][a-z0-9_]*$");

        foreach (var name in await factory.StringsAsync(
                     "SELECT table_name FROM information_schema.tables WHERE table_schema = 'public' AND table_name <> '__EFMigrationsHistory'"))
        {
            if (!snake.IsMatch(name))
            {
                bad.Add($"tablo {name}");
            }
        }

        foreach (var name in await factory.StringsAsync(
                     "SELECT table_name || '.' || column_name FROM information_schema.columns WHERE table_schema = 'public' AND table_name <> '__EFMigrationsHistory'"))
        {
            if (!snake.IsMatch(name.Split('.')[1]))
            {
                bad.Add($"sütun {name}");
            }
        }

        foreach (var name in await factory.StringsAsync("SELECT indexname FROM pg_indexes WHERE schemaname = 'public' AND tablename <> '__EFMigrationsHistory'"))
        {
            if (!snake.IsMatch(name))
            {
                bad.Add($"indeks {name}");
            }
        }

        foreach (var name in await factory.StringsAsync(
                     "SELECT conname FROM pg_constraint c JOIN pg_class t ON t.oid = c.conrelid WHERE t.relnamespace = 'public'::regnamespace AND t.relname <> '__EFMigrationsHistory'"))
        {
            if (!snake.IsMatch(name))
            {
                bad.Add($"kısıt {name}");
            }
        }

        Assert.Empty(bad);
    }

    [Fact]
    public async Task Search_and_filter_indexes_exist()
    {
        var indexes = await factory.StringsAsync("SELECT indexname FROM pg_indexes WHERE schemaname = 'public'");
        string[] expected =
        [
            "ix_listings_districts", "ix_listings_destination_districts", "ix_listings_moderation_expires_province",
            "ix_listings_owner_created", "ix_listings_published_at", "ux_users_phone_active", "ux_auth_tokens_token_hash",
            "ix_sms_send_logs_phone_created", "ix_sms_send_logs_network_created", "ux_companies_user_id",
        ];
        foreach (var index in expected)
        {
            Assert.Contains(index, indexes);
        }

        var districtsIndex = await factory.ScalarAsync<string>("SELECT indexdef FROM pg_indexes WHERE indexname = 'ix_listings_districts'");
        Assert.Contains("USING gin", districtsIndex);
    }

    [Fact]
    public async Task Listing_concurrency_token_is_the_xmin_system_column_not_a_regular_column()
    {
        Assert.Equal(0L, await factory.ScalarAsync<long>(
            "SELECT count(*) FROM information_schema.columns WHERE table_name = 'listings' AND column_name IN ('version', 'xmin', 'row_version')"));

        var (userId, _) = await factory.SeedUserAsync();
        var id = await factory.WithDbAsync(async db =>
        {
            var listing = TestData.NewListing(userId);
            db.Listings.Add(listing);
            await db.SaveChangesAsync();
            Assert.NotEqual(0u, listing.Version);
            return listing.Id;
        });

        var fromSql = await factory.ScalarAsync<long>($"SELECT xmin::text::bigint FROM listings WHERE id = '{id}'");
        var fromEf = await factory.WithDbAsync(db => db.Listings.AsNoTracking().Where(l => l.Id == id).Select(l => l.Version).SingleAsync());
        Assert.Equal(fromSql, fromEf);
    }

    [Fact]
    public async Task Concurrent_listing_updates_are_detected_instead_of_silently_overwriting()
    {
        var (userId, _) = await factory.SeedUserAsync();
        var id = await factory.WithDbAsync(async db =>
        {
            var listing = TestData.NewListing(userId);
            db.Listings.Add(listing);
            await db.SaveChangesAsync();
            return listing.Id;
        });

        await using var scopeA = factory.Services.CreateAsyncScope();
        await using var scopeB = factory.Services.CreateAsyncScope();
        var a = scopeA.ServiceProvider.GetRequiredService<AppDbContext>();
        var b = scopeB.ServiceProvider.GetRequiredService<AppDbContext>();
        var first = await a.Listings.SingleAsync(l => l.Id == id);
        var second = await b.Listings.SingleAsync(l => l.Id == id);
        var versionBefore = first.Version;

        first.Title = "Birinci düzenleme";
        await a.SaveChangesAsync();
        Assert.NotEqual(versionBefore, first.Version);

        second.Title = "İkinci düzenleme";
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => b.SaveChangesAsync());

        Assert.Equal("Birinci düzenleme", await factory.WithDbAsync(db => db.Listings.AsNoTracking().Where(l => l.Id == id).Select(l => l.Title).SingleAsync()));
    }

    [Fact]
    public async Task Phone_is_unique_among_non_deleted_users_and_reusable_after_deletion()
    {
        var phone = TestData.NewPhone();
        await factory.SeedUserAsync(phone: phone);

        var duplicate = await Assert.ThrowsAsync<DbUpdateException>(() => factory.SeedUserAsync(phone: phone));
        Assert.Equal("23505", SqlState(duplicate));

        // Silinmiş kullanıcı aynı numarayı tutabilir; yeni kayıt da aynı numarayla açılabilir.
        var deletedPhone = TestData.NewPhone();
        await factory.SeedUserAsync(phone: deletedPhone, status: UserStatus.Deleted);
        await factory.SeedUserAsync(phone: deletedPhone);
        await factory.SeedUserAsync(phone: deletedPhone, status: UserStatus.Deleted);
    }

    [Theory]
    [InlineData("4000000001")]
    [InlineData("500000000")]
    [InlineData("5000000a01")]
    public async Task Active_users_must_have_a_valid_mobile_number_by_database_constraint(string phone)
    {
        var failure = await Assert.ThrowsAsync<DbUpdateException>(() => factory.SeedUserAsync(phone: phone));
        Assert.Equal("23514", SqlState(failure));
    }

    [Fact]
    public async Task Deleted_users_may_have_their_phone_anonymized()
    {
        await factory.SeedUserAsync(phone: "", status: UserStatus.Deleted);
        await factory.SeedUserAsync(phone: "silindi", status: UserStatus.Deleted);
    }

    [Fact]
    public async Task Vehicle_capacity_and_year_ranges_are_enforced()
    {
        var (userId, _) = await factory.SeedUserAsync(UserRole.Driver);
        var failure = await Assert.ThrowsAsync<DbUpdateException>(() => factory.WithDbAsync(async db =>
        {
            db.Vehicles.Add(new Vehicle { UserId = userId, Type = VehicleType.Minibus, Capacity = 0, ModelYear = 2020 });
            await db.SaveChangesAsync();
        }));
        Assert.Equal("23514", SqlState(failure));
    }

    [Fact]
    public async Task Auth_token_hash_is_unique()
    {
        var (userId, _) = await factory.SeedUserAsync();
        var hash = new byte[32];
        Random.Shared.NextBytes(hash);
        await factory.WithDbAsync(async db =>
        {
            db.AuthTokens.Add(new AuthToken { TokenHash = hash, UserId = userId, CreatedAt = DateTimeOffset.UtcNow, LastUsedAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddDays(1) });
            await db.SaveChangesAsync();
        });
        var failure = await Assert.ThrowsAsync<DbUpdateException>(() => factory.WithDbAsync(async db =>
        {
            db.AuthTokens.Add(new AuthToken { TokenHash = hash, UserId = userId, CreatedAt = DateTimeOffset.UtcNow, LastUsedAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddDays(1) });
            await db.SaveChangesAsync();
        }));
        Assert.Equal("23505", SqlState(failure));
    }

    [Fact]
    public async Task Deleting_a_user_cascades_to_profiles_tokens_listings_favorites_and_notifications()
    {
        var (userId, _) = await factory.SeedUserAsync(UserRole.Company);
        var (otherId, _) = await factory.SeedUserAsync(UserRole.Driver);
        Guid ownListing = default;
        Guid otherListing = default;

        await factory.WithDbAsync(async db =>
        {
            db.Companies.Add(new Company { UserId = userId, Name = "Test Firma", ContactName = "Yetkili", Province = "İstanbul", District = "Kadıköy" });
            db.Vehicles.Add(new Vehicle { UserId = userId, Type = VehicleType.Bus, Capacity = 40, ModelYear = 2020 });
            db.DriverProfiles.Add(new DriverProfile { UserId = userId, LicenseClasses = [LicenseClass.D, LicenseClass.E], Experience = Experience.FivePlus });
            db.HostessProfiles.Add(new HostessProfile { UserId = userId, PreferredProvince = "İstanbul", StartTime = new TimeOnly(7, 0), EndTime = new TimeOnly(17, 0) });
            var own = TestData.NewListing(userId);
            var other = TestData.NewListing(otherId);
            db.Listings.AddRange(own, other);
            await db.SaveChangesAsync();
            ownListing = own.Id;
            otherListing = other.Id;
            db.Favorites.Add(new Favorite { UserId = userId, ListingId = otherListing, CreatedAt = DateTimeOffset.UtcNow });
            db.Favorites.Add(new Favorite { UserId = otherId, ListingId = ownListing, CreatedAt = DateTimeOffset.UtcNow });
            db.Notifications.Add(new Notification { UserId = userId, Type = NotificationType.ListingApproved, Title = "t", Body = "b", CreatedAt = DateTimeOffset.UtcNow, ListingId = ownListing });
            db.Notifications.Add(new Notification { UserId = otherId, Type = NotificationType.ListingApproved, Title = "t", Body = "b", CreatedAt = DateTimeOffset.UtcNow, ListingId = ownListing });
            await db.SaveChangesAsync();
        });

        await factory.WithDbAsync(db => db.Users.Where(u => u.Id == userId).ExecuteDeleteAsync());

        await factory.WithDbAsync(async db =>
        {
            Assert.False(await db.Companies.AnyAsync(c => c.UserId == userId));
            Assert.False(await db.Vehicles.AnyAsync(v => v.UserId == userId));
            Assert.False(await db.DriverProfiles.AnyAsync(d => d.UserId == userId));
            Assert.False(await db.HostessProfiles.AnyAsync(h => h.UserId == userId));
            Assert.False(await db.AuthTokens.AnyAsync(t => t.UserId == userId));
            Assert.False(await db.Listings.AnyAsync(l => l.Id == ownListing));
            Assert.True(await db.Listings.AnyAsync(l => l.Id == otherListing));
            // Silinen ilana ait favori gider; kullanıcının kendi favorisi de gider; diğer kullanıcının ilanı etkilenmez.
            Assert.False(await db.Favorites.AnyAsync(f => f.ListingId == ownListing));
            Assert.False(await db.Favorites.AnyAsync(f => f.UserId == userId));
            // Bildirim: silinen kullanıcınınki gider; başkasınınki kalır ama derin bağlantısı boşalır.
            Assert.False(await db.Notifications.AnyAsync(n => n.UserId == userId));
            var remaining = await db.Notifications.SingleAsync(n => n.UserId == otherId);
            Assert.Null(remaining.ListingId);
        });
    }

    [Fact]
    public async Task Deleting_a_user_keeps_reports_and_audit_trail_with_a_null_actor()
    {
        var (reporterId, _) = await factory.SeedUserAsync();
        var (ownerId, _) = await factory.SeedUserAsync();
        var (actorId, _) = await factory.SeedUserAsync(staffRole: StaffRole.Moderator);
        var listingId = await factory.WithDbAsync(async db =>
        {
            var listing = TestData.NewListing(ownerId);
            db.Listings.Add(listing);
            await db.SaveChangesAsync();
            db.ListingReports.Add(new ListingReport { ListingId = listing.Id, ReporterId = reporterId, Reason = ReportReason.Spam, Note = "n", CreatedAt = DateTimeOffset.UtcNow });
            db.AuditLogs.Add(new AuditLog { ActorId = actorId, Action = "listing.approve", TargetType = "listing", TargetId = listing.Id.ToString(), At = DateTimeOffset.UtcNow });
            db.UploadedFiles.Add(new UploadedFile { FileName = Guid.NewGuid().ToString("N") + ".jpg", OwnerId = reporterId, SizeBytes = 10, ContentType = "image/jpeg", CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            return listing.Id;
        });

        await factory.WithDbAsync(db => db.Users.Where(u => u.Id == reporterId || u.Id == actorId).ExecuteDeleteAsync());

        await factory.WithDbAsync(async db =>
        {
            Assert.Null((await db.ListingReports.SingleAsync(r => r.ListingId == listingId)).ReporterId);
            Assert.Null((await db.AuditLogs.SingleAsync(a => a.TargetId == listingId.ToString())).ActorId);
            Assert.Null(await db.UploadedFiles.Where(f => f.SizeBytes == 10).Select(f => f.OwnerId).SingleAsync());
        });
    }

    [Fact]
    public async Task Deleting_a_company_unlinks_its_listings_and_deleting_a_listing_removes_its_reports()
    {
        var (userId, _) = await factory.SeedUserAsync(UserRole.Company);
        var (listingId, companyId) = await factory.WithDbAsync(async db =>
        {
            var company = new Company { UserId = userId, Name = "Firma", ContactName = "Y", Province = "İstanbul", District = "Kadıköy" };
            db.Companies.Add(company);
            var listing = TestData.NewListing(userId);
            listing.CompanyId = company.Id;
            db.Listings.Add(listing);
            await db.SaveChangesAsync();
            db.ListingReports.Add(new ListingReport { ListingId = listing.Id, Reason = ReportReason.Fraud, Note = "n", CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            return (listing.Id, company.Id);
        });

        await factory.WithDbAsync(db => db.Companies.Where(c => c.Id == companyId).ExecuteDeleteAsync());
        Assert.Null(await factory.WithDbAsync(db => db.Listings.Where(l => l.Id == listingId).Select(l => l.CompanyId).SingleAsync()));

        await factory.WithDbAsync(db => db.Listings.Where(l => l.Id == listingId).ExecuteDeleteAsync());
        Assert.False(await factory.WithDbAsync(db => db.ListingReports.AnyAsync(r => r.ListingId == listingId)));
    }

    [Fact]
    public async Task Listing_values_round_trip_through_jsonb_arrays_enums_and_time_columns()
    {
        var (userId, _) = await factory.SeedUserAsync();
        var id = await factory.WithDbAsync(async db =>
        {
            var listing = TestData.NewListing(userId, type: ListingType.VehicleWanted);
            listing.Details = """{"vehicleType":"minibus","capacity":16,"nested":{"list":[1,2,3]}}""";
            listing.Districts = ["Kadıköy", "Üsküdar", "Şişli"];
            listing.DestinationProvince = "Kocaeli";
            listing.DestinationDistricts = ["Gebze"];
            listing.WorkDays = [WorkDay.Monday, WorkDay.Sunday];
            listing.StartTime = new TimeOnly(6, 30);
            listing.EndTime = new TimeOnly(23, 45);
            listing.TimeBand = TimeBand.Night;
            listing.VehicleType = VehicleType.Minibus;
            listing.Capacity = 16;
            listing.Experience = Experience.OneToThree;
            listing.SalaryMin = 45000;
            listing.Moderation = ModerationStatus.Approved;
            listing.Status = ListingStatus.Unpublished;
            listing.PublishedAt = new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);
            db.Listings.Add(listing);
            await db.SaveChangesAsync();
            return listing.Id;
        });

        var read = await factory.WithDbAsync(db => db.Listings.AsNoTracking().SingleAsync(l => l.Id == id));
        Assert.Equal(["Kadıköy", "Üsküdar", "Şişli"], read.Districts);
        Assert.Equal([WorkDay.Monday, WorkDay.Sunday], read.WorkDays);
        Assert.Equal(new TimeOnly(6, 30), read.StartTime);
        Assert.Equal(new TimeOnly(23, 45), read.EndTime);
        Assert.Equal(VehicleType.Minibus, read.VehicleType);
        Assert.Equal(Experience.OneToThree, read.Experience);
        Assert.Equal(TimeSpan.Zero, read.PublishedAt!.Value.Offset);
        Assert.Equal(new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero), read.PublishedAt);
        Assert.Contains("\"capacity\"", read.Details);

        // Depolama gösterimi: enum'lar camelCase metin, diziler text[], ayrıntı gerçek jsonb.
        Assert.Equal("vehicleWanted", await factory.ScalarAsync<string>($"SELECT type FROM listings WHERE id = '{id}'"));
        Assert.Equal("approved", await factory.ScalarAsync<string>($"SELECT moderation FROM listings WHERE id = '{id}'"));
        Assert.Equal("unpublished", await factory.ScalarAsync<string>($"SELECT status FROM listings WHERE id = '{id}'"));
        Assert.Equal("night", await factory.ScalarAsync<string>($"SELECT time_band FROM listings WHERE id = '{id}'"));
        Assert.Equal("oneToThree", await factory.ScalarAsync<string>($"SELECT experience FROM listings WHERE id = '{id}'"));
        Assert.Equal("{monday,sunday}", await factory.ScalarAsync<string>($"SELECT work_days::text FROM listings WHERE id = '{id}'"));
        Assert.Equal("jsonb", await factory.ScalarAsync<string>("SELECT data_type FROM information_schema.columns WHERE table_name = 'listings' AND column_name = 'details'"));
        Assert.Equal(16L, await factory.ScalarAsync<long>($"SELECT (details->>'capacity')::bigint FROM listings WHERE id = '{id}'"));
        Assert.Equal("timestamp with time zone", await factory.ScalarAsync<string>("SELECT data_type FROM information_schema.columns WHERE table_name = 'listings' AND column_name = 'created_at'"));
        Assert.Equal("time without time zone", await factory.ScalarAsync<string>("SELECT data_type FROM information_schema.columns WHERE table_name = 'listings' AND column_name = 'start_time'"));
    }

    [Fact]
    public async Task District_arrays_can_be_searched_with_the_gin_index_operators()
    {
        var (userId, _) = await factory.SeedUserAsync();
        var marker = "Bölge" + Guid.NewGuid().ToString("N");
        await factory.WithDbAsync(async db =>
        {
            var listing = TestData.NewListing(userId);
            listing.Districts = [marker, "Diğer"];
            db.Listings.Add(listing);
            await db.SaveChangesAsync();
        });

        var found = await factory.WithDbAsync(db => db.Listings.AsNoTracking().CountAsync(l => l.Districts.Contains(marker)));
        Assert.Equal(1, found);
    }

    [Fact]
    public async Task Details_defaults_to_an_empty_json_object_and_ids_are_version_7_guids()
    {
        var (userId, _) = await factory.SeedUserAsync();
        var id = await factory.WithDbAsync(async db =>
        {
            var listing = TestData.NewListing(userId);
            db.Listings.Add(listing);
            await db.SaveChangesAsync();
            return listing.Id;
        });

        Assert.Equal(7, id.Version);
        Assert.Equal("{}", await factory.ScalarAsync<string>($"SELECT details::text FROM listings WHERE id = '{id}'"));
        Assert.Equal(7, new User().Id.Version);
        Assert.Equal(7, new AuthToken().Id.Version);
        Assert.Equal(7, new AuditLog().Id.Version);
    }

    [Fact]
    public async Task Version_7_guids_sort_by_creation_time()
    {
        var ids = Enumerable.Range(0, 5).Select(_ => { Thread.Sleep(2); return new Listing().Id; }).ToList();
        Assert.Equal(ids, ids.OrderBy(i => i).ToList());
    }

    [Fact]
    public async Task Favorites_have_a_composite_key_so_the_same_listing_cannot_be_favorited_twice()
    {
        var (userId, _) = await factory.SeedUserAsync();
        var listingId = await factory.WithDbAsync(async db =>
        {
            var listing = TestData.NewListing(userId);
            db.Listings.Add(listing);
            await db.SaveChangesAsync();
            db.Favorites.Add(new Favorite { UserId = userId, ListingId = listing.Id, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            return listing.Id;
        });

        var failure = await Assert.ThrowsAsync<DbUpdateException>(() => factory.WithDbAsync(async db =>
        {
            db.Favorites.Add(new Favorite { UserId = userId, ListingId = listingId, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }));
        Assert.Equal("23505", SqlState(failure));
    }

    [Fact]
    public async Task Missing_required_text_is_rejected_by_the_database()
    {
        // Telefon NOT NULL: model null göndermeyi engeller; SQL ile doğrudan da reddedilir.
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO users (id, phone) VALUES (gen_random_uuid(), '5000000000')";
        var failure = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal("23502", failure.SqlState);
    }
}
