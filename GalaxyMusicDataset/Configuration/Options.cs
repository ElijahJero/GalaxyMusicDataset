using GalaxyMusicDataset.Data;

namespace GalaxyMusicDataset.Configuration;

public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    public string Username { get; set; } = "admin";
    public string? Password { get; set; }
}

public sealed class LastFmOptions
{
    public const string SectionName = "LastFm";
    public const string DefaultBaseUrl = "https://ws.audioscrobbler.com/2.0/";

    public string? ApiKey { get; set; }
    public string? Username { get; set; }
    public string? BaseUrl { get; set; }
    public string UserAgent { get; set; } = "GalaxyMusicDataset/0.1 (https://github.com/elijahjero/galaxymusicdataset)";

    public string ResolvedBaseUrl => MusicBrainzEndpoints.NormalizeBaseUrl(BaseUrl, DefaultBaseUrl);

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ApiKey) && !string.IsNullOrWhiteSpace(Username);
}

public sealed class LibreFmOptions
{
    public const string SectionName = "LibreFm";
    public const string DefaultBaseUrl = "https://libre.fm/2.0/";

    public string? ApiKey { get; set; }
    public string? Username { get; set; }
    public string? BaseUrl { get; set; }
    public string UserAgent { get; set; } = "GalaxyMusicDataset/0.1 (https://github.com/elijahjero/galaxymusicdataset)";

    public string ResolvedBaseUrl => MusicBrainzEndpoints.NormalizeBaseUrl(BaseUrl, DefaultBaseUrl);

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ApiKey) && !string.IsNullOrWhiteSpace(Username);
}

public sealed class MalojaOptions
{
    public const string SectionName = "Maloja";
    public const int DefaultMinIntervalMs = 50;
    public const int PublicMinIntervalMs = 250;

    /// <summary>Origin of the Maloja instance (e.g. <c>http://localhost:42010</c>).</summary>
    public string? BaseUrl { get; set; }

    /// <summary>Optional API key (needed for some write endpoints; reads usually work without).</summary>
    public string? ApiKey { get; set; }

    public string UserAgent { get; set; } = "GalaxyMusicDataset/0.1 (https://github.com/elijahjero/galaxymusicdataset)";

    /// <summary>
    /// Minimum milliseconds between Maloja calls. Null = auto (50ms for localhost/private hosts, 250ms otherwise).
    /// <c>0</c> = no extra delay.
    /// </summary>
    public int? MinIntervalMs { get; set; }

    public string ResolvedBaseUrl =>
        string.IsNullOrWhiteSpace(BaseUrl)
            ? ""
            : MusicBrainzEndpoints.NormalizeBaseUrl(BaseUrl, "http://localhost:42010");

    public bool IsConfigured => !string.IsNullOrWhiteSpace(BaseUrl);

    public bool LooksLocal
    {
        get
        {
            if (!Uri.TryCreate(ResolvedBaseUrl, UriKind.Absolute, out var uri))
            {
                return true;
            }

            var host = uri.Host;
            return host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                   || host is "127.0.0.1" or "::1"
                   || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
                   || host.StartsWith("10.", StringComparison.Ordinal)
                   || host.StartsWith("192.168.", StringComparison.Ordinal)
                   || host.StartsWith("172.", StringComparison.Ordinal);
        }
    }

    public TimeSpan MinInterval =>
        TimeSpan.FromMilliseconds(Math.Max(0, MinIntervalMs ?? (LooksLocal ? DefaultMinIntervalMs : PublicMinIntervalMs)));
}

public sealed class ListenBrainzOptions
{
    public const string SectionName = "ListenBrainz";
    public const string DefaultBaseUrl = "https://api.listenbrainz.org";
    public const int DefaultMinIntervalMs = 1000;
    public const int AuthedMinIntervalMs = 250;

    public string? Username { get; set; }

    /// <summary>Optional user token. Auth is not required to read public listens, but raises rate limits.</summary>
    public string? Token { get; set; }

    public string? BaseUrl { get; set; }
    public string UserAgent { get; set; } = "GalaxyMusicDataset/0.1 (https://github.com/elijahjero/galaxymusicdataset)";

    /// <summary>Minimum milliseconds between calls. Null = auto (1000ms anonymous, 250ms with token).</summary>
    public int? MinIntervalMs { get; set; }

    public string ResolvedBaseUrl => MusicBrainzEndpoints.NormalizeBaseUrl(BaseUrl, DefaultBaseUrl);

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Username);

    public bool HasToken => !string.IsNullOrWhiteSpace(Token);

    public TimeSpan MinInterval =>
        TimeSpan.FromMilliseconds(Math.Max(
            0,
            MinIntervalMs ?? (HasToken ? AuthedMinIntervalMs : DefaultMinIntervalMs)));
}

public sealed class MusicBrainzOptions
{
    public const string SectionName = "MusicBrainz";
    public const string DefaultBaseUrl = "https://musicbrainz.org";
    public const string DefaultCoverArtBaseUrl = "https://coverartarchive.org";
    public const int PublicMinIntervalMs = 1200;
    public const int LocalMinIntervalMs = 50;

    public string UserAgent { get; set; } = "GalaxyMusicDataset/0.1 (https://github.com/elijahjero/galaxymusicdataset)";
    public string Contact { get; set; } = "https://github.com/elijahjero/galaxymusicdataset";

    /// <summary>
    /// MusicBrainz Server origin (website + <c>/ws/2</c>). Default is the public API.
    /// Point this at a self-hosted mirror such as
    /// <see href="https://github.com/metabrainz/musicbrainz-docker">musicbrainz-docker</see>
    /// (<c>http://localhost:5000</c>) — this app does not run Docker for you.
    /// </summary>
    public string? BaseUrl { get; set; }

    /// <summary>
    /// Cover Art Archive origin. Default is the public CAA. Only change this if you
    /// also host a CAA mirror; musicbrainz-docker's website on :5000 is not CAA.
    /// </summary>
    public string? CoverArtBaseUrl { get; set; }

    /// <summary>
    /// Minimum milliseconds between MusicBrainz Web Service calls.
    /// Null = auto (1200ms on musicbrainz.org, 50ms on a self-hosted mirror).
    /// 0 = no extra delay. Public Cover Art Archive stays at 1200ms regardless.
    /// </summary>
    public int? MinIntervalMs { get; set; }

    public string ResolvedBaseUrl => MusicBrainzEndpoints.NormalizeBaseUrl(BaseUrl, DefaultBaseUrl);

    public string ResolvedCoverArtBaseUrl =>
        MusicBrainzEndpoints.NormalizeBaseUrl(CoverArtBaseUrl, DefaultCoverArtBaseUrl);

    public string WebServiceRoot => MusicBrainzEndpoints.WebServiceRoot(ResolvedBaseUrl);

    public bool UsesPublicWebService => MusicBrainzEndpoints.IsPublicMusicBrainzHost(ResolvedBaseUrl);

    public bool UsesPublicCoverArt => MusicBrainzEndpoints.IsPublicCoverArtHost(ResolvedCoverArtBaseUrl);

    public TimeSpan WebServiceMinInterval
    {
        get
        {
            var ms = MinIntervalMs ?? (UsesPublicWebService ? PublicMinIntervalMs : LocalMinIntervalMs);
            return TimeSpan.FromMilliseconds(Math.Max(0, ms));
        }
    }

    public TimeSpan CoverArtMinInterval =>
        UsesPublicCoverArt
            ? TimeSpan.FromMilliseconds(PublicMinIntervalMs)
            : TimeSpan.FromMilliseconds(Math.Max(0, MinIntervalMs ?? LocalMinIntervalMs));

    public string RecordingSearchUrl(string query) =>
        $"{WebServiceRoot}/recording/?query={Uri.EscapeDataString(query)}&fmt=json&limit=8";

    public string RecordingLookupUrl(string mbid) =>
        $"{WebServiceRoot}/recording/{Uri.EscapeDataString(mbid)}?inc=artist-credits+releases+aliases+tags+isrcs+genres&fmt=json";

    public string ArtistLookupUrl(string mbid) =>
        $"{WebServiceRoot}/artist/{Uri.EscapeDataString(mbid)}?inc=aliases&fmt=json";

    public string ReleaseCoverArtUrl(string releaseMbid) =>
        $"{ResolvedCoverArtBaseUrl}/release/{Uri.EscapeDataString(releaseMbid)}";
}

public static class MusicBrainzEndpoints
{
    public static string NormalizeBaseUrl(string? value, string fallback)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return fallback.TrimEnd('/');
        }

        if (!trimmed.Contains("://", StringComparison.Ordinal))
        {
            trimmed = "http://" + trimmed;
        }

        return trimmed.TrimEnd('/');
    }

    public static string WebServiceRoot(string? baseUrl)
    {
        var root = NormalizeBaseUrl(baseUrl, MusicBrainzOptions.DefaultBaseUrl);
        if (root.EndsWith("/ws/2", StringComparison.OrdinalIgnoreCase))
        {
            return root;
        }

        return root + "/ws/2";
    }

    public static bool IsPublicMusicBrainzHost(string? baseUrl)
    {
        if (!TryGetHost(NormalizeBaseUrl(baseUrl, MusicBrainzOptions.DefaultBaseUrl), out var host))
        {
            return true;
        }

        return host.Equals("musicbrainz.org", StringComparison.OrdinalIgnoreCase)
               || host.EndsWith(".musicbrainz.org", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsPublicCoverArtHost(string? baseUrl)
    {
        if (!TryGetHost(NormalizeBaseUrl(baseUrl, MusicBrainzOptions.DefaultCoverArtBaseUrl), out var host))
        {
            return true;
        }

        return host.Equals("coverartarchive.org", StringComparison.OrdinalIgnoreCase)
               || host.EndsWith(".coverartarchive.org", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryGetHost(string url, out string host)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host))
        {
            host = uri.Host;
            return true;
        }

        host = "";
        return false;
    }
}

public sealed class DiscogsOptions
{
    public const string SectionName = "Discogs";

    public string? Token { get; set; }
    public string UserAgent { get; set; } = "GalaxyMusicDataset/0.1 +https://github.com/elijahjero/galaxymusicdataset";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Token);
}

public sealed class TheAudioDbOptions
{
    public const string SectionName = "TheAudioDb";

    public string? ApiKey { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);
}

public abstract class VocaDbSiteOptions
{
    public const int DefaultMinIntervalMs = 500;
    public const string DefaultUserAgent = "GalaxyMusicDataset/0.1 (https://github.com/elijahjero/galaxymusicdataset)";

    public string? BaseUrl { get; set; }
    public string UserAgent { get; set; } = DefaultUserAgent;

    public abstract string DefaultBaseUrl { get; }

    public string ResolvedBaseUrl => MusicBrainzEndpoints.NormalizeBaseUrl(BaseUrl, DefaultBaseUrl);

    public TimeSpan MinInterval => TimeSpan.FromMilliseconds(DefaultMinIntervalMs);
}

public sealed class VocaDbOptions : VocaDbSiteOptions
{
    public const string SectionName = "VocaDb";
    public override string DefaultBaseUrl => "https://vocadb.net";
}

public sealed class UtaiteDbOptions : VocaDbSiteOptions
{
    public const string SectionName = "UtaiteDb";
    public override string DefaultBaseUrl => "https://utaitedb.net";
}

public sealed class TouhouDbOptions : VocaDbSiteOptions
{
    public const string SectionName = "TouhouDb";
    public override string DefaultBaseUrl => "https://touhoudb.com";
}

public sealed class VgmdbOptions
{
    public const string SectionName = "Vgmdb";
    public const string DefaultBaseUrl = "https://vgmdb.info";
    public const int DefaultMinIntervalMs = 1100;
    public const string DefaultUserAgent = "GalaxyMusicDataset/0.1 (https://github.com/elijahjero/galaxymusicdataset)";

    /// <summary>
    /// Origin of the unofficial VGMdb JSON proxy
    /// (<see href="https://github.com/hufman/vgmdb">hufman/vgmdb</see>).
    /// Default is the public <c>https://vgmdb.info</c> instance, which is often
    /// unreachable. Point this at a proxy you already host (for example the
    /// optional <c>vgmdb</c> Docker Compose profile) — this app does not run
    /// that stack unless you start it.
    /// </summary>
    public string? BaseUrl { get; set; }

    public string UserAgent { get; set; } = DefaultUserAgent;

    /// <summary>
    /// Minimum milliseconds between proxy calls. Null = 1100. <c>0</c> = no extra delay.
    /// </summary>
    public int? MinIntervalMs { get; set; }

    public string ResolvedBaseUrl => MusicBrainzEndpoints.NormalizeBaseUrl(BaseUrl, DefaultBaseUrl);

    public TimeSpan MinInterval =>
        TimeSpan.FromMilliseconds(Math.Max(0, MinIntervalMs ?? DefaultMinIntervalMs));
}

public sealed class AggregationOptions
{
    public const string SectionName = "Aggregation";

    public int IncrementalIntervalMinutes { get; set; } = 60;
    public int OverlapSeconds { get; set; } = 300;
    public int LastFmPageSize { get; set; } = 200;
    public int ScrobblePageSize { get; set; } = 200;

    /// <summary>
    /// Active history source for incremental sync, backfill, and reconcile:
    /// <c>LastFm</c>, <c>Maloja</c>, <c>ListenBrainz</c>, or <c>LibreFm</c>.
    /// </summary>
    public string PrimaryScrobbleSource { get; set; } = "LastFm";

    /// <summary>
    /// When ingesting from a new provider, treat an existing play of the same track
    /// within this many seconds as the same listen (covers Last.fm → Maloja imports).
    /// </summary>
    public int CrossProviderMatchSeconds { get; set; } = 2;

    public bool SeedSampleData { get; set; }
    public bool EnableMusicBrainz { get; set; } = true;
    public bool EnableLastFmTrackInfo { get; set; } = true;
    public bool EnableMalojaAlbumArt { get; set; } = true;
    public bool EnableDiscogs { get; set; } = true;
    public bool EnableTheAudioDb { get; set; } = true;
    public bool EnableVocaDb { get; set; } = true;
    public bool EnableUtaiteDb { get; set; } = true;
    public bool EnableTouhouDb { get; set; } = true;
    public bool EnableVgmdb { get; set; } = true;
    public double AutoMatchThreshold { get; set; } = 0.92;
    public double ReviewThreshold { get; set; } = 0.55;
    public int ApiLogRetention { get; set; } = 500;

    public ScrobbleProvider ResolvedPrimaryScrobbleSource =>
        ParseScrobbleProvider(PrimaryScrobbleSource) ?? ScrobbleProvider.LastFm;

    public static ScrobbleProvider? ParseScrobbleProvider(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim().ToLowerInvariant() switch
        {
            "lastfm" or "last.fm" or "last_fm" => ScrobbleProvider.LastFm,
            "maloja" => ScrobbleProvider.Maloja,
            "listenbrainz" or "listen_brainz" or "lb" => ScrobbleProvider.ListenBrainz,
            "librefm" or "libre.fm" or "libre_fm" or "gnufm" or "gnu.fm" => ScrobbleProvider.LibreFm,
            _ when Enum.TryParse<ScrobbleProvider>(value, ignoreCase: true, out var parsed) => parsed,
            _ => null
        };
    }
}

public sealed class AnalyticsOptions
{
    public const string SectionName = "Analytics";

    /// <summary>
    /// IANA or Windows zone id for analytics aggregations and display.
    /// Aliases: EST/ET → America/New_York, UTC. Default Eastern Time.
    /// </summary>
    public string TimeZone { get; set; } = "America/New_York";
}

public enum SmtpSecurity
{
    /// <summary>Implicit TLS on port 465, otherwise STARTTLS when the server offers it.</summary>
    Auto,
    StartTls,
    SslOnConnect,
    None
}

public sealed class SmtpOptions
{
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public string? Username { get; set; }
    public string? Password { get; set; }
    public SmtpSecurity Security { get; set; } = SmtpSecurity.Auto;
    public string? FromAddress { get; set; }
    public string FromName { get; set; } = "Galaxy Music Dataset";
}

/// <summary>Scheduled monthly and yearly listening-report emails.</summary>
public sealed class EmailReportOptions
{
    public const string SectionName = "EmailReports";
    public const int DefaultSendHour = 9;
    public const int DefaultCatchUpDays = 7;

    public bool Enabled { get; set; }
    public bool Monthly { get; set; } = true;
    public bool Yearly { get; set; } = true;

    /// <summary>Attach the click-through Wrapped HTML to the yearly email.</summary>
    public bool AttachWrapped { get; set; } = true;

    /// <summary>Comma, semicolon, or newline separated list of addresses.</summary>
    public string? Recipients { get; set; }

    /// <summary>Hour of day (0-23, analytics time zone) when a report becomes due.</summary>
    public int SendHour { get; set; } = DefaultSendHour;

    /// <summary>
    /// How many days after a report becomes due it may still be sent (for example if the app
    /// was offline on the 1st, or SMTP was failing). After that the period is skipped.
    /// </summary>
    public int CatchUpDays { get; set; } = DefaultCatchUpDays;

    /// <summary>Public origin of this site (for example <c>https://music.example.com</c>) used for links in the email.</summary>
    public string? PublicBaseUrl { get; set; }

    /// <summary>Name used in the greeting. Falls back to the scrobble username.</summary>
    public string? ListenerName { get; set; }

    public SmtpOptions Smtp { get; set; } = new();

    public int ResolvedSendHour => Math.Clamp(SendHour, 0, 23);

    public int ResolvedCatchUpDays => Math.Clamp(CatchUpDays, 1, 60);

    public IReadOnlyList<string> RecipientList =>
        string.IsNullOrWhiteSpace(Recipients)
            ? []
            : Recipients
                .Split([',', ';', '\n', '\r', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(IsPlausibleEmail)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

    private static bool IsPlausibleEmail(string value)
    {
        var at = value.IndexOf('@');
        return at > 0 && at == value.LastIndexOf('@') && at < value.Length - 3 && value.IndexOf('.', at) > at + 1;
    }

    public bool SmtpConfigured =>
        !string.IsNullOrWhiteSpace(Smtp.Host) && !string.IsNullOrWhiteSpace(Smtp.FromAddress);

    public bool IsConfigured => SmtpConfigured && RecipientList.Count > 0;

    public string? ResolvedBaseUrl =>
        string.IsNullOrWhiteSpace(PublicBaseUrl) ? null : MusicBrainzEndpoints.NormalizeBaseUrl(PublicBaseUrl, "");
}

public sealed class UiOptions
{
    public const string SectionName = "Ui";

    /// <summary>
    /// Fallback theme when the browser has no saved preference:
    /// <c>dark</c> (cockpit), <c>light</c>, or <c>maloja</c> (lightweight charcoal).
    /// Clients still pick and persist their own theme in localStorage.
    /// </summary>
    public string DefaultTheme { get; set; } = "dark";

    public static string NormalizeTheme(string? value) =>
        value?.Trim().ToLowerInvariant() switch
        {
            "light" => "light",
            "maloja" => "maloja",
            _ => "dark"
        };
}
