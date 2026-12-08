using FeeLedger.Api.Common;
using FeeLedger.Api.Domain;

namespace FeeLedger.Tests.Unit;

public class ReceiptNumberTests
{
    [Theory]
    [InlineData(101, 1, "1010000001")]
    [InlineData(101, 42, "1010000042")]
    [InlineData(999, 9_999_999, "9999999999")]
    [InlineData(250, 1_234_567, "2501234567")]
    public void Receipt_number_is_ten_digits_branch_code_then_serial(int branchCode, long sequence, string expected)
    {
        var receiptNo = ReceiptNumber.Format(branchCode, sequence);

        Assert.Equal(expected, receiptNo);
        Assert.Equal(10, receiptNo.Length);
    }

    [Theory]
    [InlineData(100, 1)]
    [InlineData(1000, 1)]
    [InlineData(101, 0)]
    [InlineData(101, 10_000_000)]
    public void Values_that_would_not_fit_ten_digits_are_refused(int branchCode, long sequence)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ReceiptNumber.Format(branchCode, sequence));
    }
}

public class BangladeshTimeTests
{
    [Fact]
    public void A_bangladesh_day_starts_at_18_00_utc_of_the_previous_day()
    {
        var (start, end) = BangladeshTime.DayRange(new DateOnly(2026, 12, 8));

        Assert.Equal(new DateTimeOffset(2026, 12, 7, 18, 0, 0, TimeSpan.Zero), start);
        Assert.Equal(new DateTimeOffset(2026, 12, 8, 18, 0, 0, TimeSpan.Zero), end);
    }

    [Theory]
    [InlineData("2026-12-07T17:59:59Z", "2026-12-07")] // 23:59:59 in Dhaka
    [InlineData("2026-12-07T18:00:00Z", "2026-12-08")] // 00:00:00 in Dhaka
    [InlineData("2026-12-08T17:59:59Z", "2026-12-08")]
    [InlineData("2026-12-31T20:00:00Z", "2027-01-01")] // new year arrives six hours early
    public void The_date_of_an_instant_is_its_dhaka_date(string instant, string expectedDate)
    {
        Assert.Equal(DateOnly.Parse(expectedDate), BangladeshTime.DateOf(DateTimeOffset.Parse(instant)));
    }

    [Fact]
    public void Zone_is_six_hours_ahead_of_utc()
    {
        Assert.Equal(TimeSpan.FromHours(6), BangladeshTime.Zone.GetUtcOffset(new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc)));
    }
}

public class BangladeshDateTimeOffsetConverterTests
{
    [Theory]
    [InlineData("2026-12-08T10:30:00+06:00", "2026-12-08T04:30:00Z")]
    [InlineData("2026-12-08T04:30:00Z", "2026-12-08T04:30:00Z")]
    [InlineData("2026-12-08T04:30:00.123Z", "2026-12-08T04:30:00.123Z")]
    [InlineData("2026-12-07T23:30:00-05:00", "2026-12-08T04:30:00Z")]
    public void A_value_with_an_offset_is_that_exact_instant(string input, string expectedUtc)
    {
        Assert.True(BangladeshDateTimeOffsetConverter.TryParse(input, out var value));
        Assert.Equal(DateTimeOffset.Parse(expectedUtc), value);
        Assert.Equal(TimeSpan.Zero, value.Offset);
    }

    [Theory]
    [InlineData("2026-12-08T10:30:00", "2026-12-08T04:30:00Z")]
    [InlineData("2026-12-08T10:30", "2026-12-08T04:30:00Z")]
    [InlineData("2026-12-08 00:15:00", "2026-12-07T18:15:00Z")]
    public void A_value_without_an_offset_is_bangladesh_wall_clock_time(string input, string expectedUtc)
    {
        Assert.True(BangladeshDateTimeOffsetConverter.TryParse(input, out var value));
        Assert.Equal(DateTimeOffset.Parse(expectedUtc), value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("yesterday")]
    [InlineData("08/12/2026")]
    [InlineData("2026-13-45T10:00:00Z")]
    public void Anything_else_is_rejected(string input)
    {
        Assert.False(BangladeshDateTimeOffsetConverter.TryParse(input, out _));
    }
}

public class TextRulesTests
{
    [Theory]
    [InlineData("01712345678", "01712345678")]
    [InlineData("+8801712345678", "01712345678")]
    [InlineData("8801712345678", "01712345678")]
    [InlineData("017-1234 5678", "01712345678")]
    public void Mobile_numbers_are_normalised_to_eleven_digits(string input, string expected)
    {
        Assert.True(TextRules.TryNormalizeMobile(input, out var mobile));
        Assert.Equal(expected, mobile);
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("0171234567")]    // 10 digits
    [InlineData("017123456789")]  // 12 digits
    [InlineData("02712345678")]   // does not start with 01
    [InlineData("0171234567a")]
    public void Invalid_mobile_numbers_are_rejected(string input)
    {
        Assert.False(TextRules.TryNormalizeMobile(input, out _));
    }

    [Fact]
    public void Names_are_trimmed_and_inner_whitespace_collapsed()
    {
        Assert.Equal("Web Development - Spring 2027", TextRules.Clean("  Web   Development -  Spring 2027 "));
        Assert.Equal(string.Empty, TextRules.Clean("   "));
        Assert.Equal(string.Empty, TextRules.Clean(null));
    }
}
