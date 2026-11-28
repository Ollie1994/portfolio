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
