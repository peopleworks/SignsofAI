"""The scanner's lookalike change, compared before and after on the same texts: what it reports on
writing that was not attacked, and what it gives back under RAID's homoglyph attack.

  select   writes, as JSONL, every row of RAID's other splits (the rest of train_none, test_none,
           extra_none) that is outside the sample and holds at least one character the scanner could
           read as a lookalike.
  sentences
           writes, as JSONL, the Leipzig news sentences in Russian, Ukrainian, Bulgarian and Greek, one
           text per sentence: prose in another alphabet that names Latin-script things.
  compare  reads the `raid` verb's output from the engine before and after the change for every set,
           and writes what moved, keeping three things apart: the strong report and its pattern, which
           the change is meant to leave alone; the weaker reports it adds; and the score and rules, which
           move only through the words it restores.

What each set can show depends on when it was read, and part of every set shaped the rule: the
calibration corpus and the RAID sample while it was explored; the rest of train_none, read with an
earlier version, which changed it; the Leipzig sentences, added after review found an earlier version
reporting them. test_none and extra_none were first read with a later version, still before the present
one was written; no set was first read by the engine compared here. The `howEachSetWasRead` block of
the output says this in the author's words: it is written by hand below, not computed. The engine
produces every number; this only lines up two runs of it over the same texts.
"""

import argparse
import csv
import json
import re
import statistics
from collections import Counter
from pathlib import Path

csv.field_size_limit(1 << 30)


def table_characters(characters_cs: Path) -> str:
    """A character class of everything the scanner's table or its styled-Latin blocks can read as Latin."""
    source = characters_cs.read_text(encoding="utf-8")
    table = [chr(int(h, 16)) for h in re.findall(r"\[0x([0-9A-Fa-f]+)\] = '.'", source)]
    if not table:
        raise SystemExit(f"no lookalike table found in {characters_cs}")
    return "[" + "".join(re.escape(c) for c in table) + "\U0001D400-\U0001D7FFＡ-Ｚａ-ｚ]"


def who(model):
    return "human" if model == "human" else ("unlabelled" if model == "unlabelled" else "machine")


def select(args):
    lookalike = re.compile(table_characters(Path(args.characters)))
    sample = {r["id"] for r in csv.DictReader(open(args.sample_csv, encoding="utf-8"))}
    meta, read = {}, {}
    with open(args.out, "w", encoding="utf-8", newline="\n") as out:
        for path in map(Path, args.csv):
            n = Counter()
            with open(path, encoding="utf-8", newline="") as f:
                for row in csv.DictReader(f):
                    if row["id"] in sample:
                        continue
                    n[who(row.get("model") or "unlabelled")] += 1
                    if not lookalike.search(row["generation"]):
                        continue
                    if row["id"] in meta:
                        raise SystemExit(f"id {row['id']} appears twice")
                    out.write(json.dumps({"id": row["id"], "text": row["generation"]}, ensure_ascii=False) + "\n")
                    meta[row["id"]] = {"split": path.name, "model": row.get("model") or "unlabelled",
                                       "domain": row.get("domain") or ""}
            read[path.name] = dict(sorted(n.items()))
    Path(args.meta).write_text(json.dumps({"rowsRead": read, "texts": meta}), encoding="utf-8")
    total = sum(sum(v.values()) for v in read.values())
    print(f"{len(meta)} rows selected of {total} read: {read}")


def sentences(args):
    n = 0
    with open(args.out, "w", encoding="utf-8", newline="\n") as out:
        for path in sorted(Path(args.dir).rglob("*-sentences.txt")):
            corpus = path.name.removesuffix("-sentences.txt")
            for line in path.read_text(encoding="utf-8").splitlines():
                number, _, text = line.partition("\t")
                out.write(json.dumps({"id": f"{corpus}-{number}", "text": text}, ensure_ascii=False) + "\n")
                n += 1
    print(f"{n} sentences")


def load(path):
    rows = {}
    with open(path, encoding="utf-8") as f:
        for line in f:
            r = json.loads(line)
            if r["id"] in rows:
                raise SystemExit(f"{path}: id {r['id']} twice")
            rows[r["id"]] = r
    return rows


def pair(before_path, after_path):
    before, after = load(before_path), load(after_path)
    if set(before) != set(after):
        raise SystemExit(f"{before_path} and {after_path} score different texts")
    return before, after


def weak(r):
    return r["artifacts"] - r["strongArtifacts"]


def moved(b, a):
    """Which of the three things the change can move did move, for one text."""
    return {
        "recordChanged": b != a,
        "strongCountChanged": b["strongArtifacts"] != a["strongArtifacts"],
        "systematicChanged": (b["artifactPattern"] == "Systematic") != (a["artifactPattern"] == "Systematic"),
        "weakReportAdded": weak(a) > weak(b),
        "reportedForTheFirstTime": b["artifacts"] == 0 and a["artifacts"] > 0,
        "scoreOrRulesChanged": (b["score"], sorted(b["rules"])) != (a["score"], sorted(a["rules"])),
    }


def tally(before, after, ids):
    counts = Counter({"texts": 0, "recordChanged": 0, "strongCountChanged": 0, "systematicChanged": 0,
                      "weakReportAdded": 0, "reportedForTheFirstTime": 0, "scoreOrRulesChanged": 0})
    for i in ids:
        counts["texts"] += 1
        counts.update(k for k, v in moved(before[i], after[i]).items() if v)
    return dict(counts)


def whole_set(before_path, after_path):
    before, after = pair(before_path, after_path)
    result = tally(before, after, after)
    result["holdAnyArtifactBefore"] = sum(before[i]["artifacts"] > 0 for i in after)
    return result


def held_out(before_path, after_path, meta_path):
    before, after = pair(before_path, after_path)
    meta = json.loads(Path(meta_path).read_text(encoding="utf-8"))
    texts = meta["texts"]
    groups = {}
    for i in after:
        groups.setdefault(f"{texts[i]['split']} / {who(texts[i]['model'])}", []).append(i)
    changed = []
    for i in sorted(after):
        m = texts[i]
        if who(m["model"]) != "machine" and before[i] != after[i]:
            changed.append({"id": i, "split": m["split"], "class": who(m["model"]), "domain": m["domain"],
                            **{k: v for k, v in moved(before[i], after[i]).items() if k != "recordChanged"},
                            "weakAfter": weak(after[i])})
    return {
        "rowsRead": meta["rowsRead"],
        "examined": "rows outside the sample holding a character from the scanner's lookalike table or its "
                    "styled-Latin blocks (a prefilter: a row can hold an unassigned codepoint of those blocks)",
        "bySplitAndClass": {k: tally(before, after, ids) for k, ids in sorted(groups.items())},
        "humanOrUnlabelledThatChanged": changed,
    }


def other_alphabets(before_path, after_path, texts_path):
    before, after = pair(before_path, after_path)
    latin_word = re.compile(r"\b[A-Za-z]{2,}\b")
    corpora, latin = {}, Counter()
    with open(texts_path, encoding="utf-8") as f:
        for line in f:
            r = json.loads(line)
            corpus = r["id"].rsplit("-", 1)[0]
            corpora.setdefault(corpus, []).append(r["id"])
            latin[corpus] += bool(latin_word.search(r["text"]))
    result = {}
    for corpus, ids in sorted(corpora.items()):
        t = tally(before, after, ids)
        t["holdALatinWordOfTwoLettersOrMore"] = latin[corpus]
        t["heldAnyArtifactBefore"] = sum(before[i]["artifacts"] > 0 for i in ids)
        t["heldAStrongOneBefore"] = sum(before[i]["strongArtifacts"] > 0 for i in ids)
        t["systematicBefore"] = sum(before[i]["artifactPattern"] == "Systematic" for i in ids)
        result[corpus] = t
    return result


def attacks(before_path, after_path, attacked_csv, sample_after_path):
    before, after = pair(before_path, after_path)
    source = load(sample_after_path)
    rows = {r["id"]: r for r in csv.DictReader(open(attacked_csv, encoding="utf-8"))}
    report = {}
    for attack in sorted({r["attack"] for r in rows.values()}):
        ids = [i for i in after if rows[i]["attack"] == attack]
        entry: dict = tally(before, after, ids)
        if attack == "homoglyph":
            def lost(side):
                texts, rules = 0, Counter()
                for i in ids:
                    gone = {r for r in set(source[rows[i]["source"]]["rules"]) - set(side[i]["rules"])
                            if not r.startswith("stat.")}
                    texts += bool(gone)
                    rules.update(gone)
                return texts, rules

            lost_before, rules_before = lost(before)
            lost_after, rules_after = lost(after)
            machine = [i for i in ids if rows[i]["model"] != "human"]
            human = [i for i in ids if rows[i]["model"] == "human"]
            entry.update({
                "textsMissingAWordRuleTheUnattackedTextFired": {"before": lost_before, "after": lost_after},
                "rulesMissedBefore": dict(rules_before.most_common()),
                "rulesMissedAfter": dict(rules_after.most_common()),
                "scoreEqualToTheUnattackedText": {
                    "before": sum(before[i]["score"] == source[rows[i]["source"]]["score"] for i in ids),
                    "after": sum(after[i]["score"] == source[rows[i]["source"]]["score"] for i in ids)},
                "machineMeanScore": {
                    "unattacked": round(statistics.mean(source[rows[i]["source"]]["score"] for i in machine), 2),
                    "before": round(statistics.mean(before[i]["score"] for i in machine), 2),
                    "after": round(statistics.mean(after[i]["score"] for i in machine), 2)},
                "reportedStrong": {
                    name: {"machine": round(sum(side[i]["strongArtifacts"] > 0 for i in machine) / len(machine), 4),
                           "human": round(sum(side[i]["strongArtifacts"] > 0 for i in human) / len(human), 4)}
                    for name, side in (("before", before), ("after", after))},
            })
        report[attack] = entry
    return report


def compare(args):
    d = Path(args.dir)
    result = {
        "engine": {"before": args.before, "after": args.after},
        "howEachSetWasRead": {
            "calibrationCorpus": "the shapes were explored on it before the change was written",
            "raidSample": "the shapes were explored on it before the change was written",
            "otherRaidRows train_none.csv": "read once with an earlier version; what it reported changed the rule",
            "otherRaidRows test_none.csv and extra_none.csv": "first read with a later version, still before the "
                                                              "present one was written",
            "otherAlphabets": "added after review found an earlier version reporting Russian and Greek prose; "
                              "the rule was changed until it added no report to these",
            "attacks": "the recovery the change was written to give",
        },
        "calibrationCorpus": whole_set(d / "calibration.before.jsonl", d / "calibration.after.jsonl"),
        "raidSample": whole_set(d / "sample.before.jsonl", d / "sample.after.jsonl"),
        "otherRaidRows": held_out(d / "heldout.before.jsonl", d / "heldout.after.jsonl", d / "heldout-meta.json"),
        "otherAlphabets": other_alphabets(d / "other-alphabets.before.jsonl", d / "other-alphabets.after.jsonl",
                                          d / "other-alphabets.jsonl"),
        "attacks": attacks(d / "attacked.before.jsonl", d / "attacked.after.jsonl", args.attacked_csv,
                           d / "sample.after.jsonl"),
    }
    Path(args.out).write_text(json.dumps(result, indent=1, ensure_ascii=False) + "\n", encoding="utf-8")
    print(json.dumps({k: v for k, v in result.items() if k != "attacks"}, indent=1, ensure_ascii=False)[:3000])


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = ap.add_subparsers(dest="cmd", required=True)
    s = sub.add_parser("select")
    s.add_argument("--characters", required=True, help="src/SignsOfAI.Core/Artifacts/Characters.cs")
    s.add_argument("--sample-csv", required=True, help="sample.csv from sample.py: these ids are skipped")
    s.add_argument("--csv", nargs="+", required=True, help="RAID splits with an id and a generation column")
    s.add_argument("--out", required=True)
    s.add_argument("--meta", required=True)
    t = sub.add_parser("sentences")
    t.add_argument("--dir", required=True, help="the unpacked Leipzig corpora")
    t.add_argument("--out", required=True)
    c = sub.add_parser("compare")
    c.add_argument("--dir", required=True, help="holds <set>.before.jsonl, <set>.after.jsonl and the inputs")
    c.add_argument("--attacked-csv", required=True)
    c.add_argument("--before", required=True, help="engine commit before the change")
    c.add_argument("--after", required=True, help="engine commit after the change")
    c.add_argument("--out", required=True)
    args = ap.parse_args()
    {"select": select, "sentences": sentences, "compare": compare}[args.cmd](args)


if __name__ == "__main__":
    main()
