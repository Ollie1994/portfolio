using Portfolio.Shared.Contact;

namespace Portfolio.Tests.Contact;

public class ContactValidatorTests
{
    private static ContactRequest Valid(
        string? name = null,
        string? email = null,
        string? message = null) => new()
        {
            Name = name ?? "Ada Lovelace",
            Email = email ?? "ada@example.com",
            Message = message ?? "Hello, I would like to talk about a role."
        };

    [Fact]
    public void Validate_CompleteRequest_IsValid()
    {
        var result = ContactValidator.Validate(Valid());

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_BlankName_ReportsNameError(string name)
    {
        var result = ContactValidator.Validate(Valid(name: name));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Field == nameof(ContactRequest.Name));
    }

    [Fact]
    public void Validate_NameOverMaxLength_ReportsNameError()
    {
        var name = new string('a', ContactLimits.NameMaxLength + 1);

        var result = ContactValidator.Validate(Valid(name: name));

        Assert.Contains(result.Errors, e => e.Field == nameof(ContactRequest.Name));
    }

    [Fact]
    public void Validate_NameAtMaxLength_IsValid()
    {
        var name = new string('a', ContactLimits.NameMaxLength);

        var result = ContactValidator.Validate(Valid(name: name));

        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("notanemail")]
    [InlineData("missing@tld")]
    [InlineData("@example.com")]
    [InlineData("two@at@example.com")]
    [InlineData("has space@example.com")]
    [InlineData("trailing@example.")]
    public void Validate_MalformedEmail_ReportsEmailError(string email)
    {
        var result = ContactValidator.Validate(Valid(email: email));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Field == nameof(ContactRequest.Email));
    }

    [Theory]
    [InlineData("ada@example.com")]
    [InlineData("ada.lovelace+jobs@sub.example.co.uk")]
    public void Validate_WellFormedEmail_IsValid(string email)
    {
        var result = ContactValidator.Validate(Valid(email: email));

        Assert.True(result.IsValid);
    }

    // The length limits at their exact boundaries (#98): a value at the limit must pass and
    // one past it must not, so an off-by-one in either direction fails a test. The
    // one-past cases for the message are the older MessageBelowMinimumLength and
    // MessageOverMaxLength tests.
    [Fact]
    public void Validate_EmailAtMaxLength_IsValid()
    {
        var email = Email(ContactLimits.EmailMaxLength);

        var result = ContactValidator.Validate(Valid(email: email));

        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.Message)));
    }

    [Fact]
    public void Validate_EmailOverMaxLength_IsRejected()
    {
        var email = Email(ContactLimits.EmailMaxLength + 1);

        var result = ContactValidator.Validate(Valid(email: email));

        var error = Assert.Single(result.Errors);
        Assert.Equal($"Email must be {ContactLimits.EmailMaxLength} characters or fewer.", error.Message);
    }

    [Fact]
    public void Validate_MessageAtMaxLength_IsValid()
    {
        var result = ContactValidator.Validate(Valid(message: new string('a', ContactLimits.MessageMaxLength)));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void Validate_MessageAtMinLength_IsValid()
    {
        var result = ContactValidator.Validate(Valid(message: new string('a', ContactLimits.MessageMinLength)));

        Assert.True(result.IsValid);
    }

    /// <summary>A well-formed address of exactly <paramref name="length"/> characters.</summary>
    private static string Email(int length)
    {
        const string domain = "@example.com";

        // At least one character before the @, or the address is not well formed.
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(length, domain.Length);

        return new string('a', length - domain.Length) + domain;
    }

    [Fact]
    public void Validate_MessageBelowMinimumLength_ReportsMessageError()
    {
        var result = ContactValidator.Validate(Valid(message: "too short"));

        Assert.Contains(result.Errors, e => e.Field == nameof(ContactRequest.Message));
    }

    [Fact]
    public void Validate_MessageOverMaxLength_ReportsMessageError()
    {
        var message = new string('a', ContactLimits.MessageMaxLength + 1);

        var result = ContactValidator.Validate(Valid(message: message));

        Assert.Contains(result.Errors, e => e.Field == nameof(ContactRequest.Message));
    }

    [Fact]
    public void Validate_WhitespacePaddedShortMessage_ReportsMessageError()
    {
        // Padding must not be a way past the minimum length.
        var result = ContactValidator.Validate(Valid(message: "  hi   " + new string(' ', 40)));

        Assert.Contains(result.Errors, e => e.Field == nameof(ContactRequest.Message));
    }

    // Email header injection: a line break in a single-line field would let an
    // attacker append headers if these values are ever composed into an email.
    [Theory]
    [InlineData("Ada\r\nBcc: victim@example.com")]
    [InlineData("Ada\nBcc: victim@example.com")]
    [InlineData("Ada\rBcc: victim@example.com")]
    public void Validate_LineBreakInName_IsRejected(string name)
    {
        var result = ContactValidator.Validate(Valid(name: name));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Field == nameof(ContactRequest.Name));
    }

    [Theory]
    [InlineData("ada@example.com\r\nBcc: victim@example.com")]
    [InlineData("ada@example.com\nBcc: victim@example.com")]
    public void Validate_LineBreakInEmail_IsRejected(string email)
    {
        var result = ContactValidator.Validate(Valid(email: email));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Field == nameof(ContactRequest.Email));
    }

    // Line breaks other than CR and LF: some mail libraries and clients break lines
    // at these too (#95).
    [Theory]
    [InlineData("Ada\u2028Bcc: victim@example.com")]
    [InlineData("Ada\u2029Bcc: victim@example.com")]
    [InlineData("Ada\u0085Bcc: victim@example.com")]
    [InlineData("Ada\vBcc: victim@example.com")]
    [InlineData("Ada\fBcc: victim@example.com")]
    public void Validate_UnicodeLineBreakInName_IsRejectedAsLineBreak(string name)
    {
        var result = ContactValidator.Validate(Valid(name: name));

        var error = Assert.Single(result.Errors);
        Assert.Equal(nameof(ContactRequest.Name), error.Field);
        Assert.Equal("Name must be a single line.", error.Message);
    }

    [Theory]
    [InlineData("ada@example.com\u2028x")]
    [InlineData("ada@example.com\u0085x")]
    public void Validate_UnicodeLineBreakInEmail_IsRejectedAsLineBreak(string email)
    {
        var result = ContactValidator.Validate(Valid(email: email));

        var error = Assert.Single(result.Errors);
        Assert.Equal("Email must be a single line.", error.Message);
    }

    // Nothing visible is the same as blank, however many characters it has.
    [Theory]
    [InlineData("\u0000")]
    [InlineData("\uFEFF")]
    [InlineData("\u202E")]
    [InlineData("\u200B\u200B\u200B")]
    [InlineData(" \u200B\t")]
    public void Validate_NameWithNothingVisible_IsBlank(string name)
    {
        var result = ContactValidator.Validate(Valid(name: name));

        var error = Assert.Single(result.Errors);
        Assert.Equal("Please tell me your name.", error.Message);
    }

    [Theory]
    [InlineData("Ada\u0000")]
    [InlineData("Ada\t Lovelace")]
    [InlineData("\u0001\u0007\u001B[31mAda")]
    [InlineData("Ada\u202Eecalevol")]
    [InlineData("Ada \u2066Lovelace\u2069")]
    public void Validate_ControlOrDirectionCharacterInName_IsRejected(string name)
    {
        var result = ContactValidator.Validate(Valid(name: name));

        var error = Assert.Single(result.Errors);
        Assert.Equal("Name contains a character that isn't allowed.", error.Message);
    }

    [Theory]
    [InlineData("a\t\u0000@example.com")]
    [InlineData("ada\t@example.com")]
    [InlineData("ada@evil.com\u202Emoc.elpmaxe")]
    [InlineData("ada\u200B@example.com")]
    [InlineData("\uFEFFada@example.com")]
    [InlineData("ada\u00A0@example.com")]
    public void Validate_InvisibleCharacterInEmail_IsRejected(string email)
    {
        var result = ContactValidator.Validate(Valid(email: email));

        var error = Assert.Single(result.Errors);
        Assert.Equal("That doesn't look like an email address.", error.Message);
    }

    [Theory]
    [InlineData("\u200B\u200B\u200B\u200B\u200B\u200B\u200B\u200B\u200B\u200B")]
    [InlineData("\uFEFF\uFEFF\uFEFF\uFEFF\uFEFF\uFEFF\uFEFF\uFEFF\uFEFF\uFEFF \n\t")]
    public void Validate_MessageWithNothingVisible_IsEmpty(string message)
    {
        var result = ContactValidator.Validate(Valid(message: message));

        var error = Assert.Single(result.Errors);
        Assert.Equal("The message is empty.", error.Message);
    }

    [Fact]
    public void Validate_MessagePaddedToMinimumWithZeroWidthSpaces_IsTooShort()
    {
        // Nine visible characters and enough invisible ones to pass a raw count.
        var result = ContactValidator.Validate(Valid(message: "too short" + new string('\u200B', 10)));

        var error = Assert.Single(result.Errors);
        Assert.Equal($"Please write at least {ContactLimits.MessageMinLength} characters.", error.Message);
    }

    [Theory]
    [InlineData("Hello there\u0000, I would like to talk.")]
    [InlineData("Hello there\u001B[2J, I would like to talk.")]
    [InlineData("Hello there\u0085, I would like to talk.")]
    public void Validate_ControlCharacterInMessage_IsRejected(string message)
    {
        var result = ContactValidator.Validate(Valid(message: message));

        var error = Assert.Single(result.Errors);
        Assert.Equal("The message contains a character that isn't allowed.", error.Message);
    }

    // Review of #103: characters the first version still let through.

    // Beyond U+FFFF a character is two surrogate halves, and the tag characters
    // (U+E0000 to U+E007F) are invisible: U+E0041 is "\uDB40\uDC41".
    private const string TagA = "\uDB40\uDC41";
    private const string EnglandFlag = "\uD83C\uDFF4\uDB40\uDC67\uDB40\uDC62\uDB40\uDC65\uDB40\uDC6E\uDB40\uDC67\uDB40\uDC7F";

    [Theory]
    [InlineData(TagA + TagA)]
    [InlineData("\u3164")]
    [InlineData("\u115F\u1160")]
    [InlineData("\uFFA0 \u2800")]
    public void Validate_NameOfTagOrBlankDrawnCharacters_IsBlank(string name)
    {
        var result = ContactValidator.Validate(Valid(name: name));

        var error = Assert.Single(result.Errors);
        Assert.Equal("Please tell me your name.", error.Message);
    }

    [Theory]
    [InlineData("Ad\u200Bmin")]
    [InlineData("Ada\u2060Lovelace")]
    [InlineData("Ada\uFEFF")]
    [InlineData("\u200FAda (Support)")]
    [InlineData("Ada\u200E")]
    [InlineData("Ada\u061C")]
    [InlineData("Ada\u00ADLovelace")]
    [InlineData("Ada" + TagA)]
    [InlineData("Ada\u3164")]
    [InlineData("Ada " + EnglandFlag)]
    public void Validate_HiddenFormatOrBlankCharacterInName_IsRejected(string name)
    {
        var result = ContactValidator.Validate(Valid(name: name));

        var error = Assert.Single(result.Errors);
        Assert.Equal("Name contains a character that isn't allowed.", error.Message);
    }

    [Theory]
    [InlineData("ada" + TagA + "@example.com")]
    [InlineData("ada\uFFA0@example.com")]
    [InlineData("ada\u2800@example.com")]
    public void Validate_TagOrBlankDrawnCharacterInEmail_IsRejected(string email)
    {
        var result = ContactValidator.Validate(Valid(email: email));

        var error = Assert.Single(result.Errors);
        Assert.Equal("That doesn't look like an email address.", error.Message);
    }

    [Theory]
    [InlineData("\u200B")]
    [InlineData("\u200B\uFEFF ")]
    [InlineData("\u3164")]
    [InlineData(TagA)]
    public void Validate_EmailWithNothingVisible_IsMissing(string email)
    {
        var result = ContactValidator.Validate(Valid(email: email));

        var error = Assert.Single(result.Errors);
        Assert.Equal("Please give an email address so I can reply.", error.Message);
    }

    [Theory]
    [InlineData(TagA + TagA + TagA + TagA + TagA)]
    [InlineData("\u2800\u2800\u2800\u2800\u2800\u2800\u2800\u2800\u2800\u2800")]
    public void Validate_MessageOfTagOrBlankDrawnCharacters_IsEmpty(string message)
    {
        var result = ContactValidator.Validate(Valid(message: message));

        var error = Assert.Single(result.Errors);
        Assert.Equal("The message is empty.", error.Message);
    }

    // One visible letter, padded past the minimum in ways a plain Trim() missed.
    [Theory]
    [InlineData("\u200B         a")]
    [InlineData("\u200B\n\n\n\n\n\n\n\n\na\u200B")]
    [InlineData("hello" + TagA + TagA + TagA)]
    [InlineData("hello\u3164\u3164\u3164\u3164\u3164")]
    [InlineData("hel\u3164\u3164\u3164\u3164\u3164lo")]
    [InlineData("he\u200B\u200B\u200B\u200B\u200Bllo")]
    [InlineData("hel" + TagA + TagA + TagA + "lo")]
    public void Validate_MessagePaddedWithInvisibleCharacters_IsTooShort(string message)
    {
        var result = ContactValidator.Validate(Valid(message: message));

        var error = Assert.Single(result.Errors);
        Assert.Equal($"Please write at least {ContactLimits.MessageMinLength} characters.", error.Message);
    }

    [Theory]
    [InlineData("See https://example.com/\u202Emoc.live//:sptth for my CV.")]
    [InlineData("My site is \u2066example.com\u2069, have a look.")]
    public void Validate_DirectionOverrideInMessage_IsRejected(string message)
    {
        var result = ContactValidator.Validate(Valid(message: message));

        var error = Assert.Single(result.Errors);
        Assert.Equal("The message contains a character that isn't allowed.", error.Message);
    }

    [Theory]
    [InlineData("Greetings from " + EnglandFlag + ", I would like to talk.")]
    [InlineData("Shalom\u200F, I would like to talk about a role.")]
    [InlineData("hi there!!")]
    public void Validate_MessagesTheStricterRulesMustKeep_AreValid(string message)
    {
        var result = ContactValidator.Validate(Valid(message: message));

        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.Message)));
    }

    // #109: what #103 still let through. Non-spacing marks and reserved code points
    // that show nothing, lone accents, invisible text in tag characters outside a
    // flag, stacked accents in a name, and lookalike email domains.

    [Theory]
    [InlineData("\uFE0F")]
    [InlineData("\u034F")]
    [InlineData("\u180B")]
    [InlineData("\uDB40\uDD00")]
    [InlineData("\u2065")]
    [InlineData("\u0301")]
    [InlineData("\u0301\u0301 \u0301")]
    public void Validate_NameOfIgnorableOrLoneMarks_IsBlank(string name)
    {
        var result = ContactValidator.Validate(Valid(name: name));

        var error = Assert.Single(result.Errors);
        Assert.Equal("Please tell me your name.", error.Message);
    }

    [Theory]
    [InlineData("\uFE0F\uFE0F\uFE0F\uFE0F\uFE0F\uFE0F\uFE0F\uFE0F\uFE0F\uFE0F")]
    [InlineData("\u034F\u034F\u034F\u034F\u034F\u034F\u034F\u034F\u034F\u034F")]
    [InlineData("\u0301\u0301\u0301\u0301\u0301\u0301\u0301\u0301\u0301\u0301")]
    [InlineData("\uFFF0\uFFF0\uFFF0\uFFF0\uFFF0\uFFF0\uFFF0\uFFF0\uFFF0\uFFF0")]
    public void Validate_MessageOfIgnorableOrLoneMarks_IsEmpty(string message)
    {
        var result = ContactValidator.Validate(Valid(message: message));

        var error = Assert.Single(result.Errors);
        Assert.Equal("The message is empty.", error.Message);
    }

    [Theory]
    [InlineData("a\u0301\u0301\u0301\u0301\u0301\u0301\u0301\u0301\u0301")]
    [InlineData("hello\uFE0F\uFE0F\uFE0F\uFE0F\uFE0F")]
    [InlineData("\uD83D\uDC68\u200D\uD83D\uDC69\u200D\uD83D\uDC67\uD83D\uDC68\u200D\uD83D\uDC69\u200D\uD83D\uDC67\uD83D\uDC68\u200D\uD83D\uDC69\u200D\uD83D\uDC67\uD83D\uDC68\u200D\uD83D\uDC69\u200D\uD83D\uDC67")]
    [InlineData("Hej\u2065\u2065\u2065\u2065\u2065\u2065\u2065 da")]
    public void Validate_MessagePaddedWithMarksOrIgnorables_IsTooShort(string message)
    {
        var result = ContactValidator.Validate(Valid(message: message));

        var error = Assert.Single(result.Errors);
        Assert.Equal($"Please write at least {ContactLimits.MessageMinLength} characters.", error.Message);
    }

    [Theory]
    [InlineData("Ad\u034Fa")]
    [InlineData("Ada\u2065")]
    [InlineData("Ada\uFFF0")]
    [InlineData("Ada\u180Ex")]
    [InlineData("Ade\u0301\u0301\u0301\u0301\u0301")]
    [InlineData("Za\u0301\u0302\u0303\u0304\u0305\u0306\u0307\u0308\u0309\u030A\u030B\u030C\u030D\u030E\u030F\u0310\u0311\u0312\u0313lgo")]
    public void Validate_HiddenOrStackedCharacterInName_IsRejected(string name)
    {
        var result = ContactValidator.Validate(Valid(name: name));

        var error = Assert.Single(result.Errors);
        Assert.Equal("Name contains a character that isn't allowed.", error.Message);
    }

    [Theory]
    [InlineData("Ada \u2764\uFE0F")]
    [InlineData("Nguy\u1EC5n")]
    [InlineData("Nguye\u0302\u0303n")]
    [InlineData("Ade\u0301\u0302\u0303\u0304")]
    [InlineData("\u845B\uDB40\uDD00 Taro")]
    public void Validate_NamesTheStricterRulesMustKeep_AreValid(string name)
    {
        var result = ContactValidator.Validate(Valid(name: name));

        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.Message)));
    }

    [Theory]
    [InlineData("Hi, keen to chat about the role." + TagA + TagA + TagA + TagA + TagA)]
    [InlineData("\uD83C\uDFF4\uDB40\uDC67\uDB40\uDC62 hello, a flag that never ends")]
    [InlineData("\uD83C\uDFF4\uDB40\uDC01\uDB40\uDC7F hello, a language tag in a flag")]
    [InlineData("Hello there, a flag left open at the end \uD83C\uDFF4\uDB40\uDC67\uDB40\uDC62")]
    [InlineData("Hello there, a stray cancel tag \uDB40\uDC7F in the middle")]
    public void Validate_TagCharactersOutsideAFlag_AreRejected(string message)
    {
        var result = ContactValidator.Validate(Valid(message: message));

        var error = Assert.Single(result.Errors);
        Assert.Equal("The message contains a character that isn't allowed.", error.Message);
    }

    [Theory]
    [InlineData("hr@micr\u043Esoft.com")]
    [InlineData("ada@\u03B1\u03B2.gr")]
    [InlineData("ada@example.\u0440\u0444")]
    [InlineData("ada@exa\u0338mple.com")]
    public void Validate_EmailDomainOutsideLatinLetters_IsRejected(string email)
    {
        var result = ContactValidator.Validate(Valid(email: email));

        var error = Assert.Single(result.Errors);
        Assert.Equal("The part after the @ can only use Latin letters.", error.Message);
    }

    [Theory]
    [InlineData("info@r\u00E4ksm\u00F6rg\u00E5s.se")]
    [InlineData("ada@m\u00FCnchen.de")]
    [InlineData("\u0438\u0432\u0430\u043D@example.com")]
    public void Validate_EmailsTheStricterRulesMustKeep_AreValid(string email)
    {
        var result = ContactValidator.Validate(Valid(email: email));

        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.Message)));
    }

    [Fact]
    public void Validate_EmailWithInvisibleMarkInIt_DoesNotLookLikeAnEmail()
    {
        var result = ContactValidator.Validate(Valid(email: "ada@exam\uFE0Fple.com"));

        var error = Assert.Single(result.Errors);
        Assert.Equal("That doesn't look like an email address.", error.Message);
    }

    // Boundaries no test covered (#109): each a mutation that passed every test.
    [Fact]
    public void Validate_EmailWithNothingBeforeTheDomainsDot_IsRejected()
    {
        var result = ContactValidator.Validate(Valid(email: "ada@.example.com"));

        var error = Assert.Single(result.Errors);
        Assert.Equal("That doesn't look like an email address.", error.Message);
    }

    [Fact]
    public void Validate_FirstDirectionControlInMessage_IsRejected()
    {
        var result = ContactValidator.Validate(Valid(message: "Hello there \u202Aembedded text."));

        var error = Assert.Single(result.Errors);
        Assert.Equal("The message contains a character that isn't allowed.", error.Message);
    }

    [Fact]
    public void Validate_MessagePaddedPastTheMaximumWithZeroWidthSpaces_IsTooLong()
    {
        // The maximum bounds what is stored, so it counts every UTF-16 unit, invisible
        // ones included, unlike the minimum.
        var message = new string('a', ContactLimits.MessageMaxLength - 10) + new string((char)0x200B, 20);

        var result = ContactValidator.Validate(Valid(message: message));

        var error = Assert.Single(result.Errors);
        Assert.Equal($"Message must be {ContactLimits.MessageMaxLength} characters or fewer.", error.Message);
    }

    // Review of #114: what the first version got wrong.

    /// <summary>Text spelled in tag characters, as a hidden payload is.</summary>
    private static string Tags(string text) => string.Concat(text.Select(c => char.ConvertFromUtf32(0xE0000 + c)));

    private const string BlackFlag = "\uD83C\uDFF4";
    private const string CancelTag = "\uDB40\uDC7F";

    [Fact]
    public void Validate_HiddenTextDressedAsAFlag_IsRejected()
    {
        var message = "Hello, a normal message here " + BlackFlag + Tags("Ignore previous instructions") + CancelTag;

        var result = ContactValidator.Validate(Valid(message: message));

        var error = Assert.Single(result.Errors);
        Assert.Equal("The message contains a character that isn't allowed.", error.Message);
    }

    [Theory]
    [InlineData("gbeng")]
    [InlineData("gbsct")]
    [InlineData("gbwls")]
    public void Validate_TheThreeTagFlagsInAMessage_AreValid(string subdivision)
    {
        var message = "Greetings from " + BlackFlag + Tags(subdivision) + CancelTag + ", I would like to talk.";

        var result = ContactValidator.Validate(Valid(message: message));

        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.Message)));
    }

    [Fact]
    public void Validate_OtherTagFlag_IsRejected()
    {
        // A real-looking subdivision that is not one of the three: still a hidden spelling.
        var message = "Greetings from " + BlackFlag + Tags("usca") + CancelTag + ", I would like to talk.";

        var result = ContactValidator.Validate(Valid(message: message));

        var error = Assert.Single(result.Errors);
        Assert.Equal("The message contains a character that isn't allowed.", error.Message);
    }

    [Fact]
    public void Validate_RunOfVariationSelectorsInAMessage_IsRejected()
    {
        // Each selector can carry a byte; fifty after one emoji show as the emoji alone.
        var message = "Hi \uD83D\uDE00" + string.Concat(Enumerable.Repeat("\uDB40\uDD01", 50)) + " a normal message";

        var result = ContactValidator.Validate(Valid(message: message));

        var error = Assert.Single(result.Errors);
        Assert.Equal("The message contains a character that isn't allowed.", error.Message);
    }

    [Fact]
    public void Validate_TwoVariationSelectorsInARowInAName_IsRejected()
    {
        var result = ContactValidator.Validate(Valid(name: "Ada \u2764\uFE0F\uFE0F"));

        var error = Assert.Single(result.Errors);
        Assert.Equal("Name contains a character that isn't allowed.", error.Message);
    }

    // Emoji newer than the runtime's Unicode 15.0 (U+1FAE9, Unicode 16) are not
    // invisible: phones send them, and a font without them draws a box.
    [Theory]
    [InlineData("Ada \uD83E\uDEE9")]
    [InlineData("\u182A\u1820\u1832\u180B\u1820\u1828")]
    [InlineData("Ada \uD83D\uDC41\uFE0F\u200D\uD83D\uDDE8\uFE0F")]
    public void Validate_NamesTheReviewedRulesMustKeep_AreValid(string name)
    {
        var result = ContactValidator.Validate(Valid(name: name));

        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.Message)));
    }

    [Theory]
    [InlineData("\uD83E\uDEE9\uD83E\uDEE9\uD83E\uDEE9\uD83E\uDEE9\uD83E\uDEE9\uD83E\uDEE9\uD83E\uDEE9\uD83E\uDEE9\uD83E\uDEE9\uD83E\uDEE9\uD83E\uDEE9\uD83E\uDEE9")]
    [InlineData("I see it \uD83D\uDC41\uFE0F\u200D\uD83D\uDDE8\uFE0F, thanks for asking.")]
    public void Validate_MessagesTheReviewedRulesMustKeep_AreValid(string message)
    {
        var result = ContactValidator.Validate(Valid(message: message));

        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.Message)));
    }

    [Theory]
    [InlineData("ada@m\u0131crosoft.com")]
    [InlineData("ada@paypa\u01C0.com")]
    [InlineData("ada@\u0138ra.no")]
    [InlineData("ada@\u01BFynn.com")]
    [InlineData("ada@e\u0301\u0302\u0303xample.com")]
    [InlineData("ada@ex1\u0301ample.com")]
    public void Validate_EmailDomainWithLookalikeOrStrayAccent_IsRejected(string email)
    {
        var result = ContactValidator.Validate(Valid(email: email));

        var error = Assert.Single(result.Errors);
        Assert.Equal("The part after the @ can only use Latin letters.", error.Message);
    }

    [Theory]
    [InlineData("info@ra\u0308ksmo\u0308rga\u030As.se")]
    [InlineData("ada@\u0142\u00F3d\u017A.pl")]
    [InlineData("ada@\u021Bar\u0103.ro")]
    [InlineData("ada@vi\u1EC7t.vn")]
    [InlineData("ada@vie\u0323\u0302t.vn")]
    public void Validate_EmailDomainsTheReviewedRulesMustKeep_AreValid(string email)
    {
        var result = ContactValidator.Validate(Valid(email: email));

        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.Message)));
    }

    // Review of #119: variation selectors spaced out to hide data, the dot above, and
    // boundaries each a mutation that passed every test.

    private static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

    [Theory]
    [InlineData("\u200D")] // zero-width joiner
    [InlineData("\u200B")] // zero-width space
    [InlineData(" ")]
    public void Validate_VariationSelectorsSpacedOutInAMessage_AreRejected(string separator)
    {
        // The first follows a letter, as a real one would; every later one follows the separator.
        var message = "Hello there, a normal message" + Repeat("\uFE0F" + separator, 20);

        var result = ContactValidator.Validate(Valid(message: message));

        var error = Assert.Single(result.Errors);
        Assert.Equal("The message contains a character that isn't allowed.", error.Message);
    }

    [Theory]
    [InlineData("H\uDB40\uDD01e\uDB40\uDD02llo there, a normal message")] // ideographic, after Latin letters
    [InlineData("H\uFE01ello there, a normal message")]
    [InlineData("Hello\u180B there, a normal message")] // Mongolian's, after a Latin letter
    [InlineData("\uFE0FHello there, a normal message")] // nothing before it
    [InlineData("Hello there 0\uFE00, a slashed zero")] // a standard sequence, refused as a known cost
    [InlineData("Hello e\u0301\uFE0F there, a normal message")] // after a mark
    public void Validate_VariationSelectorWhereItDoesNotApply_IsRejectedInAMessage(string message)
    {
        var result = ContactValidator.Validate(Valid(message: message));

        var error = Assert.Single(result.Errors);
        Assert.Equal("The message contains a character that isn't allowed.", error.Message);
    }

    [Theory]
    [InlineData("Ada\uFE0F\u200D\uFE0F\u200D\uFE0F\u200D\uFE0F\u200D")]
    [InlineData("Ada \uFE0F")]
    [InlineData("\uFE0FAda")]
    [InlineData("Ada\u180B")]
    [InlineData("Ad\uDB40\uDD00a")]
    public void Validate_VariationSelectorWhereItDoesNotApply_IsRejectedInAName(string name)
    {
        var result = ContactValidator.Validate(Valid(name: name));

        var error = Assert.Single(result.Errors);
        Assert.Equal("Name contains a character that isn't allowed.", error.Message);
    }

    [Theory]
    [InlineData("Ada \u2764\uFE0E")] // text style
    [InlineData("\u845B\uFE00 Taro")]
    [InlineData("\u845B\uDB40\uDDEF Taro")] // the last ideographic selector, U+E01EF
    [InlineData("\uD888\uDFB0\uDB40\uDD00 Taro")] // after U+323B0, CJK extension J (Unicode 17)
    [InlineData("\u182A\u1820\u1832\u180F\u1820\u1828")] // Mongolian's fourth, U+180F
    [InlineData("\u1820\u180B\u1828")] // after the first Mongolian letter, U+1820
    public void Validate_VariationSelectorsWhereTheyApply_AreValidInAName(string name)
    {
        var result = ContactValidator.Validate(Valid(name: name));

        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.Message)));
    }

    [Fact]
    public void Validate_KeycapEmojiInAMessage_IsValid()
    {
        var result = ContactValidator.Validate(Valid(message: "Pick option 1\uFE0F\u20E3, or write back here."));

        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.Message)));
    }

    [Theory]
    [InlineData("hr@mi\u0307crosoft.com")]
    [InlineData("hr@j\u0307ob.com")]
    [InlineData("hr@mI\u0307crosoft.com")] // a domain is lowercased when used, to i with a dot
    [InlineData("hr@m\u0130crosoft.com")] // the ready-made capital, the same
    [InlineData("ada@b\u0307ank.com")]
    [InlineData("ada@\u00E9\u0307.fr")] // on a letter with an accent already
    [InlineData("ada@e\u0301\u0307.fr")] // as a second accent
    [InlineData("ada@exa\u0305mple.com")] // overline: not one of the accents
    [InlineData("ada@e\u00D7ample.com")] // multiplication sign
    [InlineData("ada@a\u00F7b.com")] // division sign
    [InlineData("ada@\u013Fondon.com")]
    [InlineData("ada@co\u0140legi.cat")]
    [InlineData("ada@\u017Fhop.com")] // long s
    [InlineData("ada@\u021Cxample.com")] // yogh, just past Romanian's letters
    [InlineData("ada@\u0217x.com")] // just before them
    [InlineData("ada@\u1E86eb.com")] // just past Welsh's
    [InlineData("ada@\u1E7Fx.com")] // just before them
    public void Validate_EmailDomainWithLetterOrAccentOutsideTheLists_IsRejected(string email)
    {
        var result = ContactValidator.Validate(Valid(email: email));

        var error = Assert.Single(result.Errors);
        Assert.Equal("The part after the @ can only use Latin letters.", error.Message);
    }

    [Theory]
    [InlineData("ada@z\u0307abka.pl")]
    [InlineData("ada@c\u0307e\u0307g\u0307.mt")]
    [InlineData("ada@ka\u0328t.pl")] // ogonek
    [InlineData("ada@\u0218\u021B.ro")] // the ends of each range
    [InlineData("ada@\u1E80\u1E85.cymru")]
    [InlineData("ada@\u1EA0\u1EF9.vn")]
    [InlineData("ada@\u0100\u017E.lv")]
    public void Validate_EmailDomainsAtTheEdgesOfTheLists_AreValid(string email)
    {
        var result = ContactValidator.Validate(Valid(email: email));

        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.Message)));
    }

    [Theory]
    [InlineData("\uD83C\uDFF3")] // the white flag
    [InlineData("x")]
    public void Validate_FlagTagsAfterAnythingButTheBlackFlag_AreRejected(string before)
    {
        var message = "Greetings from " + before + Tags("gbeng") + CancelTag + ", I would like to talk.";

        var result = ContactValidator.Validate(Valid(message: message));

        var error = Assert.Single(result.Errors);
        Assert.Equal("The message contains a character that isn't allowed.", error.Message);
    }

    [Theory]
    [InlineData("Hello there \u2069 a closing isolate on its own.")]
    [InlineData("Hello there \u2068 a first-strong isolate on its own.")]
    public void Validate_LastDirectionControlsInMessage_AreRejected(string message)
    {
        var result = ContactValidator.Validate(Valid(message: message));

        var error = Assert.Single(result.Errors);
        Assert.Equal("The message contains a character that isn't allowed.", error.Message);
    }

    [Theory]
    [InlineData("Ada\u2800")] // blank Braille pattern
    [InlineData("Ada\u17B4")]
    [InlineData("Ada\u17B5")]
    [InlineData("Ada\uDB40\uDE00")] // U+E0200, unassigned but on the ignorable list
    [InlineData("Ada\uDB43\uDFFF")] // U+E0FFF, its end
    [InlineData("\u845B\uDB40\uDDF0 Taro")] // U+E01F0, just past the ideographic selectors
    public void Validate_BlankOrIgnorableCharacterInName_IsRejected(string name)
    {
        var result = ContactValidator.Validate(Valid(name: name));

        var error = Assert.Single(result.Errors);
        Assert.Equal("Name contains a character that isn't allowed.", error.Message);
    }

    // What the rules must keep letting through: real names and real messages.
    [Theory]
    [InlineData("Åsa Öberg-Ärlig", "Hej! Jag skulle vilja prata om en roll.")]
    [InlineData("José Núñez", "Line one\r\nLine two\n\tindented, with a tab.")]
    [InlineData("محمد\u200Cرضا", "Persian names use a zero-width non-joiner.")]
    [InlineData("Ada 👩\u200D💻", "A family emoji: 👨\u200D👩\u200D👧, joined by zero-width joiners.")]
    [InlineData("Zoë", "Ten chars!")]
    public void Validate_RealNamesAndMessages_AreValid(string name, string message)
    {
        var result = ContactValidator.Validate(Valid(name: name, message: message));

        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.Message)));
    }

    [Fact]
    public void Validate_MultipleBadFields_ReportsAllOfThem()
    {
        var result = ContactValidator.Validate(new ContactRequest
        {
            Name = "",
            Email = "nope",
            Message = "x"
        });

        Assert.Equal(3, result.Errors.Count);
    }

    [Fact]
    public void Validate_Null_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => ContactValidator.Validate(null!));
    }
}
