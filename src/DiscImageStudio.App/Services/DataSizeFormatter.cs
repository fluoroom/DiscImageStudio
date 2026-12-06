using System.Globalization;

namespace DiscImageStudio.Services;

/// <summary>Binary size text for the design-page data estimate. Public units (MiB/GiB) are
/// kept identical to the rest of the application.</summary>
internal static class DataSizeFormatter
{
    private static readonly string[] Units = ["B", "KiB", "MiB", "GiB", "TiB"];

    internal static string Format(long bytes)
    {
        if (bytes < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bytes));
        }

        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0
            ? bytes.ToString(CultureInfo.CurrentCulture) + " " + Units[unit]
            : value.ToString("0.##", CultureInfo.CurrentCulture) + " " + Units[unit];
    }
}
