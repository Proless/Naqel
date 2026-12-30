namespace Naqel.Manager;

/// <summary>
/// Why a plugin can't run here: a message the UIs word themselves, by its key, with its values by name.
/// </summary>
/// <param name="Key">The message's key, such as <c>plugins.needsLibrary</c></param>
/// <param name="Arguments">The values in it, by name</param>
public sealed record PluginProblem(string Key, IReadOnlyDictionary<string, string> Arguments)
{
    /// <summary>The messages in English, by key; plain arguments only.</summary>
    public static readonly IReadOnlyDictionary<string, string> Templates = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["plugins.otherContract"] = "Incompatible with this version of Naqel (needs plugin API {built}, supported {current})",
        ["plugins.otherNet"] = "Needs .NET {needed}. This version of Naqel has .NET {current}.",
        ["plugins.otherSystem"] = "Runs only on {system}",
        ["plugins.needsLibrary"] = "Needs {library}, which it doesn't include",
        ["plugins.missingApi"] = "Uses parts of the plugin API this version of Naqel doesn't have: {names}",
        ["plugins.folderName"] = "Its folder must be named {id}",
        ["plugins.taken"] = "{name} is already provided by {plugin}",
        ["plugins.tooSlow"] = "Didn't finish loading within {seconds} seconds",
        ["plugins.leftOut"] = "Not loaded, as Naqel failed to start twice in a row. To load it, turn it off and on again.",
        ["plugins.didntLoad"] = "Couldn't be loaded: {reason}"
    };

    /// <summary>The message in English.</summary>
    public string Message => Arguments.Aggregate(Templates[Key], (text, argument) => text.Replace($"{{{argument.Key}}}", argument.Value, StringComparison.Ordinal));

    internal static PluginProblem Of(string key, params (string Name, string Value)[] arguments) =>
        new(key, arguments.ToDictionary(argument => argument.Name, argument => argument.Value, StringComparer.Ordinal));
}

/// <summary>
/// A plugin can't run here, and why, so it isn't installed or loaded.
/// </summary>
public sealed class PluginProblemException : Exception
{
    /// <summary>The exception, for a problem.</summary>
    public PluginProblemException(PluginProblem problem, Exception? innerException = null) : base(problem?.Message, innerException) =>
        Problem = problem ?? throw new ArgumentNullException(nameof(problem));

    /// <summary>The exception, for a reason only in English.</summary>
    public PluginProblemException(string message) : this(message, null)
    {
    }

    /// <summary>The exception, for a reason only in English, and what caused it.</summary>
    public PluginProblemException(string message, Exception? innerException) : this(PluginProblem.Of("plugins.didntLoad", ("reason", message)), innerException)
    {
    }

    /// <summary>The exception, without a reason.</summary>
    public PluginProblemException() : this("")
    {
    }

    /// <summary>Why it can't run.</summary>
    public PluginProblem Problem { get; }
}
