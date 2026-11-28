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
        else if (name.EnumerateRunes().Any(IsNotAllowedInName) || HasStackedMarks(name))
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
        else if (HasNonLatinDomain(email))
        {
            errors.Add(new ValidationError(nameof(ContactRequest.Email), "The part after the @ can only use Latin letters."));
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
        else if (message.Any(c => (char.IsControl(c) && c is not ('\r' or '\n' or '\t')) || IsDirectionControl(c))
            || HasTagsOutsideFlags(message))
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
    // used to hide text, passed every check made one char at a time. And where what
    // counts is what a reader sees, grapheme clusters: one letter with any number of
    // accents on it is one character on screen.

    /// <summary>
    /// Shows nothing on screen: whitespace, control and format characters, the
    /// characters Unicode says to ignore when displaying text, code points with no
    /// character assigned, and the blank Braille pattern. A field made only of these is
    /// blank, however long it is.
    /// </summary>
    private static bool IsInvisible(Rune r) =>
        Rune.IsWhiteSpace(r) || Rune.IsControl(r) || IsFormat(r) || IsDefaultIgnorable(r) || IsUnassigned(r) || IsDrawnBlank(r);

    private static bool IsFormat(Rune r) => Rune.GetUnicodeCategory(r) == UnicodeCategory.Format;

    /// <summary>
    /// Code points with no character assigned in the Unicode version this runtime
    /// knows (.NET 8: Unicode 15.0). They have no glyph. A character added in a later
    /// version counts here until the runtime moves on, the same in the browser and the
    /// API, since both run .NET 8.
    /// </summary>
    private static bool IsUnassigned(Rune r) => Rune.GetUnicodeCategory(r) == UnicodeCategory.OtherNotAssigned;

    private static bool IsMark(Rune r) =>
        Rune.GetUnicodeCategory(r) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

    /// <summary>
    /// Unicode's Default_Ignorable_Code_Point property (DerivedCoreProperties.txt):
    /// characters to show as nothing when they cannot be rendered. Not a category, so
    /// a list. #103 caught the format characters among them; this adds the rest
    /// (#109): variation selectors, the combining grapheme joiner, the Mongolian and
    /// Khmer ones, the Hangul fillers and the unassigned code points reserved for
    /// more of the same. Most are harmless inside text, but a field made of them
    /// showed nothing and still counted.
    /// </summary>
    private static bool IsDefaultIgnorable(Rune r) => r.Value is
        0x00AD or 0x034F or 0x061C or 0x115F or 0x1160 or 0x17B4 or 0x17B5
        or (>= 0x180B and <= 0x180F) or (>= 0x200B and <= 0x200F) or (>= 0x202A and <= 0x202E)
        or (>= 0x2060 and <= 0x206F) or 0x3164 or (>= 0xFE00 and <= 0xFE0F) or 0xFEFF or 0xFFA0
        or (>= 0xFFF0 and <= 0xFFF8) or (>= 0x1BCA0 and <= 0x1BCA3) or (>= 0x1D173 and <= 0x1D17A)
        or (>= 0xE0000 and <= 0xE0FFF);

    /// <summary>
    /// The blank Braille pattern (U+2800), a symbol drawn as nothing and not on
    /// Unicode's ignorable list, so only naming it catches it.
    /// </summary>
    private static bool IsDrawnBlank(Rune r) => r.Value == 0x2800;

    /// <summary>
    /// The joiners: zero-width non-joiner (U+200C), which Persian and Indic names
    /// need, and zero-width joiner (U+200D), which builds emoji sequences.
    /// </summary>
    private static bool IsJoiner(Rune r) => r.Value is 0x200C or 0x200D;

    /// <summary>
    /// Variation selectors pick a form of the character before them: U+FE0F makes ❤
    /// an emoji, and U+E0100 onwards pick variants of CJK ideographs.
    /// </summary>
    private static bool IsVariationSelector(Rune r) => r.Value is (>= 0xFE00 and <= 0xFE0F) or (>= 0xE0100 and <= 0xE01EF);

    /// <summary>
    /// In a name: control characters, unassigned code points, the blank Braille
    /// pattern, and every format or ignorable character except the joiners and the
    /// variation selectors that names with emoji or some scripts need. Each of the
    /// rest can hide text in, or change the look of, the name shown when the message
    /// is read. The cost is the flag emoji of England, Scotland and Wales, which are
    /// built from tag characters.
    /// </summary>
    private static bool IsNotAllowedInName(Rune r) =>
        Rune.IsControl(r) || IsUnassigned(r) || IsDrawnBlank(r)
        || ((IsFormat(r) || IsDefaultIgnorable(r)) && !IsJoiner(r) && !IsVariationSelector(r));

    /// <summary>
    /// The most combining marks one character of a name may carry. Real writing uses
    /// two or three on a letter at most (Vietnamese, Thai); dozens stacked on one
    /// letter ("Zalgo" text) smear over the text around the name where it is shown.
    /// </summary>
    private const int MaxMarksPerCharacter = 4;

    private static bool HasStackedMarks(string name) =>
        TextElements(name).Any(character => character.EnumerateRunes().Count(IsMark) > MaxMarksPerCharacter);

    /// <summary>
    /// Something a reader can see: a character that is neither invisible nor a mark,
    /// since a mark shows only on a character before it. So a field of nothing but
    /// accents, or of variation selectors, is blank.
    /// </summary>
    private static bool HasVisibleCharacter(string? value) =>
        !string.IsNullOrEmpty(value) && value.EnumerateRunes().Any(r => !IsInvisible(r) && !IsMark(r));

    /// <summary>
    /// The message's length for the minimum, in characters as a reader sees them
    /// (grapheme clusters): a letter with its accents counts once, and so does an
    /// emoji. Spaces and line breaks between words count, as they always have.
    /// Invisible characters at either end do not, including whitespace kept inside a
    /// zero-width character, and neither does anything invisible between words. So
    /// ten zero-width spaces, or one letter padded out with them or with accents, are
    /// not a message. The maximum stays in UTF-16 units: it bounds what is stored.
    /// </summary>
    private static int VisibleLength(string message)
    {
        var characters = TextElements(message);
        var first = characters.FindIndex(HasVisibleCharacter);
        if (first < 0)
        {
            return 0;
        }

        var last = characters.FindLastIndex(HasVisibleCharacter);

        return characters
            .Skip(first)
            .Take(last - first + 1)
            .Count(character => HasVisibleCharacter(character) || character.EnumerateRunes().All(Rune.IsWhiteSpace));
    }

    /// <summary>
    /// The text split into what a reader sees as single characters. StringInfo's
    /// segmentation is built into the runtime, not ICU, so it works the same under
    /// InvariantGlobalization in the browser.
    /// </summary>
    private static List<string> TextElements(string text)
    {
        var elements = new List<string>();
        var enumerator = StringInfo.GetTextElementEnumerator(text);
        while (enumerator.MoveNext())
        {
            elements.Add(enumerator.GetTextElement());
        }

        return elements;
    }

    /// <summary>
    /// Tag characters (U+E0000 to U+E007F) only as the flag emoji of England,
    /// Scotland and Wales use them: U+1F3F4, then tags, ended by the cancel tag
    /// U+E007F. Anywhere else a run of tags is ASCII text hidden from view, invisible
    /// in the portal but read by anything that processes the text, such as a tool
    /// asked to summarise the messages (#109).
    /// </summary>
    private static bool HasTagsOutsideFlags(string message)
    {
        var inFlag = false;
        var previous = 0;

        foreach (var rune in message.EnumerateRunes())
        {
            var value = rune.Value;
            if (value is >= 0xE0000 and <= 0xE007F)
            {
                // A tag continues a flag, or starts one right after the black flag;
                // the flags only use U+E0020 onwards.
                if ((!inFlag && previous != 0x1F3F4) || value < 0xE0020)
                {
                    return true;
                }

                inFlag = value != 0xE007F;
            }
            else if (inFlag)
            {
                // A flag that never ended.
                return true;
            }

            previous = value;
        }

        return inFlag;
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

    /// <summary>
    /// The part after the @ in Latin letters only (#109): ASCII, and the accented
    /// Latin letters of Swedish and other European domains (U+00C0 to U+024F, and
    /// U+1E00 to U+1EFF for Vietnamese). A domain with a Cyrillic or Greek letter that
    /// looks like a Latin one displays as another domain (micr, a Cyrillic o, soft.com
    /// reads as Microsoft's), and a reply would go to whoever owns the lookalike.
    /// </summary>
    private static bool HasNonLatinDomain(string email)
    {
        var domain = email[(email.IndexOf('@', StringComparison.Ordinal) + 1)..];
        return domain.EnumerateRunes().Any(r => !r.IsAscii && !IsLatinLetter(r));
    }

    private static bool IsLatinLetter(Rune r) =>
        Rune.IsLetter(r) && r.Value is (>= 0x00C0 and <= 0x024F) or (>= 0x1E00 and <= 0x1EFF);
}
