using AuditService.Domain;
using AuditService.Export;
using FluentAssertions;
using ServiceDefaults.Paging;
using Xunit;

namespace ServiceEndpoints.Tests;

public class AuditCsvWriterTests
{
    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("", "")]
    [InlineData(null, "")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("two\nlines", "\"two\nlines\"")]
    public void Cells_with_delimiters_quotes_or_line_breaks_are_quoted(string? value, string expected)
    {
        AuditCsvWriter.Escape(value).Should().Be(expected);
    }

    [Theory]
    [InlineData("=HYPERLINK(\"http://evil\")", "\"'=HYPERLINK(\"\"http://evil\"\")\"")]
    [InlineData("+1+1", "'+1+1")]
    [InlineData("-2", "'-2")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    public void A_cell_a_spreadsheet_would_run_as_a_formula_is_turned_into_text(string value, string expected)
    {
        AuditCsvWriter.Escape(value).Should().Be(expected);
    }

    [Fact]
    public void A_hostile_case_title_cannot_become_a_formula_in_an_exported_row()
    {
        var log = new AuditLog(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "CaseService", "Case", "1", "Create", "", "=cmd|' /C calc'!A0", "ip", "ua", "c", "t", "Success", "h");

        var csv = AuditCsvWriter.Write([log]);

        csv.Should().Contain("'=cmd").And.NotContain(",=cmd");
    }
}

public class PageRequestTests
{
    [Theory]
    [InlineData(null, null, 0, 20)]
    [InlineData(40, 5, 40, 5)]
    [InlineData(-1, 0, 0, 1)]
    [InlineData(0, 100, 0, 100)]
    [InlineData(0, 101, 0, 100)]
    [InlineData(0, int.MaxValue, 0, 100)]
    public void Untrusted_paging_values_are_clamped_to_safe_bounds(int? from, int? size, int expectedFrom, int expectedSize)
    {
        PageRequest.Of(from, size).Should().Be(new PageRequest(expectedFrom, expectedSize));
    }

    [Fact]
    public void An_endpoint_can_choose_its_own_default_and_maximum()
    {
        PageRequest.Of(null, null, defaultSize: 100, maxSize: 500).Size.Should().Be(100);
        PageRequest.Of(null, 9_999, defaultSize: 100, maxSize: 500).Size.Should().Be(500);
    }
}
