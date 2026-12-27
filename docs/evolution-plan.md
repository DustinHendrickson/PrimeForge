# Evolution plan

What was done, and what comes next, in order. The reasons are in [architecture-assessment.md](architecture-assessment.md). Milestone 1 is implemented; the rest are proposals.

Rules for every milestone: the existing tests stay green on the memory and SQLite stores, [demonstration.md](demonstration.md) is regenerated and its diff reviewed, stored graphs still open, and nothing needs a language model.

## Milestone 1: true sentences leave no false facts. Implemented

**Scope.** Embedded clauses, tense, change of possession, and questions about who knows or believes what.

**Architectural changes.** None to the pipeline. One new idea: a question reads the graph through the time it asks about.

| Part | Where |
|---|---|
| Content of hoping, hearing, claiming, denying, seeming, trying, refusing and so on is no longer stored as fact | `PrimeScripts.json`, `PosTagger` |
| "Not true that ... not" cancels | `ScriptEngine` |
| Valid time on each assertion | `Provenance/FactTime.cs` |
| What holds now, then, or since a change | `Answering/FactTimeline.cs` |
| SELL, BUY, GIVE as changes of state | molecules, with a new `time` field |
| "No longer", "anymore", "used to" | tokenizer, RG Tree, engine |
| Knowledge and belief questions check the holder | `QuestionAnswerer` (`AttitudeGoal`) |
| Every answer lists its sentences, sources, rules and times | `AnswerEvidence.Assertions` |

**Interfaces.** Only additions: `AnswerEvidence.When` and `.Assertions`, `GroundedFact.When`, `MemorySource.When`, `MoleculeComponent.Time`, `ProvenanceInfo.When`.

**Data and migration.** None needed. `When` is part of the provenance that all stores already save as JSON. Older facts have no `When` and are read as current, as before. False facts stored by earlier versions are *not* corrected; reread the source, or use Review.

**Behaviour that changed.** Check these if you depend on them:

- A fact told in the past tense no longer answers a question in the present. This also applies to pages read by the library.
- `give` writes `HAS` / `NOT(HAS)` with a time, instead of `BEFORE(HAS)` / `AFTER(HAS)`. *Hand, send, lend* and *offer* keep the old form, because they need not change whose a thing is.
- "Likes to swim" and other infinitives are stored as wanted, not as having happened.
- `GET /api/query` lookups for what someone has leave out what they no longer have.

**Tests.** `EmbeddedClauseTests`, `FactTimeTests`, `AttitudeQuestionTests`, `DemonstrationTests`, and the examples inside each new script and molecule.

**Acceptance, met:** all 26 demonstration sentences get the answers written down for them, including 23 refusals to infer; no existing test was weakened.

**Known limits.** The lists of embedding words are finite. A verb outside them is treated as not asserting its content, which is the safe direction. Dates are UTC days. Relative clauses are still read as asserted. A negated aside ("No longer hungry, Rex slept") is left unread.

## Milestone 2: ambiguity is kept, not hidden. Next

- **Scope.** Two kinds of choice: what a prepositional phrase attaches to, and who a pronoun means. Also a signal when a sentence was only partly parsed.
- **Architecture.** An interpretation layer between compiling and storing. The graph does not change.
- **Interfaces.** `Interpretation`, `Choice` (kind, words, chosen, alternatives, reason, status); `ReadResult.Interpretations`; `POST /api/parse/resolve`.
- **Data.** Open interpretations in their own table or file. `ProvenanceInfo.InterpretationId`, nullable.
- **Unit tests.** Each choice lists all its alternatives; one-reading sentences list none; the order is the same on every run.
- **Integration tests.** Read, ask ("depends on the reading"), resolve, ask again, change the resolution.
- **Accepted when** the telescope and "she was tired" sentences each show both readings, no fact that depends on an open choice is stored as plain, and a person's choice shows in the provenance.
- **Watch for.** More "unknown" answers in ordinary chat. Settle a choice silently only when the alternatives lead to the same facts.

## Milestone 3: place and history

- **Scope.** Moving changes where someone is. "Where was John before?" "When did he stop owning it?" "What did we believe on 3 March?"
- **Architecture.** Relations that can hold only one value at a time (being somewhere) are declared, so that a new value replaces the old one.
- **Interfaces.** `AskRequest.KnownAsOf`; a MOVE molecule with `since` BE_SOMEWHERE.
- **Data.** None: both times are already stored.
- **Tests.** Move twice, then ask now, before and in between; the garden is still in the city after someone leaves it; as-of answers never use later sentences.
- **Accepted when** the "John moved to Texas" scenario answers "Where is John?" with Texas, and an as-of question before the sale says he owned the truck.
- **Watch for.** Containment: being in Texas does not contradict being in Austin.

## Milestone 4: relations between people, and molecule contracts

- **Scope.** Brother, mother, friend, owner as relations with two ends. Required, optional and typed parts for molecules.
- **Interfaces.** `PrimeMolecule.Inputs` (name, type, required); a relational-noun list in the lexicon.
- **Data.** New relation types, additive. User molecules without `Inputs` load as before.
- **Tests.** "My brother John" answers "Who is my brother?" and does not say that I am his brother, since my gender is unknown; a molecule with a wrong input type is refused, with the reason.
- **Accepted when** gap 4 in the demonstration is gone and all built-in molecules have contracts.

## Milestone 5: conditionals and fuller explanations

- **Scope.** If P then Q, and P: conclude Q, with confidence and both sentences as evidence. "Why do you think ...?" as a question in chat.
- **Architecture.** Conclusions are drawn when asked and never stored, like the other inferences.
- **Tests.** P gives Q. Not-P gives nothing. Q gives nothing about P. Chains stop at a fixed depth. An exception beats the rule.
- **Accepted when** "It rains" makes the wet-ground question a yes that shows both sentences, and "Why does John no longer own the truck?" names the sale.
- **Watch for.** "If" that is not a condition ("if you ask me").

## Milestone 6: firmer foundations

- **Scope.** A typed `Relation` inside the code; scripts checked at startup; a rule-set version in provenance; `QuestionAnswerer` split into goals, solving and wording; `ProvenanceRecorder` and the old payload retired after a deprecation notice.
- **Data.** Stored relation text stays the same.
- **Accepted when** every stored type survives a round trip through the new type, and a misspelt condition stops the program at startup with the script's name.

## Milestone 7: suggestions from a language model

- **Scope.** The proposer described in the assessment, section 8. It depends on milestone 2.
- **Tests.** With a fake model: made-up words, a wrong shape, a refusal and a timeout all leave memory exactly as it was.
- **Accepted when** nothing a model proposes becomes a fact without a person or a rule agreeing, and the whole suite passes with no model connected.

## Why this order

Milestone 1 stops wrong facts from getting in. Milestone 2 stops guesses from getting in. Only then is it worth drawing more conclusions (3 to 5), because each one multiplies whatever is already wrong. Milestone 6 can be done in pieces at any time. A model comes last, when there is a layer that can hold its suggestions apart from the facts.
