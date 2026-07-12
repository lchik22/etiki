using System.Text;

namespace Api.Modules.Catalog.Import;

public sealed class CsvFormatException(string message) : Exception(message);

/// <summary>One data record; the line number refers to the physical line the record starts on.</summary>
public sealed record CsvRow(int LineNumber, IReadOnlyDictionary<string, string> Fields)
{
    public string Get(string column) => Fields[column];
}

/// <summary>
/// Reader for the seed-file dialect: comma-separated, first record is the
/// header, quoted fields may contain commas, quotes ("" escapes), and line
/// breaks. Unquoted values are trimmed, since the files are hand-edited;
/// quoted values are kept verbatim.
/// </summary>
public static class Csv
{
    public static IReadOnlyList<CsvRow> Parse(string content, IReadOnlyList<string> requiredColumns)
    {
        var records = Tokenize(content);
        if (records.Count == 0)
        {
            throw new CsvFormatException("File is empty — a header row is required.");
        }

        var header = records[0].Values;
        var duplicate = header.GroupBy(h => h).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw new CsvFormatException($"Duplicate column '{duplicate.Key}' in header.");
        }

        var missing = requiredColumns.Where(c => !header.Contains(c)).ToList();
        if (missing.Count > 0)
        {
            throw new CsvFormatException($"Missing column(s): {string.Join(", ", missing)}.");
        }

        var rows = new List<CsvRow>(records.Count - 1);
        foreach (var record in records.Skip(1))
        {
            if (record.Values.Count == 1 && record.Values[0].Length == 0)
            {
                continue; // stray blank line
            }
            if (record.Values.Count != header.Count)
            {
                throw new CsvFormatException(
                    $"Line {record.LineNumber}: {record.Values.Count} value(s), header has {header.Count}.");
            }

            var fields = new Dictionary<string, string>(header.Count);
            for (var i = 0; i < header.Count; i++)
            {
                fields[header[i]] = record.Values[i];
            }

            rows.Add(new CsvRow(record.LineNumber, fields));
        }

        return rows;
    }

    private sealed record Record(int LineNumber, List<string> Values);

    private static List<Record> Tokenize(string content)
    {
        // A leading byte-order mark would otherwise glue itself to the first header.
        if (content.StartsWith('﻿'))
        {
            content = content[1..];
        }

        var records = new List<Record>();
        var values = new List<string>();
        var value = new StringBuilder();
        var inQuotes = false;
        var valueWasQuoted = false;
        var line = 1;
        var recordStartLine = 1;

        void FinishValue()
        {
            values.Add(valueWasQuoted ? value.ToString() : value.ToString().Trim());
            value.Clear();
            valueWasQuoted = false;
        }

        void FinishRecord()
        {
            FinishValue();
            records.Add(new Record(recordStartLine, [.. values]));
            values.Clear();
        }

        for (var i = 0; i < content.Length; i++)
        {
            var c = content[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < content.Length && content[i + 1] == '"')
                    {
                        value.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    if (c == '\n')
                    {
                        line++;
                    }
                    value.Append(c);
                }
                continue;
            }

            switch (c)
            {
                case '"' when !valueWasQuoted && value.ToString().Trim().Length == 0:
                    value.Clear();
                    inQuotes = true;
                    valueWasQuoted = true;
                    break;
                case ',':
                    FinishValue();
                    break;
                case '\r':
                    break;
                case '\n':
                    FinishRecord();
                    line++;
                    recordStartLine = line;
                    break;
                default:
                    value.Append(c);
                    break;
            }
        }

        if (inQuotes)
        {
            throw new CsvFormatException($"Line {recordStartLine}: unterminated quoted value.");
        }
        if (value.Length > 0 || valueWasQuoted || values.Count > 0)
        {
            FinishRecord();
        }

        return records;
    }
}
