namespace QueueMonitor;

public static class StringExtensions
{
    public static int ToIntOrDefault(this string? str, int defaultValue = 0)
    {
        if (int.TryParse(str, out int result))
        {
            return result;
        }
        return defaultValue;
    }
}