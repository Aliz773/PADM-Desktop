using System.Globalization;

namespace Padm.Core.Utils;

public static class Format
{
    // LRM keeps Latin numbers, units and separators in the right order when
    // the surrounding text is right-to-left (Persian).
    private const string LtrMark = "\u200E";

    public static string Bytes(long bytes) => Ltr(BytesCore(bytes));

    public static string Speed(double bytesPerSecond) =>
        bytesPerSecond <= 0 ? "—" : Ltr(BytesCore((long)bytesPerSecond) + "/s");

    public static string Eta(long seconds) => Ltr(EtaCore(seconds));

    public static string Date(DateTimeOffset value) =>
        Ltr(value.ToLocalTime().ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture));

    public static string Percent(double value) =>
        Ltr((value * 100).ToString("0", CultureInfo.InvariantCulture) + "%");

    private static string Ltr(string value) => LtrMark + value + LtrMark;

    private static string BytesCore(long bytes)
    {
        if (bytes < 0)
        {
            return "—";
        }

        if (bytes < 1024)
        {
            return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        }

        double value = bytes;
        string[] units = { "KB", "MB", "GB", "TB" };
        var unit = -1;
        do
        {
            value /= 1024;
            unit++;
        } while (value >= 1024 && unit < units.Length - 1);

        return value.ToString(value >= 100 ? "0" : "0.#", CultureInfo.InvariantCulture) + " " + units[unit];
    }

    private static string EtaCore(long seconds)
    {
        if (seconds <= 0)
        {
            return "—";
        }

        var time = TimeSpan.FromSeconds(seconds);
        if (time.TotalHours >= 1)
        {
            return $"{(int)time.TotalHours}h {time.Minutes:00}m";
        }

        if (time.TotalMinutes >= 1)
        {
            return $"{time.Minutes}m {time.Seconds:00}s";
        }

        return $"{Math.Max(1, time.Seconds)}s";
    }
}
