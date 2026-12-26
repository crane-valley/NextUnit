namespace NextUnit.Shared;

/// <summary>
/// The key is public UID text. Keep separators used by the execution hosts out of it.
/// </summary>
internal static class TestDataKey
{
    public static bool IsValid(string? key)
    {
        if (key is null || key.Length is < 1 or > 64)
        {
            return false;
        }

        foreach (var c in key)
        {
            if (c is not (>= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_'))
            {
                return false;
            }
        }

        return true;
    }
}
