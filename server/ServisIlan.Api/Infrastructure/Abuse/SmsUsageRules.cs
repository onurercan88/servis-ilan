using ServisIlan.Api.Infrastructure.Options;

namespace ServisIlan.Api.Infrastructure.Abuse;

/// <summary>OTP SMS'i için kural kümesi (eşikler <see cref="SmsAbuseOptions"/> ve <see cref="SmsOptions"/> içindedir).</summary>
public static class SmsUsageRules
{
    public const string Circuit = "sms.circuit.open";
    public const string GlobalHour = "sms.global.hour";
    public const string GlobalDay = "sms.global.day";

    /// <summary>
    /// Sınır denetim kapısı dolu (<see cref="SmsAbuseOptions.MaxConcurrentChecks"/>): istek veritabanına hiç dokunmadan geri çevrilir.
    /// Hizmet geneli sayılır (503 sms_unavailable); yük azalınca kendiliğinden açılır.
    /// </summary>
    public const string Busy = "sms.global.busy";
    public const string PhoneCooldown = "sms.phone.cooldown";
    public const string PhoneFiveMinutes = "sms.phone.5min";
    public const string PhoneHour = "sms.phone.hour";
    public const string PhoneDay = "sms.phone.day";
    public const string PhoneNetworkDay = "sms.phone.network_day";
    public const string NetworkBlocked = "sms.network.blocked";
    public const string NetworkHour = "sms.network.hour";
    public const string NetworkDay = "sms.network.day";
    public const string NetworkPhonesHour = "sms.network.phones_hour";
    public const string NetworkPhonesDay = "sms.network.phones_day";

    /// <summary>
    /// Hizmet geneli (tek bir kullanıcıyla ilgisi olmayan) kural mı? Bu kurallara takılan istek 429 değil
    /// 503 sms_unavailable alır: kullanıcının bekleyip tekrar denemesi bir işe yaramaz, hizmet geçici kapalıdır.
    /// </summary>
    public static bool IsServiceWide(string? rule) =>
        rule is not null && (rule.StartsWith("sms.global.", StringComparison.Ordinal) || rule == Circuit);

    public static IReadOnlyList<UsageRule> ForOtp(SmsAbuseOptions s, SmsOptions sms)
    {
        var hour = TimeSpan.FromHours(1);
        var day = TimeSpan.FromDays(1);
        var rules = new List<UsageRule>();

        // Önce hizmet geneli korumalar: devre kesici, sonra saatlik/günlük harcama tavanı.
        if (sms.CircuitBreaker.Enabled)
        {
            rules.Add(new UsageConversionRule(
                Circuit,
                TimeSpan.FromMinutes(sms.CircuitBreaker.WindowMinutes),
                sms.CircuitBreaker.MinRequests,
                sms.CircuitBreaker.MinSuccessRate));
        }

        rules.Add(new UsageWindowRule(GlobalHour, UsageDimension.Global, hour, sms.HourlyLimit));
        rules.Add(new UsageWindowRule(GlobalDay, UsageDimension.Global, day, sms.DailyLimit));

        // Sonra kullanıcıya en anlaşılır olanlar: bekleme, telefon, ağ.
        rules.Add(new UsageCooldownRule(PhoneCooldown, UsageDimension.Phone, TimeSpan.FromSeconds(s.ResendCooldownSeconds), s.ResendBackoffFactor, TimeSpan.FromSeconds(s.ResendCooldownMaxSeconds), hour));
        // Telefon pencerelerinden ÖNCE: ağın günlük payı dolduysa kullanıcıya kısa (yanıltıcı) bir süre söylenmesin.
        rules.Add(new UsageWindowRule(PhoneNetworkDay, UsageDimension.PhoneNetwork, day, s.PhonePerNetworkPerDay));
        rules.Add(new UsageWindowRule(PhoneFiveMinutes, UsageDimension.Phone, TimeSpan.FromMinutes(5), s.PhonePer5Minutes));
        rules.Add(new UsageWindowRule(PhoneHour, UsageDimension.Phone, hour, s.PhonePerHour));
        rules.Add(new UsageWindowRule(PhoneDay, UsageDimension.Phone, day, s.PhonePerDay));
        rules.Add(new UsageWindowRule(NetworkHour, UsageDimension.Network, hour, s.NetworkPerHour));
        rules.Add(new UsageWindowRule(NetworkDay, UsageDimension.Network, day, s.NetworkPerDay));
        rules.Add(new UsageDistinctPhonesRule(NetworkPhonesHour, UsageDimension.Network, hour, s.NetworkDistinctPhonesPerHour));
        rules.Add(new UsageDistinctPhonesRule(NetworkPhonesDay, UsageDimension.Network, day, s.NetworkDistinctPhonesPerDay));
        return rules;
    }
}
