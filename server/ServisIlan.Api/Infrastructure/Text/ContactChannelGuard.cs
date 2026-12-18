using System.Text.RegularExpressions;

namespace ServisIlan.Api.Infrastructure.Text;

/// <summary>
/// Telefon dışındaki iletişim kanallarını (e-posta, @kullanıcı adı, bağlantı) herkese açık metinde yakalar. İletişim yalnızca
/// ilan sahibinin izniyle, uygulamadaki düğmelerle kurulur; ad ve ilan metni platform dışına yönlendirme ya da reklam yüzeyi olmasın.
/// Denetim <see cref="PhoneTextGuard.Plain"/> ile sadeleştirilmiş metin üzerindedir (görünmezler atılmış, tam genişlik "＠" ve "．" ASCII).
/// Yanlış pozitiften kaçınmak için "A.Ş.", "Ltd.", "Tic." gibi noktalı kısaltmalar eşleşmez: bağlantı için ya şema ("https://", "www."),
/// ya bilinen kısaltıcı/mesajlaşma alan adı ("wa.me", "t.me", "bit.ly"...) ya da yaygın bir alan adı uzantısı (".com", ".net"...) gerekir.
/// </summary>
public static class ContactChannelGuard
{
    private static readonly string[] KnownHosts =
    [
        "wa.me", "wa.link", "t.me", "m.me", "fb.me", "fb.com", "telegram.me", "telegram.org", "whatsapp.com", "signal.me", "discord.gg",
        "instagram.com", "instagr.am", "facebook.com", "tiktok.com", "twitter.com", "x.com", "youtube.com", "youtu.be", "linkedin.com",
        "lnkd.in", "linktr.ee", "bit.ly", "goo.gl", "t.co", "ow.ly", "is.gd", "cutt.ly", "rb.gy", "tinyurl.com",
    ];

    // Herhangi bir sunucu adının sonunda beklenen yaygın uzantılar. Kısa ve belirsiz olanlar (.me, .co, .in...) yalnız yukarıdaki listede.
    private const string CommonSuffixes = "com|net|org|info|biz|edu|gov|io|app|link|xyz|site|online|shop|store|tr";

    private static readonly Regex Channel = new(
        string.Join(
            '|',
            // "@servisci34", "ali@ornek.com": @ işaretinden sonra en az iki kimlik karakteri.
            @"@[\p{L}\p{N}_][\p{L}\p{N}_.]+",
            // "https://...", "ftp://...".
            @"(?<![\p{L}\p{N}])[a-z][a-z0-9+.\-]*://",
            @"(?<![\p{L}\p{N}])www\.",
            // Bilinen alan adları ve genel uzantılı sunucu adları.
            $@"(?<![\p{{L}}\p{{N}}\-])(?:{string.Join('|', KnownHosts.Select(Regex.Escape))})(?![\p{{L}}\p{{N}}])",
            $@"(?<![\p{{L}}\p{{N}}\-])(?:[a-z0-9][a-z0-9\-]*\.)+(?:{CommonSuffixes})(?![\p{{L}}\p{{N}}])"),
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(250));

    /// <summary>Metin e-posta, @kullanıcı adı ya da bağlantı içeriyor mu?</summary>
    public static bool ContainsChannel(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        try
        {
            return Channel.IsMatch(PhoneTextGuard.Plain(text));
        }
        catch (RegexMatchTimeoutException)
        {
            // Beklenmez; ama kasıtlı olarak kötü kurgulanmış metni kabul etme.
            return true;
        }
    }
}
