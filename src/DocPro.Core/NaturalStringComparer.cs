using System.Globalization;

namespace DocPro.Core;

/// <summary>
/// Alphanumeric sort: "p1, p2, p10", not "p1, p10, p2" (ordinal string compare gets this wrong).
/// Used for ordering scanned pages and browsed storage entries (PLAN.md §7.1, docs/entry-screen.md §2.1).
/// </summary>
public sealed class NaturalStringComparer : IComparer<string>
{
    public static readonly NaturalStringComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null)
        {
            return -1;
        }

        if (y is null)
        {
            return 1;
        }

        var i = 0;
        var j = 0;
        while (i < x.Length && j < y.Length)
        {
            var comparison = char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j])
                ? CompareDigitRuns(x, ref i, y, ref j)
                : CompareSingleChar(x, ref i, y, ref j);

            if (comparison != 0)
            {
                return comparison;
            }
        }

        return (x.Length - i) - (y.Length - j);
    }

    private static int CompareDigitRuns(string x, ref int i, string y, ref int j)
    {
        var xStart = i;
        var yStart = j;
        while (i < x.Length && char.IsAsciiDigit(x[i]))
        {
            i++;
        }

        while (j < y.Length && char.IsAsciiDigit(y[j]))
        {
            j++;
        }

        var xNumber = x.AsSpan(xStart, i - xStart).TrimStart('0');
        var yNumber = y.AsSpan(yStart, j - yStart).TrimStart('0');

        return xNumber.Length != yNumber.Length
            ? xNumber.Length - yNumber.Length
            : xNumber.CompareTo(yNumber, StringComparison.Ordinal);
    }

    private static int CompareSingleChar(string x, ref int i, string y, ref int j)
    {
        var comparison = CultureInfo.InvariantCulture.CompareInfo.Compare(
            x, i, 1, y, j, 1, CompareOptions.IgnoreCase);

        i++;
        j++;
        return comparison;
    }
}
