using System.Text.Json;
using ServisIlan.Api.Infrastructure.Json;

namespace ServisIlan.Api.Tests.Api;

/// <summary>
/// Gövdedeki her metin alanı U+0000 (NUL) içeremez: PostgreSQL NUL'u metin ve jsonb sütunlarına yazamaz (22021, 22P05) ve eskiden 500 olurdu.
/// Veritabanı gerektirmez; HTTP üzerindeki sonucu <see cref="InputRobustnessTests"/> sınar.
/// </summary>
public class NoNulStringConverterTests
{
    private sealed record Sample(string? Name, string[]? Tags, Dictionary<string, int>? Map);

    private static Sample Read(string json) => JsonSerializer.Deserialize<Sample>(json, JsonDefaults.Options)!;

    [Fact]
    public void Ordinary_text_including_turkish_letters_is_read_and_written_unchanged()
    {
        var sample = Read("""{"name":"Şoför İlanı çğıöşü","tags":["a","b"],"map":{"x":1}}""");
        Assert.Equal("Şoför İlanı çğıöşü", sample.Name);
        Assert.Equal(["a", "b"], sample.Tags!);

        var json = JsonSerializer.Serialize(sample, JsonDefaults.Options);
        Assert.Contains("Şoför İlanı çğıöşü", json);
        Assert.DoesNotContain("\\u", json);
    }

    [Theory]
    [InlineData("""{"name":"a\u0000b"}""", "$.name")]
    [InlineData("""{"name":"\u0000"}""", "$.name")]
    [InlineData("""{"name":"x","tags":["ok","bad\u0000"]}""", "$.tags[1]")]
    [InlineData("""{"map":{"k\u0000":1}}""", "$.map")]
    public void A_nul_character_in_any_string_is_rejected_with_the_json_path(string json, string path)
    {
        var error = Assert.Throws<JsonException>(() => Read(json));
        Assert.Equal(NoNulStringConverter.Message, error.Message.Split(" Path:")[0]);
        Assert.StartsWith(path, error.Path);
    }

    [Fact]
    public void Only_nul_is_refused_other_control_characters_are_left_to_the_field_validators()
    {
        Assert.Equal("\u0001\t", Read("""{"name":"\u0001\t"}""").Name);
    }

    [Fact]
    public void A_lone_surrogate_never_reaches_the_validators()
    {
        // Eşsiz vekil (UTF-16) metne çevrilemez: gövde okunurken hata olur, Normalize'a ulaşmaz.
        Assert.ThrowsAny<JsonException>(() => Read("""{"name":"\ud800"}"""));
    }

    [Fact]
    public void Null_and_missing_values_stay_null()
    {
        Assert.Null(Read("""{"name":null}""").Name);
        Assert.Null(Read("{}").Name);
    }
}
