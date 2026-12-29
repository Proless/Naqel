namespace Naqel.Application;

/// <summary>Names every system takes, for a file or folder called by what may be anything.</summary>
internal static class SafeNames
{
    private const string Refused = "<>:\"/\\|?*";

    /// <summary><paramref name="name"/> without what one of the systems refuses in one; <c>_</c> where nothing of it is left.</summary>
    public static string Of(string name)
    {
        var safe = string.Concat(name.Select(each => char.IsControl(each) || Refused.Contains(each, StringComparison.Ordinal) ? '_' : each)).Trim().TrimEnd('.', ' ');
        return safe.Length > 0 ? safe : "_";
    }
}
