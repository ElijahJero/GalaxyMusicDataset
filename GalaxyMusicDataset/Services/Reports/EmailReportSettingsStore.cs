using System.Text.Json;
using GalaxyMusicDataset.Configuration;
using GalaxyMusicDataset.Services.Aggregation;

namespace GalaxyMusicDataset.Services.Reports;

public sealed class EmailReportSettingsModel
{
    public bool Enabled { get; set; }
    public bool Monthly { get; set; } = true;
    public bool Yearly { get; set; } = true;
    public bool AttachWrapped { get; set; } = true;
    public string? Recipients { get; set; }
    public int SendHour { get; set; } = EmailReportOptions.DefaultSendHour;
    public int CatchUpDays { get; set; } = EmailReportOptions.DefaultCatchUpDays;
    public string? PublicBaseUrl { get; set; }
    public string? ListenerName { get; set; }
    public string? SmtpHost { get; set; }
    public int SmtpPort { get; set; } = 587;
    public SmtpSecurity SmtpSecurity { get; set; } = SmtpSecurity.Auto;
    public string? SmtpUsername { get; set; }
    public string? SmtpPassword { get; set; }
    public string? FromAddress { get; set; }
    public string? FromName { get; set; } = "Galaxy Music Dataset";

    public static EmailReportSettingsModel From(EmailReportOptions options) => new()
    {
        Enabled = options.Enabled,
        Monthly = options.Monthly,
        Yearly = options.Yearly,
        AttachWrapped = options.AttachWrapped,
        Recipients = options.Recipients,
        SendHour = options.ResolvedSendHour,
        CatchUpDays = options.ResolvedCatchUpDays,
        PublicBaseUrl = options.PublicBaseUrl,
        ListenerName = options.ListenerName,
        SmtpHost = options.Smtp.Host,
        SmtpPort = options.Smtp.Port,
        SmtpSecurity = options.Smtp.Security,
        SmtpUsername = options.Smtp.Username,
        FromAddress = options.Smtp.FromAddress,
        FromName = options.Smtp.FromName
    };
}

/// <summary>
/// Persists email report settings to <c>App_Data/email-reports.json</c>, which is layered over appsettings and
/// environment variables. Kept separate from <see cref="UserSettingsStore"/>, which rewrites its whole file on save.
/// </summary>
public sealed class EmailReportSettingsStore(IWebHostEnvironment env, IConfiguration configuration)
{
    public const string FileName = "email-reports.json";

    private readonly string _path = Path.Combine(env.ContentRootPath, "App_Data", FileName);

    public async Task SaveAsync(EmailReportSettingsModel posted, string? existingPassword, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var password = UserSettingsStore.KeepIfBlank(posted.SmtpPassword, existingPassword);
        var payload = new Dictionary<string, object?>
        {
            [EmailReportOptions.SectionName] = new Dictionary<string, object?>
            {
                ["Enabled"] = posted.Enabled,
                ["Monthly"] = posted.Monthly,
                ["Yearly"] = posted.Yearly,
                ["AttachWrapped"] = posted.AttachWrapped,
                ["Recipients"] = posted.Recipients?.Trim() ?? "",
                ["SendHour"] = Math.Clamp(posted.SendHour, 0, 23),
                ["CatchUpDays"] = Math.Clamp(posted.CatchUpDays, 1, 60),
                ["PublicBaseUrl"] = posted.PublicBaseUrl?.Trim() ?? "",
                ["ListenerName"] = posted.ListenerName?.Trim() ?? "",
                ["Smtp"] = new Dictionary<string, object?>
                {
                    ["Host"] = posted.SmtpHost?.Trim() ?? "",
                    ["Port"] = posted.SmtpPort is > 0 and <= 65535 ? posted.SmtpPort : 587,
                    ["Security"] = posted.SmtpSecurity.ToString(),
                    ["Username"] = posted.SmtpUsername?.Trim() ?? "",
                    ["Password"] = password ?? "",
                    ["FromAddress"] = posted.FromAddress?.Trim() ?? "",
                    ["FromName"] = string.IsNullOrWhiteSpace(posted.FromName) ? "Galaxy Music Dataset" : posted.FromName.Trim()
                }
            }
        };

        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(_path, json, cancellationToken);
        if (configuration is IConfigurationRoot root)
        {
            root.Reload();
        }
    }
}
