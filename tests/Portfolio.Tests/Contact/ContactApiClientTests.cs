using System.Net;
using System.Text;
using System.Text.Json;
using Portfolio.Client.Services;
using Portfolio.Shared.Contact;

namespace Portfolio.Tests.Contact;

/// <summary>
/// The client turns every response into a result the form can render. A wrong
/// mapping fails quietly: the form shows nothing, or the wrong thing.
/// </summary>
public class ContactApiClientTests
{
    /// <summary>How the API reads a body (JsonBody): web defaults, property names in any case.</summary>
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private static readonly ContactRequest Request = new()
    {
        Name = "Ada Lovelace",
        Email = "ada@example.com",
        Message = "Hello, I would like to talk about a role."
    };

    [Fact]
    public async Task Success_IsSent()
    {
        var result = await SendAsync(HttpStatusCode.OK, """{"message":"Thanks"}""");

        Assert.Equal(ContactSendStatus.Sent, result.Status);
    }

    [Fact]
    public async Task BadRequestWithFieldErrors_IsInvalidAndCarriesThem()
    {
        var result = await SendAsync(
            HttpStatusCode.BadRequest,
            """{"errors":[{"field":"Email","message":"That doesn't look like an email address."}]}""");

        Assert.Equal(ContactSendStatus.Invalid, result.Status);
        var error = Assert.Single(result.Errors);
        Assert.Equal(nameof(ContactRequest.Email), error.Field);
    }

    [Theory]
    [InlineData("""{"message":"Request body was not valid JSON."}""")]
    [InlineData("""{"errors":[]}""")]
    [InlineData("""{"errors":null}""")]
    [InlineData("""{"errors":[null]}""")]
    [InlineData("""{"errors":[null,null]}""")]
    public async Task BadRequestWithoutFieldErrors_IsFailed(string body)
    {
        // Invalid with nothing to show beside a field left the form blank.
        var result = await SendAsync(HttpStatusCode.BadRequest, body);

        Assert.Equal(ContactSendStatus.Failed, result.Status);
    }

    [Fact]
    public async Task BadRequestWithNullAmongFieldErrors_CarriesOnlyTheRealOnes()
    {
        // The form reads each error's field; a null one threw while rendering (#120).
        var result = await SendAsync(
            HttpStatusCode.BadRequest,
            """{"errors":[null,{"field":"Email","message":"That doesn't look like an email address."}]}""");

        Assert.Equal(ContactSendStatus.Invalid, result.Status);
        var error = Assert.Single(result.Errors);
        Assert.Equal(nameof(ContactRequest.Email), error.Field);
    }

    [Fact]
    public async Task BadRequestThatIsNotJson_IsFailed()
    {
        var result = await SendAsync(HttpStatusCode.BadRequest, "<html>Bad Request</html>", "text/html");

        Assert.Equal(ContactSendStatus.Failed, result.Status);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge)]
    [InlineData(HttpStatusCode.UnsupportedMediaType)]
    public async Task OtherFailureStatus_IsFailed(HttpStatusCode status)
    {
        var result = await SendAsync(status, "");

        Assert.Equal(ContactSendStatus.Failed, result.Status);
    }

    [Fact]
    public async Task NetworkFailure_IsFailed()
    {
        var client = CreateClient(new StubHandler(_ => throw new HttpRequestException("offline")));

        var result = await client.SendAsync(Request);

        Assert.Equal(ContactSendStatus.Failed, result.Status);
    }

    [Fact]
    public async Task Timeout_IsFailed()
    {
        // HttpClient reports its own timeout as a TaskCanceledException wrapping a
        // TimeoutException. Uncaught, it would reach the form as an exception.
        var client = CreateClient(new StubHandler(_ => throw new TaskCanceledException("timed out", new TimeoutException())));

        var result = await client.SendAsync(Request);

        Assert.Equal(ContactSendStatus.Failed, result.Status);
    }

    [Fact]
    public async Task CancelledBeforeSending_IsFailed()
    {
        var client = CreateClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        var result = await client.SendAsync(Request, cancelled.Token);

        Assert.Equal(ContactSendStatus.Failed, result.Status);
    }

    [Fact]
    public async Task CancelledWhileSending_IsFailed()
    {
        // The caller gives up while the request is in flight: the handler sees its token
        // cancelled and stops, as a real one does.
        using var caller = new CancellationTokenSource();
        var client = CreateClient(new StubHandler(_ =>
        {
            caller.Cancel();
            throw new OperationCanceledException(caller.Token);
        }));

        var result = await client.SendAsync(Request, caller.Token);

        Assert.Equal(ContactSendStatus.Failed, result.Status);
    }

    [Fact]
    public async Task Request_IsAJsonPostToTheRelativeApiAddress()
    {
        // What the client sends (#110): a POST of JSON the API can read, to a path
        // relative to whatever base address it is given. A relative path resolves
        // against the page's origin, which differs between local, previews and
        // production. The deploy check posts with curl, so it checks none of this.
        // Not checked here: that Program.cs gives the client the page's origin as its
        // base address. That is the other half, and only reading Program.cs as text
        // could test it.
        var handler = new RecordingHandler();

        await CreateClient(handler).SendAsync(Request);

        Assert.Equal(HttpMethod.Post, handler.Method);
        Assert.Equal(new Uri("https://example.test/api/contact"), handler.Address);
        Assert.Equal("application/json", handler.MediaType);
        Assert.NotNull(handler.Body);
        var sent = JsonSerializer.Deserialize<ContactRequest>(handler.Body, WebJson);
        Assert.Equal(Request, sent);
    }

    private static Task<ContactSendResult> SendAsync(HttpStatusCode status, string body, string mediaType = "application/json") =>
        CreateClient(new StubHandler(_ => new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, mediaType)
        })).SendAsync(Request);

    private static ContactApiClient CreateClient(HttpMessageHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") });

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }

    /// <summary>Keeps what the client sent, and answers as the API does on success.</summary>
    private sealed class RecordingHandler : HttpMessageHandler
    {
        public HttpMethod? Method { get; private set; }
        public Uri? Address { get; private set; }
        public string? MediaType { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Method = request.Method;
            Address = request.RequestUri;
            MediaType = request.Content?.Headers.ContentType?.MediaType;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"message":"Thanks"}""", Encoding.UTF8, "application/json")
            };
        }
    }
}
