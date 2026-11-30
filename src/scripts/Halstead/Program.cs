using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

var solution = Path.GetFullPath(args.Single());
var solutionDirectory = Path.GetDirectoryName(solution)!;
var projects = XDocument.Load(solution).Descendants("Project")
    .Select(project => (string)project.Attribute("Path")!);
var sources = projects
    .Select(project => Path.GetDirectoryName(Path.Combine(solutionDirectory, project))!)
    .SelectMany(FindSources)
    .Distinct(StringComparer.Ordinal)
    .Order(StringComparer.Ordinal);

Console.WriteLine("File\tDistinct operators\tDistinct operands\tOperators\tOperands\tVolume\tDifficulty\tEffort");
foreach (var path in sources)
{
    var source = File.ReadAllText(path);
    var root = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest)).GetRoot();
    var tokens = root.DescendantTokens().Where(IsCountedToken).ToArray();
    var operands = tokens.Where(IsOperand).ToArray();
    var operators = tokens.Where(token => !IsOperand(token)).ToArray();
    var distinctOperands = operands.Select(token => (token.Kind(), token.ValueText)).Distinct().Count();
    var distinctOperators = operators.Select(token => token.Kind()).Distinct().Count();
    var vocabulary = distinctOperators + distinctOperands;
    var volume = vocabulary == 0 ? 0 : tokens.Length * Math.Log2(vocabulary);
    var difficulty = distinctOperands == 0 ? 0 : distinctOperators / 2.0 * operands.Length / distinctOperands;
    var file = Path.GetRelativePath(solutionDirectory, path);
    Console.WriteLine(FormattableString.Invariant(
        $"{file}\t{distinctOperators}\t{distinctOperands}\t{operators.Length}\t{operands.Length}\t{volume:F2}\t{difficulty:F2}\t{volume * difficulty:F2}"));
}

static IEnumerable<string> FindSources(string directory)
{
    return Directory.EnumerateFiles(directory, "*.cs").Where(path => !IsGenerated(path))
        .Concat(Directory.EnumerateDirectories(directory)
            .Where(path => Path.GetFileName(path) is not ("bin" or "obj"))
            .SelectMany(FindSources));
}

static bool IsGenerated(string path)
{
    return path.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(".feature.cs", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith("ModelSnapshot.cs", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase);
}

static bool IsCountedToken(SyntaxToken token)
{
    return !token.IsMissing && token.Kind() is not (
        SyntaxKind.EndOfFileToken or SyntaxKind.SemicolonToken or SyntaxKind.CommaToken
        or SyntaxKind.OpenParenToken or SyntaxKind.CloseParenToken
        or SyntaxKind.OpenBraceToken or SyntaxKind.CloseBraceToken
        or SyntaxKind.OpenBracketToken or SyntaxKind.CloseBracketToken
        or SyntaxKind.InterpolatedStringEndToken or SyntaxKind.InterpolatedRawStringEndToken);
}

static bool IsOperand(SyntaxToken token)
{
    return token.Kind() is SyntaxKind.IdentifierToken or SyntaxKind.NumericLiteralToken
        or SyntaxKind.CharacterLiteralToken or SyntaxKind.StringLiteralToken
        or SyntaxKind.SingleLineRawStringLiteralToken or SyntaxKind.MultiLineRawStringLiteralToken
        or SyntaxKind.Utf8StringLiteralToken or SyntaxKind.Utf8SingleLineRawStringLiteralToken
        or SyntaxKind.Utf8MultiLineRawStringLiteralToken or SyntaxKind.InterpolatedStringTextToken
        or SyntaxKind.TrueKeyword or SyntaxKind.FalseKeyword or SyntaxKind.NullKeyword
        or SyntaxKind.ThisKeyword or SyntaxKind.BaseKeyword;
}
