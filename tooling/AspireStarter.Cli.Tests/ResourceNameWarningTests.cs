using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AspireStarter.Cli.Tests;

// `--resource Task` scaffolds an entity that hides .NET's Task, and `--resource Event` scaffolds
// `var event`. Neither result compiles.
// `dotnet new` cannot refuse a free-text value, so aspire-base warns instead. These run the real
// template.json through `dotnet new` in a temporary hive, so nothing installed on the machine changes.
public sealed class ResourceNameWarningTests : IDisposable
{
    private const string Warning = "clashes with a .NET type, a type of the scaffold or a C# keyword";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "aspire-starter-resource-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [Theory]
    [InlineData("Task")]
    [InlineData("Case")]
    [InlineData("Event")]
    [InlineData("Class")]
    [InlineData("Param")]
    [InlineData("Await")]
    [InlineData("Record")]
    [InlineData("Home")]
    [InlineData("Typography")]
    public async Task AClashingResourceName_PrintsAWarning(string resource)
    {
        var output = await Scaffold(resource);

        output.ShouldContain(Warning);
        output.ShouldContain("will not compile");
        output.ShouldContain("Scaffold again with another noun, such as WorkItem");
    }

    [Theory]
    [InlineData("Product")]
    [InlineData("TaskItem")]
    [InlineData("User")]
    [InlineData("Group")]
    public async Task AnOrdinaryResourceName_PrintsNoWarning(string resource)
    {
        var output = await Scaffold(resource);

        output.ShouldNotContain(Warning);
        output.ShouldNotContain("will not compile");
    }

    [Fact]
    public void TheList_HoldsTheClashingNames()
    {
        var pattern = ClashPattern();

        string[] names =
        [
            "Action", "Activity", "Appearance", "Array", "Attribute", "Barrier", "Buffer", "Case", "Console",
            "Controller", "DateTime", "Delegate", "Directory", "Endpoint", "Enum", "Environment", "Exception", "File",
            "Flag", "Guid", "Host", "Index", "Lock", "Math", "Monitor", "Mutex", "Object", "Orientation", "Path",
            "Program", "Random", "Range", "Response", "Route", "Semaphore", "Stream", "String", "Task", "Thread",
            "Timer", "Type", "Uri", "Version",
        ];

        foreach (var name in names)
        {
            Regex.IsMatch(name, pattern).ShouldBeTrue(name);
            Regex.IsMatch(name + "Item", pattern).ShouldBeFalse(name + "Item");
            Regex.IsMatch("Work" + name, pattern).ShouldBeFalse("Work" + name);
        }
    }

    // The scaffold also uses the name in lower case, as in `var widget`, so casing does not save a keyword.
    [Fact]
    public void TheList_HoldsEveryCSharpKeyword()
    {
        var pattern = ClashPattern();
        var keywords = SyntaxFacts.GetReservedKeywordKinds().Select(SyntaxFacts.GetText).ToArray();

        keywords.ShouldContain("event");
        foreach (var keyword in keywords)
        {
            var pascal = char.ToUpperInvariant(keyword[0]) + keyword[1..];
            foreach (var name in new[] { keyword, pascal, keyword.ToUpperInvariant() })
            {
                Regex.IsMatch(name, pattern).ShouldBeTrue(name);
                Regex.IsMatch(name + "Item", pattern).ShouldBeFalse(name + "Item");
                Regex.IsMatch("Work" + name, pattern).ShouldBeFalse("Work" + name);
            }
        }

        Regex.IsMatch("ForEach", pattern).ShouldBeTrue();

        // Only the keywords and Param ignore case; the type names do not.
        Regex.IsMatch("task", pattern).ShouldBeFalse();
    }

    // A contextual keyword is a legal name in most places, so the scaffold's own code decides which ones
    // clash. Record is not found here: it parses, and fails because one method already has a `record`.
    [Fact]
    public void TheList_HoldsEveryContextualKeywordThatDoesNotParse()
    {
        var pattern = ClashPattern();
        var root = Path.GetDirectoryName(RepoPaths.File("template.slnx"))!;
        var sources = new[] { "base-project", "event-project" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(root, d), "*.cs", SearchOption.AllDirectories))
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(f => !Regex.IsMatch(f, "/(bin|obj|node_modules)/"))
            .Select(f => (File: f, Code: File.ReadAllText(Path.Combine(root, f))))
            .Where(s => s.Code.Contains("widget", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var broken = new Dictionary<string, string>();
        foreach (var keyword in SyntaxFacts.GetContextualKeywordKinds().Select(SyntaxFacts.GetText))
        {
            var pascal = char.ToUpperInvariant(keyword[0]) + keyword[1..];
            var error = sources
                .SelectMany(s => CSharpSyntaxTree.ParseText(s.Code.Replace("Widget", pascal).Replace("widget", keyword), path: s.File).GetDiagnostics())
                .FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error);
            if (error is not null) broken[keyword] = $"{pascal}: {error}";
        }

        broken.Keys.ShouldContain("await");
        broken.Where(b => !Regex.IsMatch(char.ToUpperInvariant(b.Key[0]) + b.Key[1..], pattern)).Select(b => b.Value).ShouldBeEmpty(
            "these contextual keywords do not parse as a resource: add them to resourceClashes in templating/aspire-base/template.json");
    }

    // Read from the scaffold's own code, so a type the scaffold starts to use cannot be forgotten.
    [Fact]
    public void TheList_HoldsEveryNameTheScaffoldUses()
    {
        var pattern = ClashPattern();
        var names = ScaffoldNames.Read(Path.GetDirectoryName(RepoPaths.File("template.slnx"))!);

        foreach (var known in new[] { "Task", "Activity", "Case", "Home", "Typography", "MessageIntent", "Data" })
        {
            names.Keys.ShouldContain(known);
        }

        names.Keys.ShouldNotContain("User");

        names.Where(n => !Regex.IsMatch(n.Key, pattern)).Select(n => $"{n.Key} ({n.Value})").ShouldBeEmpty(
            "these names clash with a resource of the same name: add them to resourceClashes in templating/aspire-base/template.json");
    }

    [Fact]
    public void TheWarning_ComesBeforeTheRestore()
    {
        using var template = JsonDocument.Parse(File.ReadAllText(TemplateJson));

        template.RootElement.GetProperty("postActions").EnumerateArray()
            .Select(a => (a.GetProperty("id").GetString(), a.GetProperty("condition").GetString()))
            .ShouldBe([("resourceClashWarning", "(resourceClashes)"), ("restore", "(!skipRestore)")]);
    }

    [Fact]
    public void TheReadme_SaysWhichNamesToAvoid()
    {
        // Through templating/, so a README.md nearer the test output cannot be found instead.
        var readme = File.ReadAllText(RepoPaths.File("templating/../README.md")).ReplaceLineEndings("\n");
        var paragraph = readme.Split("\n\n").Single(p => p.StartsWith("**A scaffold arrives with your noun"));

        paragraph.ReplaceLineEndings(" ").ShouldContain(
            "Do not pass the name of a .NET type, such as `Task`, or a C# keyword, such as `Event`");
    }

    private static string TemplateJson => RepoPaths.File("templating/aspire-base/template.json");

    private static string ClashPattern()
    {
        using var template = JsonDocument.Parse(File.ReadAllText(TemplateJson));
        return template.RootElement.GetProperty("symbols").GetProperty("resourceClashes")
            .GetProperty("parameters").GetProperty("pattern").GetString()!;
    }

    private async Task<string> Scaffold(string resource)
    {
        var template = Path.Combine(_root, "pack");
        Directory.CreateDirectory(Path.Combine(template, ".template.config"));
        File.Copy(TemplateJson, Path.Combine(template, ".template.config", "template.json"));
        await File.WriteAllTextAsync(Path.Combine(template, "Widget.cs"), "public class Widget;\n");

        var hive = Path.Combine(_root, "hive");
        var scaffold = Path.Combine(_root, "out");
        await DotnetNew("install", template, "--debug:custom-hive", hive);
        var output = await DotnetNew("aspire-base", "-n", "Probe", "-o", scaffold, "--resource", resource,
            "--skipRestore", "true", "--no-update-check", "--debug:custom-hive", hive);

        // Without this, a run that scaffolded nothing would pass as "no warning".
        (await File.ReadAllTextAsync(Path.Combine(scaffold, resource + ".cs"))).ShouldBe($"public class {resource};\n");
        return output;
    }

    private async Task<string> DotnetNew(params string[] args)
    {
        var info = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = _root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        info.ArgumentList.Add("new");
        foreach (var arg in args) info.ArgumentList.Add(arg);

        using var process = Process.Start(info)!;
        var stderr = process.StandardError.ReadToEndAsync();
        var output = await process.StandardOutput.ReadToEndAsync() + await stderr;
        await process.WaitForExitAsync();

        process.ExitCode.ShouldBe(0, output);
        return output;
    }

    // The names a resource cannot take, each with a file that uses it. Syntax only: the scaffold's
    // packages are not restored here, so nothing can be bound to a symbol.
    private static class ScaffoldNames
    {
        private const string PagesNamespace = "Template.Blazor.Maui.Pages";

        // The namespaces the entity is in: the API's, the events slice's and the Blazor client's.
        private static readonly string[] EntityNamespaces =
            ["template.data", "template.events.Domain", PagesNamespace + ".Providers"];

        // Names the reader finds that do not clash, each with its reason. To add one, scaffold with it
        // first (ui-blazor and events added) and see it compile.
        private static readonly Dictionary<string, string> Exceptions = new()
        {
            ["Dictionary"] = "used only as Dictionary<,>, which a resource without type arguments does not hide",
            ["Func"] = "used only as Func<>, as above",
            ["List"] = "used only as List<>, as above",
            ["Request"] = "a member ControllerBase gives the controller, and a member wins over a type",
            ["Logging"] = "only in Microsoft.Extensions.Logging, where nothing names the entity",
            ["Migrations"] = "only in the migrations projects, where nothing names the entity",
            ["Web"] = "only in the WebAssembly host, where nothing names the entity",
            ["WinUI"] = "only in the MAUI host, where nothing names the entity",
            ["Template"] = "the root namespace of the Blazor projects, which -n renames",
        };

        public static SortedDictionary<string, string> Read(string root)
        {
            var files = new[] { "base-project", "event-project" }
                .SelectMany(d => Directory.EnumerateFiles(Path.Combine(root, d), "*", SearchOption.AllDirectories))
                .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
                .Where(f => !Regex.IsMatch(f, "/(bin|obj|node_modules)/"))
                .ToArray();

            var pages = $"base-project/src/ui/blazor/{PagesNamespace}/";
            var sources = files.Where(f => f.EndsWith(".cs"))
                .Select(f => (File: f, Root: Parse(f, File.ReadAllText(Path.Combine(root, f)))))
                .Concat(files.Where(f => f.StartsWith(pages) && f.EndsWith(".razor"))
                    .Select(f => (File: f, Root: Parse(f, RazorCode.ToCSharp(
                        File.ReadAllText(Path.Combine(root, f)),
                        Path.GetFileNameWithoutExtension(f),
                        (PagesNamespace + "/" + Path.GetDirectoryName(f[pages.Length..])).TrimEnd('/').Replace('/', '.').Replace('\\', '.'))))))
                .ToArray();

            var types = sources.SelectMany(s => s.Root.DescendantNodes().OfType<TypeDeclarationSyntax>())
                .ToLookup(t => t.Identifier.ValueText);

            var found = sources.Where(s => s.File.EndsWith(".razor") || SeesTheEntity(s.Root))
                .SelectMany(s => TypeNames(s.Root, types).Concat(DeclaredTypes(s.Root)).Select(n => (Name: n, s.File)))
                .Concat(sources.SelectMany(s => NamespaceSegments(s.Root).Select(n => (Name: n, s.File))));

            var names = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var (name, file) in found)
            {
                // A resource is PascalCase, and a name holding Widget is renamed with it.
                if (char.IsUpper(name[0]) && !name.Contains("Widget") && !Exceptions.ContainsKey(name))
                {
                    names.TryAdd(name, file);
                }
            }

            return names;
        }

        private static CompilationUnitSyntax Parse(string file, string code)
        {
            var tree = CSharpSyntaxTree.ParseText(code);

            // Code that does not parse would hide the names in it.
            tree.GetDiagnostics().Select(d => d.ToString()).ShouldBeEmpty($"{file} was not read as C#:\n{code}");
            return tree.GetCompilationUnitRoot();
        }

        private static bool SeesTheEntity(CompilationUnitSyntax root) =>
            root.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>().Select(n => n.Name.ToString())
                .Any(n => EntityNamespaces.Any(e => n == e || n.StartsWith(e + ".")))
            || root.DescendantNodes().OfType<UsingDirectiveSyntax>()
                .Any(u => u.Alias is null && EntityNamespaces.Contains(u.Name?.ToString()));

        private static IEnumerable<string> DeclaredTypes(SyntaxNode root) =>
            root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>().Select(t => t.Identifier.ValueText)
                .Concat(root.DescendantNodes().OfType<DelegateDeclarationSyntax>().Select(t => t.Identifier.ValueText));

        private static IEnumerable<string> NamespaceSegments(SyntaxNode root) =>
            root.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>().SelectMany(n => n.Name.ToString().Split('.'));

        private static IEnumerable<string> TypeNames(SyntaxNode root, ILookup<string, TypeDeclarationSyntax> types)
        {
            foreach (var simple in root.DescendantNodes(n => n is not UsingDirectiveSyntax).OfType<SimpleNameSyntax>())
            {
                var name = simple.Identifier.ValueText;

                // `System` in `System.Guid` is what a resource can hide; `Guid` there is not, nor is a name after `global::`.
                ExpressionSyntax whole = simple;
                while (whole.Parent is QualifiedNameSyntax qualified && qualified.Left == whole) whole = qualified;
                if (whole.Parent is QualifiedNameSyntax or AliasQualifiedNameSyntax or BaseNamespaceDeclarationSyntax) continue;

                if (whole.Parent is AttributeSyntax)
                {
                    // `[Fact]` is FactAttribute. A resource named Fact is no attribute, so C# passes over it.
                    yield return whole != simple || name.EndsWith("Attribute") ? name : name + "Attribute";
                }
                else if (SyntaxFacts.IsInTypeOnlyContext(whole))
                {
                    if (!IsTypeParameter(simple, name)) yield return name;
                }
                else if (StartsAnExpression(simple) && !IsTypeParameter(simple, name) && !IsMemberOrLocal(simple, name, types))
                {
                    yield return name;
                }
            }
        }

        // `Math.Max`, `is not Widget` and `nameof(Widget)`.
        private static bool StartsAnExpression(SimpleNameSyntax name) =>
            name.Parent is MemberAccessExpressionSyntax access && access.Expression == name
            || name.Parent is ConstantPatternSyntax
            || name.Parent is ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" } } };

        private static bool IsTypeParameter(SyntaxNode node, string name) =>
            node.Ancestors().SelectMany(a => a.ChildNodes().OfType<TypeParameterListSyntax>())
                .Any(l => l.Parameters.Any(p => p.Identifier.ValueText == name));

        private static bool IsMemberOrLocal(SyntaxNode node, string name, ILookup<string, TypeDeclarationSyntax> types)
        {
            var enclosing = node.Ancestors().OfType<TypeDeclarationSyntax>().ToArray();
            if (enclosing.Any(t => HasMember(t.Identifier.ValueText, name, types, []))) return true;

            var member = node.Ancestors().TakeWhile(a => a is not TypeDeclarationSyntax).LastOrDefault();
            return member is not null && member.DescendantNodesAndSelf().Any(d => name == d switch
            {
                ParameterSyntax p => p.Identifier.ValueText,
                VariableDeclaratorSyntax v => v.Identifier.ValueText,
                SingleVariableDesignationSyntax v => v.Identifier.ValueText,
                ForEachStatementSyntax f => f.Identifier.ValueText,
                _ => null,
            });
        }

        // The type's own members, its other parts' and those it inherits from a type of the scaffold.
        private static bool HasMember(string type, string name, ILookup<string, TypeDeclarationSyntax> types, HashSet<string> seen) =>
            seen.Add(type) && types[type].Any(t =>
                t.ParameterList?.Parameters.Any(p => p.Identifier.ValueText == name) == true
                || t.Members.Any(m => m switch
                {
                    PropertyDeclarationSyntax p => p.Identifier.ValueText == name,
                    BaseFieldDeclarationSyntax f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name),
                    EventDeclarationSyntax e => e.Identifier.ValueText == name,
                    _ => false,
                })
                || t.BaseList?.Types.Any(b => HasMember(
                    b.Type.DescendantNodesAndSelf().OfType<SimpleNameSyntax>().First().Identifier.ValueText, name, types, seen)) == true);
    }

    // The C# in a .razor file, as a class that is only ever parsed. Text, comments and tag names are
    // not in it: Razor writes the component a tag stands for in full, so a resource cannot hide it.
    private sealed class RazorCode
    {
        private static readonly Regex Directive = new(
            @"^@(?<name>using|inject|inherits|implements|attribute|layout|typeparam|page|namespace|rendermode|preservewhitespace)\b(?![ \t]*\()[ \t]*(?<value>.*?)[ \t\r]*$",
            RegexOptions.Multiline);
        private static readonly Regex Header = new(
            @"\G(?<at>(?<!\w)@|(?<=^[ \t}]*)(?:else[ \t]+)?)(?<code>(?:if|foreach|for|while|switch|using|lock)\s*)(?=\()", RegexOptions.Multiline);
        private static readonly Regex Line = new(@"\G(?<=^[ \t]*)\w.*[;:](?=[ \t\r]*$)", RegexOptions.Multiline);
        private static readonly Regex Tag = new(@"\G<(?<name>[A-Za-z][\w.]*)");
        private static readonly Regex Attribute = new(@"\G(?<=\s)(?<name>@?[\w:.-]+)=(?<quote>[""'])");
        private static readonly Regex Implicit = new(@"\G(?<!\w)@(?=[A-Za-z_])(?:await\s+)?\w+");
        private static readonly Regex Access = new(@"\G\??\.[A-Za-z_]\w*");

        private readonly StringBuilder _statements = new();

        public static string ToCSharp(string razor, string name, string @namespace)
        {
            razor = Regex.Replace(razor, @"@\*.*?\*@", "", RegexOptions.Singleline);

            var members = new StringBuilder();
            while (Regex.Match(razor, @"^@(?:code|functions)\s*(?={)", RegexOptions.Multiline) is { Success: true } code)
            {
                var start = code.Index + code.Length;
                var end = Balanced(razor, start);
                members.AppendLine(razor[(start + 1)..(end - 1)]);
                razor = razor.Remove(code.Index, end - code.Index);
            }

            List<string> usings = [], attributes = [], parameters = [], bases = [];
            razor = Regex.Replace(razor, "<!--.*?-->", "", RegexOptions.Singleline);
            razor = Directive.Replace(razor, d =>
            {
                var value = d.Groups["value"].Value.TrimEnd(';');
                switch (d.Groups["name"].Value)
                {
                    case "using": usings.Add($"using {value};"); break;
                    case "inject": members.AppendLine($"{value} {{ get; set; }}"); break;
                    case "inherits": bases.Insert(0, value); break;
                    case "implements": bases.Add(value); break;
                    case "attribute": attributes.Add(value); break;
                    case "layout": attributes.Add($"[Layout(typeof({value}))]"); break;
                    case "typeparam": parameters.Add(value.Split(' ')[0]); break;
                }

                return "";
            });

            var reader = new RazorCode();
            reader.Markup(razor);

            return $$"""
                {{string.Join('\n', usings)}}
                namespace {{@namespace}};
                {{string.Join('\n', attributes)}}
                class {{name}}{{(parameters.Count == 0 ? "" : $"<{string.Join(", ", parameters)}>")}} {{(bases.Count == 0 ? "" : ": " + string.Join(", ", bases))}}
                {
                async void Markup()
                {
                {{reader._statements}}
                }
                {{members}}
                }
                """;
        }

        private void Markup(string text)
        {
            var component = false;
            for (var i = 0; i < text.Length;)
            {
                if (Header.Match(text, i) is { Success: true } header)
                {
                    var open = header.Index + header.Length;
                    var end = Balanced(text, open);
                    var code = header.Groups["code"].Value + text[open..end] + " { }";

                    // Without an @ it may be text that reads like code.
                    var isCode = header.Groups["at"].Value == "@" || IsStatement(code);
                    if (isCode) _statements.AppendLine(code);
                    i = isCode ? end : open;
                }
                else if (Line.Match(text, i) is { Success: true } line && IsStatement(AsStatement(line.Value)))
                {
                    _statements.AppendLine("{ " + AsStatement(line.Value) + " }");
                    i += line.Length;
                }
                else if (Tag.Match(text, i) is { Success: true } tag)
                {
                    component = char.IsUpper(tag.Groups["name"].Value.Split('.')[^1][0]);
                    i += tag.Length;
                }
                else if (Attribute.Match(text, i) is { Success: true } attribute)
                {
                    var start = i + attribute.Length;
                    var end = start;
                    while (text[end] != attribute.Groups["quote"].Value[0])
                    {
                        end = text[end] == '@' && text[end + 1] == '(' ? Balanced(text, end + 1) : end + 1;
                    }

                    AttributeValue(attribute.Groups["name"].Value, text[start..end], component);
                    i = end + 1;
                }
                else if (string.CompareOrdinal(text, i, "@@", 0, 2) == 0)
                {
                    i += 2;
                }
                else if (string.CompareOrdinal(text, i, "@(", 0, 2) == 0)
                {
                    var end = Balanced(text, i + 1);
                    _statements.AppendLine($"_ = {text[(i + 1)..end]};");
                    i = end;
                }
                else if (Implicit.Match(text, i) is { Success: true } expression)
                {
                    var end = i + expression.Length;
                    while (end < text.Length)
                    {
                        if (Access.Match(text, end) is { Success: true } access) end += access.Length;
                        else if (text[end] is '(' or '[') end = Balanced(text, end);
                        else break;
                    }

                    _statements.AppendLine($"_ = {text[(i + 1)..end]};");
                    i = end;
                }
                else
                {
                    i++;
                }
            }
        }

        // `Typo="Typography.Body"` is C# without an @, because the attribute is a component's. What does
        // not parse, such as `Title="Style guide"`, is text, with C# only after an @.
        private void AttributeValue(string name, string value, bool component)
        {
            var code = value.StartsWith('@') ? value[1..] : value;
            if ((component || name[0] == '@') && !SyntaxFactory.ParseExpression(code).ContainsDiagnostics)
            {
                _statements.AppendLine(Regex.IsMatch(name, "^T[A-Z]") ? $"_ = default({code});" : $"_ = {code};");
            }
            else
            {
                Markup(value);
            }
        }

        private static string AsStatement(string line) => line.StartsWith("case ") ? $"switch (0) {{ {line} break; }}" : line;

        private static bool IsStatement(string code) => !SyntaxFactory.ParseStatement(code).ContainsDiagnostics;

        // The end of the bracketed code that starts at `start`. C#'s own lexer, so a bracket in a string does not count.
        private static int Balanced(string text, int start)
        {
            var depth = 0;
            foreach (var token in SyntaxFactory.ParseTokens(text, start, start))
            {
                if (token.Kind() is SyntaxKind.OpenParenToken or SyntaxKind.OpenBraceToken or SyntaxKind.OpenBracketToken) depth++;
                if (token.Kind() is SyntaxKind.CloseParenToken or SyntaxKind.CloseBraceToken or SyntaxKind.CloseBracketToken && --depth == 0)
                {
                    return token.Span.End;
                }
            }

            throw new InvalidOperationException("No closing bracket for: " + text[start..]);
        }
    }
}
