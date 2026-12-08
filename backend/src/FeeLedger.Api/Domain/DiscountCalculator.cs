namespace FeeLedger.Api.Domain;

public sealed record CourseFeeLine(long CourseId, string CourseName, long Fee, long Discount, long Payable);

public sealed record FeeBreakdown(
    IReadOnlyList<CourseFeeLine> Lines,
    long TotalFee,
    long TotalDiscount,
    long TotalPayable);

/// <summary>
/// All money is whole taka, so every calculation here is integer arithmetic.
/// A percentage with at most two decimals is held as basis points (15.25% = 1525),
/// which keeps the maths exact - no float or decimal rounding surprises.
/// </summary>
public static class DiscountCalculator
{
    private const int BasisPointsPerWhole = 10_000;

    /// <summary>
    /// Converts a percentage to basis points. Fails when the value is outside 0-100
    /// or carries more than two decimal places.
    /// </summary>
    public static bool TryToBasisPoints(decimal percent, out int basisPoints)
    {
        basisPoints = 0;
        if (percent < 0m || percent > 100m)
        {
            return false;
        }

        var scaled = percent * 100m;
        if (scaled != decimal.Truncate(scaled))
        {
            return false;
        }

        basisPoints = (int)scaled;
        return true;
    }

    /// <summary>
    /// total discount = total fee x percent / 100, rounded to whole taka with an exact
    /// half going up (87.5 becomes 88).
    /// </summary>
    public static long TotalDiscount(long totalFee, int basisPoints)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(totalFee);
        ArgumentOutOfRangeException.ThrowIfNegative(basisPoints);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(basisPoints, BasisPointsPerWhole);

        // Adding half of the divisor before an integer division is round-half-up for non-negative values.
        return ((totalFee * basisPoints) + (BasisPointsPerWhole / 2)) / BasisPointsPerWhole;
    }

    /// <summary>
    /// Works out the fee, discount and payable of every course.
    ///
    /// The brief defines the discount on the TOTAL fee. Rounding each course on its own could
    /// make the lines add up to a different figure, so the total is calculated first and then
    /// shared between the courses with the largest-remainder method: every course gets the
    /// floor of its exact share, and the taka still left over go one each to the courses that
    /// lost the biggest fraction. The lines therefore always add up to the total.
    /// </summary>
    public static FeeBreakdown Calculate(IReadOnlyList<(long CourseId, string CourseName, long Fee)> courses, int basisPoints)
    {
        ArgumentNullException.ThrowIfNull(courses);

        var totalFee = courses.Sum(c => c.Fee);
        var totalDiscount = TotalDiscount(totalFee, basisPoints);

        var discounts = new long[courses.Count];
        var remainders = new long[courses.Count];
        long allocated = 0;

        for (var i = 0; i < courses.Count; i++)
        {
            var exactTimesTenThousand = courses[i].Fee * basisPoints;
            discounts[i] = exactTimesTenThousand / BasisPointsPerWhole;
            remainders[i] = exactTimesTenThousand % BasisPointsPerWhole;
            allocated += discounts[i];
        }

        var leftover = totalDiscount - allocated;
        if (leftover > 0)
        {
            // Biggest lost fraction first; the original course order breaks ties so the result is deterministic.
            var order = Enumerable.Range(0, courses.Count)
                .OrderByDescending(i => remainders[i])
                .ThenBy(i => i);

            foreach (var i in order)
            {
                if (leftover == 0)
                {
                    break;
                }

                discounts[i]++;
                leftover--;
            }
        }

        var lines = new List<CourseFeeLine>(courses.Count);
        for (var i = 0; i < courses.Count; i++)
        {
            var (courseId, courseName, fee) = courses[i];
            lines.Add(new CourseFeeLine(courseId, courseName, fee, discounts[i], fee - discounts[i]));
        }

        return new FeeBreakdown(lines, totalFee, totalDiscount, totalFee - totalDiscount);
    }
}
