using ServisIlan.Api.Features.Auth;
using ServisIlan.Api.Features.Demo;
using ServisIlan.Api.Features.Listings;
using ServisIlan.Api.Features.Moderation;
using ServisIlan.Api.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.ConfigureServisIlanKestrel();
builder.Services.AddServisIlanInfrastructure(builder.Configuration);

// Özellikler: her biri kendi klasöründeki <Ad>Module.cs ile kaydolur. Yeni özellik = yeni satır.
builder.Services.AddAuthFeature(builder.Configuration);
builder.Services.AddListingsFeature(builder.Configuration);
builder.Services.AddModerationFeature(builder.Configuration);
builder.Services.AddDemoFeature(builder.Configuration);

var app = builder.Build();

await app.InitializeServisIlanAsync();
// Seed:Demo=true (yalnızca Development/Testing) ise demo hesaplar ve ilanlar; migration'dan sonra, istek almadan önce.
await app.SeedDemoDataAsync();
app.UseServisIlanPipeline();
app.MapServisIlanEndpoints();

app.Run();

// WebApplicationFactory<Program> (testler) için.
public partial class Program;
