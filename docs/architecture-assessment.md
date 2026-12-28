# Architecture assessment

What PrimeForge is today, what was wrong with it, and what to do about it. The plan that follows from this is in [evolution-plan.md](evolution-plan.md); 29 sentences run end to end are in [demonstration.md](demonstration.md).

Status words mean exactly this:

- **Implemented**: works and has tests.
- **Partly implemented**: works for the cases named, not in general.
- **Designed**: described in this repository, no code.
- **Proposed**: new in this assessment, no code.

## 1. Summary

The core idea holds up. Text becomes a grammatical tree, rules turn the tree into a small vocabulary of meanings, and the result is stored with its evidence and can be questioned without a language model. The layers are separate in the code, not just on paper. It does not need a rewrite.

The most serious weakness was not missing coverage. It was that **true sentences could leave false facts in memory**. "It is not true that John owns a car" stored that he does. "John sold his truck" left him owning it. "Dustin hopes that John is rich" stored that John is rich. For a system whose purpose is trustworthy memory, that outranks everything else, so it was fixed first (section 3).

The next weakness is ambiguity: a sentence with two readings gets one, and nothing records that there was a choice.

## 2. Inventory

In pipeline order. Paths are under `src/`.

| Component | Purpose | In → out | Status | Strengths | Limits |
|---|---|---|---|---|---|
| Normalizer, Tokenizer (`Normalizer/`) | Clean text, split sentences and words | text → words | Implemented | Deterministic; handles contractions | English only |
| PosTagger, SyntaxParser (`SyntaxParser/`) | Grammar | words → syntax tree | Partly implemented | Rule-based, repeatable, every tag names its rule | One tree per sentence; unusual word order and long sentences misparse, with no signal that they did |
| Lexicon (`Lexicon/`) | Word forms, classes, verb-to-prime map | word → features | Partly implemented | One place, plain data | Hand-listed; unknown words are guessed |
| RgTreeBuilder (`RgTree/`) | The grammatical representation (RG Tree) | syntax tree → `RgTreeDto` | Implemented | Typed, serialisable, free of semantics | Carries no alternatives |
| Prime Scripts (`PrimeScript/`) | Meaning rules as data | conditions → actions | Implemented: 127 scripts, all 65 primes | Readable; each rule carries tested examples | Condition and reference names are strings, checked when run |
| Prime molecules (`PrimeScript/`, `Library/MoleculeWorkbench`) | Verbs defined from primes | verb → component facts | Partly implemented: 11 built in, plus user-written ones | Extend the system without code | No input types or optional parts yet (section 4) |
| ScriptEngine, ReferentResolver (`ScriptEngine/`) | Run the scripts, apply operators, decide who "she" and "the dog" are | RG Tree → triples and stories | Implemented | Operator scope; every fact names its rule | Every rule and open choice is recorded |
| SemanticCompiler, DiscourseContext (`SemanticCompiler/`) | Compile within a conversation | RG Tree + conversation → `SemanticResult` | Implemented | Compiling is separate from storing, so previews are free | |
| FactTime (`Provenance/`), FactTimeline (`Answering/`) | When a fact held, and what changed it | assertion → holds now / then | Implemented (new) | Nothing is overwritten | States only; no durations or time zones |
| Graph stores (`GraphRepository/`) | Keep nodes and edges | edge → stored edge | Implemented: memory, SQLite, Neo4j | One interface, shared tests | Neo4j tests need a server |
| Reinforcement (`Reinforcement/`) | Strength (recall) and confidence (belief) | assertions → numbers | Implemented | Keeps the two apart; repeats from one source do not raise belief | Independence of sources is declared, not detected |
| Activation (`Activation/`) | Find related concepts | seeds → nodes | Implemented | Only chooses context, never decides truth | |
| QuestionAnswerer (`Answering/`) | Answer and check, with the evidence | question → verdict + evidence | Implemented | Refuses rather than guesses | The largest file (about 1,850 lines); no conditionals |
| QueryService (`Query/`) | Lookups and context for prompts | name or text → facts | Implemented | | Older fixed lookups such as hair color |
| Sidecar (`Sidecar/`) | Read both sides of an LLM conversation | turns → grounding, held-back claims | Implemented | Model claims are weak and checked first | |
| Library, Review (`Library/`, `Review/`) | Learn from vetted text; human judgement | page → facts; fact → verdict | Implemented | Reversible, attributed | |
| Chat, Api, web app (`Chat/`, `Api/`, `wwwroot/`) | Use it | HTTP | Implemented | | |
| ProvenanceRecorder (`Provenance/`) | Meant to record provenance | – | Stub: prints to the console, nothing calls it | | Real provenance travels on each fact; this can go |
| GroundingPayloadBuilder (`GroundingPayload/`) | Early payload format | result → payload | Partly implemented | | Superseded by the sidecar; `/api/parse` still returns it |
| Interpretation (`Interpretation/`) | Keep competing readings apart until one is chosen | sentence → choices + facts per reading | Implemented | Beside the graph, not in it | Three kinds of choice; section 5 |
| Focus (`SemanticCompiler/Focus`) | About seven things a conversation is attending to | mentions → what is in focus | Implemented (new) | Helps decide who is meant, never what is true | Lost on restart |
| Identity (`Identity/`) | Which bearer of a name is meant; splitting and joining | name + clues + focus → person or open choice | Implemented (new) | Says when it assumes; corrections can be undone | Exact names only |

Dependencies run one way: grammar knows nothing of meaning, compiling knows nothing of storage, and answering reads the graph through one interface. The one shortcut is that the answerer uses the lexicon directly, for opposites and scales.

## 3. Findings, by severity

Each was reproduced by running sentences through the system.

| # | Severity | Finding | Now |
|---|---|---|---|
| 1 | Critical | Clauses inside other clauses were stored as facts: "it is not true that P", "hopes / heard / claims that P", "tried to", "refused to", "told Maria that P" | **Fixed**, for the listed constructions |
| 2 | Critical | Tense was dropped: "Dustin had a car" answered yes to "Does Dustin have a car?" | **Fixed** |
| 3 | Critical | Selling, buying and giving changed nothing. The giver's and receiver's states were written in a form no question read | **Fixed** for sell, buy, give and their synonyms |
| 4 | High | "Does Dustin know that P?" was answered from P itself; "Does Dustin believe P?" from anyone's belief | **Fixed** |
| 5 | High | Not owning one particular truck was taken as owning no truck | **Fixed** |
| 6 | High | Ambiguity is settled silently ("saw the man with the telescope") | **Fixed** for pronouns and prepositional phrases |
| – | High | Everyone with one name was one person: "Dustin is a doctor" and another Dustin's address were joined | **Fixed** in milestone 3 |
| 7 | Medium | Moving does not change where someone is | **Fixed** in milestone 4 |
| 8 | Medium | "My brother John" does not relate John to the speaker as brother | Open: milestone 5 |
| 9 | Medium | Conditionals are stored but never applied | Open: milestone 6 |
| 10 | Medium | A misparse looks the same as a good parse | **Partly fixed**: words left out are reported. A wrong parse that uses every word is not noticed |
| 11 | Low | Relation types are strings that are parsed again wherever they are read | Open: milestone 7 |
| 12 | Low | Two leftover components: ProvenanceRecorder and the old payload | Open: milestone 7 |

## 4. Primes and molecules

**The vocabulary.** The [65 primes of the Natural Semantic Metalanguage](https://intranet.secure.griffith.edu.au/__data/assets/pdf_file/0019/346033/NSM_Chart_ENGLISH_v19_April_12_2017_Greyscale.pdf) are a reasonable base, and all 65 have scripts with tests. Judged by the directive's criteria:

| Criterion | Verdict |
|---|---|
| Expressive | Good for states, minds, speech and logic. Weak for quantity beyond counting, and for kinship and social roles |
| Consistent | Mostly. HAS covers owning, holding and having as a part, so "owns" and "is carrying" are not told apart |
| Compositional | Yes for operators (`THINK(NOT(IS))`). Partly for molecules, which are flat lists and cannot use other molecules |
| Nonredundant | Two overlaps: IS and KIND, and BE_SOMEWHERE with INSIDE. Both are handled by the answerer |
| Extensible | Yes: scripts and molecules are data |
| Formally definable | Partly. The operators have rules in code; the primes themselves are defined by examples, as in NSM |

NSM treats primes as meanings that cannot be defined further, and adds [semantic molecules](https://intranet.secure.griffith.edu.au/schools-departments/natural-semantic-metalanguage/what-is-nsm/semantic-molecules) for words built from them. PrimeForge follows that, with one deliberate difference: NSM explications are texts for people, and these must run. Keep the vocabulary. Do not add primes; add molecules.

**What a molecule should state.** This contract is *Proposed*, apart from the parts marked with a tick, which exist.

| Part | Example: SELL |
|---|---|
| Name, verbs ✓ | SELL: sell |
| Components ✓ | HAS {seller, thing}; NOT(HAS) {seller, thing}; HAS {buyer, thing} |
| Time of each component ✓ (new) | until; since; since |
| Required and optional parts | seller and thing required; buyer optional |
| Input types | seller, buyer: someone. thing: something in particular |
| Result type | a completed event with two changes of state |
| Composition rule ✓ (in the engine) | Changes are written only if the clause is plainly asserted, has happened, and is about something in particular |
| Validation ✓ | Every example must pass; a time is allowed only on a state |
| Examples ✓ | "John sold his truck." |
| Counterexamples ✓ (as `reject`) | "John wants to sell the truck." "John sells cars." |

Some words are deliberately left out. *Lose* also means losing a game, *take* also takes a bus, and *lend* does not change whose a thing is. A missing change gives "unknown" or an outdated answer; a wrong rule gives a false fact.

## 5. Ambiguity

*Implemented* in milestone 2 for pronouns and prepositional phrases. It belongs in a **separate interpretation layer, not in the graph**. The graph holds what was asserted, and a reading nobody has chosen is not an assertion. Mixing the two would force every query to filter candidates out.

The design:

- A reading produces one or more `Interpretation`s: the tree, the choices that led to it (kind, words, chosen, alternatives, reason) and a status: only reading, preferred by a rule, chosen by a person, or unresolved.
- Facts common to every reading are stored as usual. Facts that depend on an open choice are held, and questions that touch them answer "depends on the reading".
- A person's choice is recorded as provenance, and choosing again withdraws the first choice's facts.

This is the idea behind [Minimal Recursion Semantics](https://www.cl.cam.ac.uk/~aac10/papers/mrs.pdf): leave open what the sentence leaves open. PrimeForge can use a much simpler form of it, a short list of named choices.

Milestone 3 added which bearer of a name is meant, and lets one answer settle every later mention that rests on it.

Other kinds of ambiguity (word senses, the scope of "every" and "not", what "and" joins) are still settled by the parser without a trace.

## 6. Truth, belief and provenance

| Status | How it is represented | State |
|---|---|---|
| Asserted | A plain edge with at least one source | Implemented |
| Established | An asserted edge, with confidence from independent sources | Implemented as a number, not a separate status |
| Reported | `SAY(...)`, linked to who said it and to whom | Implemented |
| Believed, known | `THINK(...)`; KNOW also asserts what is known | Implemented |
| Hypothetical | `IF(...)`, `MAYBE(...)` | Implemented |
| Inferred | Worked out when asked, never stored; each step is labelled | Implemented |
| Unknown | No evidence: an answer in its own right | Implemented |
| Disputed | Plain assertions both ways: "conflicting" | Implemented |
| Retracted | Evidence withdrawn by review, reversible | Implemented |

An assertion is not a fact: a plain edge means a source said so, and confidence says how far to trust that.

**Belief rules.** Knowing implies being so and believing. Believing P is taken to exclude believing not-P. These match the usual [logics of knowledge (S5) and belief (KD45)](https://plato.stanford.edu/archives/Win2023/entries/dynamic-epistemic/appendix-D-normal-ML.html) on those two points only. Real people do contradict themselves, so the second is an assumption, and evidence for it is labelled `believes-otherwise`. The parts of those logics that make everyone a perfect reasoner are left out on purpose: that P follows from what Anna knows does not mean Anna knows P.

**Where provenance belongs: on the assertion.** That is the `EdgeSource` list on each edge, where it already was. A node has no single origin, and an edge may have several. Each source carries who, which sentence, which document, which rule, which clause, when it was read and, now, when it says the fact held. The one gap is that the version of the rule set is not recorded, so a fact cannot yet be traced to a rule that has since changed (milestone 7).

## 7. Time

Two times are kept, as in [bitemporal databases](https://en.wikipedia.org/wiki/Temporal_database):

- **Recorded time**: when a sentence was read (`EdgeSource.Timestamp`). It already existed.
- **Valid time**: when the sentence says the fact held (`ProvenanceInfo.When`). It is new.

| `When` | Meaning | From |
|---|---|---|
| null | so when it was said | present tense, and everything stored earlier |
| `past`, `future` | so then; nothing about now | "had", "will be" |
| `until`, `since` | an event ended or began it | "sold", "bought", "no longer" |
| `undated` | only identifies something | "John's truck" |

The rules, all in [`FactTimeline`](../src/Answering/FactTimeline.cs):

1. A change replaces, for the present, what was said earlier about the same two things. It never deletes it.
2. Two plain statements that disagree are a dispute, not a change.
3. A weak source cannot end what a stronger one said.
4. Only an event that is plainly said to have happened changes anything.
5. Nothing is in two places: a move ends every earlier place, unless one is known to lie in the other (milestone 4).

This is a small part of the [Event Calculus](https://en.wikipedia.org/wiki/Event_calculus): events start and end states, and a state lasts until something ends it. [VerbNet](https://verbs.colorado.edu/verb-index/vn/give-13.1.php) describes giving the same way, as possession at the start and at the end of the event.

## 8. Language models

*Implemented:* the sidecar reads a model's replies like any other text. Each claim is checked before it is stored; contradicted claims are held back; the rest are stored at reliability 0.2, below the level that can decide against a person's word. A model cannot end a fact a person stated.

*Proposed:* let a model suggest readings when the rules fail or a sentence is ambiguous, with these limits:

```csharp
public interface IInterpretationProposer
{
    /// Suggests readings. Never writes, and never sees a way to.
    Task<IReadOnlyList<ProposedReading>> ProposeAsync(string sentence, IReadOnlyList<Interpretation> known);
}
```

1. A proposal is an RG Tree, not facts. The Prime Scripts still decide what it means.
2. It is rejected unless every noun and verb in it occurs in the sentence and it fits the schema.
3. It enters as an unresolved reading, marked with the model's name. Only a person, or agreement with a rule-based reading, can promote it.
4. With no model connected, everything works as it does now.

## 9. Code quality

**Good:** deterministic (injected clock, ordered output), nullable types on, small interfaces at the seams, rules tested by their own examples, one behaviour tested across stores, no needless packages.

**To improve, in order of value:**

- **Typing.** Relation types are strings such as `NOT(THINK)`, parsed wherever they are read, and names that are both operator and relation parse awkwardly. A small `Relation` type should replace them inside the code, keeping the stored text.
- **Errors at load.** A misspelt condition in a script fails when a sentence first reaches it. It should fail at startup.
- **Size.** `QuestionAnswerer` holds goals, solving and wording in one file. Split it along those lines when next changed.
- **Observability.** Answers are fully explained, but nothing counts how often sentences fail to parse outside the library's gap report.
- **Runtime.** The project targets .NET 8. On a machine with only a newer runtime, tests need `DOTNET_ROLL_FORWARD=Major`.

## 10. Compared with existing work

Items marked † are described from general knowledge; the source was not checked for this document.

| Field | What PrimeForge shares | What differs, or what to borrow |
|---|---|---|
| [NSM](https://journals.rudn.ru/linguistics/article/view/26795/en_US) | The vocabulary, primes and molecules | Explications here must execute and pass tests |
| Compositional semantics † | Meaning is built up clause by clause | No lambda calculus; scope is limited to operators over a clause |
| Compilers and syntax trees † | Parse, intermediate tree, code generation | Source here is ambiguous, so one tree is not enough |
| [Semantic role labelling (PropBank)](https://aclanthology.org/J05-1004/) | Stories with ACTOR, OBJECT, RECIPIENT | Few general roles rather than roles per verb |
| [Description logics](https://arxiv.org/abs/1201.4089) | Kinds, individuals, open world: not known is not false | Here, exceptions override (penguins do not fly), which classical description logic does not allow † |
| First-order and modal logic † | NOT, IF, quantity words, knowledge and belief | No general theorem proving, on purpose: every answer must stay explainable |
| [Factuality (FactBank)](https://catalog.ldc.upenn.edu/LDC2009T23) | Whether an event happened, according to whom | Milestone 1 applies the idea with word lists |
| [Temporal databases (TSQL2)](https://homes.cs.aau.dk/~csj/Papers/Files/1994_jensenTR2051.pdf) | Valid and recorded time | Asking as of a date works through the API (`knownAsOf`) |
| [Event sourcing](https://martinfowler.com/eaaDev/EventSourcing.html) | Changes are kept, and the present is worked out from them | Assertions are kept on edges, not in one ordered log |
| [Provenance (W3C PROV)](https://www.w3.org/ns/prov-o) | Who, from what, by which activity | A mapping would be straightforward; no need yet |
| Knowledge graphs, [RDF 1.2](https://www.w3.org/TR/2025/WD-rdf12-concepts-20250806/) | Triples, with statements about statements. RDF 1.2 (a working draft when checked) lets a triple be mentioned without being asserted | PrimeForge does this with operators such as `THINK(IS)` |
| [Zep / Graphiti](https://arxiv.org/abs/2501.13956) | The closest relative: a memory graph with two kinds of time, for LLM agents | It relies on a model to extract facts. PrimeForge uses rules, so extraction is repeatable and explainable, but covers far less language |
| Type systems † | A time is only valid on a state | Molecule inputs should be typed |

The honest trade-off: rules cover much less English than a model does. What they give is that the same sentence always yields the same facts, and each fact can name the rule that produced it.
