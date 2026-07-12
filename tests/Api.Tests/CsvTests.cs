using Api.Modules.Catalog.Import;
using FluentAssertions;

namespace Api.Tests;

public class CsvTests
{
    private static readonly string[] AbColumns = ["a", "b"];

    [Fact]
    public void Parse_ShouldMapValues_ByHeaderName()
    {
        var rows = Csv.Parse("a,b\n1,2\n3,4\n", AbColumns);

        rows.Should().HaveCount(2);
        rows[0].Get("a").Should().Be("1");
        rows[1].Get("b").Should().Be("4");
        rows[1].LineNumber.Should().Be(3);
    }

    [Fact]
    public void Parse_ShouldTrimUnquotedValues_AndKeepQuotedVerbatim()
    {
        var rows = Csv.Parse("a,b\n  spaced  ,\" kept , verbatim \"\n", AbColumns);

        rows[0].Get("a").Should().Be("spaced");
        rows[0].Get("b").Should().Be(" kept , verbatim ");
    }

    [Fact]
    public void Parse_ShouldHandleEscapedQuotes_AndEmbeddedLineBreaks()
    {
        var rows = Csv.Parse("a,b\n\"say \"\"hi\"\"\",\"line1\nline2\"\nafter,break\n", AbColumns);

        rows[0].Get("a").Should().Be("say \"hi\"");
        rows[0].Get("b").Should().Be("line1\nline2");
        // The record after an embedded break still reports its physical line.
        rows[1].Get("a").Should().Be("after");
        rows[1].LineNumber.Should().Be(4);
    }

    [Fact]
    public void Parse_ShouldAcceptCrLf_AndSkipBlankLines()
    {
        var rows = Csv.Parse("a,b\r\n1,2\r\n\r\n3,4\r\n", AbColumns);

        rows.Should().HaveCount(2);
        rows[1].Get("a").Should().Be("3");
    }

    [Fact]
    public void Parse_ShouldReject_WrongValueCount()
    {
        var act = () => Csv.Parse("a,b\n1,2,3\n", AbColumns);
        act.Should().Throw<CsvFormatException>().WithMessage("*Line 2*3 value(s)*");
    }

    [Fact]
    public void Parse_ShouldReject_MissingRequiredColumn()
    {
        var act = () => Csv.Parse("a,c\n1,2\n", AbColumns);
        act.Should().Throw<CsvFormatException>().WithMessage("*Missing column(s): b*");
    }

    [Fact]
    public void Parse_ShouldReject_DuplicateHeader()
    {
        var act = () => Csv.Parse("a,a\n1,2\n", AbColumns);
        act.Should().Throw<CsvFormatException>().WithMessage("*Duplicate column 'a'*");
    }

    [Fact]
    public void Parse_ShouldReject_UnterminatedQuote()
    {
        var act = () => Csv.Parse("a,b\n\"open,2\n", AbColumns);
        act.Should().Throw<CsvFormatException>().WithMessage("*unterminated*");
    }

    [Fact]
    public void Parse_ShouldIgnoreByteOrderMark_AndMissingTrailingNewline()
    {
        var rows = Csv.Parse("﻿a,b\n1,2", AbColumns);

        rows.Should().HaveCount(1);
        rows[0].Get("a").Should().Be("1");
        rows[0].Get("b").Should().Be("2");
    }
}
