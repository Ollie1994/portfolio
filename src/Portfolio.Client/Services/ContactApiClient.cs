using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Portfolio.Shared;
using Portfolio.Shared.Contact;

namespace Portfolio.Client.Services;

public enum ContactSendStatus
{
    Sent,
    Invalid,

    /// <summary>Network failure, or the API returned something unexpected.</summary>
    Failed
}

public sealed record ContactSendResult(ContactSendStatus Status, IReadOnlyList<ValidationError> Errors)
{
    public static ContactSendResult Sent { get; } = new(ContactSendStatus.Sent, []);
    public static ContactSendResult Failed { get; } = new(ContactSendStatus.Failed, []);
    public static ContactSendResult Invalid(IReadOnlyList<ValidationError> errors) => new(ContactSendStatus.Invalid, errors);
}

/// <summary>
/// The only place the contact endpoint is called. Components talk to this rather
/// than to <see cref="HttpClient"/>, so deserialisation and failure handling
/// exist once instead of in every component that needs them.
/// </summary>
public sealed class ContactApiClient
{
    private readonly HttpClient _http;

    public ContactApiClient(HttpClient http) => _http = http;

    public async Task<ContactSendResult> SendAsync(ContactRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            // Relative URL - the origin differs between local, PR previews and production.
            using var response = await _http.PostAsJsonAsync("api/contact", request, cancellationToken);

            if (response.IsSuccessStatusCode)
            {
                return ContactSendResult.Sent;
            }

            if (response.StatusCode == HttpStatusCode.BadRequest)
            {
                // A 400 without field errors, such as the API's "not valid JSON", has
                // nothing to show beside a field. As Invalid with an empty list, the form
                // cleared and showed nothing at all. Null entries are dropped: System.Text.Json
                // on .NET 8 does not enforce the list's non-nullable elements, and the form
                // reading one threw while rendering, replacing the page with the error panel (#120).
                var problem = await response.Content.ReadFromJsonAsync<ErrorResponse>(cancellationToken);
                var errors = problem?.Errors?.OfType<ValidationError>().ToList() ?? [];
                return errors.Count > 0
                    ? ContactSendResult.Invalid(errors)
                    : ContactSendResult.Failed;
            }

            return ContactSendResult.Failed;
        }
        catch (HttpRequestException)
        {
            return ContactSendResult.Failed;
        }
        catch (JsonException)
        {
            return ContactSendResult.Failed;
        }
        catch (OperationCanceledException)
        {
            // Covers both a timeout and the caller cancelling. HttpClient and
            // ReadFromJsonAsync report both as TaskCanceledException on .NET 8 (checked
            // at each stage of the request), but cancellation is defined by the base
            // type, and a plain OperationCanceledException must not reach the form either.
            return ContactSendResult.Failed;
        }
    }

    private sealed record ErrorResponse(IReadOnlyList<ValidationError>? Errors);
}
