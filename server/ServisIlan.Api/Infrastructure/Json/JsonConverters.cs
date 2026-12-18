using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ServisIlan.Api.Infrastructure.Json;

/// <summary>
/// Enum'u camelCase METİN olarak yazar ve okur; sayıyı, PascalCase'i ve bilinmeyen adı REDDEDER
/// (varsayılan <see cref="JsonStringEnumConverter"/> okurken büyük/küçük harfe bakmaz).
/// </summary>
public sealed class StrictEnumConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum;

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(StrictEnumConverter<>).MakeGenericType(typeToConvert))!;
}

public sealed class StrictEnumConverter<T> : JsonConverter<T> where T : struct, Enum
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException($"{typeof(T).Name} metin olmalıdır.");
        }

        return EnumNames<T>.Parse(reader.GetString());
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WriteStringValue(EnumNames<T>.ToName(value));

    public override T ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        EnumNames<T>.Parse(reader.GetString());

    public override void WriteAsPropertyName(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WritePropertyName(EnumNames<T>.ToName(value));
}

/// <summary>
/// Metni olduğu gibi okur ve yazar; yalnızca U+0000 (NUL) içeren metni REDDEDER. PostgreSQL metin sütunlarına ve jsonb'ye
/// NUL yazamaz (22021 / 22P05); bu yüzden gövdedeki her metin alanında NUL, veritabanına inmeden 400 olur.
/// </summary>
public sealed class NoNulStringConverter : JsonConverter<string>
{
    public const string Message = "Metin geçersiz karakter içeriyor.";

    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => Check(reader.GetString());

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);

    // Sözlük anahtarları da bu dönüştürücüden geçer.
    public override string ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => Check(reader.GetString())!;

    public override void WriteAsPropertyName(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WritePropertyName(value);

    private static string? Check(string? value) =>
        value is not null && value.Contains('\0') ? throw new JsonException(Message) : value;
}

/// <summary>
/// DateTimeOffset her zaman UTC ve "Z" ile yazılır: 2026-12-11T09:00:00Z (kesirli saniye varsa
/// en çok milisaniye). Okurken ofsetli girdi UTC'ye çevrilir; ofsetsiz girdi UTC sayılır.
/// </summary>
public sealed class UtcDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{
    private const string Format = "yyyy-MM-dd'T'HH:mm:ss.FFF'Z'";

    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String ||
            !DateTimeOffset.TryParse(
                reader.GetString(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var value))
        {
            throw new JsonException("Geçerli bir ISO-8601 zaman damgası bekleniyordu.");
        }

        return value;
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.UtcDateTime.ToString(Format, CultureInfo.InvariantCulture));
}

/// <summary>Yalnızca tarih: "yyyy-MM-dd" (zaman ve saat dilimi taşımaz).</summary>
public sealed class StrictDateOnlyConverter : JsonConverter<DateOnly>
{
    private const string Format = "yyyy-MM-dd";

    public override DateOnly Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String ||
            !DateOnly.TryParseExact(reader.GetString(), Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value))
        {
            throw new JsonException("Tarih yyyy-MM-dd biçiminde olmalıdır.");
        }

        return value;
    }

    public override void Write(Utf8JsonWriter writer, DateOnly value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString(Format, CultureInfo.InvariantCulture));
}

/// <summary>Saat: yazarken "HH:mm"; okurken "HH:mm" ve "HH:mm:ss" (istemci parseMinutes ikisini de okur).</summary>
public sealed class HourMinuteTimeOnlyConverter : JsonConverter<TimeOnly>
{
    public override TimeOnly Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            var text = reader.GetString();
            if (TimeOnly.TryParseExact(text, ["HH:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var value))
            {
                return value;
            }
        }

        throw new JsonException("Saat HH:mm biçiminde olmalıdır.");
    }

    public override void Write(Utf8JsonWriter writer, TimeOnly value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString("HH:mm", CultureInfo.InvariantCulture));
}
