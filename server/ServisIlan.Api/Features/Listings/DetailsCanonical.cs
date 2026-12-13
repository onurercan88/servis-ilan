using System.Text;
using System.Text.Json;

namespace ServisIlan.Api.Features.Listings;

/// <summary>
/// "details" jsonb'sini tek bir kanonik metne çevirir: anahtarlar istemcinin yazdığı sırada (lib/models/listing_details.dart toJson;
/// README örneği: type, vehicleType, passengerCapacity, startDate), bilinmeyenler sona ve ordinal sıralı; boşluksuz.
/// PostgreSQL jsonb anahtar sırasını ve boşlukları kendi düzenine çevirdiği için, kaydedilen metin ile yeniden okunan metin
/// birbirinden farklı olur; yanıt biçimi (create ile GET aynı) ve "içerik değişti mi" karşılaştırması bu biçim üzerinden yapılır.
/// </summary>
internal static class DetailsCanonical
{
    /// <summary>
    /// Bilinen anahtarların sırası; her ilan türünün toJson sırası bu listenin alt dizisidir (ör. vehicleSeeking: type, vehicle, experience;
    /// iç içe araç: type, capacity, modelYear).
    /// </summary>
    private static readonly Dictionary<string, int> Rank = new[]
    {
        "type", "vehicleType", "passengerCapacity", "startDate", "licenseClass", "srcRequired", "psychotechnicRequired",
        "vehicle", "licenseClasses", "hasSrc", "hasPsychotechnic", "experience", "capacity", "modelYear",
    }.Select((name, index) => (name, index)).ToDictionary(x => x.name, x => x.index, StringComparer.Ordinal);

    public static string Canonicalize(string? json)
    {
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            Write(writer, document.RootElement);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void Write(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject()
                    .OrderBy(p => Rank.GetValueOrDefault(p.Name, int.MaxValue))
                    .ThenBy(p => p.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    Write(writer, property.Value);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    Write(writer, item);
                }

                writer.WriteEndArray();
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }
}
