using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GeoLab.Simulation.Core;

/// <summary>
/// A date and hour in any era. .NET's own dates begin in the year 1, but written history begins
/// about 3,200 years earlier. Uses the Gregorian calendar throughout, extended backwards, with
/// astronomical years: year 0 is 1 BC and year -479 is 480 BC.
/// </summary>
[JsonConverter(typeof(JsonForm))]
public readonly record struct SimDate : IComparable<SimDate>
{
    public const int FirstYear = -9998, LastYear = 9999;
    private static readonly string[] Months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    /// <summary>Hours since the start of 1 March of year 0.</summary>
    private readonly long _hours;

    private SimDate(long hours) => _hours = hours;

    public SimDate(int year, int month, int day, int hour = 0)
    {
        if (year is < FirstYear or > LastYear) throw new ArgumentOutOfRangeException(nameof(year), $"Years run from {FirstYear} to {LastYear}.");
        if (month is < 1 or > 12) throw new ArgumentOutOfRangeException(nameof(month), "There are twelve months.");
        if (day < 1 || day > DaysInMonth(year, month)) throw new ArgumentOutOfRangeException(nameof(day), $"{Months[month - 1]} of year {year} has {DaysInMonth(year, month)} days.");
        if (hour is < 0 or > 23) throw new ArgumentOutOfRangeException(nameof(hour), "Hours run from 0 to 23.");
        // Counting years from March puts the leap day last, so month lengths follow one formula.
        long y = month <= 2 ? year - 1 : year;
        long era = Math.DivRem(y >= 0 ? y : y - 399, 400).Quotient;
        long yearOfEra = y - era * 400;
        long dayOfYear = (153 * (month > 2 ? month - 3 : month + 9) + 2) / 5 + day - 1;
        long days = era * 146_097 + yearOfEra * 365 + yearOfEra / 4 - yearOfEra / 100 + dayOfYear;
        _hours = days * 24 + hour;
    }

    public static int DaysInMonth(int year, int month) =>
        month == 2 ? (year % 4 == 0 && year % 100 != 0 || year % 400 == 0 ? 29 : 28) : month is 4 or 6 or 9 or 11 ? 30 : 31;

    public SimDate AddHours(long hours) => new(_hours + hours);
    public long HoursSince(SimDate earlier) => _hours - earlier._hours;
    public int CompareTo(SimDate other) => _hours.CompareTo(other._hours);

    public int Year => Split().Year;
    public int Month => Split().Month;
    public int Day => Split().Day;
    public int Hour => (int)(_hours - FloorDiv(_hours, 24) * 24);

    private (int Year, int Month, int Day) Split()
    {
        long days = FloorDiv(_hours, 24);
        long era = FloorDiv(days, 146_097);
        long dayOfEra = days - era * 146_097;
        long yearOfEra = (dayOfEra - dayOfEra / 1460 + dayOfEra / 36_524 - dayOfEra / 146_096) / 365;
        long dayOfYear = dayOfEra - (365 * yearOfEra + yearOfEra / 4 - yearOfEra / 100);
        long shifted = (5 * dayOfYear + 2) / 153;
        int month = (int)(shifted < 10 ? shifted + 3 : shifted - 9);
        return ((int)(yearOfEra + era * 400 + (month <= 2 ? 1 : 0)), month, (int)(dayOfYear - (153 * shifted + 2) / 5 + 1));
    }

    private static long FloorDiv(long a, long b) => a >= 0 ? a / b : -((-a + b - 1) / b);

    /// <summary>For readers, such as "27 Aug 480 BC", "9 Aug AD 378" or "18 May 2000".</summary>
    public string ToDisplay()
    {
        var (year, month, day) = Split();
        string era = year <= 0 ? $"{1 - year} BC" : year < 1000 ? $"AD {year}" : year.ToString(CultureInfo.InvariantCulture);
        return $"{day} {Months[month - 1]} {era}";
    }

    /// <summary>Day, month and hour, for lists where the year is clear.</summary>
    public string ToShortDisplay()
    {
        var (_, month, day) = Split();
        return $"{day:00} {Months[month - 1]}, {Hour:00}:00";
    }

    /// <summary>The form used in files, such as "-0479-08-27T06:00".</summary>
    public override string ToString()
    {
        var (year, month, day) = Split();
        return string.Create(CultureInfo.InvariantCulture, $"{(year < 0 ? "-" : "")}{Math.Abs(year):0000}-{month:00}-{day:00}T{Hour:00}:00");
    }

    public static SimDate Parse(string text)
    {
        const string help = "Write dates as year-month-dayThour:00, such as 1985-05-01T04:00. Years before 1 are negative: -0479 is 480 BC.";
        bool negative = text.StartsWith('-');
        string[] halves = (negative ? text[1..] : text).Split('T');
        string[] date = halves[0].Split('-'), time = halves.Length == 2 ? halves[1].Split(':') : ["0"];
        var parts = new int[date.Length + time.Length];
        bool ok = halves.Length <= 2 && date.Length == 3 && date[0].Length == 4 && time.Length <= 3;
        for (int i = 0; ok && i < parts.Length; i++)
        {
            ok = int.TryParse(i < 3 ? date[i] : time[i - 3], NumberStyles.None, CultureInfo.InvariantCulture, out parts[i]) && (i < 4 || parts[i] == 0);
        }
        if (!ok) throw new FormatException($"'{text}' is not a date. {help}");
        try
        {
            return new SimDate(negative ? -parts[0] : parts[0], parts[1], parts[2], parts[3]);
        }
        catch (ArgumentOutOfRangeException e)
        {
            throw new FormatException($"'{text}' is not a real date. {e.Message.Split('\n', '(')[0].Trim()}");
        }
    }

    private sealed class JsonForm : JsonConverter<SimDate>
    {
        public override SimDate Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.String) throw new JsonException("A date must be text.");
            try
            {
                return Parse(reader.GetString()!);
            }
            catch (FormatException e)
            {
                throw new JsonException(e.Message);
            }
        }

        public override void Write(Utf8JsonWriter writer, SimDate value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
    }
}
