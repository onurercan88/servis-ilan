using System.Text.RegularExpressions;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Json;

namespace ServisIlan.Api.Tests.Api;

/// <summary>
/// Sözleşme kaynağı lib/models/enums.dart (ve search_filter.dart): sunucudaki her enum, tel adlarıyla
/// Dart'takiyle BİREBİR aynı olmalıdır. Test Dart dosyasını doğrudan okur; biri değişirse bu test kırılır.
/// </summary>
public partial class DartEnumContractTests
{
    private static readonly string LibModels = FindLibModels();

    public static TheoryData<string, string, string[]> Cases() => new()
    {
        { "UserRole", "enums.dart", EnumNames<UserRole>.All.ToArray() },
        { "ListingType", "enums.dart", EnumNames<ListingType>.All.ToArray() },
        { "VehicleType", "enums.dart", EnumNames<VehicleType>.All.ToArray() },
        { "LicenseClass", "enums.dart", EnumNames<LicenseClass>.All.ToArray() },
        { "Experience", "enums.dart", EnumNames<Experience>.All.ToArray() },
        { "WorkDay", "enums.dart", EnumNames<WorkDay>.All.ToArray() },
        { "ListingStatus", "enums.dart", EnumNames<ListingStatus>.All.ToArray() },
        { "ModerationStatus", "enums.dart", EnumNames<ModerationStatus>.All.ToArray() },
        { "StaffRole", "enums.dart", EnumNames<StaffRole>.All.ToArray() },
        { "NotificationType", "enums.dart", EnumNames<NotificationType>.All.ToArray() },
        { "ReportReason", "enums.dart", EnumNames<ReportReason>.All.ToArray() },
        { "TimeBand", "search_filter.dart", EnumNames<TimeBand>.All.ToArray() },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Server_enum_names_equal_the_dart_enum_names(string dartEnum, string file, string[] serverNames)
    {
        var dartNames = ParseDartEnum(Path.Combine(LibModels, file), dartEnum);
        Assert.NotEmpty(dartNames);
        Assert.Equal(dartNames, serverNames);
    }

    [Fact]
    public void Tricky_dart_enums_are_parsed_correctly_by_the_test_itself()
    {
        // Ayrıştırıcının kendisini sına: etiketlerinde virgül/parantez/eğik çizgi olan sabitler.
        Assert.Equal(["company", "driver", "hostess"], ParseDartEnum(Path.Combine(LibModels, "enums.dart"), "UserRole"));
        Assert.Equal(["morning", "day", "evening", "night"], ParseDartEnum(Path.Combine(LibModels, "search_filter.dart"), "TimeBand"));
    }

    private static string[] ParseDartEnum(string path, string name)
    {
        var text = File.ReadAllText(path);
        var start = Regex.Match(text, $@"\benum\s+{name}\s*\{{");
        Assert.True(start.Success, $"{name} {path} içinde bulunamadı.");

        // Gövde: eşleşen süslü parantezde biter; sabitler ilk üst düzey ';' ya da kapanışa kadardır.
        var index = start.Index + start.Length;
        var depth = 1;
        var inString = false;
        var constants = new List<string>();
        var current = new System.Text.StringBuilder();
        var paren = 0;
        var done = false;
        for (; index < text.Length && depth > 0; index++)
        {
            var ch = text[index];
            if (inString)
            {
                current.Append(ch);
                if (ch == '\'')
                {
                    inString = false;
                }

                continue;
            }

            switch (ch)
            {
                case '\'':
                    inString = true;
                    current.Append(ch);
                    break;
                case '(':
                    paren++;
                    current.Append(ch);
                    break;
                case ')':
                    paren--;
                    current.Append(ch);
                    break;
                case '{':
                    depth++;
                    break;
                case '}':
                    depth--;
                    break;
                case ',' when paren == 0 && !done:
                    constants.Add(current.ToString());
                    current.Clear();
                    break;
                case ';' when paren == 0 && !done:
                    constants.Add(current.ToString());
                    current.Clear();
                    done = true;
                    break;
                default:
                    if (!done)
                    {
                        current.Append(ch);
                    }

                    break;
            }
        }

        if (!done && current.ToString().Trim().Length > 0)
        {
            constants.Add(current.ToString());
        }

        return constants
            .Select(c => IdentifierRegex().Match(c.Trim()))
            .Where(m => m.Success)
            .Select(m => m.Groups[1].Value)
            .ToArray();
    }

    [GeneratedRegex(@"^(\w+)")]
    private static partial Regex IdentifierRegex();

    private static string FindLibModels()
    {
        // Test çıktısından (bin/Debug/net10.0) depo köküne çık.
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "lib", "models", "enums.dart");
            if (File.Exists(candidate))
            {
                return Path.GetDirectoryName(candidate)!;
            }
        }

        throw new FileNotFoundException("lib/models/enums.dart bulunamadı; testler depo içinden (server/ klasörü lib/ ile yan yana) çalıştırılmalı.");
    }
}
