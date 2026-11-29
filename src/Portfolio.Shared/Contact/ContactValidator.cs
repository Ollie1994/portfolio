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
        else if (name.EnumerateRunes().Any(IsNotAllowedInName) || HasStackedMarks(name) || HasMisplacedVariationSelector(name))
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
            || HasTagsOutsideFlags(message) || HasMisplacedVariationSelector(message))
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
    /// characters Unicode says to ignore when displaying text, and the blank Braille
    /// pattern. A field made only of these is blank, however long it is.
    ///
    /// Not code points that are merely unassigned in the Unicode version this runtime
    /// knows (.NET 8: Unicode 15.0). Those include the emoji added since, which phones
    /// send (U+1FAE9 and the rest of Unicode 16 and 17), and a font without them draws
    /// a box, not nothing. The unassigned code points reserved to be invisible are on
    /// the ignorable list below.
    /// </summary>
    private static bool IsInvisible(Rune r) =>
        Rune.IsWhiteSpace(r) || Rune.IsControl(r) || IsFormat(r) || IsDefaultIgnorable(r) || IsDrawnBlank(r);

    private static bool IsFormat(Rune r) => Rune.GetUnicodeCategory(r) == UnicodeCategory.Format;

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
    /// an emoji, U+E0100 onwards pick variants of CJK ideographs, and Mongolian's own
    /// free variation selectors (U+180B to U+180D, U+180F) pick letter forms in that
    /// script. U+180E, the Mongolian vowel separator, is not one.
    /// </summary>
    private static bool IsVariationSelector(Rune r) =>
        r.Value is (>= 0xFE00 and <= 0xFE0F) or (>= 0xE0100 and <= 0xE01EF) or (>= 0x180B and <= 0x180D) or 0x180F;

    /// <summary>
    /// A variation selector anywhere but straight after a character it applies to.
    /// There are 260 of them, so each can carry a byte, and on its own one shows
    /// nothing: a known way to hide data in text that reads as ordinary. Rejecting only
    /// two in a row (#114) left them spaced out by joiners or zero-width spaces, or one
    /// after every letter (#119). So each must follow a visible character, and be the
    /// kind used with it:
    /// <list type="bullet">
    /// <item>U+FE0E and U+FE0F, text or emoji style, after any visible character: ❤ drawn
    /// as text or as an emoji, or the digit of a keycap emoji.</item>
    /// <item>The ideographic ones, U+FE00 to U+FE0D and U+E0100 to U+E01EF, after a Han
    /// character, where they pick a variant of it (Japanese names use them).</item>
    /// <item>Mongolian's own, after a Mongolian letter, where they pick its form.</item>
    /// </list>
    /// What is left to hide data in: under two bits per visible character, or a byte
    /// per Han character. The cost: Unicode's few other standard sequences with U+FE00
    /// to U+FE02 (a math symbol with serifs, the slashed zero, Myanmar letters and some
    /// historic scripts) are refused, a rarity in a name or a message.
    /// </summary>
    private static bool HasMisplacedVariationSelector(string text)
    {
        Rune? previous = null;
        foreach (var rune in text.EnumerateRunes())
        {
            if (IsVariationSelector(rune) && !(previous is { } character && SelectorFits(rune, character)))
            {
                return true;
            }

            previous = rune;
        }

        return false;
    }

    /// <summary>Whether the selector applies to the character before it. Never to
    /// something invisible, which includes another selector and a joiner, or to a
    /// mark.</summary>
    private static bool SelectorFits(Rune selector, Rune character)
    {
        if (IsInvisible(character) || IsMark(character))
        {
            return false;
        }

        return selector.Value switch
        {
            0xFE0E or 0xFE0F => true,
            (>= 0xFE00 and <= 0xFE0D) or (>= 0xE0100 and <= 0xE01EF) => IsHan(character),
            _ => IsMongolianLetter(character),
        };
    }

    /// <summary>The Han ideographs: the main block, extension A, the compatibility
    /// ideographs, and all of planes 2 and 3, which Unicode sets aside for ideographs:
    /// extensions B to J today (J is Unicode 17), and any added there later.</summary>
    private static bool IsHan(Rune r) =>
        r.Value is (>= 0x3400 and <= 0x4DBF) or (>= 0x4E00 and <= 0x9FFF) or (>= 0xF900 and <= 0xFAFF)
            or (>= 0x20000 and <= 0x3FFFF);

    private static bool IsMongolianLetter(Rune r) =>
        r.Value is (>= 0x1820 and <= 0x1878) or (>= 0x1880 and <= 0x18AA);

    /// <summary>
    /// In a name: control characters, the blank Braille pattern, and every format or
    /// ignorable character except the joiners and the variation selectors that names
    /// with emoji or some scripts need. Each of the rest can hide text in, or change
    /// the look of, the name shown when the message is read. The cost is the flag
    /// emoji of England, Scotland and Wales, which are built from tag characters.
    /// </summary>
    private static bool IsNotAllowedInName(Rune r) =>
        Rune.IsControl(r) || IsDrawnBlank(r)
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
    /// The three flag emoji built from tag characters: U+1F3F4, the tags spelling the
    /// subdivision, then the cancel tag U+E007F. Only these: a tag sequence can spell
    /// any ASCII text, so allowing any sequence after U+1F3F4 let a whole hidden
    /// sentence pass as one black flag.
    /// </summary>
    private static readonly string[] TagFlagSubdivisions = ["gbeng", "gbsct", "gbwls"];

    private static bool IsTag(Rune r) => r.Value is >= 0xE0000 and <= 0xE007F;

    /// <summary>
    /// Tag characters (U+E0000 to U+E007F) anywhere but in one of those three flags.
    /// Elsewhere a run of tags is ASCII text hidden from view: invisible in the portal,
    /// but read by anything that processes the text, such as a tool asked to summarise
    /// the messages (#109).
    /// </summary>
    private static bool HasTagsOutsideFlags(string message)
    {
        var runes = message.EnumerateRunes().ToArray();

        for (var i = 0; i < runes.Length; i++)
        {
            if (!IsTag(runes[i]))
            {
                continue;
            }

            // Only as the start of a flag, right after the black flag, up to its cancel tag.
            var cancel = Array.FindIndex(runes, i, r => r.Value == 0xE007F);
            if (i == 0 || runes[i - 1].Value != 0x1F3F4 || cancel < 0)
            {
                return true;
            }

            var spelled = runes[i..cancel];
            var subdivision = spelled.All(IsTag)
                ? string.Concat(spelled.Select(r => (char)(r.Value - 0xE0000)))
                : string.Empty;

            if (!TagFlagSubdivisions.Contains(subdivision, StringComparer.Ordinal))
            {
                return true;
            }

            i = cancel;
        }

        return false;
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
    /// letters European and Vietnamese domains use (<see cref="IsDomainLetter"/>). A
    /// domain with a letter that looks like an ASCII one displays as another domain
    /// (micr, a Cyrillic o, soft.com reads as Microsoft's), and a reply would go to
    /// whoever owns the lookalike.
    ///
    /// An accent typed as a separate mark after its letter (decomposed, as some
    /// systems paste it) is allowed too, up to two on a letter as Vietnamese needs,
    /// from the list in <see cref="IsDomainAccent"/>. Normalising the text first would
    /// be neater, but under InvariantGlobalization, as the browser runs, Normalize
    /// returns the text unchanged, so the two sides would disagree.
    ///
    /// The dot above only on the letters it makes (#119): ċ ė ġ ż. On i and j it shows
    /// nothing, since a dot above them replaces their own, so mi, a dot, crosoft.com
    /// reads as Microsoft's: the dotless ı lookalike, the other way round. Not on I
    /// either, nor the ready-made İ: a domain is lowercased when used (IDNA), and both
    /// become that same i with a dot (measured: all three give xn--microsoft-6jf.com).
    /// </summary>
    private static bool HasNonLatinDomain(string email)
    {
        var domain = email[(email.IndexOf('@', StringComparison.Ordinal) + 1)..];
        Rune? letter = null; // the letter accents would go on; none after a digit or a dot
        var accentsOnLetter = 0;

        foreach (var rune in domain.EnumerateRunes())
        {
            if (rune.IsAscii || IsDomainLetter(rune))
            {
                letter = Rune.IsLetter(rune) ? rune : null;
                accentsOnLetter = 0;
            }
            else if (letter is not { } baseLetter || !IsDomainAccent(rune) || ++accentsOnLetter > 2
                || (rune.Value == 0x0307 && (accentsOnLetter > 1 || !TakesDotAbove(baseLetter))))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TakesDotAbove(Rune letter) =>
        letter.Value is 'c' or 'C' or 'e' or 'E' or 'g' or 'G' or 'z' or 'Z';

    /// <summary>
    /// The non-ASCII letters a domain may use: every letter of Latin-1; Latin
    /// Extended-A except those that pass for an ASCII letter or appear in no domain
    /// (dotless ı, kra ĸ, Ŀ and ŀ, ŉ, the Ĳ and ĳ ligature, long s ſ), and İ, which
    /// lowercases to i with a dot that shows nothing (see <see cref="HasNonLatinDomain"/>);
    /// Romanian ș and ț; Welsh ẁ, ẃ and ẅ; capital ẞ; and the Vietnamese letters U+1EA0
    /// to U+1EF9. Not the rest of Latin Extended-B and Additional, which hold lookalikes
    /// such as the click letter ǀ (a pipe, or an l). The cost: Turkish domains spelled
    /// with ı or İ. Every letter here was mapped as a domain is when used (IDNA), and
    /// İ was the only one that became something outside this list.
    /// </summary>
    private static bool IsDomainLetter(Rune r) => r.Value switch
    {
        >= 0x00C0 and <= 0x00FF => r.Value is not (0x00D7 or 0x00F7),
        >= 0x0100 and <= 0x017F => r.Value is not (0x0130 or 0x0131 or 0x0132 or 0x0133 or 0x0138 or 0x013F or 0x0140 or 0x0149 or 0x017F),
        >= 0x0218 and <= 0x021B => true,
        (>= 0x1E80 and <= 0x1E85) or 0x1E9E or (>= 0x1EA0 and <= 0x1EF9) => true,
        _ => false,
    };

    /// <summary>
    /// The accents those letters are made of, as separate combining marks: grave,
    /// acute, circumflex, tilde, macron, breve, dot above, diaeresis, hook above, ring,
    /// double acute, caron, horn, dot below, comma below, cedilla and ogonek. The dot
    /// above has its own rule in <see cref="HasNonLatinDomain"/>.
    /// </summary>
    private static bool IsDomainAccent(Rune r) => r.Value is
        (>= 0x0300 and <= 0x0304) or 0x0306 or 0x0307 or 0x0308 or 0x0309 or 0x030A or 0x030B or 0x030C
        or 0x031B or 0x0323 or 0x0326 or 0x0327 or 0x0328;
}
