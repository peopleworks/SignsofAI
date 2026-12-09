using System.ComponentModel;
using ModelContextProtocol.Server;
using SignsOfAI.Core.Artifacts;

namespace SignsOfAI.Mcp.Tools;

/// <summary>
/// The character-artifact scan, exposed on its own.
///
/// It is a separate tool rather than a corner of the analysis because it answers a different kind of
/// question. "Does this read like AI" is a judgement and comes back as a score; "is there a Cyrillic
/// letter at line 14, column 3" is a fact and comes back as coordinates. An agent helping someone
/// work through a disputed document needs to be able to ask the second question without dragging in
/// the first, and to hand back an answer the person can verify in any text editor.
/// </summary>
[McpServerToolType]
public static class ArtifactTools
{
    [McpServerTool(Name = "inspect_characters", ReadOnly = true),
     Description("""
        Reports unusual characters in a text: invisible/zero-width characters, letters of another alphabet
        standing where Latin ones would (a Cyrillic "а" for an "a"), text direction controls, and hidden tag
        characters. Tools that rewrite text to defeat AI detectors insert these deliberately. Returns the exact
        codepoint, line and column of every occurrence. Occurrences with isStrong true are ones typing does not
        produce; only those decide the pattern: "Systematic" when they are spread through the whole document
        (what a rewriting tool leaves behind), "Incidental" otherwise. Occurrences with isStrong false are
        things ordinary writing produces: spaces and soft hyphens from copy-paste, and, for a lookalike letter,
        one that can be read as Latin but may be the writer's own alphabet (a quoted Cyrillic "а", a slip of
        the keyboard). Relay each occurrence's own message and the summary rather than the pattern alone:
        "Incidental" says nothing about how weak occurrences are distributed. Language-independent and fully offline.
        This is a checkable fact about a file, NOT proof of dishonesty and NOT a claim about who wrote the text:
        legitimate documents pick these up from PDFs, web pages and multilingual writing. The correct response
        to a finding is to ask the writer how the document was produced.
        """)]
    public static CharacterReport InspectCharacters(
        [Description("The text to inspect, exactly as it arrived — not a cleaned copy.")] string text,
        [Description("Language for the wording of the messages: \"en\" or \"es\". Default \"en\".")] string language = "en")
    {
        var pack = Core.Rules.RulePackLoader.Load(string.IsNullOrWhiteSpace(language) ? "en" : language);
        var report = ArtifactScanner.Scan(text ?? string.Empty, pack);

        return new CharacterReport(
            report.Pattern.ToString(),
            report.Count,
            report.StrongCount,
            report.SectionsAffected,
            report.SectionCount,
            report.Any ? report.Summary : "Nothing unusual: every character in this text is one that writing it produces.",
            report.Advice,
            report.Groups
                .Select(g => new CharacterGroup(g.Kind.ToString(), g.CodePoint, g.CharacterName, g.LooksLike, g.Count, g.IsStrong))
                .ToList(),
            report.Occurrences
                .Select(o => new CharacterAt(o.Kind.ToString(), o.CodePoint, o.CharacterName,
                    o.LooksLike, o.Word, o.Line, o.Column, o.Span.Start, o.IsStrong, o.Message))
                .ToList());
    }
}

/// <param name="Pattern">"None", "Systematic" (strong occurrences spread through the document) or "Incidental" (anything else).</param>
/// <param name="StrongCount">Occurrences that typing does not produce. For a lookalike letter that depends on its word, not on the character.</param>
/// <param name="SectionsAffected">Sections holding a strong occurrence; weak ones are not counted here.</param>
public sealed record CharacterReport(
    string Pattern,
    int Count,
    int StrongCount,
    int SectionsAffected,
    int SectionCount,
    string Summary,
    string Advice,
    IReadOnlyList<CharacterGroup> Groups,
    IReadOnlyList<CharacterAt> Occurrences);

public sealed record CharacterGroup(
    string Kind, string CodePoint, string CharacterName, string? LooksLike, int Count, bool IsStrong);

/// <param name="Line">1-based, so it matches what a text editor shows.</param>
/// <param name="Message">What can be said about this occurrence, in the requested language.</param>
public sealed record CharacterAt(
    string Kind, string CodePoint, string CharacterName, string? LooksLike, string? Word,
    int Line, int Column, int Offset, bool IsStrong, string Message);
