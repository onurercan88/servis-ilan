using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ServisIlan.Api.Infrastructure.Json;

/// <summary>
/// Tüm API için tek JSON ayarı. MVC (<c>AddJsonOptions</c>), hata gövdeleri ve servis kodu
/// (ör. jsonb sütunlarına yazarken) aynı <see cref="Options"/> örneğini kullanmalıdır.
/// </summary>
public static class JsonDefaults
{
    /// <summary>İstemcinin kabul ettiği en derin iç içelik (varsayılan 64 gereksiz yüksek).</summary>
    public const int MaxDepth = 16;

    public static JsonSerializerOptions Options { get; } = Create();

    public static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions();
        Configure(options);
        return options;
    }

    public static void Configure(JsonSerializerOptions options)
    {
        options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.DictionaryKeyPolicy = JsonNamingPolicy.CamelCase;
        // null değerler yanıtta açıkça yer alır (istemci "alan yok" ile "null"u ayırır).
        options.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
        options.MaxDepth = MaxDepth;
        options.NumberHandling = JsonNumberHandling.Strict;
        // Türkçe karakterler ü diye kaçırılmasın; yanıtlar HTML içine gömülmez.
        options.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
        options.Converters.Add(new NoNulStringConverter());
        options.Converters.Add(new StrictEnumConverterFactory());
        options.Converters.Add(new UtcDateTimeOffsetConverter());
        options.Converters.Add(new StrictDateOnlyConverter());
        options.Converters.Add(new HourMinuteTimeOnlyConverter());
    }
}
