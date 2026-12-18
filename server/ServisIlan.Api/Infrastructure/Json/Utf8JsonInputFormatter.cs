using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Formatters;

namespace ServisIlan.Api.Infrastructure.Json;

/// <summary>
/// JSON gövdesini yalnızca UTF-8 okuyan giriş biçimlendiricisi. Varsayılan biçimlendirici UTF-16'yı da kabul eder: bozuk bayt
/// dizisinde çözümleyici istisna atar (500). Başka kodlama bildiren istek 415 olur. Çerçevenin Content-Type ayrıştırıcısı değersiz
/// <c>charset=</c> gibi bozuk parametrelerde de istisna atar; o istek de 500 değil 415'tir.
/// </summary>
public sealed class Utf8JsonInputFormatter : SystemTextJsonInputFormatter
{
    public Utf8JsonInputFormatter(JsonOptions options, ILogger<SystemTextJsonInputFormatter> logger)
        : base(options, logger)
    {
        SupportedEncodings.Clear();
        SupportedEncodings.Add(new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public override bool CanRead(InputFormatterContext context)
    {
        if (!base.CanRead(context))
        {
            return false;
        }

        try
        {
            return SelectCharacterEncoding(context) is not null;
        }
        catch (ArgumentException)
        {
            // Bozuk charset parametresi: okunabilir bir içerik türü değil.
            return false;
        }
    }
}
