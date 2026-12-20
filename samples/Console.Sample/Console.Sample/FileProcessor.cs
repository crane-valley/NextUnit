namespace Console.Sample;

/// <summary>
/// Processes text files and generates reports.
/// </summary>
public class FileProcessor
{
    /// <summary>
    /// Analyzes a text file and returns statistics.
    /// </summary>
    public FileStatistics AnalyzeFile(string content)
    {
        if (string.IsNullOrEmpty(content))
        {
            return new FileStatistics();
        }

        var lineCount = ReadLines(content).Count();
        var words = content.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        return new FileStatistics
        {
            LineCount = lineCount,
            WordCount = words.Length,
            CharacterCount = content.Length,
            NonWhitespaceCharacterCount = content.Count(c => !char.IsWhiteSpace(c)),
            AverageWordsPerLine = lineCount > 0 ? (double)words.Length / lineCount : 0
        };
    }

    /// <summary>
    /// Filters lines based on a predicate.
    /// </summary>
    public IEnumerable<string> FilterLines(string content, Func<string, bool> predicate)
    {
        if (string.IsNullOrEmpty(content))
        {
            return Enumerable.Empty<string>();
        }

        return ReadLines(content).Where(predicate);
    }

    /// <summary>
    /// Finds lines containing a specific search term.
    /// </summary>
    public IEnumerable<LineMatch> SearchLines(string content, string searchTerm, bool caseSensitive = false)
    {
        if (string.IsNullOrEmpty(content) || string.IsNullOrEmpty(searchTerm))
        {
            return Enumerable.Empty<LineMatch>();
        }

        var comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var lineNumber = 0;
        var matches = new List<LineMatch>();

        foreach (var line in ReadLines(content))
        {
            lineNumber++;
            if (line.Contains(searchTerm, comparison))
            {
                matches.Add(new LineMatch
                {
                    LineNumber = lineNumber,
                    Content = line,
                    MatchCount = CountOccurrences(line, searchTerm, comparison)
                });
            }
        }

        return matches;
    }

    private static IEnumerable<string> ReadLines(string content)
    {
        using var reader = new StringReader(content);
        while (reader.ReadLine() is { } line)
        {
            yield return line;
        }
    }

    private static int CountOccurrences(string text, string searchTerm, StringComparison comparison)
    {
        int count = 0;
        int index = 0;

        while ((index = text.IndexOf(searchTerm, index, comparison)) != -1)
        {
            count++;
            index += searchTerm.Length;
        }

        return count;
    }
}

/// <summary>
/// Statistics about a file.
/// </summary>
public class FileStatistics
{
    public int LineCount { get; init; }
    public int WordCount { get; init; }
    public int CharacterCount { get; init; }
    public int NonWhitespaceCharacterCount { get; init; }
    public double AverageWordsPerLine { get; init; }
}

/// <summary>
/// Represents a line that matches a search term.
/// </summary>
public class LineMatch
{
    public int LineNumber { get; init; }
    public string Content { get; init; } = string.Empty;
    public int MatchCount { get; init; }
}
