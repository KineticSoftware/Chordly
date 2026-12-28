using System.Net;
using NetCord.Rest;

namespace Chordly.Common;

/// <summary>
/// Sends requests to Discord like NetCord's own <see cref="RestRequestHandler"/>, but keeps a good answer in pooled memory, where that
/// one allocates a copy of it on every request. The answer is read whole before it is handed on, as there: NetCord never
/// disposes a response, and one it drops, as before a retry, would keep its connection busy.
/// </summary>
internal sealed class PooledRequestHandler : IRestRequestHandler
{
    private readonly HttpClient _http;

    /// <summary>Creates the handler.</summary>
    /// <param name="network">Sends the requests; null for a plain connection.</param>
    public PooledRequestHandler(HttpMessageHandler? network = null) => _http = new HttpClient(new AnswerReader(network ?? new HttpClientHandler()));

    /// <inheritdoc />
    public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken = default)
    {
        request.VersionPolicy = HttpVersionPolicy.RequestVersionOrHigher;

        // "Headers read" only keeps HttpClient from making its copy. The body has been read by then, within its time limit.
        return _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
    }

    /// <inheritdoc />
    public void AddDefaultHeader(string name, IEnumerable<string> values) => _http.DefaultRequestHeaders.Add(name, values);

    /// <inheritdoc />
    public void Dispose() => _http.Dispose();

    /// <summary>Reads each answer to its end. It works inside <see cref="HttpClient"/>, whose time limit so covers the body too.</summary>
    /// <param name="network">Sends the requests.</param>
    private sealed class AnswerReader(HttpMessageHandler network) : DelegatingHandler(network)
    {
        /// <inheritdoc />
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            try
            {
                var content = response.Content;
                if (!response.IsSuccessStatusCode)
                {
                    // Short and rare, and NetCord looks at its headers.
                    await content.LoadIntoBufferAsync(cancellationToken);
                    return response;
                }

                var body = await PooledStream.ReadAsync(await content.ReadAsStreamAsync(cancellationToken), content.Headers.ContentLength, cancellationToken);
                response.Content = new PooledContent(body);
                content.Dispose();
                return response;
            }
            catch (Exception ex)
            {
                response.Dispose();

                // What HttpClient makes of a connection that breaks while it reads the body.
                if (ex is IOException)
                {
                    throw new HttpRequestException((ex as HttpIOException)?.HttpRequestError ?? HttpRequestError.Unknown, "Error while copying content to a stream.", ex);
                }

                throw;
            }
        }
    }

    /// <summary>The body of a good answer. It has none of the content headers, which nobody reads then.</summary>
    /// <param name="body">The answer.</param>
    private sealed class PooledContent(PooledStream body) : HttpContent
    {
        /// <inheritdoc />
        protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult<Stream>(body);

        /// <inheritdoc />
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => body.CopyToAsync(stream);

        /// <inheritdoc />
        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        /// <inheritdoc />
        protected override void Dispose(bool disposing)
        {
            body.Dispose();
            base.Dispose(disposing);
        }
    }
}
