using System.Text.Json;
using System.Text.RegularExpressions;
using ServisIlan.Api.Infrastructure.Text;
using ServisIlan.Api.Tests.Demo;
using Xunit.Sdk;

namespace ServisIlan.Api.Tests.Configuration;

/// <summary>
/// Testte koşulamayan dağıtım dosyalarının bilinen hataları geri gelmesin (Caddy burada çalıştırılamaz; metin denetlenir).
/// Her kural dosya METNİNİ alan bir yardımcıdır. "..._catch_deliberately_broken_copies" testleri aynı kuralları bilerek
/// bozulmuş kopyalara uygular: bir kural gevşeyip hiçbir şeyi yakalamaz olursa (boş doğrulama) o testler kırılır.
/// </summary>
public class DeploymentFilesTests
{
    // ---- Dosya okuma ----

    /// <summary>Yorum satırları (#) atılır; satır sonları LF yapılır (dosyalar CRLF de olabilir).</summary>
    private static string StripComments(string text) =>
        string.Join('\n', text.ReplaceLineEndings("\n").Split('\n').Where(l => !l.TrimStart().StartsWith('#')));

    private static string Read(params string[] parts) => StripComments(File.ReadAllText(DemoTestSupport.RepoFile(parts)));

    /// <summary>Yorum ayıklanmaz (Markdown başlıkları # ile başlar); yalnızca satır sonları LF yapılır.</summary>
    private static string ReadRaw(params string[] parts) => File.ReadAllText(DemoTestSupport.RepoFile(parts)).ReplaceLineEndings("\n");

    // ---- Bilerek bozma yardımcıları ----

    /// <summary>
    /// Bozulmuş kopyayı kurala verir ve kuralın KIRILMASINI bekler. Bozma gerçekten bir şey değiştirmiş olmalı:
    /// metne hiç dokunmayan bir "bozma" kuralı sınamış sayılmaz.
    /// </summary>
    private static void AssertCaught(string what, string original, Func<string, string> mutate, Action<string> rule)
    {
        var broken = mutate(original);
        Assert.NotEqual(original, broken);
        var failure = Record.Exception(() => rule(broken));
        Assert.True(failure is XunitException, $"Bozulmuş kopya yakalanmadı: {what}");
    }

    private static string ReplaceFirst(string text, string from, string to)
    {
        var at = text.IndexOf(from, StringComparison.Ordinal);
        return at < 0 ? text : text[..at] + to + text[(at + from.Length)..];
    }

    private static string ReplaceLast(string text, string from, string to)
    {
        var at = text.LastIndexOf(from, StringComparison.Ordinal);
        return at < 0 ? text : text[..at] + to + text[(at + from.Length)..];
    }

    /// <summary>Kırpılmış hâli verilen satıra eşit olan satırları siler.</summary>
    private static string WithoutLine(string text, string line) =>
        string.Join('\n', text.Split('\n').Where(l => l.Trim() != line));

    // ---- Caddyfile ----

    private static void AssertNoResponseOnlyHeaderOperator(string caddyfile) =>
        // "header_down ?Alan" yapılandırma hatasıdır: Caddy hiç açılmaz.
        Assert.DoesNotMatch(@"header_(up|down)\s+\?", caddyfile);

    private static void AssertAccessLogRedactsSearchParameters(string caddyfile)
    {
        Assert.Matches(@"format\s+filter\s*\{\s*wrap\s+json", caddyfile);

        // İstek adresi ve yönlendirme yanıtının Location başlığı: her ikisinin kendi süzgeci iki parametreyi de silmeli
        // (biri öbürünün süzgecine yaslanamaz).
        foreach (var field in new[] { "request>uri", "resp_headers>Location" })
        {
            var block = Regex.Match(caddyfile, Regex.Escape(field) + @"\s+query\s*\{(?<body>[^}]*)\}");
            Assert.True(block.Success, $"{field} için query süzgeci yok");
            Assert.Matches(@"replace\s+query\s+REDACTED", block.Groups["body"].Value);   // yönetici araması: ad ya da telefon
            Assert.Matches(@"replace\s+q\s+REDACTED", block.Groups["body"].Value);       // herkese açık arama metni
        }
    }

    private static void AssertServerTimeoutsAndHeaderLimit(string caddyfile)
    {
        // Caddy'de varsayılan başlık/gövde zaman aşımı yoktur; 0 da "sınırsız" demektir, bu yüzden sıfırdan büyük olmalı.
        Assert.Matches(@"servers\s*\{\s*timeouts\s*\{", caddyfile);
        foreach (var ad in new[] { "read_header", "read_body", "write", "idle" })
        {
            Assert.Matches($@"timeouts\s*\{{[^}}]*\b{ad}\s+[1-9]\d*(s|m)\b", caddyfile);
        }

        // Başlık sınırı servers bloğunun DOĞRUDAN içinde olmalı: iç içe (timeouts) ya da dışarıda yazılırsa Caddy hiç açılmaz.
        // (?:[^{}]|\{[^{}]*\})*? iç bloğu bir bütün olarak geçer, yani iç bloktaki bir satır eşleşmez.
        Assert.Matches(@"servers\s*\{(?:[^{}]|\{[^{}]*\})*?\bmax_header_size\s+[1-9]\d*\s*(KiB|KB)\b", caddyfile);
    }

    private static void AssertAccessLogRollsBySizeAndStaysBounded(string caddyfile)
    {
        Assert.Matches(@"roll_size\s+\d+\s*MiB", caddyfile);
        Assert.Matches(@"roll_keep\s+\d+", caddyfile);
        Assert.Matches(@"roll_keep_for\s+\d+d", caddyfile);
        var sizeMiB = int.Parse(Regex.Match(caddyfile, @"roll_size\s+(?<n>\d+)\s*MiB").Groups["n"].Value);
        var keep = int.Parse(Regex.Match(caddyfile, @"roll_keep\s+(?<n>\d+)").Groups["n"].Value);
        var keepDays = int.Parse(Regex.Match(caddyfile, @"roll_keep_for\s+(?<n>\d+)d").Groups["n"].Value);

        // Sıkıştırılmamış üst sınır (dosya sayısı x dosya boyutu) birkaç on GiB'a çıkmasın: 16 GiB. (Tek VPS'te disk dolarsa
        // PostgreSQL de düşer: tavan bilinçli bir erişilebilirlik tercihidir, kaldırmak ya da şişirmek için önce README'ye bakın.)
        Assert.InRange(sizeMiB * keep, 1, 16 * 1024);
        // Günlük dosya (roll_at) ile en az 366 günlük kayıt tutulabilmeli (5651); süre ve dosya sayısı birbirini kısıtlamasın.
        Assert.True(keepDays >= 366, "roll_keep_for en az 366 gün olmalı");
        Assert.True(keep >= 366, "roll_keep günlük dosyalarla 366 günü karşılamalı");
        Assert.Matches(@"roll_at\s+00:00", caddyfile);
    }

    [Fact]
    public void The_Caddyfile_uses_no_response_only_header_operator_inside_reverse_proxy() =>
        AssertNoResponseOnlyHeaderOperator(Read("server", "Caddyfile"));

    [Fact]
    public void The_access_log_redacts_search_parameters() =>
        AssertAccessLogRedactsSearchParameters(Read("server", "Caddyfile"));

    [Fact]
    public void The_Caddyfile_sets_server_timeouts_and_a_header_size_limit() =>
        AssertServerTimeoutsAndHeaderLimit(Read("server", "Caddyfile"));

    [Fact]
    public void The_access_log_rolls_by_size_and_stays_bounded_while_keeping_a_year_of_daily_files() =>
        AssertAccessLogRollsBySizeAndStaysBounded(Read("server", "Caddyfile"));

    [Fact]
    public void The_Caddyfile_rules_catch_deliberately_broken_copies()
    {
        var caddyfile = Read("server", "Caddyfile");

        AssertCaught("header_down ?Alan", caddyfile, c => c + "\nreverse_proxy x {\n\theader_down ?Alan beta\n}", AssertNoResponseOnlyHeaderOperator);

        AssertCaught("q süzgeci kalktı (istek adresi)", caddyfile, c => ReplaceFirst(c, "replace q REDACTED", ""), AssertAccessLogRedactsSearchParameters);
        AssertCaught("q süzgeci kalktı (Location)", caddyfile, c => ReplaceLast(c, "replace q REDACTED", ""), AssertAccessLogRedactsSearchParameters);
        AssertCaught("query süzgeci kalktı", caddyfile, c => c.Replace("replace query REDACTED", ""), AssertAccessLogRedactsSearchParameters);
        AssertCaught("Location süzgeci kalktı", caddyfile, c => c.Replace("resp_headers>Location query", "resp_headers>Baska query"), AssertAccessLogRedactsSearchParameters);

        AssertCaught("write sıfır (sınırsız)", caddyfile, c => c.Replace("write 60s", "write 0s"), AssertServerTimeoutsAndHeaderLimit);
        AssertCaught("read_body yok", caddyfile, c => c.Replace("read_body 60s", ""), AssertServerTimeoutsAndHeaderLimit);
        AssertCaught("servers bloğu yok", caddyfile, c => c.Replace("servers {", "baska {"), AssertServerTimeoutsAndHeaderLimit);
        AssertCaught("başlık sınırı yok", caddyfile, c => Regex.Replace(c, @"\n[ \t]*max_header_size [^\n]+", ""), AssertServerTimeoutsAndHeaderLimit);
        AssertCaught(
            "başlık sınırı servers bloğunun dışında",
            caddyfile,
            c => Regex.Replace(c, @"\n[ \t]*max_header_size [^\n]+", "") + "\nmax_header_size 16KiB",
            AssertServerTimeoutsAndHeaderLimit);
        AssertCaught(
            "başlık sınırı timeouts bloğunun içinde",
            caddyfile,
            c => Regex.Replace(c, @"\n[ \t]*max_header_size [^\n]+", "").Replace("idle 2m", "idle 2m\n\t\t\tmax_header_size 16KiB"),
            AssertServerTimeoutsAndHeaderLimit);

        AssertCaught("disk tavanı kalktı", caddyfile, c => c.Replace("roll_keep 400", "roll_keep 5000"), AssertAccessLogRollsBySizeAndStaysBounded);
        AssertCaught("dosya sayısı 366'dan az", caddyfile, c => c.Replace("roll_keep 400", "roll_keep 100"), AssertAccessLogRollsBySizeAndStaysBounded);
        AssertCaught("saklama süresi kısaldı", caddyfile, c => c.Replace("roll_keep_for 366d", "roll_keep_for 90d"), AssertAccessLogRollsBySizeAndStaysBounded);
        AssertCaught("günlük dosya yok", caddyfile, c => c.Replace("roll_at 00:00", "roll_at 12:00"), AssertAccessLogRollsBySizeAndStaysBounded);
    }

    // ---- Bilgi sayfaları (server/site): gizlilik, hesap silme, destek ----

    private static readonly string[] InfoPages = ["gizlilik", "hesap-silme", "destek"];

    private static void AssertInfoPagesNeedContactDetails(string caddyfile)
    {
        var matcher = Regex.Match(caddyfile, @"@bilgi\s*\{(?<body>(?:[^{}]|\{[^{}]*\})*)\}");
        Assert.True(matcher.Success, "@bilgi eşleştiricisi yok");
        var body = matcher.Groups["body"].Value;
        foreach (var page in InfoPages)
        {
            Assert.Matches($@"\bpath\b[^\n]*\s/{page}(\s|$)", body);
        }

        // İkisi birden dolu olmalı ve istek anında okunmalı: {$...} değeri dosyaya metin olarak sokar, bir tırnak Caddy'yi açılmaz yapar.
        Assert.Contains("""expression `{env.SUPPORT_EMAIL} != "" && {env.DATA_CONTROLLER} != ""`""", body);
        Assert.DoesNotMatch(@"\{\$(SUPPORT_EMAIL|DATA_CONTROLLER)", caddyfile);
        Assert.Matches(@"handle\s+@bilgi\s*\{[^@]*?\{path\}\.html\s+templates\s", caddyfile);
    }

    private static void AssertInfoPageHasNoFixedContactAndNoScript(string page)
    {
        Assert.Contains("mailto:{{env \"SUPPORT_EMAIL\" | html}}", page);
        Assert.DoesNotMatch(@"[\w.-]+@[\w-]+\.\w+", page);                 // sabit e-posta adresi (yer tutucu dahil)
        Assert.DoesNotMatch(@"\{\{\s*env\s+""\w+""\s*\}\}", page);         // kaçırılmamış değer
        Assert.DoesNotMatch(@"(?i)<script|<style|\sstyle=|\son\w+=|https?://", page); // CSP hepsini engeller; dış kaynak yok
    }

    /// <summary>
    /// <c>&lt;span data-ayar="Bölüm:Anahtar"&gt;7 gün&lt;/span&gt;</c>: sayfadaki süre ayar dosyasındaki değerle aynı olmalı.
    /// Bir saklama süresi değişip herkese açık metin eskide kalırsa gizlilik metni yanlış bilgi verir.
    /// </summary>
    private static void AssertPeriodsMatchTheSettings(string page, int atLeast)
    {
        var periods = Regex.Matches(page, @"data-ayar=""(?<key>[^""]+)"">(?<n>\d+) (?<unit>\w+)</span>");
        Assert.Equal(Regex.Count(page, "data-ayar=\""), periods.Count);
        Assert.True(periods.Count >= atLeast, $"yalnızca {periods.Count} süre işaretli");

        foreach (Match period in periods)
        {
            var key = period.Groups["key"].Value;
            var (value, unit) = SettingFor(key);
            Assert.True(
                period.Groups["n"].Value == value.ToString() && period.Groups["unit"].Value == unit,
                $"{key}: sayfada {period.Groups["n"].Value} {period.Groups["unit"].Value}, ayarda {value} {unit}");
        }
    }

    private static (int Value, string Unit) SettingFor(string key)
    {
        switch (key)
        {
            case "sunucu:ilanSuresi":
                return (ListingRules.Lifetime.Days, "gün");
            case "caddy:roll_keep_for":
                return (Number(Read("server", "Caddyfile"), @"roll_keep_for\s+(\d+)d"), "gün");
            case "yedek:veritabani":
                // find -mtime +N, N+1 tam günü dolanı siler ve betik günde bir koşar: gerçek üst sınır N+2 gündür.
                return (Number(Read("server", "yedek.sh"), @"-name 'db-\*\.dump'.*-mtime \+(\d+)") + 2, "gün");
        }

        using var settings = JsonDocument.Parse(ReadRaw("server", "ServisIlan.Api", "appsettings.json"));
        var element = settings.RootElement;
        foreach (var part in key.Split(':'))
        {
            Assert.True(element.TryGetProperty(part, out element), $"appsettings.json içinde {key} yok");
        }

        return (element.GetInt32(), key.EndsWith("Minutes", StringComparison.Ordinal) ? "dakika" : key.EndsWith("Hours", StringComparison.Ordinal) ? "saat" : "gün");
    }

    private static int Number(string text, string pattern)
    {
        var match = Regex.Match(text, pattern);
        Assert.True(match.Success, $"ayar bulunamadı: {pattern}");
        return int.Parse(match.Groups[1].Value);
    }

    [Fact]
    public void The_information_pages_are_served_only_when_the_contact_details_are_set() =>
        AssertInfoPagesNeedContactDetails(Read("server", "Caddyfile"));

    [Fact]
    public void The_information_pages_take_the_contact_details_from_the_environment_and_load_nothing_external() =>
        Assert.All(InfoPages, page => AssertInfoPageHasNoFixedContactAndNoScript(ReadRaw("server", "site", page + ".html")));

    [Theory]
    [InlineData("gizlilik", 11)]
    [InlineData("hesap-silme", 6)]
    [InlineData("destek", 1)]
    public void The_periods_on_the_information_pages_match_the_settings(string page, int atLeast) =>
        AssertPeriodsMatchTheSettings(ReadRaw("server", "site", page + ".html"), atLeast);

    [Fact]
    public void The_information_page_rules_catch_deliberately_broken_copies()
    {
        var caddyfile = Read("server", "Caddyfile");
        AssertCaught("koşul kalktı", caddyfile, c => Regex.Replace(c, @"\n[ \t]*expression [^\n]+", ""), AssertInfoPagesNeedContactDetails);
        AssertCaught("yalnızca biri aranıyor", caddyfile, c => c.Replace(" && {env.DATA_CONTROLLER} != \"\"", ""), AssertInfoPagesNeedContactDetails);
        AssertCaught("değer dosyaya gömülüyor", caddyfile, c => c.Replace("{env.SUPPORT_EMAIL}", "\"{$SUPPORT_EMAIL}\""), AssertInfoPagesNeedContactDetails);
        AssertCaught("hesap silme sayfası yok", caddyfile, c => c.Replace(" /hesap-silme", ""), AssertInfoPagesNeedContactDetails);
        AssertCaught("şablon işlenmiyor", caddyfile, c => WithoutLine(c, "templates"), AssertInfoPagesNeedContactDetails);

        var page = ReadRaw("server", "site", "gizlilik.html");
        AssertCaught("sabit adres", page, p => ReplaceFirst(p, "{{env \"SUPPORT_EMAIL\" | html}}</a>", "destek@example.com</a>"), AssertInfoPageHasNoFixedContactAndNoScript);
        AssertCaught("kaçırılmamış değer", page, p => p.Replace("\"DATA_CONTROLLER\" | html", "\"DATA_CONTROLLER\""), AssertInfoPageHasNoFixedContactAndNoScript);
        AssertCaught("dış betik", page, p => p.Replace("</main>", "<script src=\"/x.js\"></script></main>"), AssertInfoPageHasNoFixedContactAndNoScript);

        AssertCaught("süre eski", page, p => p.Replace(">120 gün<", ">90 gün<"), p => AssertPeriodsMatchTheSettings(p, 11));
        AssertCaught("birim yanlış", page, p => p.Replace(">2 saat<", ">2 gün<"), p => AssertPeriodsMatchTheSettings(p, 11));
        AssertCaught("yedek süresi eksik", page, p => p.Replace(">32 gün<", ">30 gün<"), p => AssertPeriodsMatchTheSettings(p, 11));
        AssertCaught("işaret kalktı", page, p => ReplaceFirst(p, " data-ayar=\"Retention:AuditLogDays\"", ""), p => AssertPeriodsMatchTheSettings(p, 11));
    }

    // ---- CI'daki "caddy adapt" denetimleri Caddyfile ile aynı değerleri TAM eşlemeli ----

    /// <summary>Caddyfile'daki değerlerin "caddy adapt" JSON'undaki karşılıkları (süreler nanosaniye, boyutlar bayt/MiB).</summary>
    private static Dictionary<string, long> ExpectedCaddyJson(string caddyfile)
    {
        long Number(string pattern, string what)
        {
            var match = Regex.Match(caddyfile, pattern);
            Assert.True(match.Success, $"Caddyfile'da {what} yok");
            return long.Parse(match.Groups["n"].Value);
        }

        long Seconds(string name)
        {
            var match = Regex.Match(caddyfile, $@"\b{name}\s+(?<n>\d+)(?<unit>s|m|h)\b");
            Assert.True(match.Success, $"Caddyfile'da {name} süresi yok");
            var unit = match.Groups["unit"].Value switch { "s" => 1L, "m" => 60L, _ => 3600L };
            return long.Parse(match.Groups["n"].Value) * unit * 1_000_000_000L;
        }

        var header = Regex.Match(caddyfile, @"max_header_size\s+(?<n>\d+)\s*(?<unit>KiB|KB)\b");
        Assert.True(header.Success, "Caddyfile'da max_header_size yok");

        return new Dictionary<string, long>
        {
            ["roll_size_mb"] = Number(@"roll_size\s+(?<n>\d+)\s*MiB", "roll_size"),
            ["roll_keep"] = Number(@"roll_keep\s+(?<n>\d+)", "roll_keep"),
            ["roll_keep_days"] = Number(@"roll_keep_for\s+(?<n>\d+)d", "roll_keep_for"),
            ["read_header_timeout"] = Seconds("read_header"),
            ["read_timeout"] = Seconds("read_body"),
            ["write_timeout"] = Seconds("write"),
            ["idle_timeout"] = Seconds("idle"),
            ["max_header_bytes"] = long.Parse(header.Groups["n"].Value) * (header.Groups["unit"].Value == "KiB" ? 1024L : 1000L),
        };
    }

    private static void AssertCaddyAdaptChecksPinTheCaddyfileValues(string workflow, string caddyfile)
    {
        var expected = ExpectedCaddyJson(caddyfile);
        var checks = Regex.Matches(workflow, @"grep -Eq '""(?<key>[a-z_]+)"": \?(?<value>\d+)(?<tail>[^']*)' caddy\.json")
            .Select(m => (Key: m.Groups["key"].Value, Value: long.Parse(m.Groups["value"].Value), Tail: m.Groups["tail"].Value))
            .ToList();

        Assert.Equal(expected.Keys.Order(), checks.Select(c => c.Key).Order());
        foreach (var check in checks)
        {
            Assert.True(expected[check.Key] == check.Value, $"{check.Key}: iş akışı {check.Value} bekliyor, Caddyfile {expected[check.Key]} üretir");
            // Sayıdan sonra rakam gelmemeli: yoksa 25 değeri 250'yi, 400 değeri 4000'i de kabul ederdi.
            Assert.True(check.Tail == "([^0-9]|$)", $"{check.Key}: desen sayıyı tam eşlemiyor (sonuna ([^0-9]|$) gerekir)");
        }
    }

    [Fact]
    public void The_CI_caddy_adapt_checks_pin_the_Caddyfile_values_exactly() =>
        AssertCaddyAdaptChecksPinTheCaddyfileValues(Read(".github", "workflows", "server.yml"), Read("server", "Caddyfile"));

    [Fact]
    public void The_CI_caddy_adapt_check_rules_catch_deliberately_broken_copies()
    {
        var workflow = Read(".github", "workflows", "server.yml");
        var caddyfile = Read("server", "Caddyfile");

        AssertCaught("sayı sonrası sınır yok (roll_keep)", workflow, w => w.Replace("\"roll_keep\": ?400([^0-9]|$)", "\"roll_keep\": ?400"), c => AssertCaddyAdaptChecksPinTheCaddyfileValues(c, caddyfile));
        AssertCaught("sayı sonrası sınır yok (max_header_bytes)", workflow, w => w.Replace("?16384([^0-9]|$)", "?16384"), c => AssertCaddyAdaptChecksPinTheCaddyfileValues(c, caddyfile));
        AssertCaught("denetim satırı silindi", workflow, w => string.Join('\n', w.Split('\n').Where(l => !l.Contains("\"idle_timeout\""))), c => AssertCaddyAdaptChecksPinTheCaddyfileValues(c, caddyfile));
        AssertCaught("iş akışının değeri eski", workflow, w => w.Replace("\"roll_keep_days\": ?366", "\"roll_keep_days\": ?365"), c => AssertCaddyAdaptChecksPinTheCaddyfileValues(c, caddyfile));

        AssertCaught("Caddyfile değişti: roll_keep", caddyfile, c => c.Replace("roll_keep 400", "roll_keep 401"), c => AssertCaddyAdaptChecksPinTheCaddyfileValues(workflow, c));
        AssertCaught("Caddyfile değişti: write", caddyfile, c => c.Replace("write 60s", "write 90s"), c => AssertCaddyAdaptChecksPinTheCaddyfileValues(workflow, c));
        AssertCaught("Caddyfile değişti: başlık sınırı", caddyfile, c => c.Replace("max_header_size 16KiB", "max_header_size 32KiB"), c => AssertCaddyAdaptChecksPinTheCaddyfileValues(workflow, c));
    }

    // ---- Yedek betiği ----

    private static void AssertBackupScript(string script)
    {
        // Bir adım başarısız olursa betik durur: yarım dosya yedek sanılmaz.
        Assert.Matches(@"(?m)^set -eu$", script);
        Assert.Matches(@"(?m)^umask 077$", script);
        // Yarım dosyalar yedek sanılmasın: .yarim adıyla yazılır, başarısızlıkta silinir (EXIT tuzağı), hepsi tamamsa yeniden adlandırılır.
        Assert.Contains(".yarim", script);
        Assert.Matches(@"trap\s+\w+\s+EXIT", script);
        // Boş ya da bozuk döküm yedek sayılmasın: içindekiler listesi okunabilmeli.
        Assert.Contains("pg_restore -l", script);

        var rename = script.LastIndexOf("mv ", StringComparison.Ordinal);
        var complete = script.IndexOf("tamam=1", StringComparison.Ordinal);
        var firstPrune = script.IndexOf("-delete", StringComparison.Ordinal);
        Assert.True(rename >= 0 && firstPrune > rename, "eski yedekler yalnızca yeniden adlandırmadan (başarılı yedekten) sonra silinmeli");
        Assert.True(complete >= 0 && complete < firstPrune, "eski yedekler yalnızca 'tamam' işaretlendikten sonra silinmeli");

        // Yardımcı imaj sürüme sabit olmalı: etiketsiz (latest), ":latest" ya da yalnızca ana sürüm ("alpine:3") olmasın.
        Assert.DoesNotMatch(@"\balpine(?!:\d)", script);
        Assert.Matches(@"\balpine:\d+\.\d+\b", script);
    }

    /// <summary>Yardımcı imaj etiketi betikte, CI geri yükleme denemesinde ve README'deki komutlarda aynı olmalı.</summary>
    private static void AssertSameHelperImageTag(string script, string workflow, string readme)
    {
        static string[] Tags(string text) =>
            Regex.Matches(text, @"\balpine:(?<v>\d+\.\d+)\b").Select(m => m.Groups["v"].Value).Distinct().ToArray();

        var expected = Tags(script);
        Assert.Single(expected);
        Assert.Equal(expected, Tags(workflow));
        Assert.Equal(expected, Tags(readme));
    }

    [Fact]
    public void The_backup_script_keeps_files_private_writes_partial_files_aside_and_prunes_only_after_a_complete_backup() =>
        AssertBackupScript(Read("server", "yedek.sh"));

    [Fact]
    public void The_helper_image_tag_is_the_same_in_the_backup_script_the_CI_restore_check_and_the_README() =>
        AssertSameHelperImageTag(Read("server", "yedek.sh"), Read(".github", "workflows", "server.yml"), ReadRaw("server", "README.md"));

    [Fact]
    public void The_backup_script_rules_catch_deliberately_broken_copies()
    {
        var script = Read("server", "yedek.sh");

        AssertCaught("alpine:latest", script, s => s.Replace("alpine:3.22", "alpine:latest"), AssertBackupScript);
        AssertCaught("etiketsiz alpine", script, s => s.Replace("alpine:3.22", "alpine"), AssertBackupScript);
        AssertCaught("yalnızca ana sürüm", script, s => s.Replace("alpine:3.22", "alpine:3"), AssertBackupScript);
        AssertCaught("umask yok", script, s => WithoutLine(s, "umask 077"), AssertBackupScript);
        AssertCaught("set -eu yok", script, s => WithoutLine(s, "set -eu"), AssertBackupScript);
        AssertCaught("EXIT tuzağı yok", script, s => s.Replace("trap temizle EXIT", ":"), AssertBackupScript);
        AssertCaught(".yarim yok", script, s => s.Replace(".yarim", ".tmp"), AssertBackupScript);
        AssertCaught("döküm doğrulaması yok", script, s => s.Replace("pg_restore -l", "true"), AssertBackupScript);
        AssertCaught("tamam işareti yok", script, s => s.Replace("tamam=1\n", ""), AssertBackupScript);
        AssertCaught(
            "budama yeniden adlandırmadan önce",
            script,
            s => s.Replace("for dosya in", "find \"$hedef\" -maxdepth 1 -name '*.dump' -mtime +30 -delete\nfor dosya in"),
            AssertBackupScript);

        var workflow = Read(".github", "workflows", "server.yml");
        var readme = ReadRaw("server", "README.md");
        AssertCaught("README başka etiket söylüyor", readme, r => ReplaceFirst(r, "alpine:3.22", "alpine:3.21"), r => AssertSameHelperImageTag(script, workflow, r));
        AssertCaught("CI başka etiket deniyor", workflow, w => w.Replace("alpine:3.22", "alpine:3.21"), w => AssertSameHelperImageTag(script, w, readme));
        AssertCaught("betik başka etiket kullanıyor", script, s => s.Replace("alpine:3.22", "alpine:3.21"), s => AssertSameHelperImageTag(s, workflow, readme));
    }

    // ---- Mağaza yükleme iş akışları ----

    /// <summary>workflow_dispatch girdisinin (<c>inputs.&lt;ad&gt;</c>) kendi girintili satırları.</summary>
    private static List<string> InputBlock(string workflow, string name)
    {
        var lines = workflow.Split('\n');
        var start = Array.FindIndex(lines, l => Regex.IsMatch(l, $@"^\s+{Regex.Escape(name)}:\s*$"));
        Assert.True(start >= 0, $"'{name}' girdisi bulunamadı");
        var indent = lines[start].Length - lines[start].TrimStart().Length;
        return lines.Skip(start + 1).TakeWhile(l => l.Trim().Length == 0 || l.Length - l.TrimStart().Length > indent).ToList();
    }

    private static void AssertStoreUploadWorkflow(string workflow)
    {
        var guard = workflow.IndexOf("-z \"$SUNUCU\"", StringComparison.Ordinal);
        var firstSecret = workflow.IndexOf("secrets.", StringComparison.Ordinal);

        Assert.True(guard >= 0, "boş API adresini reddeden denetim yok");
        Assert.True(firstSecret >= 0, "iş akışı hiç sır kullanmıyor: bu kural neyi koruduğunu yitirdi");
        Assert.True(guard < firstSecret, "adres denetimi, imzalama sırlarına dokunan ilk adımdan önce gelmeli");
        // Denetim yalnızca yazı yazmamalı, adımı durdurmalı: boş adres koşulunun gövdesi (ilk "fi"den önce) "exit 1" içermeli.
        Assert.Matches(@"(?s)-z ""\$SUNUCU""\s*\]\s*;\s*then(?:(?!\bfi\b).)*?\bexit 1\b", workflow);
        // "required: true" sunucu girdisinin KENDİ bloğunda olmalı; başka bir girdinin zorunluluğu bunu sağlamaz.
        Assert.True(
            InputBlock(workflow, "sunucu").Any(l => Regex.IsMatch(l, @"^\s*required:\s*true\s*$")),
            "'sunucu' girdisi required: true olmalı");
    }

    [Theory]
    [InlineData("play.yml")]
    [InlineData("testflight.yml")]
    public void The_store_upload_workflows_stop_on_an_empty_server_address_before_any_signing_secret_is_read(string file) =>
        AssertStoreUploadWorkflow(Read(".github", "workflows", file));

    [Theory]
    [InlineData("play.yml")]
    [InlineData("testflight.yml")]
    public void The_store_upload_workflow_rules_catch_deliberately_broken_copies(string file)
    {
        var workflow = Read(".github", "workflows", file);

        AssertCaught("adres denetimi başka bir denetime döndü", workflow, w => w.Replace("-z \"$SUNUCU\"", "-n \"$SUNUCU\""), AssertStoreUploadWorkflow);
        AssertCaught(
            "adres denetimi durdurmuyor",
            workflow,
            w => Regex.Replace(w, @"(-z ""\$SUNUCU""[^\n]*\n[^\n]*\n\s*)exit 1", "${1}exit 0"),
            AssertStoreUploadWorkflow);
        AssertCaught("sır denetimden önce okunuyor", workflow, w => "      X: ${{ secrets.ERKEN }}\n" + w, AssertStoreUploadWorkflow);
        AssertCaught("sunucu girdisi zorunlu değil", workflow, w => ReplaceFirst(w, "required: true", "required: false"), AssertStoreUploadWorkflow);
        AssertCaught(
            "zorunluluk başka bir girdiye kaydı",
            workflow,
            w => ReplaceFirst(w, "required: true", "required: false") + "\n      baska:\n        required: true",
            AssertStoreUploadWorkflow);
    }

    // ---- .gitignore ----

    private static void AssertGitignores(string rootText, string serverText)
    {
        static List<string> Lines(string text) => text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        var root = Lines(rootText);
        var server = Lines(serverText);

        string[] secretPatterns =
        [
            ".env", ".env.*", "*.pem", "*.p8", "*.p12", "*.pfx", "*.jks", "*.keystore", "key.properties",
            "*service-account*.json", "play-*.json", "appsettings.Production.json", "appsettings.*.local.json", "*.save", "*.bak", "*~",
        ];
        Assert.All(secretPatterns, p => Assert.Contains(p, root));
        Assert.All(new[] { ".env", ".env.*", "appsettings.Production.json", "*.pem", "*.dump", "*.tgz" }, p => Assert.Contains(p, server));
        Assert.Contains("!.env.example", root);
        Assert.Contains("!.env.example", server);
        // git son eşleşen kuralı uygular: "!.env.example" ".env.*" satırından ÖNCE gelirse örnek dosya da yok sayılır.
        Assert.True(root.IndexOf("!.env.example") > root.IndexOf(".env.*") && root.IndexOf(".env.*") >= 0, "kök .gitignore: !.env.example, .env.* satırından SONRA gelmeli");
        Assert.True(server.IndexOf("!.env.example") > server.IndexOf(".env.*") && server.IndexOf(".env.*") >= 0, "server/.gitignore: !.env.example, .env.* satırından SONRA gelmeli");
        // appsettings.Development.json izlenir (sırsızdır): hiçbir genel desen onu yok saymamalı.
        Assert.DoesNotContain("appsettings.*.json", root);
    }

    [Fact]
    public void The_gitignores_cover_secret_files_and_keep_only_the_example_env_tracked() =>
        AssertGitignores(Read(".gitignore"), Read("server", ".gitignore"));

    [Fact]
    public void The_gitignore_rules_catch_deliberately_broken_copies()
    {
        var root = Read(".gitignore");
        var server = Read("server", ".gitignore");

        AssertCaught("kök: !.env.example .env.* satırından önce", root, r => r.Replace(".env.*\n!.env.example", "!.env.example\n.env.*"), r => AssertGitignores(r, server));
        AssertCaught("server: !.env.example .env.* satırından önce", server, s => s.Replace(".env.*\n!.env.example", "!.env.example\n.env.*"), s => AssertGitignores(root, s));
        AssertCaught("kök: *.pem yok", root, r => WithoutLine(r, "*.pem"), r => AssertGitignores(r, server));
        AssertCaught("server: *.dump yok", server, s => WithoutLine(s, "*.dump"), s => AssertGitignores(root, s));
        AssertCaught("kök: !.env.example yok", root, r => WithoutLine(r, "!.env.example"), r => AssertGitignores(r, server));
        AssertCaught("kök: genel appsettings.*.json deseni", root, r => r + "\nappsettings.*.json", r => AssertGitignores(r, server));
    }

    // ---- SECURITY.md ----

    private static void AssertSecurityPolicyPlaceholder(string policy)
    {
        // Koşul bilerek: gerçek bir posta kutusu açılıp adres değişince bu kural serbest kalır. Yer tutucu adres ise,
        // "YER TUTUCU" uyarısı o adresin hemen yanında olmalı (metnin başka bir yerinde geçmesi yetmez).
        if (policy.Contains("@example.com", StringComparison.Ordinal))
        {
            Assert.Matches(@"example\.com[\s\S]{0,300}YER TUTUCU|YER TUTUCU[\s\S]{0,300}example\.com", policy);
        }
    }

    [Fact]
    public void The_security_policy_does_not_present_its_placeholder_address_as_a_working_mailbox() =>
        AssertSecurityPolicyPlaceholder(ReadRaw("SECURITY.md"));

    // ---- NuGet ----

    private static void AssertEntityFrameworkPackagesArePinned(string project)
    {
        var references = Regex.Matches(project, "PackageReference Include=\"(?<name>[^\"]*EntityFrameworkCore[^\"]*)\" Version=\"(?<version>[^\"]+)\"");

        Assert.Equal(4, references.Count);
        Assert.All(references, m => Assert.DoesNotContain("*", m.Groups["version"].Value));
    }

    [Fact]
    public void No_NuGet_reference_of_the_server_floats_between_the_pinned_Entity_Framework_packages() =>
        AssertEntityFrameworkPackagesArePinned(ReadRaw("server", "ServisIlan.Api", "ServisIlan.Api.csproj"));

    [Fact]
    public void The_security_policy_and_package_rules_catch_deliberately_broken_copies()
    {
        var policy = ReadRaw("SECURITY.md");
        AssertCaught("yer tutucu uyarısı kalktı", policy, p => p.Replace("YER TUTUCU", "BOŞ"), AssertSecurityPolicyPlaceholder);
        AssertCaught(
            "uyarı adresten uzakta",
            policy,
            p => p.Replace("YER TUTUCU", "BOŞ") + new string('\n', 400) + "YER TUTUCU",
            AssertSecurityPolicyPlaceholder);

        var project = ReadRaw("server", "ServisIlan.Api", "ServisIlan.Api.csproj");
        AssertCaught("kayan Entity Framework sürümü", project, p => ReplaceFirst(p, "Version=\"10.0.16\"", "Version=\"10.*\""), AssertEntityFrameworkPackagesArePinned);
    }

    // ---- server.yml: testlerin okuduğu dosyalar değişince iş akışı koşmalı ----

    /// <summary>
    /// Sunucu testlerinin okuduğu, <c>server/**</c> dışındaki depo dosyaları. Yeni bir test başka bir depo dosyası okursa buraya
    /// (ve .github/workflows/server.yml içindeki iki <c>paths</c> listesine) eklenmeli; <c>RepoFile</c>/<c>FindRepoFile</c>/<c>Read</c>
    /// çağrıları aşağıdaki testle kaynaktan da taranır, bu liste yalnızca öteki okuma biçimlerini (Path.Combine ile arama) kapsar.
    /// </summary>
    private static readonly string[] RepoFilesTheTestsRead =
    [
        ".github/workflows/server.yml",
        ".github/workflows/play.yml",
        ".github/workflows/testflight.yml",
        ".gitignore",
        "SECURITY.md",
        "README.md",
        "pubspec.yaml",
        "lib/models/enums.dart",
        "lib/models/search_filter.dart",
        "lib/core/data/turkey_locations.dart",
        "lib/repositories/mock/mock_seed.dart",
        "server/Caddyfile",
        "server/yedek.sh",
        "server/.gitignore",
        "server/README.md",
        "server/ServisIlan.Api/ServisIlan.Api.csproj",
    ];

    /// <summary>"on:" altındaki olay adı -> o olayın <c>paths</c> listesi. İş akışının kendi biçimine göre satır tabanlı okur.</summary>
    private static Dictionary<string, List<string>> WorkflowPaths(string workflow)
    {
        var result = new Dictionary<string, List<string>>();
        var inOn = false;
        string? current = null;
        var inPaths = false;
        foreach (var raw in workflow.Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Length == 0)
            {
                continue;
            }

            var indent = line.Length - line.TrimStart().Length;
            var text = line.Trim();
            if (indent == 0)
            {
                inOn = text == "on:";
                current = null;
                inPaths = false;
            }
            else if (!inOn)
            {
                continue;
            }
            else if (indent == 2)
            {
                current = text.TrimEnd(':');
                inPaths = false;
            }
            else if (indent == 4)
            {
                inPaths = current is not null && text == "paths:";
                if (inPaths)
                {
                    result[current!] = [];
                }
            }
            else if (inPaths && text.StartsWith("- ", StringComparison.Ordinal))
            {
                result[current!].Add(text[2..].Split(" #")[0].Trim().Trim('\'', '"'));
            }
        }

        return result;
    }

    /// <summary>GitHub yol süzgeci: <c>**</c> her şeyi (/ dahil), <c>*</c> yalnızca / dışını eşler.</summary>
    private static bool GlobMatches(string pattern, string path) =>
        Regex.IsMatch(path, "^" + Regex.Escape(pattern).Replace(@"\*\*", ".*").Replace(@"\*", "[^/]*") + "$");

    private static void AssertServerWorkflowCovers(string workflow, IReadOnlyCollection<string> repoFiles)
    {
        var paths = WorkflowPaths(workflow);
        foreach (var trigger in new[] { "push", "pull_request" })
        {
            Assert.True(paths.TryGetValue(trigger, out var patterns) && patterns.Count > 0, $"on.{trigger}.paths bulunamadı");
            var missing = repoFiles.Where(file => !patterns!.Any(p => GlobMatches(p, file))).ToList();
            Assert.True(
                missing.Count == 0,
                $"on.{trigger}.paths şu dosyaları kapsamıyor (testler okuyor; yalnızca bunlar değişirse sunucu iş akışı hiç koşmaz): {string.Join(", ", missing)}");
        }
    }

    /// <summary>Test kaynaklarında string sabitleriyle çağrılan <c>RepoFile</c>/<c>FindRepoFile</c>/<c>Read</c> yardımcılarının depo yolları.</summary>
    private static List<string> RepoFilesNamedInTestSources()
    {
        var root = DemoTestSupport.RepoFile("server", "ServisIlan.Api.Tests");
        var found = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.StartsWith("bin/", StringComparison.Ordinal) || relative.StartsWith("obj/", StringComparison.Ordinal))
            {
                continue;
            }

            // "Read" adı başka test dosyalarında başka şeyler okur (ör. JSON): yalnızca bu sınıfın kendi yardımcıları sayılır.
            var helpers = Path.GetFileName(file) == nameof(DeploymentFilesTests) + ".cs" ? "RepoFile|FindRepoFile|ReadRaw|Read" : "RepoFile|FindRepoFile";
            foreach (Match call in Regex.Matches(File.ReadAllText(file), @"\b(?:" + helpers + @")\(\s*(?<args>""[^""]*""(?:\s*,\s*""[^""]*"")*)\s*\)"))
            {
                var parts = Regex.Matches(call.Groups["args"].Value, @"""(?<s>[^""]*)""").Select(m => m.Groups["s"].Value);
                found.Add(string.Join('/', parts));
            }
        }

        return found;
    }

    [Fact]
    public void The_server_workflow_runs_when_any_repo_file_the_tests_read_changes()
    {
        var named = RepoFilesNamedInTestSources();
        // Tarama çalışmıyorsa (örneğin kaynaklar bulunamadıysa) bu test sessizce boşa geçmesin.
        Assert.Contains("server/Caddyfile", named);
        Assert.Contains("README.md", named);

        AssertServerWorkflowCovers(Read(".github", "workflows", "server.yml"), [.. RepoFilesTheTestsRead.Concat(named).Distinct()]);
    }

    [Fact]
    public void The_server_workflow_coverage_rules_catch_deliberately_broken_copies()
    {
        var workflow = Read(".github", "workflows", "server.yml");
        string[] files = [.. RepoFilesTheTestsRead];

        AssertCaught("push listesinde SECURITY.md yok", workflow, w => ReplaceFirst(w, "- 'SECURITY.md'\n", ""), w => AssertServerWorkflowCovers(w, files));
        AssertCaught("pull_request listesinde SECURITY.md yok", workflow, w => ReplaceLast(w, "- 'SECURITY.md'\n", ""), w => AssertServerWorkflowCovers(w, files));
        AssertCaught("README.md yok", workflow, w => w.Replace("- 'README.md'\n", ""), w => AssertServerWorkflowCovers(w, files));
        AssertCaught("kök .gitignore yok", workflow, w => ReplaceLast(w, "- '.gitignore'\n", ""), w => AssertServerWorkflowCovers(w, files));
        AssertCaught("play.yml yok", workflow, w => ReplaceFirst(w, "- '.github/workflows/play.yml'\n", ""), w => AssertServerWorkflowCovers(w, files));
        AssertCaught("testflight.yml yok", workflow, w => ReplaceLast(w, "- '.github/workflows/testflight.yml'\n", ""), w => AssertServerWorkflowCovers(w, files));
        AssertCaught("server/** yerine server/*", workflow, w => w.Replace("- 'server/**'", "- 'server/*'"), w => AssertServerWorkflowCovers(w, files));
        AssertCaught("paths listesi hiç yok", workflow, w => w.Replace("pull_request:\n    paths:", "pull_request:\n    branches: [main]\n    xpaths:"), w => AssertServerWorkflowCovers(w, files));
    }

    // ---- README: olay müdahalesi denetim sorgusu ----

    /// <summary>Üretim kodunun <c>Audit(...)</c> çağrılarında yazdığı noktalı eylem adları ("listing.approve", ...).</summary>
    private static List<string> AuditActionsInCode()
    {
        var root = DemoTestSupport.RepoFile("server", "ServisIlan.Api");
        var actions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.StartsWith("bin/", StringComparison.Ordinal) || relative.StartsWith("obj/", StringComparison.Ordinal) ||
                relative.StartsWith("Data/Migrations/", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (Match call in Regex.Matches(File.ReadAllText(file), @"\.Audit\((?<args>[^;]*)\);"))
            {
                foreach (Match literal in Regex.Matches(call.Groups["args"].Value, @"""(?<action>[a-z]+(?:\.[a-z_]+)+)"""))
                {
                    actions.Add(literal.Groups["action"].Value);
                }
            }
        }

        return [.. actions.Order()];
    }

    private static string SuspectedAdminSection(string readme)
    {
        var start = readme.IndexOf("### Yönetici hesabından şüphe", StringComparison.Ordinal);
        Assert.True(start >= 0, "README'de 'Yönetici hesabından şüphe' bölümü yok");
        var end = readme.IndexOf("\n### ", start + 1, StringComparison.Ordinal);
        return end < 0 ? readme[start..] : readme[start..end];
    }

    private static void AssertIncidentSectionCoversAuditActions(string readme, IReadOnlyCollection<string> actions)
    {
        var section = SuspectedAdminSection(readme);

        // Sorgu hesabın yaptığı ve hesaba yapılan kayıtları birlikte getirmeli ("admin.assigned" kaydında actor_id boştur, hesap
        // target_id'dedir) ve "or" parantezli olmalı (parantezsiz yazılırsa tarih süzgeci bozulur).
        Assert.Matches(@"and \(actor_id = '[^']+' or target_id = '[^']+'\) order by", section);
        var missing = actions.Where(a => !section.Contains($"`{a}`", StringComparison.Ordinal)).ToList();
        Assert.True(missing.Count == 0, $"README 'Yönetici hesabından şüphe' bölümü kodun yazdığı şu eylemleri anmıyor: {string.Join(", ", missing)}");
    }

    [Fact]
    public void The_incident_response_audit_query_finds_actions_by_and_on_the_account_and_names_every_audit_action_the_code_writes()
    {
        var actions = AuditActionsInCode();
        // Tarama çalışmıyorsa bu test sessizce boşa geçmesin.
        Assert.Contains("admin.assigned", actions);
        Assert.Contains("user.staff_role_changed", actions);

        AssertIncidentSectionCoversAuditActions(ReadRaw("server", "README.md"), actions);
    }

    [Fact]
    public void The_incident_response_audit_rules_catch_deliberately_broken_copies()
    {
        var readme = ReadRaw("server", "README.md");
        var actions = AuditActionsInCode();

        AssertCaught(
            "sorgu yalnızca actor_id'ye bakıyor",
            readme,
            r => r.Replace("(actor_id = 'YONETICI-KIMLIGI' or target_id = 'YONETICI-KIMLIGI')", "actor_id = 'YONETICI-KIMLIGI'"),
            r => AssertIncidentSectionCoversAuditActions(r, actions));
        AssertCaught(
            "or parantezsiz",
            readme,
            r => r.Replace("(actor_id = 'YONETICI-KIMLIGI' or target_id = 'YONETICI-KIMLIGI')", "actor_id = 'YONETICI-KIMLIGI' or target_id = 'YONETICI-KIMLIGI'"),
            r => AssertIncidentSectionCoversAuditActions(r, actions));
        AssertCaught("bir eylem anılmıyor", readme, r => r.Replace("`report.dismiss`, `auth.logout_all`", "`auth.logout_all`"), r => AssertIncidentSectionCoversAuditActions(r, actions));

        // Kodda belgede olmayan yeni bir eylem belirirse (belge geride kalırsa) kural kırılmalı.
        var failure = Record.Exception(() => AssertIncidentSectionCoversAuditActions(readme, [.. actions, "yeni.eylem"]));
        Assert.True(failure is XunitException, "Kodda yeni bir eylem belirdiği hâlde kural kırılmadı");
    }
}
