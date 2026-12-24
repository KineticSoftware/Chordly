namespace Chordly.Access;

/// <summary>Where a request to Discord goes.</summary>
internal static class RequestAddress
{
    /// <summary>The address of a request. Everything NetCord sends has one.</summary>
    /// <param name="request">The request.</param>
    /// <returns>The address.</returns>
    /// <exception cref="InvalidOperationException">The request has no address.</exception>
    public static Uri Address(this HttpRequestMessage request)
        => request.RequestUri ?? throw new InvalidOperationException("A request to Discord has no address.");
}
