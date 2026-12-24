using DocumentService.Files;
using FluentAssertions;
using Xunit;

namespace ServiceEndpoints.Tests;

public class FileNameTests
{
    [Theory]
    [InlineData("contract.pdf", "contract.pdf")]
    [InlineData("Vertrag Müller 2026.pdf", "Vertrag Müller 2026.pdf")]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData(@"C:\Users\ada\brief.docx", "brief.docx")]
    [InlineData("a\r\nSet-Cookie: x=1.pdf", "a__Set-Cookie_ x=1.pdf")]
    [InlineData("say \"hello\" <now>?.txt", "say _hello_ _now__.txt")]
    [InlineData("invoice\u202Egpj.exe", "invoice_gpj.exe")]
    [InlineData("  trailing. . ", "trailing")]
    [InlineData(".env", ".env")]
    public void A_name_is_reduced_to_one_that_is_safe_everywhere(string sent, string kept) =>
        FileNames.Sanitize(sent).Should().Be(kept);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("..")]
    [InlineData("folder/")]
    public void A_name_with_nothing_usable_in_it_becomes_file(string? sent) =>
        FileNames.Sanitize(sent).Should().Be("file");

    [Fact]
    public void A_long_name_is_cut_and_keeps_its_extension()
    {
        var kept = FileNames.Sanitize(new string('a', 400) + ".docx");

        kept.Should().HaveLength(FileNames.MaxLength).And.EndWith(".docx");
    }

    [Fact]
    public void Cutting_a_long_name_never_splits_a_character_made_of_two_parts()
    {
        // Each emoji is two UTF-16 units, so an even cut point falls inside one once the leading letter shifts them.
        var kept = FileNames.Sanitize("a" + string.Concat(Enumerable.Repeat("\U0001F4C4", 200)));

        kept.Length.Should().BeLessThanOrEqualTo(FileNames.MaxLength);
        char.IsHighSurrogate(kept[^1]).Should().BeFalse();
    }
}

public class ContentTypeTests
{
    [Theory]
    [InlineData("a.pdf", "application/pdf")]
    [InlineData("A.PDF", "application/pdf")]
    [InlineData("photo.jpeg", "image/jpeg")]
    [InlineData("letter.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document")]
    [InlineData("page.html", ContentTypes.Unknown)]
    [InlineData("drawing.svg", ContentTypes.Unknown)]
    [InlineData("script.js", ContentTypes.Unknown)]
    [InlineData("no-extension", ContentTypes.Unknown)]
    public void Only_listed_kinds_of_file_get_their_own_type(string fileName, string type) =>
        ContentTypes.ForFileName(fileName).Should().Be(type);
}
