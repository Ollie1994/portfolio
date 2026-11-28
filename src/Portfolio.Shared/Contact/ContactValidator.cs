using System.Globalization;
using System.Text;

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
        else if (name.EnumerateRunes().Any(IsNotAllowedInName))
        {
            errors.Add(new ValidationError(nameof(ContactRequest.Name), "Name contains a character that isn't allowed."));
        }
    }

    private static void ValidateEmail(string email, List<ValidationError> errors)
    {
        if (!HasVisibleCharacter(email))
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
        else if (message.Any(c => (char.IsControl(c) && c is not ('\r' or '\n' or '\t')) || IsDirectionControl(c)))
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
    /// (U+202A to U+202E) and isolates (U+2066 to U+2069). They can make a name look
    /// like someone else's, or a link in a message read backwards, wherever the text
    /// is displayed, and nobody types them by hand. Rejected in a message; in a name
    /// and an address every format character is.
    /// </summary>
    private static bool IsDirectionControl(char c) =>
        (int)c is >= 0x202A and <= 0x202E or >= 0x2066 and <= 0x2069;

    // Whole characters (runes), not UTF-16 units, from here on: a character beyond
    // U+FFFF arrives as two surrogate halves, each of which reports the category
    // "Surrogate", so the Unicode tag characters (U+E0000 to U+E007F), invisible and
    // used to hide text, passed every check made one char at a time.

    /// <summary>
    /// Shows nothing on screen: whitespace, control characters, format characters
    /// (zero-width spaces, byte order marks, direction marks, tag characters) and the
    /// letters and symbols that are drawn blank. A field made only of these is blank,
    /// however long it is.
    /// </summary>
    private static bool IsInvisible(Rune r) =>
        Rune.IsWhiteSpace(r) || Rune.IsControl(r) || IsFormat(r) || IsDrawnBlank(r);

    private static bool IsFormat(Rune r) => Rune.GetUnicodeCategory(r) == UnicodeCategory.Format;

    /// <summary>
    /// Letters and symbols with no visible shape, the usual way to make a name that
    /// looks empty: the Hangul fillers (U+115F, U+1160, U+3164, U+FFA0) and the blank
    /// Braille pattern (U+2800). Their categories say "letter" and "symbol", so only a
    /// list catches them.
    /// </summary>
    private static bool IsDrawnBlank(Rune r) => r.Value is 0x115F or 0x1160 or 0x3164 or 0xFFA0 or 0x2800;

    /// <summary>
    /// The joiners: zero-width non-joiner (U+200C), which Persian and Indic names
    /// need, and zero-width joiner (U+200D), which builds emoji sequences. The only
    /// format characters a name may contain.
    /// </summary>
    private static bool IsJoiner(Rune r) => r.Value is 0x200C or 0x200D;

    /// <summary>
    /// In a name: control characters, every other format character (zero-width
    /// spaces, direction marks and overrides, tag characters), and blank-drawn
    /// characters. Each can hide text in, or change the look of, the name shown when
    /// the message is read. The cost is the flag emoji of England, Scotland and Wales,
    /// which are built from tag characters.
    /// </summary>
    private static bool IsNotAllowedInName(Rune r) =>
        Rune.IsControl(r) || (IsFormat(r) && !IsJoiner(r)) || IsDrawnBlank(r);

    private static bool HasVisibleCharacter(string? value) =>
        !string.IsNullOrEmpty(value) && value.EnumerateRunes().Any(r => !IsInvisible(r));

    /// <summary>
    /// The message's length for the minimum, in the same UTF-16 units as the maximum.
    /// Spaces and line breaks between words count, as they always have. Invisible
    /// characters at either end do not, including whitespace kept inside a zero-width
    /// character, and neither do format or blank-drawn characters anywhere, so ten
    /// zero-width spaces, or one letter padded out with them, are not a message.
    /// </summary>
    private static int VisibleLength(string message)
    {
        var runes = message.EnumerateRunes().ToArray();
        var first = Array.FindIndex(runes, r => !IsInvisible(r));
        if (first < 0)
        {
            return 0;
        }

        var last = Array.FindLastIndex(runes, r => !IsInvisible(r));

        return runes[first..(last + 1)]
            .Where(r => !IsFormat(r) && !IsDrawnBlank(r))
            .Sum(r => r.Utf16SequenceLength);
    }

    /// <summary>
    /// Intentionally permissive. Full RFC 5322 validation by regular expression
    /// is a well-known way to reject valid addresses; the only real proof an
    /// address works is sending to it. This catches typos and obvious rubbish.
    /// </summary>
    private static bool LooksLikeEmail(string email)
    {
        // No address contains anything invisible: whitespace, control, format or
        // blank-drawn characters. Format characters include the direction overrides
        // that can make one address display as another.
        if (email.EnumerateRunes().Any(IsInvisible))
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
