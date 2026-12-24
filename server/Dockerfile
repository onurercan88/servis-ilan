# syntax=docker/dockerfile:1
#
# Servisciler Burada API imajı (çok aşamalı). Bağlam klasörü server/ olmalıdır:
#   docker build -t servis-ilan-api server
# Derleme CI'da (.github/workflows/server.yml, "docker" işi) ve VPS'te docker compose ile yapılır.

# ---- 1) Derleme -----------------------------------------------------------------------------------------------------
# Taban imaj etiketleri (10.0) bilerek ana.küçük sürümdür: .NET yama sürümlerini kendiliğinden alır. Tam sürüme sabitlenmedi;
# yamaları almak için güncellemede `docker compose build --pull` çalıştırılır (server/README.md "Güncelleme, geri alma ve günlükler").
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Önce yalnızca proje dosyası: kaynak değişince NuGet paketleri yeniden indirilmez (katman önbelleği).
COPY ServisIlan.Api/ServisIlan.Api.csproj ServisIlan.Api/
RUN dotnet restore ServisIlan.Api/ServisIlan.Api.csproj

# Test projesi ve geliştirme dosyaları .dockerignore ile dışarıda kalır; yalnızca API kaynağı.
COPY ServisIlan.Api/ ServisIlan.Api/
RUN dotnet publish ServisIlan.Api/ServisIlan.Api.csproj \
      --configuration Release --no-restore --output /out \
      -p:UseAppHost=false

# ---- 2) Çalışma -----------------------------------------------------------------------------------------------------
# Ubuntu tabanlı (alpine DEĞİL): ICU kitaplığı dahildir; Türkçe büyük/küçük harf ve sıralama kuralları için gerekli.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime

# Yalnızca HEALTHCHECK için curl.
RUN apt-get update \
 && apt-get install -y --no-install-recommends curl \
 && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY --from=build /out ./

# Yüklenen dosyalar: kalıcı birim /data/uploads'a bağlanır. İmajdaki klasör uygulama kullanıcısına aittir ki yeni
# (boş) adlandırılmış birim aynı sahipliği devralsın ve root olmayan kullanıcı yazabilsin.
RUN mkdir -p /data/uploads && chown -R "$APP_UID:$APP_UID" /data

ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    Uploads__Path=/data/uploads \
    DOTNET_NOLOGO=1 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1

# Root olmayan kullanıcı (taban imajdaki "app", APP_UID=1654).
USER $APP_UID
EXPOSE 8080

# /healthz veritabanına erişimi de denetler (200 ya da 503).
HEALTHCHECK --interval=30s --timeout=5s --start-period=60s --retries=3 \
  CMD curl --fail --silent --show-error --max-time 4 http://127.0.0.1:8080/healthz || exit 1

ENTRYPOINT ["dotnet", "ServisIlan.Api.dll"]
