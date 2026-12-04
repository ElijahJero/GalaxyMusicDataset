using GalaxyMusicDataset.Services.Reports;
using GalaxyMusicDataset.Configuration;
using GalaxyMusicDataset.Data;
using GalaxyMusicDataset.Services.Aggregation;
using GalaxyMusicDataset.Services.Analytics;
using GalaxyMusicDataset.Services.Api;
using GalaxyMusicDataset.Services.Auth;
using GalaxyMusicDataset.Services.Discogs;
using GalaxyMusicDataset.Services.Http;
using GalaxyMusicDataset.Services.LastFm;
using GalaxyMusicDataset.Services.ListenBrainz;
using GalaxyMusicDataset.Services.Maloja;
using GalaxyMusicDataset.Services.MusicBrainz;
using GalaxyMusicDataset.Services.Search;
using GalaxyMusicDataset.Services.TheAudioDb;
using GalaxyMusicDataset.Services.Vgmdb;
using GalaxyMusicDataset.Services.VocaDb;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GalaxyMusicDataset.Services;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddGalaxyAggregation(this IServiceCollection services, IConfiguration configuration, IWebHostEnvironment environment)
    {
        services.Configure<LastFmOptions>(configuration.GetSection(LastFmOptions.SectionName));
        services.Configure<LibreFmOptions>(configuration.GetSection(LibreFmOptions.SectionName));
        services.Configure<MalojaOptions>(configuration.GetSection(MalojaOptions.SectionName));
        services.Configure<ListenBrainzOptions>(configuration.GetSection(ListenBrainzOptions.SectionName));
        services.Configure<MusicBrainzOptions>(configuration.GetSection(MusicBrainzOptions.SectionName));
        services.Configure<DiscogsOptions>(configuration.GetSection(DiscogsOptions.SectionName));
        services.Configure<TheAudioDbOptions>(configuration.GetSection(TheAudioDbOptions.SectionName));
        services.Configure<VocaDbOptions>(configuration.GetSection(VocaDbOptions.SectionName));
        services.Configure<UtaiteDbOptions>(configuration.GetSection(UtaiteDbOptions.SectionName));
        services.Configure<TouhouDbOptions>(configuration.GetSection(TouhouDbOptions.SectionName));
        services.Configure<VgmdbOptions>(configuration.GetSection(VgmdbOptions.SectionName));
        services.Configure<AggregationOptions>(configuration.GetSection(AggregationOptions.SectionName));
        services.Configure<AnalyticsOptions>(configuration.GetSection(AnalyticsOptions.SectionName));
        services.Configure<UiOptions>(configuration.GetSection(UiOptions.SectionName));
        services.Configure<AuthOptions>(configuration.GetSection(AuthOptions.SectionName));
        services.Configure<EmailReportOptions>(configuration.GetSection(EmailReportOptions.SectionName));
        services.AddSingleton(sp =>
        {
            var zone = AppTimeZone.FromOptions(sp.GetRequiredService<IOptions<AnalyticsOptions>>().Value);
            AnalyticsDisplay.TimeZone = zone;
            return zone;
        });
        services.AddSingleton<AdminSignIn>();

        var dbPath = Path.Combine(environment.ContentRootPath, "App_Data", "galaxy.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);

        services.AddDbContext<AppDbContext>(options => options.UseSqlite($"Data Source={dbPath}"));
        services.AddSingleton<ApiCallRecorder>();
        services.AddSingleton<EnrichmentSourceHealth>();
        services.AddSingleton<AggregationProgress>();
        services.AddSingleton<AggregationCoordinator>();
        services.AddHttpClient(nameof(LastFmClient));
        services.AddHttpClient(nameof(MalojaClient))
            .ConfigureHttpClient(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(30);
                // Follow redirects so /image?album_id=… can resolve to the cached art URL.
                client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json,image/*");
            });
        services.AddHttpClient(nameof(ListenBrainzClient));
        services.AddHttpClient(nameof(MusicBrainzClient));
        services.AddHttpClient(nameof(DiscogsClient));
        services.AddHttpClient(nameof(TheAudioDbClient));
        services.AddHttpClient(nameof(VocaDbClient))
            .ConfigureHttpClient(client => client.Timeout = TimeSpan.FromSeconds(25));
        services.AddHttpClient(nameof(VgmdbClient))
            .ConfigureHttpClient(client => client.Timeout = TimeSpan.FromSeconds(25))
            .ConfigurePrimaryHttpMessageHandler(VgmdbClient.CreateSocketsHandler);
        services.AddSingleton<ExternalClientFactory>();
        services.AddScoped<CatalogService>();
        services.AddScoped<ScrobbleIngestService>();
        services.AddScoped<ScrobbleReconcileService>();
        services.AddScoped<ScrobbleSyncService>();
        services.AddSingleton<OrphanScanStore>();
        services.AddSingleton<OrphanKeepStore>();
        services.AddScoped<OrphanScrobbleService>();
        services.AddScoped<MusicBrainzLookupService>();
        services.AddScoped<TagService>();
        services.AddScoped<MetadataEnrichmentService>();
        services.AddScoped<TrackEditService>();
        services.AddScoped<Audio.AudioProfileService>();
        services.AddScoped<SampleDataSeeder>();
        services.AddScoped<AggregationStatusService>();
        services.AddScoped<AnalyticsQueries>();
        services.AddSingleton<UserSettingsStore>();
        services.AddSingleton<ApiKeyStore>();
        services.AddSingleton<LibrarySearchService>();
        services.AddHostedService<AggregationHostedService>();
        services.AddSingleton<ReportHistoryStore>();
        services.AddSingleton<EmailReportSettingsStore>();
        services.AddSingleton<IReportEmailSender, MailKitReportEmailSender>();
        services.AddScoped<EmailReportService>();
        services.AddSingleton<EmailReportHostedService>();
        services.AddHostedService(sp => sp.GetRequiredService<EmailReportHostedService>());
        return services;
    }
}
