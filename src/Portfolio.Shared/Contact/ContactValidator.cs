using System.Globalization;

namespace Portfolio.Shared.Contact;

/// <summary>
/// Validation rules for a contact submission.
///
/// Deliberately a pure function over the request with no I/O and no framework
/// dependencies: the client runs it to give immediate feedback, and the API
/// runs it again as the authoritative check. The client's copy is a
/// convenience — it can be bypassed entirely by calling the API directly, so
/// the server result is the one that counts.
///
/// Every character test here is by Unicode category or code point, which needs no
/// culture data: the client runs with InvariantGlobalization, and both sides must
/// give the same answer.
/// </summary>
public static class ContactValidator
{
    public static ValidationResult Validate(ContactRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var errors = new List<ValidationError>();

        ValidateName(request.Name, errors);
        ValidateEmail(request.Email, errors);
        ValidateMessage(request.Message, errors);

        return ValidationResult.Failure(errors);
    }

    private static void ValidateName(string name, List<ValidationError> errors)
    {
        if (!HasVisibleCharacter(name))
        {
            errors.Add(new ValidationError(nameof(ContactRequest.Name), "Please tell me your name."));
        }
        else if (name.Length > ContactLimits.NameMaxLength)
        {
            errors.Add(new ValidationError(
                nameof(ContactRequest.Name),
                $"Name must be {ContactLimits.NameMaxLength} characters or fewer."));
        }
        else if (name.Any(IsLineBreak))
        {
            errors.Add(new ValidationError(nameof(ContactRequest.Name), "Name must be a single line."));
        }
        else if (name.Any(c => char.IsControl(c) || IsDirectionControl(c)))
        {
            errors.Add(new ValidationError(nameof(ContactRequest.Name), "Name contains a character that isn't allowed."));
        }
    }

    private static void ValidateEmail(string email, List<ValidationError> errors)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            errors.Add(new ValidationError(nameof(ContactRequest.Email), "Please give an email address so I can reply."));
            return;
        }

        if (email.Length > ContactLimits.EmailMaxLength)
        {
            errors.Add(new ValidationError(
                nameof(ContactRequest.Email),
                $"Email must be {ContactLimits.EmailMaxLength} characters or fewer."));
            return;
        }

        if (email.Any(IsLineBreak))
        {
            errors.Add(new ValidationError(nameof(ContactRequest.Email), "Email must be a single line."));
            return;
        }

        if (!LooksLikeEmail(email))
        {
            errors.Add(new ValidationError(nameof(ContactRequest.Email), "That doesn't look like an email address."));
        }
    }

    private static void ValidateMessage(string message, List<ValidationError> errors)
    {
        if (!HasVisibleCharacter(message))
        {
            errors.Add(new ValidationError(nameof(ContactRequest.Message), "The message is empty."));
        }
        else if (VisibleLength(message) < ContactLimits.MessageMinLength)
        {
            errors.Add(new ValidationError(
                nameof(ContactRequest.Message),
                $"Please write at least {ContactLimits.MessageMinLength} characters."));
        }
        else if (message.Length > ContactLimits.MessageMaxLength)
        {
            errors.Add(new ValidationError(
                nameof(ContactRequest.Message),
                $"Message must be {ContactLimits.MessageMaxLength} characters or fewer."));
        }
        else if (message.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
        {
            errors.Add(new ValidationError(nameof(ContactRequest.Message), "The message contains a character that isn't allowed."));
        }
    }

    /// <summary>
    /// Line breaks are rejected in single-line fields. If these values are ever
    /// composed into an email, a line break in the name or address lets an attacker
    /// inject additional headers and use the endpoint as a relay. Not only CR and LF:
    /// some mail libraries and clients also break lines at the vertical tab, form feed,
    /// next line (U+0085) and the Unicode line and paragraph separators. Rejecting them
    /// at the boundary removes the class of bug regardless of what the delivery
    /// mechanism turns out to be.
    /// </summary>
    private static bool IsLineBreak(char c) =>
        c is '\r' or '\n' or '\v' or '\f' or '\u0085' or '\u2028' or '\u2029';

    /// <summary>
    /// Characters that reorder the text around them: embeddings and overrides
    /// (U+202A–U+202E) and isolates (U+2066–U+2069). In a name they can make the
    /// sender look like someone else wherever it is displayed. Joiners (U+200C,
    /// U+200D), which Persian names and emoji need, are format characters too and are
    /// allowed.
    /// </summary>
    private static bool IsDirectionControl(char c) =>
        c is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069';

    /// <summary>
    /// Shows nothing on screen: whitespace, control characters and format characters
    /// such as zero-width spaces and byte order marks. A field made only of these is
    /// blank, however long it is.
    /// </summary>
    private static bool IsInvisible(char c) =>
        char.IsWhiteSpace(c) || char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format;

    private static bool HasVisibleCharacter(string value) =>
        !string.IsNullOrEmpty(value) && !value.All(IsInvisible);

    /// <summary>
    /// The message's length for the minimum: spaces between words count, as they
    /// always have, but padding at the ends and format characters do not, so ten
    /// zero-width spaces are not a message.
    /// </summary>
    private static int VisibleLength(string message) =>
        message.Trim().Count(c => char.GetUnicodeCategory(c) != UnicodeCategory.Format);

    /// <summary>
    /// Intentionally permissive. Full RFC 5322 validation by regular expression
    /// is a well-known way to reject valid addresses; the only real proof an
    /// address works is sending to it. This catches typos and obvious rubbish.
    /// </summary>
    private static bool LooksLikeEmail(string email)
    {
        // No address contains whitespace, control or format characters. Format
        // characters include the direction overrides that can make one address
        // display as another.
        if (email.Any(IsInvisible))
        {
            return false;
        }

        var at = email.IndexOf('@', StringComparison.Ordinal);

        // Needs something before the @, and a dot with something either side after it.
        if (at <= 0 || at == email.Length - 1)
        {
            return false;
        }

        var domain = email[(at + 1)..];

        // A second @ makes it ambiguous; reject rather than guess.
        if (domain.Contains('@', StringComparison.Ordinal))
        {
            return false;
        }

        var dot = domain.IndexOf('.', StringComparison.Ordinal);

        return dot > 0 && dot < domain.Length - 1;
    }
}
