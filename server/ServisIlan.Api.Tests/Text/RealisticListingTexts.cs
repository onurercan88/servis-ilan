namespace ServisIlan.Api.Tests.Text;

/// <summary>
/// Gerçekçi, sayı yoğun ilan metni üreticisi (başlık, güzergâh notu, açıklama): saat, ücret, yıl, kilometre, plaka, kapasite,
/// adres ve tarih sayıları. Tohum sabit olduğundan çıktı her koşuda aynıdır. Amaç meşru metinlerin telefon süzgecinden
/// geçtiğini ölçmektir (yanlış pozitif); numara içermez. Uzunluklar alan sınırlarına uyar (100 / 120 / 1000).
/// </summary>
internal sealed class RealisticListingTexts(int seed)
{
    private static readonly string[] Districts = ["Kadıköy", "Üsküdar", "Ataşehir", "Maltepe", "Kartal", "Pendik", "Beşiktaş", "Şişli", "Sarıyer", "Bakırköy", "Esenyurt", "Başakşehir", "Çankaya", "Keçiören", "Yenimahalle", "Konak", "Bornova", "Karşıyaka", "Nilüfer", "Osmangazi", "Gebze", "Darıca", "Beylikdüzü", "Avcılar", "Levent", "Maslak"];
    private static readonly string[] Makes = ["Sprinter", "Transit", "Crafter", "Vito", "Daily", "Novociti", "Sultan", "Probus", "Prestij", "Jest", "Boxer", "Caddy"];
    private static readonly string[] Quarters = ["00", "15", "30", "45"];
    private readonly Random _random = new(seed);

    private int N(int min, int max) => _random.Next(min, max + 1);

    private string Pick(params string[] items) => items[_random.Next(items.Length)];

    private string Time() => Pick($"{N(5, 9):00}:{Pick(Quarters)}", $"{N(15, 19):00}:{Pick(Quarters)}", $"{N(5, 9):00}.{Pick(Quarters)}", $"{N(5, 9)}:{Pick("00", "30")}");

    private string Pay() => Pick($"{N(20, 70)}.000 TL", $"{N(20, 70)}000 TL", $"{N(20, 70)} 000 TL", $"{N(20, 60)}.000 - {N(30, 80)}.000 TL", $"{N(20, 70)} bin TL", $"{N(1, 9)}.{N(0, 9)}00 TL/ay", $"{N(800, 3500)} TL", $"net {N(20, 70)}.500 TL");

    private string Year() => N(2005, 2025).ToString();

    private string Km() => Pick($"{N(20, 450)} bin km", $"{N(20, 450)}.000 km", $"{N(20, 450)}000 km", $"{N(20, 450)}.{N(0, 9)}{N(0, 9)}{N(0, 9)} km");

    private string Plate() => $"{N(1, 81):00} {Pick("ABC", "FY", "ZS", "BS", "TL", "KD", "SB", "ZZ", "A", "EB", "GH", "DL")} {N(10, 9999)}";

    private string Capacity() => Pick($"{N(7, 27)}+1", $"{N(7, 27)} + 1", $"{N(7, 27)} kişilik", $"{N(7, 27)}+1 koltuk");

    private string Date() => Pick($"{N(1, 28):00}.{N(1, 12):00}.202{N(5, 7)}", $"{N(1, 28)}/{N(1, 12)}/202{N(5, 7)}", $"{N(1, 28)} Eylül");

    private string Address() => Pick($"No: {N(1, 150)}/{N(1, 20)}", $"{N(1, 60)}. Sokak No {N(1, 80)}", $"D-{N(100, 650)}", "TEM", "E-5", $"O-{N(1, 7)}", $"{N(1, 12)}. Cadde");

    private string Days() => Pick($"{N(2, 7)} gün", $"haftada {N(3, 6)} gün", $"her gün {N(2, 6)} sefer", $"günde {N(1, 4)} sefer");

    public string Title()
    {
        var from = Pick(Districts);
        var to = Pick(Districts);
        var text = Pick(
            $"{from} - {to} hattı {Time()}-{Time()} servis şoförü aranıyor",
            $"{Capacity()} {Pick(Makes)} servis aracı {Year()} model",
            $"{from} {Pick("okul", "personel", "öğrenci")} servisi için {Capacity()} araç",
            $"Maaş {Pay()}, {Pick("SRC ve psikoteknik belgeli şoför", "hostes", "tecrübeli şoför")}",
            $"{Days()} çalışacak {Pick("şoför", "hostes")} aranıyor",
            $"{Year()} model {Pick(Makes)}, {Km()}, hat devri",
            $"{Plate()} plakalı araç için şoför aranıyor",
            $"{from} servisi {Pick("Hat", "No", "Hat No")} {N(1, 120)}",
            $"{Pick(Makes)} {Capacity()} {Year()}",
            $"{from}'den {to}'e {Time()} servisi",
            $"{Year()}-{N(2026, 2027)} eğitim yılı okul servisi {Pick("şoförü", "hostesi")}",
            $"Şoför aranıyor {Time()} - {Time()} ({Days()})",
            $"{from} {N(2, 6)} araç {N(2, 8)} şoför {N(2, 7)} gün");
        return text.Length > 100 ? text[..100].TrimEnd() : text;
    }

    public string RouteNote()
    {
        var text = Pick(
            $"{Pick(Districts)} - {Pick(Districts)} - {Pick(Districts)}",
            $"{Address()} üzerinden {Pick(Districts)}",
            $"{N(2, 9)} durak, {N(5, 60)} km, {N(10, 90)} dakika",
            $"Hat {N(1, 120)}",
            $"{Time()} / {Time()}",
            $"{Address()} civarı, {Plate()} plakalı araç",
            Days(),
            $"{Time()}-{Time()} ve {Time()}-{Time()}",
            $"Okul {N(1, 60)}. İlkokul, {N(10, 40)} öğrenci",
            string.Empty);
        return text.Length > 120 ? text[..120].TrimEnd() : text;
    }

    public string Description()
    {
        var parts = new List<string>();
        var count = N(2, 6);
        for (var i = 0; i < count; i++)
        {
            parts.Add(Pick(
                $"Sabah {Time()}'de başlar, akşam {Time()}'de biter.",
                $"{Days()} çalışılır.",
                $"Ücret {Pay()}, ödeme her ayın {N(1, 28)}'inde.",
                $"{Year()} model, {Km()}, {Capacity()} koltuk, klimalı.",
                "SRC ve psikoteknik belgesi şart.",
                $"Plaka {Plate()}.",
                $"{N(5, 40)} öğrenci, {N(2, 12)} durak, {N(5, 70)} km.",
                $"Başlangıç tarihi {Date()}.",
                $"Eğitim yılı {Year()}-{N(2026, 2027)}.",
                $"{Address()} ve {Address()} üzerinden gidilir.",
                $"Yaş {N(20, 35)}-{N(36, 60)} yaş, {N(1, 20)} yıl tecrübe.",
                $"{N(1, 6)} araç, {N(1, 8)} şoför, {N(1, 4)} hostes aranıyor.",
                $"Aylık {Pay()}; yol {N(10, 70)} km; {N(3, 10)} saat.",
                $"Mesafe {N(0, 9)}-{N(10, 30)} km: {N(300, 1500)} TL.",
                $"Sefer saatleri: {Time()} {Time()} {Time()} {Time()}.",
                $"Fiyat {N(1, 3)}.{N(100, 999)}.{N(100, 999)} TL, hat devri dahil.",
                $"{Pick(Districts)}, {Pick(Districts)}, {Pick(Districts)}, {Pick(Districts)}: {N(3, 6)} ilçe.",
                $"{N(10, 99)} {Pick("kişilik", "koltuklu", "yolcu")} {Pick(Makes)}, {Year()} model.",
                "Başvuru için uygulamadaki iletişim düğmelerini kullanın.",
                "Deneyimli, güvenilir ve zamanında çalışan şoför aranıyor."));
        }

        var text = string.Join(' ', parts);
        return text.Length > 1000 ? text[..1000] : text;
    }
}
