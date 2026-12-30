using System.Text.Json;
using GeoLab.Simulation.Core;

namespace GeoLab.Simulation.Tests;

public class DateTests
{
    /// <summary>.NET's calendar covers years 1 to 9999, so every day there can be checked against it.</summary>
    [Fact]
    public void EveryDaySinceYearOneMatchesTheStandardCalendar()
    {
        var expected = new DateTime(1, 1, 1);
        var actual = new SimDate(1, 1, 1);
        for (int day = 0; day < 3_652_058; day++)
        {
            if ((expected.Year, expected.Month, expected.Day) != (actual.Year, actual.Month, actual.Day)) Assert.Fail($"{actual} should be {expected:yyyy-MM-dd}.");
            expected = expected.AddDays(1);
            actual = actual.AddHours(24);
        }
    }

    [Fact]
    public void DaysBeforeYearOneFollowEachOther()
    {
        var date = new SimDate(SimDate.FirstYear, 1, 1);
        int year = SimDate.FirstYear, month = 1, day = 1;
        while (year < 2)
        {
            if ((year, month, day) != (date.Year, date.Month, date.Day)) Assert.Fail($"{date} should be {year}-{month}-{day}.");
            if (date != new SimDate(year, month, day)) Assert.Fail($"{date} does not match its own parts.");
            if (++day > SimDate.DaysInMonth(year, month))
            {
                day = 1;
                if (++month > 12) (month, year) = (1, year + 1);
            }
            date = date.AddHours(24);
        }
    }

    [Theory]
    [InlineData("1985-05-01T04:00", "1 May 1985", "01 May, 04:00")]
    [InlineData("1985-05-01T04:00:00", "1 May 1985", "01 May, 04:00")]
    [InlineData("-0479-08-27", "27 Aug 480 BC", "27 Aug, 00:00")]
    [InlineData("0000-12-31T23:00", "31 Dec 1 BC", "31 Dec, 23:00")]
    [InlineData("0378-08-09T06:00", "9 Aug AD 378", "09 Aug, 06:00")]
    [InlineData("-9998-01-01", "1 Jan 9999 BC", "01 Jan, 00:00")]
    [InlineData("9999-12-31T23:00", "31 Dec 9999", "31 Dec, 23:00")]
    [InlineData("-0004-02-29", "29 Feb 5 BC", "29 Feb, 00:00")]
    [InlineData("-9999-12-31", "", "")]
    [InlineData("-3199-02-29T00:00", "", "")]
    [InlineData("1900-02-29", "", "")]
    [InlineData("1985-13-01", "", "")]
    [InlineData("1985-05-01T24:00", "", "")]
    [InlineData("1985-05-01T04:30", "", "")]
    [InlineData("1985-05", "", "")]
    [InlineData("85-05-01", "", "")]
    [InlineData("", "", "")]
    [InlineData("1985-05-01T4T5", "", "")]
    public void DatesAreReadOrRefused(string text, string display, string brief)
    {
        if (display.Length == 0)
        {
            Assert.Throws<FormatException>(() => SimDate.Parse(text));
            return;
        }
        var date = SimDate.Parse(text);
        Assert.Equal((display, brief), (date.ToDisplay(), date.ToShortDisplay()));
        Assert.Equal(date, SimDate.Parse(date.ToString()));
        Assert.Equal(date, JsonSerializer.Deserialize<SimDate>(JsonSerializer.Serialize(date)));
    }

    [Fact]
    public void HoursCrossTheYearZeroBoundary()
    {
        var before = new SimDate(0, 12, 31, 22);
        Assert.Equal("AD 1", before.AddHours(3).ToDisplay()[6..]);
        Assert.Equal(1, before.AddHours(3).Hour);
        Assert.Equal(before, before.AddHours(50_000).AddHours(-50_000));
        Assert.Equal(3, before.AddHours(3).HoursSince(before));
        Assert.True(before.CompareTo(before.AddHours(1)) < 0);
    }

    [Fact]
    public void AScenarioCanStartBeforeYearOne()
    {
        var modern = new Simulator(TestWorlds.Duel(), 1);
        var ancient = new Simulator(TestWorlds.Duel() with { Start = new SimDate(-3199, 3, 1) }, 1);
        modern.Run(500);
        ancient.Run(500);
        Assert.Equal("21 Mar 3200 BC", ancient.World.Now.ToDisplay());
        Assert.Equal(modern.StateHash(), ancient.StateHash());
    }
}
