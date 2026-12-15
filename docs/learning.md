# Learning by Reading

PrimeForge learns the way a careful student does. It reads vetted human writing, keeps only the sentences it
understands, remembers who said each thing, and believes a fact more as independent sources agree. A person can see
every fact it holds, vouch for it, overrule it, or undo either verdict.

This page covers:

- what it reads, and why those sources;
- how agreement reinforces a fact;
- the reading gate;
- human review;
- prime scripts;
- the design for many PrimeForge instances that read on their own and reach consensus.

## The loop

```
source page ──fetch──▶ plain text ──split──▶ sentences ──gate──▶ understood? ──▶ compile to primes ──▶ graph
                                                  │                    │                              │
                                                  ▼                    ▼                              ▼
                                            gaps report         "not understood"            contradicts memory?
                                       (what to teach next)      kept with reason           ──▶ review queue
```

1. **Fetch.** A page comes from a catalog source (the Read tab, or `POST /api/library/fetch`), or its text is pasted
   (`POST /api/library/read`). `DocumentText.Prepare` strips citations (`[1]`), headings and the
   reference/external-links tail. It also expands abbreviations that would break sentence splitting
   (U.S., e.g., Dr.).
2. **Gate.** Each sentence is parsed, then judged *before* anything is written (see [The reading gate](#the-reading-gate)).
   A sentence it does not understand is kept in the document report with its reason. Nothing it says is stored.
3. **Write.** An understood sentence's facts are stored with full provenance:
   - the source;
   - the document title and URL;
   - the sentence;
   - the Prime Script that produced each fact.
4. **Dispute.** A fact that contradicts what memory already holds is still stored, as weak evidence, and the sentence
   goes to the review queue. A human decides; the reader never overwrites memory on its own.
5. **Gaps.** Sentences that failed are tallied by reason. An `unknown-verb:include` gap means a script or molecule for
   *include* would unlock those sentences. The Read tab links each verb gap to the Scripts tab.

## What to read first: the source curriculum

PrimeForge should first learn from plain, factual prose written by people for people who are still learning. That
means short declarative sentences, one idea each, about the concrete world. Encyclopedias for children and
government science-education pages fit well. Reliabilities below are the catalog defaults; change them in the Read
tab's source table.

| Source | Licence (checked 2026-12-15) | Default reliability | Why |
|---|---|---|---|
| [Simple English Wikipedia](https://simple.wikipedia.org) | CC BY-SA 4.0: credit and link each page, share alike | 0.75 | Plain-language articles on everyday topics (animals, nature, the body, places); its style guide favours short sentences |
| [Wikijunior](https://en.wikibooks.org/wiki/Wikijunior) | CC BY-SA 4.0 | 0.75 | Children's books on the solar system, animals and the body; same origin as Simple Wikipedia (see below) |
| [USGS Water Science School](https://www.usgs.gov/special-topics/water-science-school) | US public domain (credit USGS) | 0.90 | Expert-written, reviewed, plain-language earth science |
| [NASA Space Place](https://spaceplace.nasa.gov) | NASA content is generally not under copyright (credit NASA; implies no endorsement) | 0.85 | Space and earth science written for children |
| [MedlinePlus health topics](https://medlineplus.gov) | Public domain for health-topic summaries only; the A.D.A.M. encyclopedia and drug pages are copyrighted | 0.90 | Reviewed plain-language health facts |
| [GenericsKB-Best](https://huggingface.co/datasets/community-datasets/generics_kb) | CC BY 4.0 | 0.50 | One-line generic facts ("Penguins eat fish."). They were mined by machine, not vetted by people, so it is useful for coverage and weak as a witness |
| Pasted text | unknown | 0.45 | For trying things out; never trusted to decide an answer alone |

The Read tab includes ready-made suggestions (Penguin, Cat, Dog, Bird, Fish, Horse, Moon, Sun, Tree, Water, and
Wikijunior's Earth). Each Wikipedia page is fetched through the MediaWiki API, one page per request. The request
carries a generic `User-Agent`; set `PrimeForge:UserAgent` to identify your deployment, as Wikimedia asks.

**Left out on purpose:**

- **OpenStax** and **CK-12**: both are well written, but their terms forbid using the content to train AI systems.
- **Project Gutenberg**: McGuffey's readers are public domain and would suit the gate, but the Gutenberg website is
  for human readers only. Bulk access should go through its mirrors, not the site.
- **Wikidata** (CC0) and **WordNet / Open English WordNet** suit lexicon and taxonomy work (what a *penguin* is a kind
  of), not reading practice. They are candidates for seeding the lexicon, not the reading catalog.
- **General web pages**: no vetting, unknown licences.

### Origins, not page counts

Simple Wikipedia and Wikijunior are written by the same community under the same policies. Agreement between them is
one witness, not two. The catalog records this with `SameOriginAs`, and both share one witness id. Reading the
Penguin article and a Wikijunior page that repeats it strengthens the fact but does not raise its confidence. A USGS
page that agrees does raise it.

## How reading reinforces what it knows

Each fact (edge) carries two separate numbers, following the cognitive-architecture model in the paper
(ACT-R base-level activation for use, independent evidence for belief):

- **Strength** says how available the fact is. Every access counts: reading it again, being asked about it, using it
  in an answer. Strength decays when the fact goes unused, like a memory you have not thought of in a while. It
  decides what comes to mind first, not what is true.
- **Confidence** says how well supported the fact is. Only a *new independent witness* moves it. Confidence is a
  noisy-OR over distinct witnesses: `1 − Π(1 − rᵢ)`, where each witness counts once at its highest reliability.

Some examples:

| Event | Strength | Confidence |
|---|---|---|
| Simple Wikipedia says "Penguins eat fish." | up | 0.75 |
| The same article is read again | up | 0.75, the same witness |
| Wikijunior says it too | up | 0.75, the same origin |
| GenericsKB says it | up | 1 − 0.25 × 0.5 = 0.875 |
| A reviewer confirms it | up | 1 − 0.25 × 0.5 × 0.05 ≈ 0.99 |
| A user asks "Do penguins eat fish?" | up | unchanged |

This is what "more connections that are the same reinforce learning" means here: the same meaning reached by
different sentences, from different origins, raises belief. Repetition alone only makes the fact easier to recall.
Because facts are stored as primes, agreement does not need matching wording. These two sentences compile to the same
`EAT: {penguin, fish}` edge and reinforce each other:

- "Penguins eat fish."
- "Penguins catch fish and eat them."

**Deciding an answer.** A fact decides an answer only when its confidence is at least 0.5 and no reviewer has
overruled it. Weaker facts are shown as "considered, but not deciding". They are used only when nothing stronger bears
on the question.

## The reading gate

The parser and the scripts are deterministic, but they do not understand everything. The gate's job is to keep wrong
facts out. It trades coverage for precision: a sentence the reader cannot parse well is skipped, never half-learned.

| Reason | Meaning | Strict | Normal |
|---|---|---|---|
| `question` / `instruction` | Not a claim | skip | skip |
| `nothing-to-learn` | No script produced a fact | skip | skip |
| `too-long` | More words than the limit | > 16 | > 26 |
| `complex-clauses` | Subordinate clauses (relative, adverbial, *because*, *that*-clauses) | any | more than one |
| `complex-punctuation` | `;`, `:`, quotes or brackets; in strict mode also a fronted phrase ("In most places, …") | skip | skip, except a fronted phrase |
| `unclear-reference` | *this / that*, first or second person, or an unresolved pronoun; in strict mode also *these planets* or *this layer* (which ones was said elsewhere), and a pronoun that means something other than the article's topic or a noun named earlier in the same sentence | skip | skip, except those strict-only cases |
| `unknown-verb:x` | The main verb has no script or molecule | skip | skip |
| `misparsed` | Fragments, a dangling clause ("Though these planets are too hot."), a verb form or adjective read as a thing, a unit read as an amount ("4 C"), a year read as a thing ("between 1969 and 1972") | skip | skip |

*Lenient* lets through anything that produced a fact. It is meant for measuring coverage, not for learning.

**Measured on ten Simple Wikipedia articles** (Bird, Cat, Dog, Fish, Horse, Moon, Penguin, Sun, Tree, Water; 3,024
sentences), strict mode:

- 481 sentences were used (16%), giving 2,875 facts.
- 1 sentence was sent to review as a dispute.
- The rest were skipped: too-long 827, unclear-reference 476, complex-punctuation 349, complex-clauses 230,
  nothing-to-learn 225, misparsed 171.

A hand-checked sample of what got through is mostly right, but not all. Two wrong facts it still learns:

- "Many live in the open ocean" makes *live* the subject.
- "Penguins feed on fish" reads *on* as a surface, giving `on(thing, surface): {penguin, fish}`.

That is what review is for. The skipped sentences are the to-do list for scripts and parsing. They are not lost:
each document keeps every sentence with its reason, and the gaps report counts them.

## Human review: verify, override, reteach

Every fact in the Memory panel and the review queue has the same buttons. A verdict is signed with the reviewer's
name (`reviewer:ana`) and stored as evidence at reviewer reliability (0.95).

| Action | What it does |
|---|---|
| **Confirm** | Adds the reviewer as a witness, which raises confidence. For an event ("Penguins cannot fly"), it confirms the event and its roles too. |
| **Overrule** | Marks the fact overruled: it stays on record, with its sources, but never decides an answer again. The opposite is stored under the reviewer's name. For an event, the story is overruled only where it says this. In "Penguins eat fish and squid", overruling *fish* leaves *squid* standing. |
| **Misread** | The source never said this; the reader got it wrong. The reader's evidence is withdrawn, and a fact left with no source is deleted. Anything a reviewer vouched for stays. The sentence and the script that produced it are kept on the Misreads list, as a test case for script authors. |
| **Undo review** | Takes back a Confirm or an Overrule. The reviewer's evidence is removed everywhere the verdict wrote it, and the fact stands as its sources left it. Undoing the opposite that an overrule wrote undoes the overrule. A misread is undone by reading the source again. |
| **Teach** | Sentences typed in the Review tab, read as the reviewer's own claims at reviewer reliability. Use it to state what is true when it is missing. |
| **Source reliability** | Re-weighs a source and every fact it witnessed, at once. Use it when a whole source turns out to be better or worse than assumed. |

The review queue fills itself. When a document contradicts memory, the queue shows what the sentence added next to
what memory held, and both sides can be judged.

API: `GET /api/review/queue`, and `POST /api/review/{confirm|overrule|retract|misread|teach}`. Each takes
`{ "edgeId", "reviewer", "note" }`; teach takes `{ "text", "reviewer" }`.

## Teaching it new verbs: Prime Scripts and molecules

When the gaps report says `unknown-verb:lick`, the reader has no meaning for *lick*. In the Scripts tab you can:

- **Try a sentence**: see the gate's verdict, the facts, the pronoun resolutions and the parse. Nothing is stored.
- **Write a molecule**: define a verb as a combination of primes and fixed concepts. For example, LICK =
  `TOUCH: {subject, object}` plus `INSTRUMENT: {story, #tongue}`. Give it example sentences with facts it must and
  must not produce. **Test** runs the examples; **Test and save** saves the molecule only if every example passes.
- Saved molecules go to `molecules.json` in the data directory and load when PrimeForge starts. Built-in molecules
  and all Prime Scripts are listed for reference, and built-ins can be copied as a starting point.

New sentence patterns, beyond new verbs, are written as Prime Scripts in `src/PrimeScript/PrimeScripts.json`. Each
carries its examples, and `dotnet test` runs them all. For instance, `made_of` reads "Water is made of hydrogen and
oxygen" as `MADE_OF` and `PART`.

## Next: many readers, one consensus

The aim is for PrimeForge instances to read on their own and share what they learned. Together they should reach
consensus the way people do: you trust a friend's report of what they read, but if you both read the same article,
that is still one source. Here is the design for that next step. It is not built yet.

### Principles

1. **Share evidence, not conclusions.** A peer exchanges facts *with their sources*: the original witness ids,
   document title and URL, sentence, script, and any reviewer verdicts. It never sends just its own confidence
   number. The receiver computes confidence from the evidence.
2. **Count origins, not peers.** Two peers that both read Simple Wikipedia add one witness, not two. A witness's
   identity is its origin (`simple-wikipedia`, `usgs`, `reviewer:ana@peer-b`), and that identity travels unchanged
   through any number of relays. Consensus by repetition, the echo-chamber failure, cannot raise belief.
3. **Trust the relay too.** Evidence that arrives through peer P counts at `min(my reliability for the origin,
   my trust in P)`. If I do not know the origin, it counts at `P's reliability for the origin × my trust in P`. A
   trusted peer can pass on its reviewers' verdicts, but they still count below my own reviewers.
4. **Disagreement goes to review, not to a vote.** A shared fact that contradicts my memory joins my review queue,
   just like a disputed sentence. A peer's overrule is evidence I weigh, not a command.
5. **Everything stays checkable.** Each shared fact points to a document URL and sentence, so any peer can re-fetch
   the source and read it itself. That turns hearsay into its own witness.

### Shape of the exchange

- `GET /api/peer/facts?since=<cursor>` returns facts changed since the cursor: endpoints, relation, metadata, and
  sources with their origins and provenance. Peers only pull; no peer writes into another.
- A peer catalog sits beside the source catalog. Each entry has an id, a URL, a trust value and a public key. Exports
  are signed, so a relay cannot change what it passes on.
- Imported evidence is stored as sources with `relayedBy`. Undoing trust in a peer works like re-weighing a source:
  everything it relayed is re-weighed at once.
- Consensus for a fact is its confidence over independent origins, plus how many peers hold it and how many dispute
  it. It is shown, not hidden. A fact everyone holds from one origin is visibly weaker than one with three
  independent origins.

### Risks to design against

- **Laundering**: a peer relabels LLM text as a document. Defences:
  - signed exports;
  - provenance that must point to a fetchable source;
  - spot re-reading: re-fetching a sample of shared sentences and comparing.
- **Sybil peers**: many fake peers agreeing. This is harmless under principle 2, because peers are not witnesses.
  Only origins and reviewers are, and new reviewers from unknown peers start at low trust.
- **Drift**: two instances with different scripts read the same sentence differently. Shared facts carry the script
  id and version, so a mismatch can be detected and re-read locally.

## Limits today

- The gate keeps about one sentence in six from encyclopedia prose. Most of the rest are long or have subordinate
  clauses. Better clause splitting would unlock the most text.
- Some wrong facts still get through (see the sample above); review catches them one at a time.
- The Neo4j repository supports the new review operations (get edge by id, revise, delete, re-weigh), but they have
  only been tested against the in-memory graph.
- The demo saves facts (`data/graph.db`) and molecules across restarts. The Read tab's document reports, the review
  queue and the misreads list are still kept in the process: after a restart the facts remain, with their provenance,
  but the queue starts empty.
