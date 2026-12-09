using System.Text;
using SignsOfAI.Core.Model;
using SignsOfAI.Core.Rules;

namespace SignsOfAI.Core.Artifacts;

/// <summary>
/// Finds characters in a document that writing it does not produce: zero-width characters, letters
/// borrowed from another script to impersonate Latin ones, direction controls, hidden tag characters.
///
/// This is the one check in the product that returns a fact instead of a judgement. Every other
/// analyzer answers "does this read like AI", which is a probability and is arguable by construction.
/// This one answers "is there a Cyrillic а at line 14, column 3", which either is or is not true, and
/// which anyone can verify in any editor without trusting us. That is why it does not feed the score.
///
/// It is also why the wording never says "cheating". Legitimate documents pick these up: text pasted
/// from a web page, extracted from a PDF, or written in more than one language. What the report
/// carries is the count, the positions, and how widely they are spread — the reader draws the
/// conclusion, and the right first move is always to ask the writer.
///
/// Stateless and language-independent: it works below the level of language, so it needs no rule pack
/// to find anything. The pack is consulted only for the words the reader sees.
/// </summary>
public static class ArtifactScanner
{
    /// <summary>Strong artifacts needed before spread is even considered.</summary>
    private const int SystematicMinimum = 4;

    private const int MaxSections = 10;
    private const int CharsPerSection = 150;

    private static readonly RulePack NeutralPack = new() { Language = "*" };

    /// <param name="text">The document, exactly as it arrived — never a cleaned copy.</param>
    /// <param name="pack">Supplies the wording; the built-in English text is used when null.</param>
    public static ArtifactReport Scan(string? text, RulePack? pack = null)
    {
        if (string.IsNullOrEmpty(text))
            return ArtifactReport.Empty;

        pack ??= NeutralPack;

        var scalars = Decode(text);
        var lineStarts = LineStarts(text);

        var occurrences = new List<ArtifactOccurrence>();
        ScanCharacters(scalars, text, lineStarts, pack, occurrences);
        ScanWords(scalars, text, lineStarts, pack, occurrences);

        if (occurrences.Count == 0)
            return ArtifactReport.Empty;

        occurrences.Sort((a, b) => a.Span.Start.CompareTo(b.Span.Start));

        int strong = occurrences.Count(o => o.IsStrong);
        int sectionCount = Math.Clamp(text.Length / CharsPerSection, 1, MaxSections);
        int sectionsAffected = CountSectionsAffected(occurrences, text.Length, sectionCount);

        // A tag character is the one kind with no innocent explanation in ordinary prose: it renders
        // as nothing and exists to carry text a reader cannot see. One is enough.
        bool hidden = occurrences.Any(o => o.Kind == ArtifactKind.TagCharacter);
        bool spread = strong >= SystematicMinimum && sectionsAffected * 2 >= sectionCount;

        var pattern = hidden || spread ? ArtifactPattern.Systematic : ArtifactPattern.Incidental;

        // Letters that may be ordinary writing in another alphabet get their own sentence, alone or
        // beside the other one. The incidental sentence says "not spread" and "copying produces these",
        // and the systematic one says "typing does not produce"; a student quoting their own language in
        // every paragraph would read each as a false statement about their file. So those sentences
        // count everything except these letters, and these letters are counted in a sentence of their
        // own, and the two counts add up to what the report lists.
        int readable = occurrences.Count(o => o.Kind == ArtifactKind.LookalikeLetter && !o.IsStrong);
        int rest = occurrences.Count - readable;

        var summary = pattern == ArtifactPattern.Systematic
            ? pack.Text(PackMessages.ArtifactSummarySystematic, strong, sectionsAffected, sectionCount)
            : rest > 0
                ? pack.Text(PackMessages.ArtifactSummaryIncidental, rest)
                : string.Empty;
        if (readable > 0)
            summary = (summary.Length > 0 ? summary + " " : summary)
                      + pack.Text(PackMessages.ArtifactSummaryReadsAs, readable);

        return new ArtifactReport
        {
            Occurrences = occurrences,
            Groups = Group(occurrences),
            Pattern = pattern,
            SectionsAffected = sectionsAffected,
            SectionCount = sectionCount,
            StrongCount = strong,
            Summary = summary,
            // "Where the file has been" is the wrong question about a letter someone typed on purpose.
            Advice = pack.Text(rest == 0 ? PackMessages.ArtifactAdviceReadsAs : PackMessages.ArtifactAdvice),
        };
    }

    // ---- character-level pass -------------------------------------------------------------------

    private static void ScanCharacters(
        IReadOnlyList<Scalar> scalars, string text, int[] lineStarts,
        RulePack pack, List<ArtifactOccurrence> into)
    {
        for (int i = 0; i < scalars.Count; i++)
        {
            var s = scalars[i];
            int cp = s.CodePoint;

            ArtifactKind kind;
            bool strong;
            string messageKey;

            if (Characters.IsZeroWidth(cp))
            {
                if (IsLegitimateJoin(scalars, i)) continue;
                (kind, strong, messageKey) = (ArtifactKind.InvisibleCharacter, true, PackMessages.ArtifactInvisible);
            }
            else if (Characters.IsBidiControl(cp))
            {
                (kind, strong, messageKey) = (ArtifactKind.BidiControl, true, PackMessages.ArtifactBidi);
            }
            else if (Characters.IsTagCharacter(cp))
            {
                (kind, strong, messageKey) = (ArtifactKind.TagCharacter, true, PackMessages.ArtifactTag);
            }
            else if (Characters.IsVariationSelector(cp))
            {
                if (FollowsEmoji(scalars, i)) continue;
                (kind, strong, messageKey) = (ArtifactKind.VariationSelector, true, PackMessages.ArtifactVariationSelector);
            }
            else if (Characters.IsPrivateUse(cp))
            {
                (kind, strong, messageKey) = (ArtifactKind.PrivateUse, true, PackMessages.ArtifactPrivateUse);
            }
            else if (cp == Characters.SoftHyphen)
            {
                (kind, strong, messageKey) = (ArtifactKind.SoftHyphen, false, PackMessages.ArtifactSoftHyphen);
            }
            else if (Characters.IsUnusualSpace(cp))
            {
                (kind, strong, messageKey) = (ArtifactKind.UnusualSpace, false, PackMessages.ArtifactSpace);
            }
            else
            {
                continue;
            }

            var code = Characters.Format(cp);
            var name = Characters.Name(cp);
            var (line, column) = Position(lineStarts, s.Index);

            into.Add(new ArtifactOccurrence
            {
                Kind = kind,
                Span = new TextSpan(s.Index, s.Length),
                Line = line,
                Column = column,
                CodePoint = code,
                CharacterName = name,
                IsStrong = strong,
                Message = pack.Text(messageKey, code, name),
            });
        }
    }

    /// <summary>
    /// A zero-width joiner or non-joiner is ordinary orthography in Arabic, Hebrew and the Indic
    /// scripts, and it is how emoji sequences are built. Neither is an artifact.
    /// </summary>
    private static bool IsLegitimateJoin(IReadOnlyList<Scalar> scalars, int i)
    {
        int cp = scalars[i].CodePoint;
        if (cp is not (0x200C or 0x200D))
            return false;

        int before = i > 0 ? scalars[i - 1].CodePoint : -1;
        int after = i + 1 < scalars.Count ? scalars[i + 1].CodePoint : -1;

        if (before >= 0 && Characters.NeedsJoinControls(before)) return true;
        if (after >= 0 && Characters.NeedsJoinControls(after)) return true;

        return cp == 0x200D
               && before >= 0 && after >= 0
               && Characters.IsEmojiLike(before) && Characters.IsEmojiLike(after);
    }

    private static bool FollowsEmoji(IReadOnlyList<Scalar> scalars, int i) =>
        i > 0 && Characters.IsEmojiLike(scalars[i - 1].CodePoint);

    // ---- word-level pass ------------------------------------------------------------------------

    /// <summary>
    /// Looks for letters standing in for Latin ones, one word at a time.
    ///
    /// The decision is made per run of letters rather than per character, because the character alone
    /// cannot tell the two cases apart. In "аnalysis" a Cyrillic а sits among Latin letters and is an
    /// impostor. In "α-helix" the Greek letter is the whole first run and is exactly what the writer
    /// meant.
    ///
    /// **Strong: Latin letters are at least half the word.** This is the shape of a substitution and not
    /// of a word of another alphabet, so it is reported as a fact about the file and counts towards the
    /// pattern.
    ///
    /// **Reported, but never strong**, because ordinary writing produces each of them too:
    ///
    /// - A word of Latin letters and lookalikes in which the lookalikes are the majority. A substitution
    ///   that replaces every letter it can leaves "сruсіаl" with three Latin letters of seven. So does a
    ///   Cyrillic word typed with one Latin key, and a fifth of Russian or Greek words are spelled
    ///   entirely in letters on the table.
    /// - A word with no Latin letter standing among Latin words: a one-letter word of English or Spanish
    ///   (а for "a", І for "I"), or a longer word that mixes two alphabets. A student quoting their own
    ///   language writes the same thing.
    ///
    /// These carry a message that claims no substitution: the letter is not the Latin one and can be
    /// read as it. They never make a document systematic and never fail a gate on strong artifacts. They
    /// are still restored for the rules, because a rule switched off by a substitution is the harm this
    /// scanner exists to undo. The price is stated rather than hidden: the text is scored as it reads, so
    /// "serves as Α" with a Greek capital alpha scores exactly as "serves as A" does.
    ///
    /// Not reported at all, because the innocent reading is the likely one and nothing in the word tells
    /// them apart: a capitalised word in one other alphabet whose only Latin letter is the capital (the
    /// first keystroke before the layout switched, "Cовет"); one whose lookalikes are all lower-case
    /// Greek (a Greek word with a stray accent, "κρανïον"); phonetic symbols and styled letters mixed
    /// with Latin (a transcription, a formula); a whole word in one other alphabet (Москва quoted after
    /// Moscow); a lone lower-case Greek letter and a capital upsilon (how science names a variable or a
    /// set); a lone letter beside a digit, a sign or a hyphen, or without Latin words on both sides; and
    /// either weaker shape within <see cref="Neighbourhood"/> words of a letter that only that alphabet has
    /// (д, и, λ, έ), which means the prose there is in that alphabet. Missing an artifact is the right
    /// way to be wrong here.
    /// </summary>
    private static void ScanWords(
        IReadOnlyList<Scalar> scalars, string text, int[] lineStarts,
        RulePack pack, List<ArtifactOccurrence> into)
    {
        var runs = new List<LetterRun>();
        int i = 0;
        while (i < scalars.Count)
        {
            if (!Rune.IsLetter(scalars[i].Rune)) { i++; continue; }

            int start = i;
            while (i < scalars.Count && Rune.IsLetter(scalars[i].Rune)) i++;

            runs.Add(LetterRun.Read(scalars, start, i));
        }

        for (int k = 0; k < runs.Count; k++)
        {
            var reading = Classify(runs, k, text);
            if (reading != Reading.None)
                Report(runs[k], strong: reading == Reading.Strong, text, lineStarts, pack, into);
        }
    }

    private enum Reading { None, Strong, Weak }

    /// <summary>One run of letters, counted by what each letter is.</summary>
    /// <param name="Native">
    /// The alphabets (as <see cref="Bit"/> flags) in which the run has a letter that is not on the
    /// lookalike table: the sign that the prose around it is written in that alphabet.
    /// </param>
    /// <param name="LatinCapitalFirst">Whether the run starts with a Latin capital.</param>
    private sealed record LetterRun(
        int From, int To, int Latin, int Other, int Native, bool LatinCapitalFirst,
        List<(Scalar Scalar, char Latin)>? Suspects)
    {
        /// <summary>Latin letters and no letter of another alphabet's own: the word around a lookalike neighbour.</summary>
        public bool IsLatinWord => Latin > 0 && Other == 0;

        public static LetterRun Read(IReadOnlyList<Scalar> scalars, int start, int end)
        {
            int latin = 0, other = 0, native = 0;
            List<(Scalar Scalar, char Latin)>? suspects = null;

            for (int i = start; i < end; i++)
            {
                int cp = scalars[i].CodePoint;

                if (Characters.LooksLike(cp) is { } letter)
                {
                    (suspects ??= []).Add((scalars[i], letter));
                }
                else if (Characters.IsLatinLetter(cp))
                {
                    latin++;
                }
                else
                {
                    other++;
                    if (IsAlphabet(Characters.SourceOf(cp)))
                        native |= Bit(Characters.SourceOf(cp));
                }
            }

            bool latinCapitalFirst = Characters.IsLatinLetter(scalars[start].CodePoint)
                                     && Rune.IsUpper(scalars[start].Rune);

            int from = scalars[start].Index;
            int to = scalars[end - 1].Index + scalars[end - 1].Length;
            return new LetterRun(from, to, latin, other, native, latinCapitalFirst, suspects);
        }
    }

    private static int Bit(LookalikeSource source) => 1 << (int)source;

    /// <summary>The alphabets that people write prose in, as opposed to phonetic and styled symbols.</summary>
    private static bool IsAlphabet(LookalikeSource source) =>
        source is LookalikeSource.Cyrillic or LookalikeSource.Greek or LookalikeSource.Armenian;

    private static Reading Classify(List<LetterRun> runs, int k, string text)
    {
        var run = runs[k];
        if (run.Suspects is not { } suspects)
            return Reading.None;

        if (run.Latin > 0 && run.Latin >= suspects.Count + run.Other)
            return Reading.Strong;

        if (run.Other > 0)
            return Reading.None;

        var sources = suspects.Select(s => Characters.SourceOf(s.Scalar.CodePoint)).Distinct().ToList();
        if (!sources.All(IsAlphabet))
            return Reading.None;

        bool shape;
        if (run.Latin > 0)
        {
            bool keyboardSlip = sources.Count == 1 && run.Latin == 1 && run.LatinCapitalFirst;
            bool greekWord = suspects.All(s => Characters.IsLowerCaseGreek(s.Scalar.CodePoint));
            shape = !keyboardSlip && !greekWord;
        }
        else
        {
            shape = suspects.Count == 1
                ? StandsForOneLetterWord(suspects[0].Scalar.CodePoint, suspects[0].Latin)
                : sources.Count > 1;
            shape = shape && StandsAmongLatinWords(runs, k, text);
        }

        return shape && !WrittenInThatAlphabetNearby(runs, k) ? Reading.Weak : Reading.None;
    }

    /// <summary>Letter runs either side that count as "nearby": about a sentence or two.</summary>
    private const int Neighbourhood = 25;

    /// <summary>
    /// Whether a word within <see cref="Neighbourhood"/> runs either side has a letter of the
    /// alphabet the run's lookalikes come from that is not itself on the table.
    /// </summary>
    private static bool WrittenInThatAlphabetNearby(List<LetterRun> runs, int k)
    {
        int alphabets = 0;
        foreach (var (scalar, _) in runs[k].Suspects!)
            alphabets |= Bit(Characters.SourceOf(scalar.CodePoint));

        int last = Math.Min(runs.Count - 1, k + Neighbourhood);
        for (int j = Math.Max(0, k - Neighbourhood); j <= last; j++)
            if ((runs[j].Native & alphabets) != 0)
                return true;

        return false;
    }

    /// <summary>The one-letter words of English and Spanish: a, I; a, y, o, e, u.</summary>
    private const string OneLetterWords = "aAIyYoOeEuU";

    private static bool StandsForOneLetterWord(int cp, char latin) =>
        OneLetterWords.Contains(latin)
        && Characters.SourceOf(cp) is LookalikeSource.Cyrillic or LookalikeSource.Armenian or LookalikeSource.Greek
        && !Characters.IsLowerCaseGreek(cp)
        && cp != Characters.GreekCapitalUpsilon;

    /// <summary>
    /// Whether the run is a word of its own in Latin prose: the word on each side is Latin (or the text
    /// ends there), at least one side has such a word, and what separates them is spacing and ordinary
    /// punctuation. That last part is what keeps "(К = .90)" and "α-helix" out.
    /// </summary>
    private static bool StandsAmongLatinWords(List<LetterRun> runs, int k, string text)
    {
        var run = runs[k];
        bool latinNeighbour = false;

        if (k == 0)
        {
            if (!SpacedLikeAWord(text.AsSpan(0, run.From), edge: true)) return false;
        }
        else
        {
            var before = runs[k - 1];
            if (!before.IsLatinWord || !SpacedLikeAWord(text.AsSpan(before.To, run.From - before.To), edge: false))
                return false;
            latinNeighbour = true;
        }

        if (k == runs.Count - 1)
        {
            if (!SpacedLikeAWord(text.AsSpan(run.To), edge: true)) return false;
        }
        else
        {
            var after = runs[k + 1];
            if (!after.IsLatinWord || !SpacedLikeAWord(text.AsSpan(run.To, after.From - run.To), edge: false))
                return false;
            latinNeighbour = true;
        }

        return latinNeighbour;
    }

    private const string ProsePunctuation = ",.;:!?'\"()[]—–‘’“”¿¡«»„‹›";

    /// <summary>
    /// Spacing and ordinary punctuation only, with at least one space between two words; a lone
    /// apostrophe is allowed because "І'm" is one word to a reader. Characters the character pass
    /// reports — zero-width, direction controls, tags, soft hyphens — are skipped: a reader does not
    /// see them, so they cannot be what makes a word stop looking like a word.
    /// </summary>
    private static bool SpacedLikeAWord(ReadOnlySpan<char> gap, bool edge)
    {
        bool space = false;
        int shown = 0, only = 0;

        foreach (var rune in gap.EnumerateRunes())
        {
            int cp = rune.Value;
            if (Characters.IsZeroWidth(cp) || Characters.IsBidiControl(cp) || Characters.IsTagCharacter(cp)
                || Characters.IsVariationSelector(cp) || cp == Characters.SoftHyphen)
                continue;

            shown++;
            only = cp;

            if (Rune.IsWhiteSpace(rune)) space = true;
            else if (!rune.IsBmp || !ProsePunctuation.Contains((char)cp)) return false;
        }

        return edge || space || (shown == 1 && only is '\'' or '’');
    }

    private static void Report(
        LetterRun run, bool strong, string text, int[] lineStarts, RulePack pack, List<ArtifactOccurrence> into)
    {
        var word = text[run.From..run.To];
        var messageKey = strong ? PackMessages.ArtifactLookalike : PackMessages.ArtifactLookalikeReadsAs;

        foreach (var (scalar, letter) in run.Suspects!)
        {
            var code = Characters.Format(scalar.CodePoint);
            var name = Characters.Name(scalar.CodePoint);
            var (line, column) = Position(lineStarts, scalar.Index);

            into.Add(new ArtifactOccurrence
            {
                Kind = ArtifactKind.LookalikeLetter,
                Span = new TextSpan(scalar.Index, scalar.Length),
                Line = line,
                Column = column,
                CodePoint = code,
                CharacterName = name,
                LooksLike = letter.ToString(),
                Word = word,
                IsStrong = strong,
                Message = pack.Text(messageKey, code, name, letter, word),
            });
        }
    }

    // ---- rollups --------------------------------------------------------------------------------

    private static List<ArtifactGroup> Group(IEnumerable<ArtifactOccurrence> occurrences) =>
        [.. occurrences
            .GroupBy(o => (o.Kind, o.CodePoint, o.LooksLike, o.IsStrong))
            .Select(g => new ArtifactGroup
            {
                Kind = g.Key.Kind,
                CodePoint = g.Key.CodePoint,
                CharacterName = g.First().CharacterName,
                LooksLike = g.Key.LooksLike,
                Count = g.Count(),
                IsStrong = g.Key.IsStrong,
            })
            .OrderByDescending(g => g.IsStrong)
            .ThenByDescending(g => g.Count)
            .ThenBy(g => g.CodePoint, StringComparer.Ordinal)];

    /// <summary>
    /// How many equal slices of the document contain a strong artifact. This is the measurement that
    /// separates a paste from a pass: pasted text carries its artifacts in one place, whereas a tool
    /// that rewrote the document leaves them everywhere it touched.
    /// </summary>
    private static int CountSectionsAffected(
        IEnumerable<ArtifactOccurrence> occurrences, int length, int sectionCount)
    {
        if (sectionCount <= 1) return occurrences.Any(o => o.IsStrong) ? 1 : 0;

        var seen = new bool[sectionCount];
        foreach (var o in occurrences)
        {
            if (!o.IsStrong) continue;
            int section = Math.Clamp(o.Span.Start * sectionCount / Math.Max(1, length), 0, sectionCount - 1);
            seen[section] = true;
        }
        return seen.Count(x => x);
    }

    // ---- text plumbing --------------------------------------------------------------------------

    /// <summary>A single Unicode scalar with the offset and width it occupies in the UTF-16 string.</summary>
    internal readonly record struct Scalar(Rune Rune, int Index, int Length)
    {
        public int CodePoint => Rune.Value;
    }

    internal static List<Scalar> Decode(string text)
    {
        var scalars = new List<Scalar>(text.Length);
        int pos = 0;
        while (pos < text.Length)
        {
            // An unpaired surrogate decodes to the replacement rune over one char, which keeps
            // offsets exact; malformed input must not shift every position after it.
            Rune.DecodeFromUtf16(text.AsSpan(pos), out var rune, out int consumed);
            scalars.Add(new Scalar(rune, pos, consumed));
            pos += consumed;
        }
        return scalars;
    }

    private static int[] LineStarts(string text)
    {
        var starts = new List<int> { 0 };
        for (int i = 0; i < text.Length; i++)
            if (text[i] == '\n') starts.Add(i + 1);
        return [.. starts];
    }

    /// <summary>1-based line and column, so the numbers match what an editor shows.</summary>
    private static (int Line, int Column) Position(int[] lineStarts, int index)
    {
        int lo = 0, hi = lineStarts.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (lineStarts[mid] <= index) lo = mid; else hi = mid - 1;
        }
        return (lo + 1, index - lineStarts[lo] + 1);
    }
}
