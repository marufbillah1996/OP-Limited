using FeeLedger.Api.Domain;

namespace FeeLedger.Tests.Unit;

public class DiscountCalculatorTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(15, 1500)]
    [InlineData(12.5, 1250)]
    [InlineData(33.33, 3333)]
    [InlineData(100, 10000)]
    public void Percent_with_up_to_two_decimals_is_accepted(decimal percent, int expectedBasisPoints)
    {
        Assert.True(DiscountCalculator.TryToBasisPoints(percent, out var basisPoints));
        Assert.Equal(expectedBasisPoints, basisPoints);
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(100.01)]
    [InlineData(150)]
    [InlineData(12.345)]
    [InlineData(0.001)]
    public void Percent_out_of_range_or_with_three_decimals_is_rejected(decimal percent)
    {
        Assert.False(DiscountCalculator.TryToBasisPoints(percent, out _));
    }

    [Theory]
    // total fee, basis points, expected discount
    [InlineData(875, 1000, 88)]      // 87.5  -> 88  (the example in the brief: exactly .5 goes up)
    [InlineData(874, 1000, 87)]      // 87.4  -> 87
    [InlineData(876, 1000, 88)]      // 87.6  -> 88
    [InlineData(1, 5000, 1)]         // 0.5   -> 1
    [InlineData(1, 4999, 0)]         // 0.4999 -> 0
    [InlineData(3, 5000, 2)]         // 1.5   -> 2
    [InlineData(30000, 1500, 4500)]  // exact, no rounding
    [InlineData(10000, 3333, 3333)]  // 3333.0
    [InlineData(999, 3333, 333)]     // 332.9667 -> 333
    [InlineData(12345, 0, 0)]
    [InlineData(12345, 10000, 12345)]
    public void Total_discount_rounds_half_up_to_whole_taka(long totalFee, int basisPoints, long expected)
    {
        Assert.Equal(expected, DiscountCalculator.TotalDiscount(totalFee, basisPoints));
    }

    [Fact]
    public void Course_lines_add_up_to_the_rounded_total()
    {
        // 500 + 250 + 125 = 875; 10% = 87.5 -> 88.
        // Exact shares are 50, 25 and 12.5: floors give 87, the missing taka goes to the course that lost .5.
        var result = DiscountCalculator.Calculate([(1, "A", 500), (2, "B", 250), (3, "C", 125)], 1000);

        Assert.Equal(875, result.TotalFee);
        Assert.Equal(88, result.TotalDiscount);
        Assert.Equal(787, result.TotalPayable);
        Assert.Equal([50L, 25L, 13L], result.Lines.Select(l => l.Discount));
        Assert.Equal([450L, 225L, 112L], result.Lines.Select(l => l.Payable));
    }

    [Fact]
    public void Leftover_taka_go_to_the_largest_fractions_first_then_by_course_order()
    {
        // Three courses of 333 at 33.33%: each exact share is 110.9889, total 332.9667 -> 333.
        // Floors give 330, so all three get one more taka.
        var equal = DiscountCalculator.Calculate([(1, "A", 333), (2, "B", 333), (3, "C", 333)], 3333);
        Assert.Equal([111L, 111L, 111L], equal.Lines.Select(l => l.Discount));

        // 10 + 10 + 10 at 15%: each share is exactly 1.5, total 4.5 -> 5. Floors give 3, two taka left over;
        // every fraction ties, so the first two courses get them.
        var tie = DiscountCalculator.Calculate([(1, "A", 10), (2, "B", 10), (3, "C", 10)], 1500);
        Assert.Equal(5, tie.TotalDiscount);
        Assert.Equal([2L, 2L, 1L], tie.Lines.Select(l => l.Discount));
    }

    [Fact]
    public void Zero_and_full_discount_are_exact()
    {
        var none = DiscountCalculator.Calculate([(1, "A", 12000), (2, "B", 8000)], 0);
        Assert.Equal(0, none.TotalDiscount);
        Assert.Equal(20000, none.TotalPayable);

        var full = DiscountCalculator.Calculate([(1, "A", 12000), (2, "B", 8000)], 10000);
        Assert.Equal(20000, full.TotalDiscount);
        Assert.Equal(0, full.TotalPayable);
        Assert.All(full.Lines, l => Assert.Equal(0, l.Payable));
    }

    [Fact]
    public void Invariants_hold_for_many_random_inputs()
    {
        var random = new Random(20261208);
        for (var run = 0; run < 5000; run++)
        {
            var courses = Enumerable.Range(1, random.Next(1, 9))
                .Select(i => ((long)i, $"C{i}", (long)random.Next(1, 200_000)))
                .ToList();
            var basisPoints = random.Next(0, 10_001);

            var result = DiscountCalculator.Calculate(courses, basisPoints);

            // The total follows the rule in the brief ...
            var exact = result.TotalFee * (decimal)basisPoints / 10_000m;
            Assert.Equal((long)Math.Round(exact, 0, MidpointRounding.AwayFromZero), result.TotalDiscount);

            // ... and the per-course lines always add up to it, without ever leaving a course negative.
            Assert.Equal(result.TotalDiscount, result.Lines.Sum(l => l.Discount));
            Assert.Equal(result.TotalPayable, result.Lines.Sum(l => l.Payable));
            Assert.All(result.Lines, l =>
            {
                Assert.InRange(l.Discount, 0, l.Fee);
                Assert.Equal(l.Fee - l.Discount, l.Payable);
            });
        }
    }
}
