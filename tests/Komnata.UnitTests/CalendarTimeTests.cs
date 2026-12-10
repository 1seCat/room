using Komnata.Domain;
using Xunit;

namespace Komnata.UnitTests;

public sealed class CalendarTimeTests
{
    private static readonly TimeZoneInfo Moscow = RequireZone("Europe/Moscow");
    private static readonly TimeZoneInfo NewYork = RequireZone("America/New_York");

    [Theory]
    [InlineData("Europe/Moscow", true)]
    [InlineData("America/New_York", true)]
    [InlineData("UTC", true)]
    [InlineData("Asia/Kathmandu", true)]
    [InlineData("Mars/Olympus", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void TryResolveZone_ChecksIanaIdentifiers(string? timeZoneId, bool expected)
    {
        Assert.Equal(expected, CalendarTime.TryResolveZone(timeZoneId, out _));
    }

    [Fact]
    public void Resolve_ConvertsLocalTimeToUtcUsingZone()
    {
        var resolution = CalendarTime.Resolve(new DateTime(2026, 12, 1, 15, 30, 0), Moscow);

        Assert.Equal(new DateTime(2026, 12, 1, 12, 30, 0, DateTimeKind.Utc), resolution.UtcDateTime);
        Assert.Equal(DateTimeKind.Utc, resolution.UtcDateTime.Kind);
        Assert.Equal(TimeSpan.FromHours(3), resolution.UtcOffset);
        Assert.False(resolution.IsAmbiguous);
    }

    [Fact]
    public void Resolve_RejectsLocalTimeThatDoesNotExist()
    {
        // 8 марта 2026 в 02:00 часы в Нью-Йорке переводят на час вперёд: 02:30 не существует.
        var exception = Assert.Throws<InvalidInputException>(
            () => CalendarTime.Resolve(new DateTime(2026, 3, 8, 2, 30, 0), NewYork));

        Assert.Equal("localDateTime", Assert.Single(exception.Errors).Key);
    }

    [Fact]
    public void Resolve_ForAmbiguousTimeChoosesLaterInstant()
    {
        // 1 ноября 2026 в 02:00 часы переводят на час назад: 01:30 существует дважды (UTC-4 и UTC-5).
        var resolution = CalendarTime.Resolve(new DateTime(2026, 11, 1, 1, 30, 0), NewYork);

        Assert.True(resolution.IsAmbiguous);
        Assert.Equal(new DateTime(2026, 11, 1, 6, 30, 0, DateTimeKind.Utc), resolution.UtcDateTime);
        Assert.Equal(TimeSpan.FromHours(-5), resolution.UtcOffset);
    }

    [Fact]
    public void Resolve_RejectsDatesOutsideSupportedRange()
    {
        Assert.Throws<InvalidInputException>(() => CalendarTime.Resolve(new DateTime(1899, 12, 31, 23, 59, 0), Moscow));
    }

    [Fact]
    public void GetLocalDate_TakesZoneOffsetIntoAccount()
    {
        var utc = new DateTime(2026, 12, 1, 23, 30, 0, DateTimeKind.Utc);

        Assert.Equal(new DateOnly(2026, 12, 2), CalendarTime.GetLocalDate(utc, Moscow));
        Assert.Equal(new DateOnly(2026, 12, 1), CalendarTime.GetLocalDate(utc, TimeZoneInfo.Utc));
        Assert.Equal(new DateOnly(2026, 12, 1), CalendarTime.GetLocalDate(utc, NewYork));
    }

    [Fact]
    public void GroupByLocalDate_SplitsRecordsByLocalDay()
    {
        var first = new DateTime(2026, 12, 1, 20, 0, 0, DateTimeKind.Utc);
        var lateEvening = new DateTime(2026, 12, 1, 23, 30, 0, DateTimeKind.Utc);
        var nextMorning = new DateTime(2026, 12, 2, 8, 0, 0, DateTimeKind.Utc);
        var records = new[] { first, lateEvening, nextMorning };

        var byMoscow = CalendarTime.GroupByLocalDate(records, utc => utc, Moscow);
        var byUtc = CalendarTime.GroupByLocalDate(records, utc => utc, TimeZoneInfo.Utc);

        Assert.Equal(new[] { new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 2) }, byMoscow.Keys.ToArray());
        Assert.Equal(new[] { first }, byMoscow[new DateOnly(2026, 12, 1)]);
        Assert.Equal(new[] { lateEvening, nextMorning }, byMoscow[new DateOnly(2026, 12, 2)]);

        Assert.Equal(new[] { first, lateEvening }, byUtc[new DateOnly(2026, 12, 1)]);
        Assert.Equal(new[] { nextMorning }, byUtc[new DateOnly(2026, 12, 2)]);
    }

    [Fact]
    public void ToLocal_RoundTripsWithResolve()
    {
        var local = new DateTime(2026, 6, 15, 9, 45, 0);
        var resolution = CalendarTime.Resolve(local, NewYork);

        Assert.Equal(local, CalendarTime.ToLocal(resolution.UtcDateTime, NewYork));
    }

    private static TimeZoneInfo RequireZone(string id)
    {
        return TimeZoneInfo.FindSystemTimeZoneById(id);
    }
}
