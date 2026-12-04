using GalaxyMusicDataset.Configuration;
using GalaxyMusicDataset.Services.Analytics;

namespace GalaxyMusicDataset.Services.Reports;

public sealed record DueReport(ReportPeriod Period, DateTimeOffset DueAt, DateTimeOffset Deadline);

/// <summary>
/// Decides which reports are due. A monthly report for the previous calendar month becomes due on the 1st
/// at the configured hour; the yearly report for the previous year becomes due on January 1st. Each stays
/// due for <see cref="EmailReportOptions.CatchUpDays"/> so a restart or SMTP outage does not lose it.
/// </summary>
public static class ReportSchedule
{
    public static ReportPeriod LastCompletedMonth(DateTimeOffset utcNow, AppTimeZone tz)
    {
        var today = tz.LocalDate(utcNow);
        var prev = new DateOnly(today.Year, today.Month, 1).AddMonths(-1);
        return ReportPeriod.Monthly(prev.Year, prev.Month, tz);
    }

    public static ReportPeriod LastCompletedYear(DateTimeOffset utcNow, AppTimeZone tz) =>
        ReportPeriod.Yearly(tz.LocalDate(utcNow).Year - 1, tz);

    public static IReadOnlyList<DueReport> Due(
        DateTimeOffset utcNow,
        AppTimeZone tz,
        EmailReportOptions options,
        Func<ReportKind, string, bool> alreadyDone)
    {
        var due = new List<DueReport>();
        if (!options.Enabled)
        {
            return due;
        }

        var catchUp = TimeSpan.FromDays(options.ResolvedCatchUpDays);
        var today = tz.LocalDate(utcNow);

        if (options.Monthly)
        {
            var period = LastCompletedMonth(utcNow, tz);
            var dueAt = DueAt(new DateOnly(today.Year, today.Month, 1), options.ResolvedSendHour, tz);
            Consider(due, period, dueAt, catchUp, utcNow, alreadyDone);
        }

        if (options.Yearly)
        {
            var period = LastCompletedYear(utcNow, tz);
            var dueAt = DueAt(new DateOnly(today.Year, 1, 1), options.ResolvedSendHour, tz);
            Consider(due, period, dueAt, catchUp, utcNow, alreadyDone);
        }

        return due;
    }

    public static DateTimeOffset NextMonthlyDue(DateTimeOffset utcNow, AppTimeZone tz, int sendHour)
    {
        var today = tz.LocalDate(utcNow);
        var thisMonth = DueAt(new DateOnly(today.Year, today.Month, 1), sendHour, tz);
        if (thisMonth > utcNow)
        {
            return thisMonth;
        }

        var next = new DateOnly(today.Year, today.Month, 1).AddMonths(1);
        return DueAt(next, sendHour, tz);
    }

    public static DateTimeOffset NextYearlyDue(DateTimeOffset utcNow, AppTimeZone tz, int sendHour)
    {
        var today = tz.LocalDate(utcNow);
        var thisYear = DueAt(new DateOnly(today.Year, 1, 1), sendHour, tz);
        return thisYear > utcNow ? thisYear : DueAt(new DateOnly(today.Year + 1, 1, 1), sendHour, tz);
    }

    private static void Consider(
        List<DueReport> due,
        ReportPeriod period,
        DateTimeOffset dueAt,
        TimeSpan catchUp,
        DateTimeOffset utcNow,
        Func<ReportKind, string, bool> alreadyDone)
    {
        if (utcNow < dueAt || utcNow >= dueAt + catchUp)
        {
            return;
        }

        if (alreadyDone(period.Kind, period.Key))
        {
            return;
        }

        due.Add(new DueReport(period, dueAt, dueAt + catchUp));
    }

    private static DateTimeOffset DueAt(DateOnly day, int hour, AppTimeZone tz)
    {
        var local = day.ToDateTime(new TimeOnly(hour, 0), DateTimeKind.Unspecified);
        if (tz.Zone.IsInvalidTime(local))
        {
            local = local.AddHours(1);
        }

        return new DateTimeOffset(local, tz.Zone.GetUtcOffset(local));
    }
}
