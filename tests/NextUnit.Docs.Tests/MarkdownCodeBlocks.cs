namespace NextUnit.Docs.Tests;

internal sealed record MarkdownCodeBlock(string DocumentName, int FenceLine, string InfoString, string Code)
{
    public string Language => Tokens.Length == 0 ? string.Empty : Tokens[0];

    public IReadOnlyList<string> Annotations => Tokens.Length == 0 ? [] : Tokens[1..];

    public string Location => $"{DocumentName} line {FenceLine}";

    private string[] Tokens => InfoString.Split(' ', StringSplitOptions.RemoveEmptyEntries);
}

internal static class MarkdownCodeBlocks
{
    private const string Fence = "```";

    public static IReadOnlyList<MarkdownCodeBlock> Parse(string documentName, string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var blocks = new List<MarkdownCodeBlock>();

        for (var index = 0; index < lines.Length; index++)
        {
            if (!lines[index].TrimStart().StartsWith(Fence, StringComparison.Ordinal))
            {
                continue;
            }

            var fenceLine = index + 1;
            var infoString = lines[index].Trim().TrimStart('`').Trim();
            var body = new List<string>();

            index++;
            while (index < lines.Length && !string.Equals(lines[index].Trim(), Fence, StringComparison.Ordinal))
            {
                body.Add(lines[index]);
                index++;
            }

            if (index >= lines.Length)
            {
                throw new InvalidOperationException(
                    $"{documentName}: the code fence opened on line {fenceLine} is never closed.");
            }

            blocks.Add(new MarkdownCodeBlock(documentName, fenceLine, infoString, string.Join('\n', body)));
        }

        return blocks;
    }
}
