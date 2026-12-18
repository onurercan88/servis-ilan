using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Data;
using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Http;
using ServisIlan.Api.Infrastructure.Json;
using ServisIlan.Api.Infrastructure.Maintenance;
using ServisIlan.Api.Infrastructure.Options;
using ServisIlan.Api.Infrastructure.RateLimiting;
using ServisIlan.Api.Infrastructure.Sms;

namespace ServisIlan.Api.Infrastructure;

/// <summary>
/// Ortak altyapının DI kaydı. Önemli: yapılandırma değerleri kayıt anında DEĞİL, kullanım anında
/// (IOptions) okunur; böylece testlerin ve ortam değişkenlerinin geç eklenen ayarları da görülür.
/// </summary>
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddServisIlanInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpContextAccessor();

        AddOptions(services, config);
        AddDatabase(services);
        AddAuth(services);
        AddHttp(services);
        AddAbuseProtection(services);

        services.AddScoped<DataRetentionJob>();
        services.AddHostedService<DataRetentionService>();
        return services;
    }

    /// <summary>Kestrel sınırları: gövde boyutu, yavaş istemci (slowloris) ve zaman aşımları. TestServer'da etkisizdir.</summary>
    public static WebApplicationBuilder ConfigureServisIlanKestrel(this WebApplicationBuilder builder)
    {
        builder.WebHost.ConfigureKestrel((context, kestrel) =>
        {
            var http = context.Configuration.GetSection($"{AbuseOptions.Section}:Http").Get<HttpAbuseOptions>() ?? new HttpAbuseOptions();
            kestrel.AddServerHeader = false;
            kestrel.Limits.MaxRequestBodySize = http.JsonMaxBytes;
            kestrel.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(http.HeadersTimeoutSeconds);
            kestrel.Limits.MaxRequestHeadersTotalSize = 32 * 1024;
            kestrel.Limits.MaxRequestLineSize = 8 * 1024;
            kestrel.Limits.KeepAliveTimeout = TimeSpan.FromMinutes(2);
            kestrel.Limits.MinRequestBodyDataRate = new MinDataRate(http.MinBodyBytesPerSecond, TimeSpan.FromSeconds(5));
            kestrel.Limits.MinResponseDataRate = new MinDataRate(http.MinBodyBytesPerSecond, TimeSpan.FromSeconds(5));
        });
        return builder;
    }

    private static void AddOptions(IServiceCollection services, IConfiguration config)
    {
        Add<DatabaseOptions, DatabaseOptionsValidator>(services, config.GetSection(DatabaseOptions.Section),
            o => o.ConnectionString = config.GetConnectionString("Default") ?? "");
        Add<AdminOptions, AdminOptionsValidator>(services, config.GetSection(AdminOptions.Section));
        Add<AuthOptions, AuthOptionsValidator>(services, config.GetSection(AuthOptions.Section));
        Add<SmsOptions, SmsOptionsValidator>(services, config.GetSection(SmsOptions.Section));
        Add<UploadOptions, UploadOptionsValidator>(services, config.GetSection(UploadOptions.Section));
        Add<PublicUrlOptions, PublicUrlOptionsValidator>(services, config);
        Add<ProxyOptions, ProxyOptionsValidator>(services, config.GetSection(ProxyOptions.Section));
        Add<RateLimitOptions, RateLimitOptionsValidator>(services, config.GetSection(RateLimitOptions.Section));
        Add<AbuseOptions, AbuseOptionsValidator>(services, config.GetSection(AbuseOptions.Section));
        Add<RetentionOptions, RetentionOptionsValidator>(services, config.GetSection(RetentionOptions.Section));
        services.AddOptions<MaintenanceOptions>().Bind(config.GetSection(MaintenanceOptions.Section));
        services.AddOptions<CorsSettings>().Bind(config.GetSection(CorsSettings.Section));
    }

    private static void Add<TOptions, TValidator>(IServiceCollection services, IConfiguration section, Action<TOptions>? post = null)
        where TOptions : class
        where TValidator : class, IValidateOptions<TOptions>
    {
        services.AddOptions<TOptions>().Bind(section).ValidateOnStart();
        services.AddSingleton<IValidateOptions<TOptions>, TValidator>();
        if (post is not null)
        {
            services.PostConfigure(post);
        }
    }

    private static void AddDatabase(IServiceCollection services)
    {
        services.AddDbContextFactory<AppDbContext>((provider, options) =>
        {
            var connection = provider.GetRequiredService<IOptions<DatabaseOptions>>().Value.BuildConnectionString();
            var timeout = provider.GetRequiredService<IOptions<AbuseOptions>>().Value.Http.DbCommandTimeoutSeconds;
            options.UseNpgsql(connection, npgsql => npgsql.CommandTimeout(timeout));

            // Hata istek başına TEK kayıtla yazılır (ExceptionHandlingMiddleware, yığınlı). EF Core aynı istisna için ayrıca
            // üç kayıt daha yazardı (komut, sorgu/kayıt, bağlantı); bunlar Debug'a iner, Debug açılırsa yine görünür.
            options.ConfigureWarnings(warnings => warnings.Log(
                (RelationalEventId.CommandError, LogLevel.Debug),
                (RelationalEventId.ConnectionError, LogLevel.Debug),
                (RelationalEventId.TransactionError, LogLevel.Debug),
                (CoreEventId.QueryIterationFailed, LogLevel.Debug),
                (CoreEventId.SaveChangesFailed, LogLevel.Debug)));
        });

        // İstek başına bir bağlam; fabrikadan üretilir, kapsam kapanınca atılır.
        services.AddScoped(provider => provider.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContext());

        // /healthz sonucu 5 sn önbelleklenir ve eşzamanlı çağrılar tek yoklamada birleşir (her istekte bağlantı açılmaz).
        services.AddSingleton(provider => new DatabaseHealth(
            DatabaseHealth.ProbeOf(provider.GetRequiredService<IDbContextFactory<AppDbContext>>()),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<DatabaseHealth>>()));
    }

    private static void AddAuth(IServiceCollection services)
    {
        services.AddAuthentication(AppClaims.Scheme)
            .AddScheme<AuthenticationSchemeOptions, BearerTokenHandler>(AppClaims.Scheme, _ => { });

        services.AddAuthorization(options =>
        {
            // Güvenli varsayılan: açıkça [AllowAnonymous] olmayan her uç oturum ister.
            options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
            options.AddPolicy(AuthPolicies.Staff, p => p.RequireAuthenticatedUser().RequireClaim(AppClaims.StaffRole, "moderator", "admin"));
            options.AddPolicy(AuthPolicies.Admin, p => p.RequireAuthenticatedUser().RequireClaim(AppClaims.StaffRole, "admin"));
        });

        services.AddScoped<ICurrentUser, CurrentUser>();
        services.AddSingleton<SecretHasher>();
        services.AddSingleton<ISmsSender>(SmsProviderSelection.Create);
    }

    private static void AddHttp(IServiceCollection services)
    {
        services.AddControllers(options =>
            {
                options.Conventions.Add(new WritesRateLimitConvention());
                options.ModelMetadataDetailsProviders.Add(new TurkishValidationMetadataProvider());
                ValidationResponses.LocalizeBindingMessages(options.ModelBindingMessageProvider);
            })
            .AddJsonOptions(options => JsonDefaults.Configure(options.JsonSerializerOptions))
            .ConfigureApiBehaviorOptions(options =>
            {
                options.InvalidModelStateResponseFactory = ValidationResponses.Create;
                // Boş gövdeli 4xx'lerde çerçevenin İngilizce ProblemDetails'i yerine UseStatusCodePages devreye girer.
                options.SuppressMapClientErrors = true;
            });

        // JSON gövdesi yalnızca UTF-8 okunur; bozuk ya da başka kodlamalı Content-Type 500 değil 415 olur (Utf8JsonInputFormatter).
        services.AddOptions<Microsoft.AspNetCore.Mvc.MvcOptions>().Configure<IOptions<Microsoft.AspNetCore.Mvc.JsonOptions>, ILoggerFactory>((options, json, loggers) =>
        {
            var index = options.InputFormatters.ToList().FindIndex(formatter => formatter is SystemTextJsonInputFormatter);
            options.InputFormatters[index] = new Utf8JsonInputFormatter(json.Value, loggers.CreateLogger<SystemTextJsonInputFormatter>());
        });

        services.ConfigureHttpJsonOptions(options => JsonDefaults.Configure(options.SerializerOptions));

        services.AddOptions<ForwardedHeadersOptions>().Configure<IOptions<ProxyOptions>>((options, proxy) =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 1;
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();

            var settings = proxy.Value;
            var networks = settings.KnownNetworks.Count == 0 && settings.KnownProxies.Count == 0
                ? ProxyOptions.DefaultNetworks
                : settings.KnownNetworks.ToArray();
            foreach (var network in networks)
            {
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
            }

            foreach (var address in settings.KnownProxies)
            {
                options.KnownProxies.Add(System.Net.IPAddress.Parse(address));
            }
        });

        services.AddRequestTimeouts();
        services.AddOptions<RequestTimeoutOptions>().Configure<IOptions<AbuseOptions>>((options, abuse) =>
        {
            options.DefaultPolicy = new RequestTimeoutPolicy { Timeout = TimeSpan.FromSeconds(abuse.Value.Http.RequestTimeoutSeconds) };
            options.AddPolicy("upload", TimeSpan.FromSeconds(abuse.Value.Http.UploadTimeoutSeconds));
        });

        services.AddRateLimiter(RateLimitPolicies.Configure);

        services.AddCors();
        services.AddOptions<Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions>().Configure<IOptions<CorsSettings>>((options, settings) =>
        {
            if (settings.Value.AllowedOrigins.Count > 0)
            {
                options.AddDefaultPolicy(policy => policy
                    .WithOrigins(settings.Value.AllowedOrigins.ToArray())
                    .WithHeaders("Authorization", "Content-Type", "Accept")
                    .AllowAnyMethod());
            }
        });
    }

    private static void AddAbuseProtection(IServiceCollection services)
    {
        services.AddScoped<IClientNetwork, HttpClientNetwork>();
        services.AddSingleton<IUsageLimiter, UsageLimiter>();
        services.AddSingleton<IQuotaCounter, QuotaCounter>();
        services.AddScoped<UserQuotaSubject>();
        services.AddSingleton<IAbuseBlocker, AbuseBlocker>();
        services.AddSingleton<SmsRuntime>();
        services.AddScoped<ISmsDispatcher, SmsDispatcher>();
        services.AddSingleton<Paging>();
    }
}
