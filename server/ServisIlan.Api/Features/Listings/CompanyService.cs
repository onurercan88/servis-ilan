using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Auth;
using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Errors;

namespace ServisIlan.Api.Features.Listings;

/// <summary>Herkese açık firma profili ve firmanın yayındaki ilanları.</summary>
public sealed class CompanyService(AppDbContext db, ICurrentUser current, TimeProvider clock, Paging paging)
{
    /// <summary>
    /// Firma kimliği KULLANICI kimliği değildir (Company.Id). Yetkili adı (contactName) yalnızca firmanın sahibine gösterilir;
    /// başkasına boş metin döner (istemci alanı zorunlu okur, null olmamalı). Telefon hiçbir yanıtta yoktur.
    /// </summary>
    public async Task<CompanyResponse> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var company = await db.Companies.AsNoTracking()
            .Where(c => c.Id == id && c.User!.Status == UserStatus.Active)
            .FirstOrDefaultAsync(cancellationToken) ?? throw ApiException.NotFound("Firma bulunamadı.");

        var isOwner = current.UserId == company.UserId;
        return new CompanyResponse(company.Id, company.Name, isOwner ? company.ContactName : "", company.Province, company.District, company.LogoUrl);
    }

    /// <summary>Firmanın şu an yayındaki ilanları (en yeni önce). Olmayan firma 404; ilanı olmayan firma boş liste.</summary>
    public async Task<List<ListingResponse>> ListingsAsync(Guid id, int? limit, CancellationToken cancellationToken)
    {
        var exists = await db.Companies.AsNoTracking().AnyAsync(c => c.Id == id && c.User!.Status == UserStatus.Active, cancellationToken);
        if (!exists)
        {
            throw ApiException.NotFound("Firma bulunamadı.");
        }

        var rows = await db.Listings.AsNoTracking()
            .Public(clock.GetUtcNow())
            .VisibleTo(db, current.UserId)
            .Where(l => l.CompanyId == id)
            .NewestFirst()
            .Take(paging.Clamp(limit))
            .ToListAsync(cancellationToken);
        return ListingMapper.ToResponses(rows, _ => false);
    }
}
