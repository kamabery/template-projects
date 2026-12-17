using System.Text.Json;
using Shouldly;

namespace AspireStarter.Cli.Tests;

// ai-factory spec 30 (D1, D6, D7): the aspire-starter plugin carries the frontend-design skill, which a factory build
// loads for new UI, and DESIGN.md says what an app's direction may change and where it is recorded.
public sealed class FrontendDesignSkillTests
{
    private static readonly string Design = File.ReadAllText(RepoPaths.File("docs/DESIGN.md"));

    [Fact]
    public void Plugin_lists_frontend_design()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(RepoPaths.File(".claude-plugin/plugin.json")));
        var skills = manifest.RootElement.GetProperty("skills").EnumerateArray().Select(s => s.GetString()).ToList();
        skills.ShouldContain("./.claude/skills/frontend-design");
    }

    [Fact]
    public void Skill_ships_with_its_licence()
    {
        File.ReadAllText(RepoPaths.File(".claude/skills/frontend-design/SKILL.md")).ShouldContain("name: frontend-design");
        File.Exists(RepoPaths.File(".claude/skills/frontend-design/LICENSE.txt")).ShouldBeTrue();
    }

    [Fact]
    public void Design_doc_says_what_a_direction_may_change()
    {
        Design.ShouldContain("## 9. An app's direction");
        Design.ShouldContain("- Design: prototype I-NNN");
        Design.ShouldContain("- Design: new");
        Design.ShouldContain("/aspire-starter:frontend-design");
    }

    // Kurt, 2026-12-17: in a line-of-business app, fewer clicks and an obvious next step outrank setting a tone, so the
    // skill's hero and "one memorable element" give way to the doctrine.
    [Fact]
    public void Design_doc_puts_the_task_before_the_tone()
    {
        Design.ShouldContain("**Task first.**");
        Design.ShouldContain("no hero");
        Design.ShouldContain("Where the skill and this file disagree, this file wins.");
    }

    // stage.ps1 refuses the bare sourceName token in a staged file: the React template's substitution would splice the
    // project's name into it. #26 and #27 shipped two in section 9, and only the pack build noticed.
    [Fact]
    public void Design_doc_has_no_bare_source_name_token()
    {
        var hits = Design.Split('\n').Select((line, i) => (line, n: i + 1))
            .Where(l => System.Text.RegularExpressions.Regex.IsMatch(l.line, @"(?<![\w.-])template(?![\w.-])"))
            .Select(l => $"docs/DESIGN.md:{l.n}").ToList();
        hits.ShouldBeEmpty();
    }
}
