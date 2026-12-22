using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Moderation;
using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Options;
using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Features.Listings;

/// <summary>
/// İlan oluşturma, okuma, düzenleme, yayından kaldırma, uzatma, silme, şikâyet ve telefon açma. Yetki ve durum kuralları
/// burada (sunucuda) uygulanır; istemci denetimleri güvenlik sağlamaz. Kurallar istemci mock'uyla (mock_listing_repositories.dart)
/// ve README "Sunucuda zorunlu kurallar" ile aynıdır. Aynı kullanıcının ilan yazan işlemleri PostgreSQL advisory kilidiyle
/// sıralanır: eşzamanlı isteklerle "aynı anda en çok N açık ilan" ve kopya kontrolü aşılamaz.
/// </summary>
public sealed class ListingService(
    AppDbContext db,
    ICurrentUser current,
    TimeProvider clock,
    IQuotaCounter quota,
    IAbuseBlocker blocker,
    ContactRevealGuard contactGuard,
    Paging paging,
    ReviewSightings sightings,
    UserQuotaSubject quotaSubject,
    SavedSearchAlerts alerts,
    IOptions<AbuseOptions> abuse,
    IOptions<ListingLimitsOptions> limits,
    ILogger<ListingService> logger)
{
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);
    private static readonly TimeSpan ReportMemory = TimeSpan.FromDays(30);

    private static ApiException ListingNotFound() => ApiException.NotFound("İlan bulunamadı.");

    // ---- Okuma ---------------------------------------------------------------------------------------------------------

    /// <summary>Onaylı ilanı herkes görür (süresi dolmuş ve yayından kaldırılmış olsa da: favorilerden açılır); onaysız ilanı yalnızca sahibi ve yetkililer.</summary>
    public async Task<ListingResponse> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await db.Listings.AsNoTracking()
            .Where(l => l.Id == id)
            .Select(l => new { Listing = l, OwnerStatus = l.Owner!.Status })
            .FirstOrDefaultAsync(cancellationToken) ?? throw ListingNotFound();

        var listing = row.Listing;
        var isOwner = current.UserId == listing.OwnerId;
        var isStaff = current.IsStaff;
        if (!isOwner && !isStaff && (listing.Moderation != ModerationStatus.Approved || row.OwnerStatus != UserStatus.Active))
        {
            // Onaysız ilan başkası için "bulunamadı"dır (varlığı da sızmaz).
            throw ListingNotFound();
        }

        // Yetkilinin gördüğü sürüm: istemci onayda submittedAt göndermediği için karar bununla karşılaştırılır.
        if (isStaff && !isOwner && listing.Moderation == ModerationStatus.Pending)
        {
            await sightings.RecordAsync(current.RequiredUserId, listing.Id, listing.SubmittedAt, cancellationToken);
        }

        return ListingMapper.ToResponse(listing, includeReview: isOwner || isStaff);
    }

    public async Task<List<ListingResponse>> ListAsync(string? province, bool? featured, int? limit, CancellationToken cancellationToken)
    {
        var take = Math.Min(paging.Clamp(limit), limits.Value.ListLimitMax);
        var query = db.Listings.AsNoTracking().Public(clock.GetUtcNow()).VisibleTo(db, current.UserId);
        if (!string.IsNullOrWhiteSpace(province))
        {
            var name = province.Trim();
            query = query.Where(l => l.Province == name || l.DestinationProvince == name);
        }

        if (featured == true)
        {
            query = query.Where(l => l.IsFeatured);
        }

        var rows = await query.NewestFirst().Take(take).ToListAsync(cancellationToken);
        return ListingMapper.ToResponses(rows, _ => false);
    }

    /// <summary>Oturum sahibinin tüm ilanları (her onay durumu, süresi dolmuş ve kaldırılmış olanlar dahil).</summary>
    public async Task<List<ListingResponse>> MineAsync(CancellationToken cancellationToken)
    {
        var userId = current.RequiredUserId;
        var rows = await db.Listings.AsNoTracking()
            .Where(l => l.OwnerId == userId)
            .OrderByDescending(l => l.PublishedAt ?? l.CreatedAt)
            .ThenByDescending(l => l.Id)
            .Take(paging.Clamp(int.MaxValue))
            .ToListAsync(cancellationToken);
        return ListingMapper.ToResponses(rows, _ => true);
    }

    // ---- Yazma ---------------------------------------------------------------------------------------------------------

    public async Task<ListingResponse> CreateAsync(ListingRequest request, CancellationToken cancellationToken)
    {
        var userId = current.RequiredUserId;
        var type = ListingValidator.RequireType(request);
        var role = current.Role ?? throw ApiException.Unauthorized();
        if (!ListingTypeExtensions.AllowedFor(role).Contains(type))
        {
            throw ApiException.Forbidden("Hesap türünüz bu ilanı yayınlayamaz.");
        }

        var now = clock.GetUtcNow();
        var content = ListingValidator.Validate(request, Today(now));

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockUserAsync(userId, cancellationToken);
        // Sahip kilitten SONRA okunur: eşzamanlı hesap silme bittiyse hesap artık etkin değildir ve silinmiş hesaba ilan yazılmaz.
        var owner = await db.Users.AsNoTracking().Include(u => u.Company)
            .FirstOrDefaultAsync(u => u.Id == userId && u.Status == UserStatus.Active, cancellationToken)
            ?? throw ApiException.Unauthorized();
        var ownerName = owner.Company?.Name ?? NameMasker.Mask(owner.FullName);
        await EnsureNotDuplicateAsync(userId, content.DuplicateKey(), excludeId: null, now, cancellationToken);
        await EnsureOpenCapacityAsync(userId, excludeId: null, now, cancellationToken);
        await ConsumeDailyAsync(
            "listing.create",
            userId,
            abuse.Value.Quotas.ListingCreatePerDay,
            $"Bugün en fazla {abuse.Value.Quotas.ListingCreatePerDay} ilan verebilirsiniz. Yarın tekrar deneyin.",
            cancellationToken);

        var listing = new Listing
        {
            OwnerId = userId,
            CompanyId = owner.Company?.Id,
            OwnerName = ownerName,
            OwnerSearch = TurkishText.Fold(ownerName),
            OwnerImageUrl = owner.Company?.LogoUrl ?? owner.PhotoUrl,
            Type = type,
            Status = ListingStatus.Published,
            Moderation = ModerationStatus.Pending,
            CreatedAt = now,
            SubmittedAt = now,
        };
        content.ApplyTo(listing);

        // Yöneticinin ilanı onaysız yayınlanır; moderatörün ilanı onaya düşer (README "Kendi ilanı").
        if (current.IsAdmin)
        {
            ListingLifecycle.Approve(listing, now);
        }

        db.Listings.Add(listing);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        if (listing.Moderation == ModerationStatus.Approved)
        {
            await transaction.DisposeAsync();
            await alerts.TryNotifyAsync(listing.Id);
        }

        return ListingMapper.ToResponse(listing, includeReview: true);
    }

    /// <summary>
    /// Yalnızca sahibi. İçerik değişince ilan yeniden onaya gider (reddedilen ilan değişmese de yeniden gönderilebilir);
    /// yönetici ilanı doğrudan onaylı kalır. İçerik aynıysa (reddedilmiş değilse) onay durumu ve tarihler değişmez; yalnızca
    /// kapatılan iletişim izni yazılır. Rızayı geri almak günlük düzenleme sınırına da takılmaz (yeniden açmak takılır).
    /// </summary>
    public async Task<ListingResponse> UpdateAsync(Guid id, ListingRequest request, CancellationToken cancellationToken)
    {
        var userId = current.RequiredUserId;
        // Önce kilit, sonra okuma: çift gönderimin ikincisi birincinin yazdığı satırı görür (eski sürümle yazıp 409 almaz).
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockUserAsync(userId, cancellationToken);
        var listing = await OwnedAsync(id, userId, cancellationToken);
        var now = clock.GetUtcNow();

        if (ListingValidator.RequireType(request) != listing.Type)
        {
            throw ApiException.Validation("İlan türü değiştirilemez.");
        }

        var content = ListingValidator.Validate(request, Today(now));
        var isAdmin = current.IsAdmin;
        if (!isAdmin && listing.Moderation != ModerationStatus.Rejected && content.KeepsApprovalOf(listing))
        {
            listing.AllowCall = content.AllowCall;
            listing.AllowWhatsApp = content.AllowWhatsApp;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return ListingMapper.ToResponse(listing, includeReview: true);
        }

        // Anahtar değişmiyorsa (yalnızca saat, ücret... düzenleniyor) bu düzenleme yeni bir kopya üretemez: denetlenmez.
        var key = content.DuplicateKey();
        if (key != DuplicateKeyOf(listing))
        {
            await EnsureNotDuplicateAsync(userId, key, listing.Id, now, cancellationToken);
        }

        var wasOpen = ListingLifecycle.IsOpen(listing, now);
        content.ApplyTo(listing);
        if (!isAdmin)
        {
            ListingLifecycle.ResubmitForReview(listing, now);
        }
        else if (listing.Moderation != ModerationStatus.Approved)
        {
            ListingLifecycle.Approve(listing, now);
        }

        if (!wasOpen && ListingLifecycle.IsOpen(listing, now))
        {
            await EnsureOpenCapacityAsync(userId, listing.Id, now, cancellationToken);
        }

        await ConsumeDailyAsync(
            "listing.update",
            userId,
            limits.Value.UpdatePerDay,
            $"Bugün en fazla {limits.Value.UpdatePerDay} kez ilan düzenleyebilirsiniz. Yarın tekrar deneyin.",
            cancellationToken);

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        if (listing.Moderation == ModerationStatus.Approved)
        {
            await transaction.DisposeAsync();
            await alerts.TryNotifyAsync(listing.Id);
        }

        return ListingMapper.ToResponse(listing, includeReview: true);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var listing = await OwnedAsync(id, current.RequiredUserId, cancellationToken);
        db.Listings.Remove(listing);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Yayından kaldırma her onay durumunda mümkündür (README "Süre").</summary>
    public async Task<ListingResponse> UnpublishAsync(Guid id, CancellationToken cancellationToken)
    {
        var listing = await OwnedAsync(id, current.RequiredUserId, cancellationToken);
        if (listing.Status != ListingStatus.Unpublished)
        {
            listing.Status = ListingStatus.Unpublished;
            await db.SaveChangesAsync(cancellationToken);
        }

        return ListingMapper.ToResponse(listing, includeReview: true);
    }

    /// <summary>
    /// Süreyi şimdiden itibaren 14 gün yapar ve yayına alır ("Süreyi uzat" ve "Yeniden yayınla"). Yalnızca onaylı ilanda (aksi 409).
    /// Süre bitmeden yenilemede sıralama değişmez; yayından kalkmış ya da süresi dolmuş ilan listenin başına döner.
    /// </summary>
    public async Task<ListingResponse> RenewAsync(Guid id, CancellationToken cancellationToken)
    {
        var userId = current.RequiredUserId;
        // Önce kilit, sonra okuma (bkz. UpdateAsync).
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockUserAsync(userId, cancellationToken);
        var listing = await OwnedAsync(id, userId, cancellationToken);
        switch (listing.Moderation)
        {
            case ModerationStatus.Pending:
                throw ApiException.Conflict(ErrorCodes.InvalidState, "İlan onay beklerken süresi uzatılamaz.");
            case ModerationStatus.Rejected:
                throw ApiException.Conflict(ErrorCodes.InvalidState, "Onaylanmayan ilanın süresi uzatılamaz. İlanı düzenleyip yeniden gönderin.");
        }

        var now = clock.GetUtcNow();
        var wasActive = ListingLifecycle.StateAt(listing, now) == ListingState.Active;
        if (!wasActive)
        {
            await EnsureOpenCapacityAsync(userId, listing.Id, now, cancellationToken);
        }

        listing.Status = ListingStatus.Published;
        listing.ExpiresAt = now + ListingRules.Lifetime;
        // Listenin başına dönme günde sınırlı: "yayından kaldır, yeniden yayınla" döngüsü ilanı sürekli öne alamasın.
        // Hak dolunca ilan yine yayınlanır, yalnızca sırası değişmez.
        if (!wasActive &&
            (await quota.TryConsumeAsync(db, "listing.bump", listing.Id.ToString("N"), Day, limits.Value.BumpsPerListingPerDay, cancellationToken)).Allowed)
        {
            listing.PublishedAt = now;
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        // Yayından kaldırılmışken onaylanan ilan henüz duyurulmamıştır; duyurulmuş ilan tekrar duyurulmaz.
        await transaction.DisposeAsync();
        await alerts.TryNotifyAsync(listing.Id);
        return ListingMapper.ToResponse(listing, includeReview: true);
    }

    // ---- Şikâyet ve iletişim -------------------------------------------------------------------------------------------

    /// <summary>
    /// Bir kullanıcı bir ilanı bir kez şikâyet eder; tekrar eden istek sessizce başarılıdır (yeni satır ve kota yok).
    /// Kendi ilanı şikâyet edilemez; onaylanmamış ilan "bulunamadı"dır.
    /// </summary>
    public async Task ReportAsync(Guid id, ReportRequest request, CancellationToken cancellationToken)
    {
        var userId = current.RequiredUserId;
        var reason = request.Reason ?? throw ApiException.Validation("Şikâyet nedenini seçin.");
        // Not yalnızca yetkiliye gider: kanıt olarak bağlantı yazılabilir (telefon yine yasak).
        var note = ListingValidator.CleanText(request.Note, "Şikâyet notu", 1000, required: false, multiline: true, allowContactChannels: true);

        var ownerId = await db.Listings.AsNoTracking().Approved()
            .Where(l => l.Id == id)
            .Select(l => (Guid?)l.OwnerId)
            .FirstOrDefaultAsync(cancellationToken) ?? throw ListingNotFound();
        if (ownerId == userId)
        {
            throw ApiException.Forbidden("Kendi ilanınızı şikâyet edemezsiniz.");
        }

        if (await db.ListingReports.AnyAsync(r => r.ListingId == id && r.ReporterId == userId, cancellationToken))
        {
            return;
        }

        // Aynı numara bu ilanı başka (silinmiş) bir hesapla zaten şikâyet ettiyse: tekrar şikâyet gibi sessizce başarılı.
        // İz, şikâyetten itibaren kayan süreli kayıttır (sabit kota penceresi sınırda hemen unuturdu).
        var reportedMark = AbuseBlockKeys.Reported(await quotaSubject.ForAsync(userId, cancellationToken), id);
        if (await blocker.RemainingAsync(reportedMark, cancellationToken) is not null)
        {
            return;
        }

        // Aynı kullanıcının aynı ilan için eşzamanlı şikâyetleri (çift dokunma, otomatik yeniden deneme) sıraya girer
        // (ContactAsync ile aynı desen): ikincisi birincinin kaydını görür, günlük kotadan harcamaz ve benzersizlik ihlali
        // (23505) hiç oluşmaz. Kota ve ekleme AYNI işlemdedir: ekleme başarısız olursa sayaç da geri alınır. Çift kilidi yalnızca
        // bu çift içindir; başka kullanıcıların ya da başka ilanların şikâyetini bekletmez (kullanıcı kilidi yalnızca AYNI kullanıcının
        // ilan yazan işlemleriyle ve hesap silmeyle sıralar).
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            // Önce kullanıcı kilidi (hesap silme de önce bunu alır) ve hesabın hâlâ etkin olduğu kilidin İÇİNDE doğrulanır: silme bittiyse 401,
            // silinmiş hesaba şikâyetçi kimliği yazılmaz. Sonra çift kilidi: SIRA SABİTTİR (kullanıcı, sonra çift); çift kilidini başka kod
            // almadığı için döngü olmaz. Kilitsiz bir yoldan yine de sızan satırı bakım işi temizler (ReporterId NULL olur).
            await UserWriteLocks.AcquireForActiveUserAsync(db, UserWriteLocks.Listing(userId), userId, cancellationToken);
            var key = $"report.create:{userId:N}:{id:N}";
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
            if (await db.ListingReports.AnyAsync(r => r.ListingId == id && r.ReporterId == userId, cancellationToken))
            {
                return;
            }

            await ConsumeDailyAsync(
                "report.create",
                userId,
                abuse.Value.Quotas.ReportPerDay,
                $"Bugün en fazla {abuse.Value.Quotas.ReportPerDay} şikâyet gönderebilirsiniz. Yarın tekrar deneyin.",
                cancellationToken);

            db.ListingReports.Add(new ListingReport
            {
                ListingId = id,
                ReporterId = userId,
                Reason = reason,
                Note = note,
                CreatedAt = clock.GetUtcNow(),
            });
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // Kilit nedeniyle olmaması gereken yarış (ör. başka yoldan eklenen aynı şikâyet): işlem geri alınır, kota harcanmaz;
                // şikâyet zaten kayıtlı olduğundan istek sessizce başarılıdır.
                return;
            }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
            {
                // İlan, varlık denetimiyle ekleme arasında silindi (sahibi sildi ya da hesabını kapattı): işlem geri alınır, kota harcanmaz.
                throw ListingNotFound();
            }
        }

        await blocker.BlockAsync(reportedMark, ReportMemory, "report.seen", cancellationToken);
    }

    /// <summary>
    /// Yalnızca onaylı ve yayındaki ilan, yalnızca sahibin izniyle (ikisi de kapalıysa 403). Numara toplamaya karşı farklı ilan
    /// sayısı sınırlıdır (<see cref="ContactRevealGuard"/>). Her erişim günlüğe YAZILMAZ; ilan sahibine "ilgilenen var" bildirimi gider
    /// (bakanın kimliği olmadan), okunmamış bildirimi varken yenisi eklenmez.
    /// </summary>
    public async Task<ContactInfoResponse> ContactAsync(Guid id, CancellationToken cancellationToken)
    {
        var userId = current.RequiredUserId;
        var now = clock.GetUtcNow();
        var row = await db.Listings.AsNoTracking().Public(now)
            .Where(l => l.Id == id)
            .Select(l => new { l.OwnerId, l.Title, l.AllowCall, l.AllowWhatsApp, Phone = l.Owner!.Phone })
            .FirstOrDefaultAsync(cancellationToken) ?? throw ApiException.NotFound("İlan yayında değil.");

        // Sahibi kendi numarasını her zaman görür (sınır ve bildirim yok); başkası yalnızca sahibin izniyle.
        if (row.OwnerId != userId)
        {
            if (!row.AllowCall && !row.AllowWhatsApp)
            {
                throw ApiException.Forbidden("İlan sahibi telefon numarasını paylaşmıyor.");
            }

            // Aynı kullanıcının aynı ilan için eşzamanlı istekleri (çift dokunma, otomatik yeniden deneme) sıraya girer: ikincisi
            // birincinin "görüldü" işaretini görür ve sayılmaz. Kilit yalnızca bu çift içindir; başka istekleri bekletmez.
            // Sayaçlar bu işlemle AYNI bağlantıda çalışır (ContactRevealGuard); paylaşılan ağ sayaç satırları işlem bitene dek
            // (birkaç ms) kilitli kalır, aynı ağdan gelen başka bakışlar yalnızca o kadar bekler.
            bool isNewReveal;
            await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
            {
                var key = $"contact.reveal:{userId:N}:{id:N}";
                await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
                isNewReveal = await contactGuard.TryRevealAsync(userId, id, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }

            if (isNewReveal)
            {
                await NotifyOwnerAsync(row.OwnerId, id, row.Title, now, cancellationToken);
            }
        }

        return new ContactInfoResponse(row.Phone, row.AllowCall, row.AllowWhatsApp);
    }

    private async Task NotifyOwnerAsync(Guid ownerId, Guid listingId, string title, DateTimeOffset now, CancellationToken cancellationToken)
    {
        try
        {
            var pending = await db.Notifications.AnyAsync(
                n => n.UserId == ownerId && n.ListingId == listingId && n.Type == NotificationType.ContactReceived && !n.IsRead,
                cancellationToken);
            if (pending)
            {
                return;
            }

            db.Notifications.Add(new Notification
            {
                UserId = ownerId,
                ListingId = listingId,
                Type = NotificationType.ContactReceived,
                Title = "İlanınızla ilgilenen var",
                Body = $"\"{title}\" ilanının iletişim bilgisi görüntülendi.",
                CreatedAt = now,
            });
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is DbUpdateException)
        {
            // Bildirim yardımcı bir özelliktir; yazılamazsa (ör. ilan o an silindi) numara yine verilir.
            logger.LogWarning(exception, "İletişim bildirimi yazılamadı");
        }
    }

    // ---- Ortak yardımcılar ---------------------------------------------------------------------------------------------

    private static DateOnly Today(DateTimeOffset now) => DateOnly.FromDateTime(now.UtcDateTime);

    /// <summary>İlanı izlenen kayıt olarak getirir; sahibi değilse onaylı ilanda 403, onaysızda 404 (varlığı sızmasın).</summary>
    private async Task<Listing> OwnedAsync(Guid id, Guid userId, CancellationToken cancellationToken)
    {
        var listing = await db.Listings.FirstOrDefaultAsync(l => l.Id == id, cancellationToken) ?? throw ListingNotFound();
        if (listing.OwnerId != userId)
        {
            throw listing.Moderation == ModerationStatus.Approved
                ? ApiException.Forbidden("Bu ilan üzerinde yetkiniz yok.")
                : ListingNotFound();
        }

        return listing;
    }

    private Task LockUserAsync(Guid userId, CancellationToken cancellationToken) =>
        UserWriteLocks.AcquireAsync(db, UserWriteLocks.Listing(userId), cancellationToken);

    private async Task EnsureNotDuplicateAsync(Guid userId, string key, Guid? excludeId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var cutoff = now - TimeSpan.FromHours(limits.Value.DuplicateWindowHours);
        var others = db.Listings.AsNoTracking().Where(l => l.OwnerId == userId && l.SubmittedAt >= cutoff);
        if (excludeId is { } self)
        {
            others = others.Where(l => l.Id != self);
        }

        var recent = await others
            .Select(l => new Listing
            {
                Type = l.Type,
                Title = l.Title,
                Description = l.Description,
                RouteNote = l.RouteNote,
                Province = l.Province,
                Districts = l.Districts,
                DestinationProvince = l.DestinationProvince,
                DestinationDistricts = l.DestinationDistricts,
            })
            .ToListAsync(cancellationToken);
        if (recent.Any(l => DuplicateKeyOf(l) == key))
        {
            throw ApiException.Conflict(
                ErrorCodes.DuplicateListing,
                "Aynı içerikli bir ilanı son 24 saat içinde zaten gönderdiniz. Mevcut ilanınızı düzenleyin ya da başlık ve açıklamayı değiştirin.");
        }
    }

    private static string DuplicateKeyOf(Listing l) => ListingContent.DuplicateKeyOf(
        l.Type, l.Title, l.Description, l.RouteNote, l.Province, l.Districts, l.DestinationProvince, l.DestinationDistricts);

    private async Task EnsureOpenCapacityAsync(Guid userId, Guid? excludeId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var max = limits.Value.MaxOpenPerUser;
        var mine = db.Listings.AsNoTracking().Open(now).Where(l => l.OwnerId == userId);
        if (excludeId is { } self)
        {
            mine = mine.Where(l => l.Id != self);
        }

        var open = await mine.CountAsync(cancellationToken);
        if (open >= max)
        {
            throw ApiException.Conflict(
                ErrorCodes.LimitReached,
                $"Aynı anda en fazla {max} açık ilanınız olabilir. Önce eski bir ilanı yayından kaldırın ya da silin.");
        }
    }

    /// <summary>
    /// Günlük kotayı tüketir. Sayaç bu sınıfın kendi bağlamında (işlem açıksa AYNI bağlantıda) çalışır: işlem bağlantıyı tutarken
    /// havuzdan ikinci bağlantı istenseydi, havuz dolunca istekler birbirini beklerdi (bkz. <see cref="IQuotaCounter"/>).
    /// </summary>
    private async Task ConsumeDailyAsync(string bucket, Guid userId, int limit, string message, CancellationToken cancellationToken)
    {
        var result = await quota.TryConsumeAsync(db, bucket, await quotaSubject.ForAsync(userId, cancellationToken), Day, limit, cancellationToken);
        if (!result.Allowed)
        {
            throw ApiException.RateLimited(result.RetryAfter, message);
        }
    }
}
