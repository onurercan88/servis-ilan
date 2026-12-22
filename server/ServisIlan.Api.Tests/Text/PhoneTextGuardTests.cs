using ServisIlan.Api.Infrastructure.Text;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Text;

/// <summary>Vaka listeleri test/fix_forms_test.dart (istemci validateNoPhone) ile birebir aynıdır.</summary>
[Collection(TimedTests.Name)]
public class PhoneTextGuardTests
{
    [Theory]
    [InlineData("0532 111 22 33")]
    [InlineData("Ara 05321112233")]
    [InlineData("+90 (532) 111-22-33")]
    [InlineData("90 532 111 22 33")]
    [InlineData("532 111 22 33")]
    [InlineData("0532/111/22/33")]
    [InlineData("0532,111,22,33")]
    [InlineData("0532_111_22_33")]
    [InlineData("0532.11.12.233")]
    [InlineData("0 5 3 2 1 1 1 2 2 3 3")]
    [InlineData("0212 111 22 33")]
    [InlineData("Yıldız Turizm 0532 111 22 33")]
    public void Phone_numbers_in_text_are_caught_with_every_common_separator(string text) =>
        Assert.True(PhoneTextGuard.ContainsPhone(text), text);

    [Theory]
    [InlineData("")]
    [InlineData("Maaş 45.000-55.000 TL")]
    [InlineData("45000 - 55000")]
    [InlineData("50000-55000")]
    [InlineData("50.000 - 55.000")]
    [InlineData("45.000,00 - 55.000,00")]
    [InlineData("500 000 - 550 000 TL")]
    [InlineData("Saat 05.30-07.30 / 16.30-18.30")]
    [InlineData("05.01.2027 - 18.06.2027")]
    [InlineData("2018 model, 16 kişilik")]
    public void Salary_ranges_times_and_dates_are_not_phone_numbers(string text) =>
        Assert.False(PhoneTextGuard.ContainsPhone(text), text);

    [Theory]
    [InlineData("０５３２ １１１ ２２ ３３")]                 // tam genişlik rakamlar
    [InlineData("٠٥٣٢ ١١١ ٢٢ ٣٣")]                          // Arapça-Hint rakamlar
    [InlineData("sıfır beş üç iki bir bir bir iki iki üç üç")]  // rakam sözcükleri
    [InlineData("SIFIR BEŞ ÜÇ İKİ BİR BİR BİR İKİ İKİ ÜÇ ÜÇ")]
    [InlineData("beş üç iki, bir bir bir, iki iki, üç üç")]
    public void Evasion_attempts_beyond_the_client_rules_are_caught(string text) =>
        Assert.True(PhoneTextGuard.ContainsPhone(text), text);

    [Theory]
    [InlineData("iki bir tane servis aracı")]
    [InlineData("Üç dört kişilik küçük ekip")]
    [InlineData(null)]
    [InlineData("   ")]
    public void Ordinary_sentences_with_few_digit_words_are_fine(string? text) =>
        Assert.False(PhoneTextGuard.ContainsPhone(text));

    [Theory]
    [InlineData("𝟎𝟓𝟑𝟐𝟏𝟏𝟏𝟐𝟐𝟑𝟑")]        // matematiksel kalın rakamlar (ek düzlem: iki char)
    [InlineData("𝟢𝟧𝟥𝟤𝟣𝟣𝟣𝟤𝟤𝟥𝟥")]        // matematiksel serifsiz rakamlar
    [InlineData("⓪⑤③②①①①②②③③")]        // daire içinde rakamlar
    [InlineData("⓿❺❸❷❶❶❶❷❷❸❸")]        // dingbat rakamları (ayrışımı yoktur)
    public void Digit_lookalikes_outside_the_basic_digits_are_caught(string text) =>
        Assert.True(PhoneTextGuard.ContainsPhone("Ara " + text), text);

    [Fact]
    public void A_lone_surrogate_or_noncharacter_neither_throws_nor_hides_a_number()
    {
        Assert.False(PhoneTextGuard.ContainsPhone("servis \uD800 aranıyor \uFFFF"));
        Assert.True(PhoneTextGuard.ContainsPhone("\uD800 ⓪⑤③②①①①②②③③ \uFFFE"));
    }

    [Fact]
    public void Pathological_input_finishes_quickly_and_never_throws()
    {
        var text = new string('0', 5000) + string.Concat(Enumerable.Repeat("5 ", 3000));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        _ = PhoneTextGuard.ContainsPhone(text);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"{watch.Elapsed}");
    }
}
