using SignsOfAI.Core.Artifacts;
using SignsOfAI.Core.Model;

namespace SignsOfAI.Core.Tests;

/// <summary>
/// Shared vocabulary for these tests. Every character under test is written as an escape rather than
/// pasted in: a zero-width space in a source file is invisible to the next reader and survives a
/// careless editor only by luck, which is a poor foundation for the one check that claims to state
/// facts.
/// </summary>
internal static class Chars
{
    // Built from codepoints rather than pasted in. A zero-width space in a source file is invisible
    // to the next reader and survives a careless editor only by luck, which is a poor foundation for
    // the one check in the product that claims to state facts.
    private static string U(int codePoint) => char.ConvertFromUtf32(codePoint);

    public static readonly string ZeroWidthSpace = U(0x200B);
    public static readonly string ZeroWidthJoiner = U(0x200D);
    public static readonly string ZeroWidthNonJoiner = U(0x200C);
    public static readonly string NoBreakSpace = U(0x00A0);
    public static readonly string CyrillicA = U(0x0430);      // indistinguishable from "a"
    public static readonly string CyrillicE = U(0x0435);      // indistinguishable from "e"
    public static readonly string DotlessI = U(0x0131);        // ordinary Turkish, not a disguise
    public static readonly string ScriptG = U(0x0261);         // IPA, ordinary nowhere
    public static readonly string GreekAlpha = U(0x03B1);
    public static readonly string GreekBeta = U(0x03B2);
    public static readonly string CyrillicC = U(0x0441);      // "c"
    public static readonly string CyrillicI = U(0x0456);      // "i" (Ukrainian і)
    public static readonly string CyrillicO = U(0x043E);      // "o"
    public static readonly string CyrillicU = U(0x0443);      // "y"
    public static readonly string CyrillicCapitalI = U(0x0406); // "I"
    public static readonly string GreekCapitalIota = U(0x0399); // "I"
    public static readonly string GreekCapitalMu = U(0x039C);   // "M"
    public static readonly string GreekTau = U(0x03C4);         // "t"

    /// <summary>Spells a string from codepoints, for words in another script written out on purpose.</summary>
    public static string Of(params int[] codePoints) => string.Concat(codePoints.Select(U));
    public static readonly string MathBoldA = U(0x1D41A);     // MATHEMATICAL BOLD SMALL A
    public static readonly string TagLetterA = U(0xE0041);    // TAG LATIN CAPITAL LETTER A
    public static readonly string ManEmoji = U(0x1F468);
    public static readonly string WomanEmoji = U(0x1F469);
    public static readonly string PersianMi = U(0x0645) + U(0x06CC);
    public static readonly string PersianKhaham = U(0x062E) + U(0x0648) + U(0x0627) + U(0x0647) + U(0x0645);
}

/// <summary>
/// The character-artifact scan is the one check that returns a fact rather than a judgement, so it is
/// held to a different standard than the rest: a false positive here is not a debatable opinion about
/// prose, it is a wrong statement about what is in someone's file.
///
/// Most of what follows is therefore about what must *not* be flagged. Spanish accents, real Greek
/// words, emoji and Persian orthography all involve characters outside plain ASCII, and a scanner
/// that could not tell them from a substitution would be an instrument for punishing people over the
/// alphabet they write in.
/// </summary>
public class ArtifactScannerTests
{
    [Fact]
    public void Ordinary_text_yields_nothing()
    {
        var report = ArtifactScanner.Scan(
            "The bus was late again. I waited twelve minutes in the rain, and then it rolled past.");

        Assert.False(report.Any);
        Assert.Equal(ArtifactPattern.None, report.Pattern);
    }

    [Fact]
    public void Empty_and_null_input_are_handled()
    {
        Assert.False(ArtifactScanner.Scan(null).Any);
        Assert.False(ArtifactScanner.Scan(string.Empty).Any);
    }

    [Fact]
    public void Finds_an_invisible_character_and_says_exactly_where_it_is()
    {
        var text = $"Hello{Chars.ZeroWidthSpace}world";

        var report = ArtifactScanner.Scan(text);
        var found = Assert.Single(report.Occurrences);

        Assert.Equal(ArtifactKind.InvisibleCharacter, found.Kind);
        Assert.Equal("U+200B", found.CodePoint);
        Assert.Equal("ZERO WIDTH SPACE", found.CharacterName);
        Assert.True(found.IsStrong);

        // The position has to survive being handed to someone who will go and look.
        Assert.Equal(Chars.ZeroWidthSpace, found.Span.Slice(text));
        Assert.Equal(1, found.Line);
        Assert.Equal(6, found.Column);
    }

    [Fact]
    public void Reports_line_and_column_the_way_an_editor_counts_them()
    {
        var text = $"first line\nsecond line\nthird {Chars.ZeroWidthSpace}line";

        var found = Assert.Single(ArtifactScanner.Scan(text).Occurrences);

        Assert.Equal(3, found.Line);
        Assert.Equal(7, found.Column);
    }

    [Fact]
    public void Finds_a_letter_borrowed_from_another_script()
    {
        var text = $"This is an {Chars.CyrillicA}nalysis of the results.";

        var found = Assert.Single(ArtifactScanner.Scan(text).Occurrences);

        Assert.Equal(ArtifactKind.LookalikeLetter, found.Kind);
        Assert.Equal("U+0430", found.CodePoint);
        Assert.Equal("a", found.LooksLike);
        Assert.Equal($"{Chars.CyrillicA}nalysis", found.Word);
        Assert.True(found.IsStrong);
    }

    [Fact]
    public void Mathematical_letters_resolve_through_the_standard()
    {
        // Styled Latin folds via NFKC rather than a hand-written table, so the mapping is the
        // standard's rather than ours.
        var found = Assert.Single(ArtifactScanner.Scan($"an {Chars.MathBoldA}nalysis of it").Occurrences);

        Assert.Equal(ArtifactKind.LookalikeLetter, found.Kind);
        Assert.Equal("a", found.LooksLike);
        Assert.Equal(2, found.Span.Length); // a surrogate pair: the span must cover both code units
    }

    // ---- what must never be flagged --------------------------------------------------------------

    [Fact]
    public void Spanish_is_never_flagged_for_being_Spanish()
    {
        // If this test ever fails, the tool has become the thing it exists to argue against.
        var text = "El análisis de la señora Muñoz sobre la pingüinera fue rápido, límpido y útil. " +
                   "¿Qué más da? Añadió: «la investigación continúa». Él también lo dijo.";

        Assert.False(ArtifactScanner.Scan(text).Any);
    }

    [Fact]
    public void Turkish_names_are_never_flagged_for_being_Turkish()
    {
        // #62: a Spanish article about a Turkish organisation. The dotless i is how these names are
        // spelled, in every one of them, and nobody substituted anything. Flagging it made the one
        // check that states a fact state a false one.
        var spanish = $"El líder turcochipriota Mustafa Ak{Chars.DotlessI}nc{Chars.DotlessI} " +
                      $"y el poeta Faz{Chars.DotlessI}l Say hablaron sobre K{Chars.DotlessI}br" +
                      $"{Chars.DotlessI}s y sobre R{Chars.DotlessI}za.";

        Assert.False(ArtifactScanner.Scan(spanish).Any);

        // The same names inside English prose: the reader's language cannot be what decides whether
        // somebody's name is an artifact.
        var english = $"The Cypriot leader Mustafa Ak{Chars.DotlessI}nc{Chars.DotlessI} met the " +
                      $"pianist Faz{Chars.DotlessI}l Say to discuss K{Chars.DotlessI}br{Chars.DotlessI}s.";

        Assert.False(ArtifactScanner.Scan(english).Any);
    }

    [Fact]
    public void A_phonetic_symbol_inside_a_word_is_still_an_artifact()
    {
        // The line #62 drew is "a letter of some living alphabet", not "Latin". A script g is an IPA
        // symbol; no orthography writes prose with it, so one sitting mid-word is still a fingerprint.
        var found = Assert.Single(ArtifactScanner.Scan($"a lon{Chars.ScriptG}er analysis").Occurrences);

        Assert.Equal(ArtifactKind.LookalikeLetter, found.Kind);
        Assert.Equal("U+0261", found.CodePoint);
        Assert.Equal("g", found.LooksLike);
    }

    [Fact]
    public void A_real_Greek_word_is_left_alone()
    {
        // "α-helix" is a Greek letter beside a Latin word, not one hiding inside it. It is a lone
        // lower-case Greek letter, which is how science names a thing, and it is joined to the next
        // word by a hyphen rather than standing as a word of its own.
        var text = $"The {Chars.GreekAlpha}-helix and the {Chars.GreekBeta}-sheet are the two motifs.";

        Assert.False(ArtifactScanner.Scan(text).Any);
    }

    [Fact]
    public void Russian_and_Greek_names_quoted_in_English_are_left_alone()
    {
        // Every letter of these is on the lookalike table, so nothing inside the word tells them from
        // a substituted one. They are real words, and quoting a name in its own alphabet beside the
        // English one is ordinary writing.
        var moscow = Chars.Of(0x041C, 0x043E, 0x0441, 0x043A, 0x0432, 0x0430);   // Москва
        var ussr = Chars.Of(0x0421, 0x0421, 0x0421, 0x0420);                     // СССР
        var tass = Chars.Of(0x0422, 0x0410, 0x0421, 0x0421);                     // ТАСС
        var vostok = Chars.Of(0x0412, 0x043E, 0x0441, 0x0442, 0x043E, 0x043A);   // Восток
        var ert = Chars.Of(0x0395, 0x03A1, 0x03A4);                              // ΕΡΤ
        var inMoscow = Chars.Of(0x0432) + " " + Chars.Of(0x041C, 0x043E, 0x0441, 0x043A, 0x0432, 0x0435); // в Москве

        var text = $"Moscow ({moscow}) is the capital. The USSR ({ussr}) is gone. TASS ({tass}) and the " +
                   $"broadcaster ERT ({ert}) reported on the Vostok ({vostok}) programme, filed from " +
                   $"Moscow ({inMoscow}) as usual.";

        Assert.False(ArtifactScanner.Scan(text).Any);
    }

    [Fact]
    public void A_sentence_in_Russian_or_Greek_is_left_alone()
    {
        // One-letter words are everywhere in both languages (Russian а, в, у; Greek ο). Among their own
        // alphabet's words they are what they look like.
        var russian = Chars.Of(0x041E, 0x043D) + " " + Chars.Of(0x0441, 0x043A, 0x0430, 0x0437, 0x0430, 0x043B) +
                      ", " + Chars.Of(0x0447, 0x0442, 0x043E) + " " + Chars.Of(0x0432) + " " +
                      Chars.Of(0x041C, 0x043E, 0x0441, 0x043A, 0x0432, 0x0435) + " " +
                      Chars.Of(0x0445, 0x043E, 0x043B, 0x043E, 0x0434, 0x043D, 0x043E) + ", " + Chars.Of(0x0430) + " " +
                      Chars.Of(0x0443) + " " + Chars.Of(0x043D, 0x0430, 0x0441) + " " +
                      Chars.Of(0x0442, 0x0435, 0x043F, 0x043B, 0x043E) + ".";           // Он сказал, что в Москве холодно, а у нас тепло.
        var greek = Chars.Of(0x03A4, 0x03BF) + " " + Chars.Of(0x03C3, 0x03C0, 0x03AF, 0x03C4, 0x03B9) + " " +
                    Chars.Of(0x03BA, 0x03B1, 0x03B9) + " " + Chars.Of(0x03BF) + " " +
                    Chars.Of(0x03BA, 0x03AE, 0x03C0, 0x03BF, 0x03C2) + ".";             // Το σπίτι και ο κήπος.

        Assert.False(ArtifactScanner.Scan($"She wrote: \"{russian}\" Then: \"{greek}\" And left.").Any);
    }

    [Fact]
    public void Russian_and_Greek_prose_that_names_Latin_things_is_left_alone()
    {
        // Prose in another alphabet puts its own one-letter words between Latin names, and its typos
        // can put a Latin letter inside one of its words. Neither is a substitution in anything English.
        var notWindows = Chars.Of(0x042D, 0x0442, 0x043E) + " " + Chars.Of(0x043D, 0x0435) + " Windows, " +
                         Chars.Of(0x0430) + " Linux.";                                           // Это не Windows, а Linux.
        var notAndroid = Chars.Of(0x041D, 0x0435) + " Android, " + Chars.Of(0x0430) + " iOS.";   // Не Android, а iOS.
        var heKnows = Chars.Of(0x041E, 0x043D) + " " + Chars.Of(0x0437, 0x043D, 0x0430, 0x0435, 0x0442) + ", " +
                      Chars.Of(0x043A) + "a" + Chars.Of(0x043A) + " " + Chars.Of(0x044D, 0x0442, 0x043E) + " " +
                      Chars.Of(0x0440, 0x0430, 0x0431, 0x043E, 0x0442, 0x0430, 0x0435, 0x0442) + "."; // Он знает, кaк это работает. (Latin a)
        var linus = Chars.Of(0x039F) + " Linus Torvalds " + Chars.Of(0x03AD, 0x03B3, 0x03C1, 0x03B1, 0x03C8, 0x03B5) +
                    " " + Chars.Of(0x03C4, 0x03BF) + " Linux.";                                   // Ο Linus Torvalds έγραψε το Linux.

        Assert.False(ArtifactScanner.Scan(notWindows).Any);
        Assert.False(ArtifactScanner.Scan(linus).Any);
        Assert.False(ArtifactScanner.Scan(heKnows).Any);

        // Alone, "Не Android, а iOS." has no letter that only Russian uses. In a Russian paragraph it is
        // never alone.
        Assert.False(ArtifactScanner.Scan($"{notWindows} {notAndroid} {heKnows}").Any);
    }

    [Fact]
    public void Symbols_in_a_formula_are_left_alone()
    {
        // A lone Greek letter names a variable and one article typed its kappa with the Cyrillic letter
        // (research articles in the calibration corpus); a capital upsilon names a set and a formula
        // mixes Greek with Latin (generated abstracts in RAID). None of them is standing in for a word.
        var cyrillicKappa = Chars.Of(0x041A);
        var upsilon = Chars.Of(0x03A5);
        var gamma = Chars.Of(0x03B3);
        var kappa = Chars.Of(0x03BA);
        var text = $"Cohen's {kappa} was 0.81, and the parameter {Chars.GreekAlpha} in ridge regression sets " +
                   $"the penalty. The time constant {Chars.GreekTau} reflects the delay. Raters agreed " +
                   $"({cyrillicKappa} = .90; p < .001). Here X is a metric space and {upsilon} consists of " +
                   $"weighted graphs over the region {gamma}{gamma}w[rmax].";

        Assert.False(ArtifactScanner.Scan(text).Any);
    }

    [Fact]
    public void A_Greek_word_with_a_stray_Latin_accent_is_left_alone()
    {
        // κρανίον typed with the Latin ï for the Greek ϊ (a generated text in RAID): one Latin letter
        // among six that are on the table. Greek words are often spelled entirely in such letters, so
        // the stray one is a typo in a Greek word, not a substitution in an English one.
        var cranion = Chars.Of(0x03BA, 0x03C1, 0x03B1, 0x03BD, 0x00EF, 0x03BF, 0x03BD);

        Assert.False(ArtifactScanner.Scan($"Craniosynostosis (Greek {cranion} [kranion, skull]).").Any);
    }

    [Fact]
    public void A_word_in_another_alphabet_typed_with_one_Latin_key_is_left_alone()
    {
        // C and С share a key on Russian, Ukrainian and Kazakh keyboards, so the first keystroke before
        // switching layout lands in Latin and nobody sees it. The slip is the Latin letter; the rest of
        // the word is spelled correctly in its own alphabet.
        var sovet = "C" + Chars.Of(0x043E, 0x0432, 0x0435, 0x0442);                 // Cовет
        var anna = "A" + Chars.Of(0x043D, 0x043D, 0x0430);                          // Aнна

        Assert.False(ArtifactScanner.Scan($"The newspaper was called {sovet}, and my grandmother {anna} read it.").Any);
    }

    [Fact]
    public void Phonetic_and_styled_letters_mixed_with_Latin_are_left_alone()
    {
        // A transcription mixes phonetic symbols with Latin letters, and a formula mixes mathematical
        // letters with Greek ones. Both are what the writer meant.
        var transcription = "[" + Chars.Of(0x0251, 0x0261) + "a]";                  // [ɑɡa]
        var product = Chars.Of(0x1D400, 0x0392);                                    // 𝐀Β

        Assert.False(ArtifactScanner.Scan($"The transcription is {transcription} and the product {product} is linear.").Any);
    }

    [Fact]
    public void A_letter_from_the_extended_Cyrillic_blocks_marks_the_prose_as_Cyrillic()
    {
        var iotifiedA = Chars.Of(0xA657);   // CYRILLIC SMALL LETTER IOTIFIED A, Extended-B

        Assert.False(ArtifactScanner.Scan($"The Cyrillic forms {iotifiedA} and {Chars.CyrillicA} are shown.").Any);
    }

    // ---- substitutions that go further than half a word ------------------------------------------

    [Fact]
    public void A_word_with_more_lookalikes_than_Latin_letters_is_reported_but_not_as_strong()
    {
        // "crucial" with every letter that has a twin replaced keeps only r, u and l. That is a
        // substitution, and it is also what a Cyrillic word with a slip in it looks like, so the report
        // says what is certain — which letter it is and what it can be read as — and no more.
        var crucial = $"{Chars.CyrillicC}ru{Chars.CyrillicC}{Chars.CyrillicI}{Chars.CyrillicA}l";
        var moreover = $"{Chars.GreekCapitalMu}{Chars.CyrillicO}r{Chars.CyrillicE}{Chars.CyrillicO}v{Chars.CyrillicE}r";

        var report = ArtifactScanner.Scan($"{moreover}, it is {crucial} to start early.");

        Assert.Equal(9, report.Count);
        Assert.Equal(4, report.Occurrences.Count(o => o.Word == crucial));
        Assert.Equal(5, report.Occurrences.Count(o => o.Word == moreover));
        Assert.All(report.Occurrences, o => Assert.False(o.IsStrong));
        Assert.Equal(0, report.StrongCount);
    }

    [Fact]
    public void A_one_letter_word_standing_among_Latin_words_is_reported_but_not_as_strong()
    {
        var text = $"This is {Chars.CyrillicA} testament to it. {Chars.CyrillicCapitalI} think so, and " +
                   $"{Chars.GreekCapitalIota} agree. {Chars.CyrillicU} si te dijera que no?";

        var report = ArtifactScanner.Scan(text);

        Assert.Equal(["a", "I", "I", "y"], report.Occurrences.Select(o => o.LooksLike));
        Assert.All(report.Occurrences, o => Assert.Equal(ArtifactKind.LookalikeLetter, o.Kind));
        Assert.All(report.Occurrences, o => Assert.False(o.IsStrong));
    }

    [Fact]
    public void A_word_spelled_in_two_other_alphabets_at_once_is_reported_but_not_as_strong()
    {
        // No language writes one word with a Greek letter and a Cyrillic one.
        var to = Chars.GreekTau + Chars.CyrillicO;

        var report = ArtifactScanner.Scan($"It is up {to} you.");

        Assert.Equal(2, report.Count);
        Assert.All(report.Occurrences, o => Assert.Equal(to, o.Word));
        Assert.Equal(0, report.StrongCount);
    }

    [Fact]
    public void The_weaker_report_says_only_what_is_certain()
    {
        // "Where the Latin letter belongs" is false for a student who quotes their own alphabet. What
        // is true in every case is that the letter is not the Latin one and reads as it.
        var found = Assert.Single(ArtifactScanner.Scan($"In Serbian we say {Chars.CyrillicA} where English says but.").Occurrences);

        Assert.False(found.IsStrong);
        Assert.Contains("can be read as it", found.Message);
        Assert.DoesNotContain("belongs", found.Message);
    }

    [Fact]
    public void Quoted_letters_never_make_a_document_systematic()
    {
        // A student who quotes a letter of their own alphabet in every paragraph spreads it through the
        // document by construction. Spread is what the systematic pattern measures, so only the strong
        // shape may count towards it.
        var paragraph = "This paragraph of an ordinary essay talks about learning a second language at " +
                        "school and how the words of two alphabets sit side by side in the same notebook. ";
        var quoted = new[] { Chars.CyrillicA, Chars.CyrillicU, Chars.CyrillicO, Chars.CyrillicE, Chars.CyrillicA, Chars.CyrillicO };
        var essay = string.Concat(quoted.Select(q => $"{paragraph}In my language the word {q} is short.\n\n"));
        var card = $"Latin a: {Chars.CyrillicA}; Latin o: {Chars.CyrillicO}; Latin e: {Chars.CyrillicE}; Latin y: {Chars.CyrillicU}.";

        foreach (var text in new[] { essay, card })
        {
            var report = ArtifactScanner.Scan(text);
            Assert.True(report.Any);
            Assert.Equal(0, report.StrongCount);
            Assert.Equal(ArtifactPattern.Incidental, report.Pattern);

            // And the sentence the reader sees first does not say "not spread" or blame copying: both
            // would be false about an essay that quotes a letter in every paragraph.
            Assert.DoesNotContain("not spread", report.Summary);
            Assert.DoesNotContain("Copying", report.Summary);
            Assert.Contains("can be read as Latin ones", report.Summary);
        }
    }

    [Fact]
    public void Weaker_reports_beside_other_artifacts_get_a_sentence_of_their_own()
    {
        // One pasted space must not put "not spread ... copying produces these" back over a quoted
        // letter. The incidental sentence counts the space; the letter is counted in its own sentence,
        // and the two add up to what the report lists.
        var text = $"In Serbian we say {Chars.CyrillicA} where{Chars.NoBreakSpace}English says but.";

        var report = ArtifactScanner.Scan(text);

        Assert.Equal(2, report.Count);
        Assert.StartsWith("1 unusual characters", report.Summary);
        Assert.Contains("can be read as Latin ones: 1.", report.Summary);
        Assert.Contains("where the file has been", report.Advice);
    }

    [Fact]
    public void Weaker_reports_beside_a_systematic_substitution_are_still_told_apart()
    {
        // A text a tool has been through can also quote. The systematic sentence counts only what
        // typing does not produce, so the quoted letters need their own count beside it.
        var paragraph = "This paragraph of an ordinary essay talks about learning a second language at " +
                        "school and how the words of two alphabets sit side by side. ";
        var essay = string.Concat(Enumerable.Range(0, 6).Select(_ =>
            $"{paragraph}We must d{Chars.CyrillicE}lve into it. In my language the word {Chars.CyrillicA} is short.\n\n"));

        var report = ArtifactScanner.Scan(essay);

        Assert.Equal(ArtifactPattern.Systematic, report.Pattern);
        Assert.Equal(6, report.StrongCount);
        Assert.StartsWith("6 characters that typing does not produce", report.Summary);
        Assert.Contains("can be read as Latin ones: 6.", report.Summary);

        // The same codepoint is never rolled into one row across the two strengths.
        Assert.All(report.Groups, g => Assert.Equal(6, g.Count));
        Assert.Contains(report.Groups, g => g.IsStrong);
        Assert.Contains(report.Groups, g => !g.IsStrong);
    }

    [Fact]
    public void A_report_of_quoted_letters_alone_does_not_ask_where_the_file_has_been()
    {
        var report = ArtifactScanner.Scan($"In Serbian we say {Chars.CyrillicA} where English says but.");

        Assert.Contains("not evidence", report.Advice);
        Assert.Contains("keyboard", report.Summary);
        Assert.DoesNotContain("where the file has been", report.Advice);
    }

    [Fact]
    public void An_emoji_sequence_is_not_an_artifact()
    {
        // A zero-width joiner is how a multi-person emoji is built.
        var family = Chars.ManEmoji + Chars.ZeroWidthJoiner + Chars.WomanEmoji;

        Assert.False(ArtifactScanner.Scan($"We shipped it {family} today").Any);
    }

    [Fact]
    public void Join_controls_are_left_alone_in_the_scripts_that_need_them()
    {
        // Persian: the non-joiner is orthography, not tampering.
        var persian = Chars.PersianMi + Chars.ZeroWidthNonJoiner + Chars.PersianKhaham;

        Assert.False(ArtifactScanner.Scan(persian).Any);
    }

    [Fact]
    public void A_joiner_between_Latin_letters_is_an_artifact()
    {
        // The same character, with no orthographic reason to be there.
        var found = Assert.Single(ArtifactScanner.Scan($"dis{Chars.ZeroWidthJoiner}tance").Occurrences);

        Assert.Equal(ArtifactKind.InvisibleCharacter, found.Kind);
    }

    // ---- distribution ------------------------------------------------------------------------------

    private const string Filler =
        "Sentence number {0} carries enough words to give this document some length to measure. ";

    private static string Repeat(string template, int times) =>
        string.Concat(Enumerable.Range(0, times).Select(i => string.Format(template, i)));

    [Fact]
    public void A_handful_in_one_place_reads_as_incidental()
    {
        var text = $"Pasted{Chars.ZeroWidthSpace}from{Chars.ZeroWidthSpace}somewhere. " + Repeat(Filler, 20);

        var report = ArtifactScanner.Scan(text);

        Assert.Equal(ArtifactPattern.Incidental, report.Pattern);
        Assert.Contains("web page", report.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Artifacts_spread_through_the_document_read_as_systematic()
    {
        // What a tool that processed a whole text leaves behind: not many in one spot, but some
        // everywhere. That distribution is the measurement, and the summary states it.
        var text = Repeat($"Sentence number {{0}} carries{Chars.ZeroWidthSpace} enough words here. ", 20);

        var report = ArtifactScanner.Scan(text);

        Assert.Equal(ArtifactPattern.Systematic, report.Pattern);
        Assert.True(report.SectionsAffected * 2 >= report.SectionCount);
        Assert.Equal(20, report.StrongCount);
    }

    [Fact]
    public void Non_breaking_spaces_alone_never_read_as_systematic()
    {
        // Word inserts these on its own and a browser copy is full of them. They are reported, but
        // they are not allowed to carry a conclusion.
        var text = Repeat($"Sentence number {{0}} carries{Chars.NoBreakSpace}enough words here. ", 20);

        var report = ArtifactScanner.Scan(text);

        Assert.True(report.Any);
        Assert.Equal(0, report.StrongCount);
        Assert.Equal(ArtifactPattern.Incidental, report.Pattern);
    }

    [Fact]
    public void A_single_hidden_tag_character_is_enough()
    {
        // A tag character renders as nothing and exists to carry text a reader cannot see. There is
        // no innocent way for one to arrive in an essay, so spread is not required.
        var report = ArtifactScanner.Scan("An ordinary looking sentence." + Chars.TagLetterA);

        Assert.Equal(ArtifactPattern.Systematic, report.Pattern);
        Assert.Contains(report.Occurrences, o => o.Kind == ArtifactKind.TagCharacter);
    }

    [Fact]
    public void Identical_characters_are_rolled_up_for_reading()
    {
        var z = Chars.ZeroWidthSpace;
        var groups = ArtifactScanner.Scan($"a{z}b{z}c{z}d e").Groups;

        var zeroWidth = Assert.Single(groups, g => g.CodePoint == "U+200B");
        Assert.Equal(3, zeroWidth.Count);
        Assert.True(zeroWidth.IsStrong);
        Assert.True(groups[0].IsStrong); // strong kinds sort first: they are what carries meaning
    }

    // ---- wording -------------------------------------------------------------------------------------

    [Fact]
    public void Every_report_that_says_something_also_says_what_it_does_not_mean()
    {
        var report = ArtifactScanner.Scan($"Hello{Chars.ZeroWidthSpace}world");

        Assert.NotEmpty(report.Advice);
        Assert.Contains("not evidence", report.Advice, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_wording_comes_from_the_pack_so_Spanish_reads_in_Spanish()
    {
        var pack = Core.Rules.RulePackLoader.Load("es");

        var report = ArtifactScanner.Scan($"Hola{Chars.ZeroWidthSpace}mundo", pack);

        Assert.Contains("no ocupa espacio", report.Occurrences[0].Message, StringComparison.Ordinal);
        Assert.Contains("por dónde ha pasado el archivo", report.Advice, StringComparison.Ordinal);
    }
}

/// <summary>
/// Normalization is what stops a substituted letter from switching the catalog off, so these tests
/// are really about whether the detection rules survive contact with an adversary.
/// </summary>
public class TextNormalizerTests
{
    [Fact]
    public void Unchanged_text_is_passed_straight_through()
    {
        var normalized = TextNormalizer.Normalize("nothing unusual here");

        Assert.False(normalized.Changed);
        Assert.Equal("nothing unusual here", normalized.Text);
        Assert.Equal(7, normalized.ToSource(7));
    }

    [Fact]
    public void An_impostor_letter_becomes_the_letter_it_was_impersonating()
    {
        var normalized = TextNormalizer.Normalize($"we must d{Chars.CyrillicE}lve into it");

        Assert.True(normalized.Changed);
        Assert.Equal("we must delve into it", normalized.Text);
    }

    [Fact]
    public void Invisible_characters_are_removed_but_unusual_spaces_become_ordinary_ones()
    {
        // Deleting a space would weld two words into one token that matches nothing.
        Assert.Equal("wordword", TextNormalizer.Normalize($"word{Chars.ZeroWidthSpace}word").Text);
        Assert.Equal("word word", TextNormalizer.Normalize($"word{Chars.NoBreakSpace}word").Text);
    }

    [Fact]
    public void Positions_still_point_into_the_original_text()
    {
        var text = $"one{Chars.ZeroWidthSpace}two three";
        var normalized = TextNormalizer.Normalize(text);

        Assert.Equal("onetwo three", normalized.Text);

        // "three" starts at 7 in the cleaned copy and at 8 in the original.
        var span = normalized.ToSource(new TextSpan(7, 5));
        Assert.Equal("three", span.Slice(text));
    }

    [Fact]
    public void Nothing_is_cleaned_without_being_reported()
    {
        // The normalizer takes the report as its instructions rather than deciding for itself, so the
        // cleaned copy and the report can never describe different documents.
        var text = $"d{Chars.CyrillicE}lve{Chars.ZeroWidthSpace} deeper";

        var report = ArtifactScanner.Scan(text);
        var normalized = TextNormalizer.Apply(text, report);

        Assert.Equal("delve deeper", normalized.Text);
        Assert.Equal(2, report.Count);
    }
}

/// <summary>The attack, run end to end through the public entry point.</summary>
public class HomoglyphResistanceTests
{
    private static string Tampered(string word) =>
        word.Replace("e", Chars.CyrillicE, StringComparison.Ordinal);

    [Fact]
    public void A_substituted_letter_no_longer_switches_a_rule_off()
    {
        // Published work drives seven detectors below chance with exactly this substitution. The word
        // reads as "delve" on any screen, and before normalization the lexical rule saw a word it had
        // never heard of.
        var text = $"We must {Tampered("delve")} into the rich tapestry of the subject, " +
                   "because it is worth noting that the approach is multifaceted and nuanced.";

        var result = new AiWritingAnalyzer().Analyze(text, "en");

        var delve = Assert.Single(result.Findings, f => f.RuleId == "lex.delve");

        // And the finding points at the text the reader has, impostor letters and all — otherwise
        // they would go looking for a word that is not there.
        Assert.Equal(Tampered("delve"), delve.Span.Slice(text));
        Assert.Equal(Tampered("delve"), delve.MatchedText);
    }

    [Fact]
    public void A_substituted_one_letter_word_no_longer_switches_a_phrase_off()
    {
        // Measured on RAID: "a testament to" stopped firing when only its "a" was substituted, and the
        // scanner said nothing, because a one-letter word has no Latin letter left to outvote. The
        // report stays weak; the rule fires again either way.
        var text = $"This report is {Chars.CyrillicA} testament to {Chars.CyrillicA} careful process, " +
                   "and it plays a crucial role in what follows.";

        var result = new AiWritingAnalyzer().Analyze(text, "en");

        Assert.Single(result.Findings, f => f.RuleId == "syn.testament-to");
        Assert.Equal(2, result.Artifacts.Count);
        Assert.Equal(0, result.Artifacts.StrongCount);
    }

    [Fact]
    public void An_invisible_character_beside_a_substituted_word_does_not_hide_it()
    {
        // Two substitutions at once: the zero-width space is reported on its own, and it must not
        // also stop the letter beside it from being read as the word it is.
        var text = $"This report is {Chars.CyrillicA}{Chars.ZeroWidthSpace} testament to the work.";

        var result = new AiWritingAnalyzer().Analyze(text, "en");

        Assert.Single(result.Findings, f => f.RuleId == "syn.testament-to");
        Assert.Contains(result.Artifacts.Occurrences, o => o.Kind == ArtifactKind.LookalikeLetter);
        Assert.Contains(result.Artifacts.Occurrences, o => o.Kind == ArtifactKind.InvisibleCharacter);
    }

    [Fact]
    public void A_word_substituted_past_half_no_longer_switches_a_rule_off()
    {
        var crucial = $"{Chars.CyrillicC}ru{Chars.CyrillicC}{Chars.CyrillicI}{Chars.CyrillicA}l";
        var text = $"It is {crucial} to remember that the results depend on the setting of the study.";

        var result = new AiWritingAnalyzer().Analyze(text, "en");

        var finding = Assert.Single(result.Findings, f => f.RuleId == "lex.crucial");
        Assert.Equal(crucial, finding.Span.Slice(text));
    }

    [Fact]
    public void The_substitution_is_reported_as_a_fact_of_its_own()
    {
        var text = $"We must {Tampered("delve")} into the subject at some length here.";

        var result = new AiWritingAnalyzer().Analyze(text, "en");

        Assert.Equal(2, result.Artifacts.Count);
        Assert.All(result.Artifacts.Occurrences, o => Assert.Equal(ArtifactKind.LookalikeLetter, o.Kind));
    }

    [Fact]
    public void A_text_is_scored_as_the_text_it_reads_as()
    {
        // The price of restoring the weaker shapes, stated rather than hidden. A Greek capital alpha
        // naming a set reads as "A", so "serves as Α" is scored exactly as "serves as A" is: the same
        // score and the same rule, whichever alphabet the letter came from. What the report adds is
        // the note that the letter is not the Latin one.
        var greek = $"The bound serves as {Chars.Of(0x0391)} in the following equation.";
        const string latin = "The bound serves as A in the following equation.";

        var analyzer = new AiWritingAnalyzer();
        var asWritten = analyzer.Analyze(greek, "en");
        var asRead = analyzer.Analyze(latin, "en");

        Assert.Equal(asRead.OverallScore, asWritten.OverallScore);
        Assert.Equal(asRead.Findings.Select(f => f.RuleId), asWritten.Findings.Select(f => f.RuleId));
        Assert.Equal(0, asWritten.Artifacts.StrongCount);
        Assert.Single(asWritten.Artifacts.Occurrences);
    }

    [Fact]
    public void Artifacts_never_move_the_score()
    {
        // The whole design rests on this. A score is arguable; a character at an offset is not, and
        // letting one feed the other would turn the fact back into an opinion.
        const string clean = "We must delve into the rich tapestry of this multifaceted subject, " +
                             "because it is worth noting that the approach is nuanced.";
        var tampered = clean.Replace("delve", Tampered("delve"), StringComparison.Ordinal);

        var analyzer = new AiWritingAnalyzer();
        var before = analyzer.Analyze(clean, "en");
        var after = analyzer.Analyze(tampered, "en");

        Assert.Equal(before.OverallScore, after.OverallScore);
        Assert.Equal(before.Findings.Count, after.Findings.Count);
        Assert.False(before.Artifacts.Any);
        Assert.True(after.Artifacts.Any);
    }

    [Fact]
    public void A_document_with_nothing_unusual_carries_an_empty_report()
    {
        var result = new AiWritingAnalyzer().Analyze("The bus was late again. I walked instead.", "en");

        Assert.False(result.Artifacts.Any);
        Assert.Equal(ArtifactPattern.None, result.Artifacts.Pattern);
    }
}
