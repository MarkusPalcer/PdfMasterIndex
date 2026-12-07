using FluentAssertions;
using FluentAssertions.Extensibility;

[assembly: AssertionEngineInitializer(typeof(AssertionInitializer), nameof(AssertionInitializer.Initialize))]

public static class AssertionInitializer
{
    public static void Initialize() => License.Accepted = true;
}