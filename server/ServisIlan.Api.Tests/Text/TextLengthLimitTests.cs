using System.Text;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Auth;
using ServisIlan.Api.Features.Listings;
using ServisIlan.Api.Features.Moderation;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Tests.Text;

/// <summary>
/// Kullanıcı metninin uzunluğu NFC normalleştirmeden SONRA ölçülür: bazı karakterler normalleşince 2-3 karaktere açılır
/// (Devanagari U+0958 -> 2, U+0344 -> 2) ve sütunu aşarsa veritabanı 22001 verir, istek 500 olurdu. Veritabanı gerektirmez.
/// </summary>
public class TextLengthLimitTests
{
    private const char Expands = '\u0958';   // NFC: U+0915 U+093C (1 -> 2 karakter)

    private static ApiException Rejected(Action action) => Assert.Throws<ApiException>(action);

    [Fact]
    public void A_name_that_grows_past_the_limit_when_normalised_is_refused_with_a_400()
    {
        // Normalleşmeden önce 80 karakter (sınırda), sonra 160: eskiden geçer, 120'lik sütunda 500 verirdi.
        var error = Rejected(() => ProfileValidator.CleanName(new string(Expands, 80), "Ad soyad", ProfileValidator.MaxNameLength));
        Assert.Equal(400, error.Status);
        Assert.Equal("Ad soyad en fazla 80 karakter olabilir.", error.Message);

        Rejected(() => ProfileValidator.CleanName("a" + new string('\u0344', 79), "Ad soyad", ProfileValidator.MaxNameLength));
    }

    [Fact]
    public void The_limit_applies_to_the_normalised_length_exactly()
    {
        var atLimit = ProfileValidator.CleanName(new string(Expands, 40), "Ad soyad", ProfileValidator.MaxNameLength);
        Assert.Equal(80, atLimit.Length);
        Rejected(() => ProfileValidator.CleanName(new string(Expands, 41), "Ad soyad", ProfileValidator.MaxNameLength));

        var company = ProfileValidator.CleanName(new string(Expands, 50), "Firma adı", ProfileValidator.MaxCompanyNameLength);
        Assert.Equal(100, company.Length);
        Rejected(() => ProfileValidator.CleanName(new string(Expands, 51), "Firma adı", ProfileValidator.MaxCompanyNameLength));
    }

    [Theory]
    [InlineData('\u0958')]
    [InlineData('\u0344')]
    [InlineData('\u0F73')]
    [InlineData('\u1E9B')]
    public void No_name_length_can_make_the_stored_text_longer_than_the_limit(char expanding)
    {
        for (var count = 1; count <= 120; count++)
        {
            var text = "Ali " + new string(expanding, count);
            string cleaned;
            try
            {
                cleaned = ProfileValidator.CleanName(text, "Ad soyad", ProfileValidator.MaxNameLength);
            }
            catch (ApiException)
            {
                continue;
            }

            Assert.True(cleaned.Length <= ProfileValidator.MaxNameLength, $"{count} x U+{(int)expanding:X4} -> {cleaned.Length}");
            Assert.True(cleaned.IsNormalized(NormalizationForm.FormC));
        }
    }

    [Fact]
    public void Ordinary_turkish_names_are_unchanged_and_decomposed_input_is_stored_composed()
    {
        Assert.Equal("Şükrü Çağlayan Özdemir", ProfileValidator.CleanName("  Şükrü   Çağlayan Özdemir ", "Ad soyad", ProfileValidator.MaxNameLength));
        Assert.Equal("Şükrü", ProfileValidator.CleanName("S\u0327u\u0308kru\u0308", "Ad soyad", ProfileValidator.MaxNameLength));
    }

    [Fact]
    public void The_other_name_rules_still_apply_after_normalisation()
    {
        Assert.Equal("Ad soyad zorunlu.", Rejected(() => ProfileValidator.CleanName("   ", "Ad soyad", 80)).Message);
        Assert.Equal("Ad soyad harf içermeli.", Rejected(() => ProfileValidator.CleanName("1234", "Ad soyad", 80)).Message);
        Assert.Equal("Ad soyad geçersiz karakter içeriyor.", Rejected(() => ProfileValidator.CleanName("Ali\u200BVeli", "Ad soyad", 80)).Message);
        Assert.Equal("Ad soyad geçersiz karakter içeriyor.", Rejected(() => ProfileValidator.CleanName("Ali\ud83d\ude00", "Ad soyad", 80)).Message);
        Assert.Equal("Telefon numarası yazmayın.", Rejected(() => ProfileValidator.CleanName("Ali 0532 111 22 33", "Ad soyad", 80)).Message);
    }

    [Fact]
    public void A_rejection_reason_is_measured_after_normalisation_too()
    {
        // 150 x U+0958 = 300 karakter olur (sınırda); 151 x = 302 (sütun 300).
        Assert.Equal(300, ModerationService.CleanReason(new string(Expands, 150)).Length);

        var error = Rejected(() => ModerationService.CleanReason(new string(Expands, 151)));
        Assert.Equal(ErrorCodes.InvalidReason, error.Code);
        Assert.Contains("en fazla 300", error.Message);
    }

    [Fact]
    public void Listing_text_fields_were_already_measured_after_normalisation()
    {
        var error = Rejected(() => ListingValidator.CleanText(new string(Expands, 51), "İlan başlığı", ListingValidator.MaxTitleLength, required: true, multiline: false));
        Assert.Equal("İlan başlığı en fazla 100 karakter olabilir.", error.Message);
        Assert.Equal(100, ListingValidator.CleanText(new string(Expands, 50), "İlan başlığı", ListingValidator.MaxTitleLength, required: true, multiline: false).Length);
    }

    [Fact]
    public void Every_validator_limit_fits_its_database_column()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql("Host=localhost").Options);

        int Column<T>(string property) =>
            db.Model.FindEntityType(typeof(T))!.FindProperty(property)!.GetMaxLength() ?? throw new InvalidOperationException($"{typeof(T).Name}.{property} sınırsız");

        Assert.True(Column<User>(nameof(User.FullName)) >= ProfileValidator.MaxNameLength);
        Assert.True(Column<Company>(nameof(Company.ContactName)) >= ProfileValidator.MaxNameLength);
        Assert.True(Column<Company>(nameof(Company.Name)) >= ProfileValidator.MaxCompanyNameLength);
        Assert.True(Column<Listing>(nameof(Listing.OwnerName)) >= Math.Max(ProfileValidator.MaxNameLength, ProfileValidator.MaxCompanyNameLength));
        Assert.True(Column<Listing>(nameof(Listing.OwnerSearch)) >= ProfileValidator.MaxCompanyNameLength);
        Assert.True(Column<Listing>(nameof(Listing.Title)) >= ListingValidator.MaxTitleLength);
        Assert.True(Column<Listing>(nameof(Listing.RouteNote)) >= ListingValidator.MaxRouteNoteLength);
        Assert.True(Column<Listing>(nameof(Listing.Description)) >= ListingValidator.MaxDescriptionLength);
        Assert.True(Column<Listing>(nameof(Listing.RejectionReason)) >= ListingRules.RejectionReasonMaxLength);
        Assert.True(Column<ListingReport>(nameof(ListingReport.Note)) >= 1000);   // ListingService.ReportAsync
        Assert.Equal(SavedSearchService.MaxCriteriaLength, Column<SavedSearch>(nameof(SavedSearch.Criteria)));
    }
}
