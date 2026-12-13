using System.Text.Json;

namespace ServisIlan.Api.Infrastructure.Json;

/// <summary>
/// Enum değerlerinin tel üzerindeki (ve veritabanındaki) adı: camelCase metin.
/// Dart'taki <c>enum.name</c> ile birebir aynıdır ("underOneYear", "vehicleWanted", "d1").
/// JSON dönüştürücüsü ve EF değer dönüştürücüsü aynı eşlemeyi kullanır.
/// </summary>
public static class EnumNames<T> where T : struct, Enum
{
    private static readonly Dictionary<T, string> ToNameMap = Enum.GetValues<T>()
        .ToDictionary(v => v, v => JsonNamingPolicy.CamelCase.ConvertName(v.ToString()));

    private static readonly Dictionary<string, T> FromNameMap = ToNameMap
        .ToDictionary(p => p.Value, p => p.Key, StringComparer.Ordinal);

    /// <summary>Tanımlı tüm adlar (sıra: enum bildirimi).</summary>
    public static IReadOnlyList<string> All { get; } = Enum.GetValues<T>().Select(v => ToNameMap[v]).ToArray();

    public static string ToName(T value) => ToNameMap.TryGetValue(value, out var name)
        ? name
        : throw new JsonException($"{typeof(T).Name} için tanımsız değer: {value}");

    /// <summary>Yalnızca birebir (büyük/küçük harf duyarlı) camelCase ad kabul edilir.</summary>
    public static bool TryParse(string? name, out T value)
    {
        if (name is not null && FromNameMap.TryGetValue(name, out value))
        {
            return true;
        }

        value = default;
        return false;
    }

    public static T Parse(string? name) => TryParse(name, out var value)
        ? value
        : throw new JsonException($"{typeof(T).Name} için bilinmeyen değer: {name}");
}
