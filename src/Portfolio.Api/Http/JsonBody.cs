using System.Net.Http.Headers;
using System.Text.Json;

namespace Portfolio.Api.Http;

public enum JsonBodyStatus
{
    /// <summary>Parsed. <see cref="JsonBodyResult{T}.Value"/> is null only for a body of
    /// the JSON literal <c>null</c>.</summary>
    Read,

    /// <summary>Not valid JSON for the target type, including an empty body.</summary>
    Malformed,

    /// <summary>Over the limit, by the declared length or by the bytes actually sent.</summary>
    TooLarge
}

/// <summary>The outcome of reading a request body. Expected failures are values here,
/// not exceptions, so the function only maps them to status codes.</summary>
public sealed record JsonBodyResult<T>(JsonBodyStatus Status, T? Value) where T : class;

/// <summary>
/// Reads a JSON request body without ever reading more than one byte past the
/// limit. Takes a plain <see cref="Stream"/> rather than an HttpRequest, so it can be
/// tested without the Functions host.
/// </summary>
public static class JsonBody
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// True when the declared content type is application/json, with or without
    /// parameters such as the charset browsers add. Parsed as a media type rather than
    /// matched as a prefix, which let application/jsonx and application/json-seq through.
    /// </summary>
    public static bool IsJsonContentType(string? contentType) =>
        MediaTypeHeaderValue.TryParse(contentType, out var mediaType) &&
        string.Equals(mediaType.MediaType, "application/json", StringComparison.OrdinalIgnoreCase);

    public static async Task<JsonBodyResult<T>> ReadAsync<T>(
        Stream body,
        long? declaredLength,
        long limit,
        CancellationToken cancellationToken) where T : class
    {
        ArgumentNullException.ThrowIfNull(body);

        // Rejected on the declared length before a byte is read.
        if (declaredLength > limit)
        {
            return new(JsonBodyStatus.TooLarge, null);
        }

        // And bounded again while reading, since the caller supplies the declared
        // length: it can be wrong, or missing for a chunked body. Static Web Apps
        // currently refuses chunked requests before they reach the function, so in
        // production this is the backstop rather than the check that fires.
        using var limited = new LimitedStream(body, limit);

        try
        {
            var value = await JsonSerializer.DeserializeAsync<T>(limited, Options, cancellationToken);
            return new(JsonBodyStatus.Read, value);
        }
        catch (JsonException)
        {
            return new(JsonBodyStatus.Malformed, null);
        }
        catch (LimitExceededException)
        {
            return new(JsonBodyStatus.TooLarge, null);
        }
    }

    /// <summary>
    /// Thrown only by <see cref="LimitedStream"/>, so catching it cannot mistake some
    /// other failure inside the serializer for an oversized body.
    /// </summary>
    internal sealed class LimitExceededException : Exception
    {
        public LimitExceededException()
            : base("Request body exceeded the permitted size.")
        {
        }
    }

    /// <summary>
    /// Read-only wrapper that throws once more than <paramref name="limit"/> bytes
    /// have been read, so deserialising a hostile body stops early rather than
    /// buffering it all.
    ///
    /// Each read is also cut down to what is still allowed, plus one byte to detect
    /// the overrun. The serializer asks for a whole buffer at a time (16 KB, more as
    /// it grows for a long string), so checking only after the read let a single
    /// read go that far past the limit.
    ///
    /// Internal rather than private so the tests can call each read overload directly:
    /// the serializer only ever uses the Memory one, and the others must be bounded too.
    /// </summary>
    internal sealed class LimitedStream(Stream inner, long limit) : Stream
    {
        private long _read;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _read;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            Track(inner.Read(buffer, offset, Allowed(count)));

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Track(await inner.ReadAsync(buffer[..Allowed(buffer.Length)], cancellationToken));

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Track(await inner.ReadAsync(buffer.AsMemory(offset, Allowed(count)), cancellationToken));

        // Never zero: _read cannot pass the limit without Track throwing, so at least
        // one byte is always allowed, and a stream asked for zero would report the
        // end of the body instead of its overrun.
        private int Allowed(int requested) => (int)Math.Min(requested, limit - _read + 1);

        private int Track(int bytesRead)
        {
            _read += bytesRead;

            if (_read > limit)
            {
                throw new LimitExceededException();
            }

            return bytesRead;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
