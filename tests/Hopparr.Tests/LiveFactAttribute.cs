using Xunit;

namespace Hopparr.Tests;

/// <summary>Needs a real service in a throwaway container, and is skipped without it.</summary>
public sealed class LiveFactAttribute : FactAttribute
{
    /// <param name="variable">Set by the script.</param>
    /// <param name="script">Starts the containers and the test.</param>
    public LiveFactAttribute(string variable, string script)
    {
        if (Environment.GetEnvironmentVariable(variable) is null)
            Skip = $"{variable} is not set; run {script}";
    }
}
