using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Options;

namespace ServisIlan.Api.Tests.Security;

public class SecurityPrimitivesTests
{
    private static SecretHasher Hasher(string secret) => new(Microsoft.Extensions.Options.Options.Create(new AuthOptions { Secret = secret }));

    [Fact]
    public void Tokens_are_43_url_safe_characters_and_never_repeat()
    {
        var tokens = Enumerable.Range(0, 500).Select(_ => TokenCodec.Generate()).ToList();
        Assert.Equal(500, tokens.Distinct().Count());
        Assert.All(tokens, t =>
        {
            Assert.Equal(43, t.Length);
            Assert.Matches("^[A-Za-z0-9_-]{43}$", t);
            Assert.True(TokenCodec.LooksValid(t));
        });
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("kisa")]
    [InlineData("0123456789012345678901234567890123456789012=")]
    [InlineData("01234567890123456789012345678901234567890+/")]
    public void Malformed_tokens_are_rejected_before_any_database_lookup(string? token) =>
        Assert.False(TokenCodec.LooksValid(token));

    [Fact]
    public void Token_hash_is_a_stable_32_byte_sha256_and_differs_per_token()
    {
        var token = TokenCodec.Generate();
        Assert.Equal(TokenCodec.Hash(token), TokenCodec.Hash(token));
        Assert.Equal(32, TokenCodec.Hash(token).Length);
        Assert.NotEqual(TokenCodec.Hash(token), TokenCodec.Hash(TokenCodec.Generate()));
    }

    [Fact]
    public void Phone_hash_is_stable_hex_depends_on_the_secret_and_does_not_contain_the_phone()
    {
        var a = Hasher("ilk-sir-ilk-sir-ilk-sir-ilk-sir-0123");
        var b = Hasher("ikinci-sir-ikinci-sir-ikinci-sir-45");
        var hash = a.PhoneHash("5000000001");

        Assert.Equal(hash, a.PhoneHash("5000000001"));
        Assert.Matches("^[0-9a-f]{64}$", hash);
        Assert.NotEqual(hash, a.PhoneHash("5000000002"));
        Assert.NotEqual(hash, b.PhoneHash("5000000001"));
        Assert.DoesNotContain("5000000001", hash);
    }

    [Fact]
    public void Otp_hash_binds_code_phone_and_challenge()
    {
        var hasher = Hasher("ilk-sir-ilk-sir-ilk-sir-ilk-sir-0123");
        var challenge = Guid.CreateVersion7();
        var stored = hasher.OtpCodeHash(challenge, "5000000001", "123456");

        Assert.True(hasher.VerifyOtp(stored, challenge, "5000000001", "123456"));
        Assert.False(hasher.VerifyOtp(stored, challenge, "5000000001", "123457"));
        Assert.False(hasher.VerifyOtp(stored, challenge, "5000000002", "123456"));
        Assert.False(hasher.VerifyOtp(stored, Guid.CreateVersion7(), "5000000001", "123456"));
        Assert.Equal(32, stored.Length);
    }

    [Fact]
    public void Phone_and_otp_keys_are_derived_separately_so_one_cannot_stand_in_for_the_other()
    {
        var hasher = Hasher("ilk-sir-ilk-sir-ilk-sir-ilk-sir-0123");
        var phoneHashBytes = Convert.FromHexString(hasher.PhoneHash("5000000001"));
        Assert.NotEqual(phoneHashBytes, hasher.OtpCodeHash(Guid.Empty, "5000000001", "000000"));
    }

    [Fact]
    public void Otp_codes_are_six_digits_and_not_constant()
    {
        var codes = Enumerable.Range(0, 200).Select(_ => OtpCode.Generate()).ToList();
        Assert.All(codes, c => Assert.Matches(new Regex("^[0-9]{6}$"), c));
        Assert.True(codes.Distinct().Count() > 100);
    }
}
