#:package Microsoft.CodeAnalysis.CSharp

using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

string[] publicApi = ["src/NextUnit.AspNetCore/", "src/NextUnit.Core/", "src/NextUnit.Platform/", "src/NextUnit.TestAdapter/"];

var root = Git("rev-parse", "--show-toplevel").Trim();
var start = Git("merge-base", args.FirstOrDefault() ?? "origin/main", "HEAD").Trim();
var tracked = Git("-C", root, "diff", "--name-only", "--no-renames", "-z", start, "--", "*.cs");
var untracked = Git("-C", root, "ls-files", "--others", "--exclude-standard", "-z", "--", "*.cs");
var existing = Git("-C", root, "ls-tree", "-r", "--name-only", "-z", start).Split('\0').ToHashSet();

var files = (tracked + untracked).Split('\0', StringSplitOptions.RemoveEmptyEntries).Distinct().AsParallel().AsOrdered()
    .Select(name =>
    {
        var path = Path.Join(root, name);
        var before = CommentLines(name, existing.Contains(name) ? Git("show", $"{start}:{name}") : "");
        var after = CommentLines(name, File.Exists(path) ? File.ReadAllText(path) : "");
        return (Name: name, Growth: after.Count - before.Count, Added: Except(after, before));
    })
    .ToArray();

var growth = files.Sum(file => file.Growth);
Console.WriteLine($"C# comment lines compared with {start[..9]}: {growth:+0;-0;0}");
if (growth <= 0)
{
    return 0;
}

Console.WriteLine("\nNew comment lines:");
foreach (var file in files)
{
    file.Added.ForEach(line => Console.WriteLine($"{file.Name}: {line}"));
}

Console.WriteLine("""

    A comment may only say why code differs from the standard implementation, where nobody could tell without it.
    Delete the others above. If all of them qualify, delete older ones that do not.
    XML comments on the public API are not counted. See docs/adr/0002-comment-budget.md.
    """);
return 1;

List<string> CommentLines(string name, string source)
{
    var tree = CSharpSyntaxTree.ParseText(source);
    var lines = tree.GetText().Lines;
    var trivia = tree.GetRoot().DescendantTrivia(descendIntoTrivia: true).ToArray();
    var comments = trivia
        .Where(item => IsDocumentation(item)
            ? !publicApi.Any(folder => name.StartsWith(folder, StringComparison.Ordinal)) || !DocumentsPublicApi(item)
            : item.IsKind(SyntaxKind.SingleLineCommentTrivia) || item.IsKind(SyntaxKind.MultiLineCommentTrivia))
        .SelectMany(item =>
        {
            var first = lines.IndexOf(item.FullSpan.Start);
            return Enumerable.Range(first, lines.IndexOf(item.FullSpan.End - 1) - first + 1);
        })
        .Distinct()
        .Select(line => lines[line].ToString().Trim());
    var disabled = trivia.Where(item => item.IsKind(SyntaxKind.DisabledTextTrivia))
        .SelectMany(item => CommentLines(name, item.ToString()));
    return [.. comments, .. disabled];
}

static bool IsDocumentation(SyntaxTrivia trivia) =>
    trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
    || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);

static bool DocumentsPublicApi(SyntaxTrivia trivia)
{
    var member = trivia.Token.Parent?.AncestorsAndSelf().OfType<MemberDeclarationSyntax>()
        .FirstOrDefault(node => node.GetFirstToken() == trivia.Token);
    if (member is null or BaseNamespaceDeclarationSyntax)
    {
        return false;
    }

    var ancestors = member.AncestorsAndSelf().ToArray();
    var scope = string.Join('.', ancestors.OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(node => node.Name));
    return !$"{scope}.".StartsWith("NextUnit.Internal.", StringComparison.Ordinal)
        && ancestors.OfType<MemberDeclarationSyntax>().Where(node => node is not BaseNamespaceDeclarationSyntax).All(IsPublic);
}

static bool IsPublic(MemberDeclarationSyntax member)
{
    var modifiers = member.Modifiers;
    return modifiers.Any(SyntaxKind.PublicKeyword)
        || (!modifiers.Any(SyntaxKind.PrivateKeyword)
            && (modifiers.Any(SyntaxKind.ProtectedKeyword)
                || (!modifiers.Any(SyntaxKind.InternalKeyword) && member.Parent is InterfaceDeclarationSyntax or EnumDeclarationSyntax)));
}

static List<string> Except(List<string> lines, List<string> known)
{
    var rest = known.CountBy(line => line).ToDictionary();
    return lines.Where(line => !rest.TryGetValue(line, out var count) || (rest[line] = count - 1) < 0).ToList();
}

static string Git(params string[] arguments)
{
    var start = new ProcessStartInfo("git", arguments) { RedirectStandardOutput = true, StandardOutputEncoding = System.Text.Encoding.UTF8 };
    using var process = Process.Start(start)!;
    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    return process.ExitCode == 0 ? output : throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed.");
}
