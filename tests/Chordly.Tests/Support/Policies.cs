using Chordly.Access;
using Chordly.Hosting.Settings;

namespace Chordly.Tests.Support;

/// <summary>Access limits for tests.</summary>
internal static class Policies
{
    /// <summary>Nothing limited.</summary>
    public static AccessPolicy Open { get; } = From(new ChordlyOptions());

    /// <summary>The limits a set of settings gives; fails the test when they are not valid.</summary>
    /// <param name="options">The settings.</param>
    /// <returns>The limits.</returns>
    public static AccessPolicy From(ChordlyOptions options)
        => AccessPolicy.TryCreate(options, out var policy, out var problem) ? policy! : throw new InvalidOperationException(problem);
}
