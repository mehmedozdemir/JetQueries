using System.Globalization;
using JetQueries.Presentation.ViewModels;

namespace JetQueries.Presentation.Tests;

/// <summary>Dates and times look the same on every screen: the user's format, "today" and "yesterday" when recent.</summary>
public sealed class DisplayTimeTests
{
    public DisplayTimeTests()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("tr");
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
    }

    [Fact]
    public void Recent_runs_say_today_and_yesterday_older_ones_the_date()
    {
        var now = new DateTimeOffset(2026, 11, 26, 15, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 11, 26)));
        Assert.Equal("Bugün 09:05", DisplayTime.When(now.AddHours(-5).AddMinutes(-55), now));
        Assert.Equal("Dün 21:28", DisplayTime.When(new DateTimeOffset(2026, 11, 25, 21, 28, 0, now.Offset), now));
        Assert.Equal("10.11.2026 22:00", DisplayTime.When(new DateTimeOffset(2026, 11, 10, 22, 0, 0, now.Offset), now));
    }

    [Fact]
    public void A_providers_dates_are_shown_in_the_users_format()
    {
        Assert.Equal("Cards (—), Sales (10.11.2026 22:00)", DisplayTime.LocalDates("Cards (—), Sales (2026-11-10 22:00)"));
        Assert.Equal("Archive: 25.11.2026", DisplayTime.LocalDates("Archive: 2026-11-25"));

        // Not a date, or more than a date: left alone.
        Assert.Equal("TORN_PAGE_DETECTION", DisplayTime.LocalDates("TORN_PAGE_DETECTION"));
        Assert.Equal("2026-11-25 08:00:15", DisplayTime.LocalDates("2026-11-25 08:00:15"));
        Assert.Equal("12345-11-25", DisplayTime.LocalDates("12345-11-25"));
        Assert.Null(DisplayTime.LocalDates(null));
    }
}
