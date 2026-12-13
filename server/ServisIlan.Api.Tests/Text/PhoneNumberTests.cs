using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Tests.Text;

public class PhoneNumberTests
{
    [Theory]
    [InlineData("0500 000 00 01", "5000000001")]
    [InlineData("+90 500 000 00 01", "5000000001")]
    [InlineData("+90 (500) 000-00-01", "5000000001")]
    [InlineData("905000000001", "5000000001")]
    [InlineData("0090 500 000 00 01", "5000000001")]
    [InlineData("500-000-00-01", "5000000001")]
    [InlineData("5000000001", "5000000001")]
    [InlineData("  0532 111 22 33  ", "5321112233")]
    [InlineData("05000000001 ", "5000000001")]
    public void Normalize_reduces_valid_input_to_ten_digits(string input, string expected) =>
        Assert.Equal(expected, PhoneNumber.Normalize(input));

    [Theory]
    [InlineData("0212 000 00 00")]            // sabit hat
    [InlineData("500")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("abc5000000001")]             // harf: istemci sessizce atar, sunucu reddeder
    [InlineData("5000000001x")]
    [InlineData("4000000001")]                // 5 ile başlamıyor
    [InlineData("+1 500 000 00 01")]
    [InlineData("٥٠٠٠٠٠٠٠٠٠١")]               // Arapça-Hint rakamlar
    [InlineData("５０００００００００１")]      // tam genişlik rakamlar
    [InlineData("50000000011")]               // 11 hane, 0 ile başlamıyor
    [InlineData("0500 000 00 01 99")]
    [InlineData("5000000001 5000000001 5000000001 5000000001")]
    public void Normalize_rejects_everything_else(string? input) =>
        Assert.Null(PhoneNumber.Normalize(input));

    [Theory]
    [InlineData("5000000001", true)]
    [InlineData("5999999999", true)]
    [InlineData("0500000001", false)]
    [InlineData("500000000", false)]
    [InlineData("50000000011", false)]
    [InlineData("5000 00001", false)]
    [InlineData("500000000a", false)]
    [InlineData("٥٠٠٠٠٠٠٠٠٠١", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    public void IsValid_accepts_only_normalized_ascii_mobile_numbers(string? phone, bool expected) =>
        Assert.Equal(expected, PhoneNumber.IsValid(phone));

    [Fact]
    public void Format_matches_the_client_formatter() =>
        Assert.Equal("0500 000 00 01", PhoneNumber.Format("5000000001"));
}
