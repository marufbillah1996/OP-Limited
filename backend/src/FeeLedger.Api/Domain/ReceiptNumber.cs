namespace FeeLedger.Api.Domain;

/// <summary>
/// A receipt number is exactly ten digits: BBB + NNNNNNN.
///   BBB     - the branch code (101-999), so the branch is readable from the number.
///   NNNNNNN - that branch's own running serial, starting at 0000001.
/// Example: 1010000042 is the 42nd receipt of branch 101.
/// </summary>
public static class ReceiptNumber
{
    public const int MinBranchCode = 101;
    public const int MaxBranchCode = 999;
    public const long MaxSequence = 9_999_999;

    public static string Format(int branchCode, long sequence)
    {
        if (branchCode is < MinBranchCode or > MaxBranchCode)
        {
            throw new ArgumentOutOfRangeException(nameof(branchCode), branchCode, "Branch code must be three digits (101-999).");
        }

        if (sequence is < 1 or > MaxSequence)
        {
            throw new ArgumentOutOfRangeException(nameof(sequence), sequence, "Receipt serial must be between 1 and 9,999,999.");
        }

        return $"{branchCode:D3}{sequence:D7}";
    }
}
