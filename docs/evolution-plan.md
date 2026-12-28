# Evolution plan

What was done, and what comes next, in order. The reasons are in [architecture-assessment.md](architecture-assessment.md). Milestones 1 to 3 are implemented; the rest are proposals.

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

## Milestone 2: ambiguity is kept, not hidden. Implemented

**Scope.** Two kinds of choice: what a prepositional phrase attaches to, and who a pronoun means. Also a signal when a sentence was only partly parsed.

**How it works.** A sentence with an open choice is compiled once for each way of taking it (`ReadingService`). What all of them say is stored. The rest is kept as an `Interpretation` beside the graph, whose structure did not change.

**Interfaces.** `Choice`, `SentenceVariant` and `Interpretation` in `src/Interpretation/`; `SentenceReading.Choices`, `.Settled`, `.Interpretation` and `.Unread`; the verdict `depends` with `Answer.Readings`; `GET /api/parse/interpretations` and `POST /api/parse/resolve`; `unclear` on sidecar and library sentences.

**Data.** `interpretations.jsonl` in the data folder, when the graph is persistent. `ProvenanceInfo.InterpretationId` and `ChosenBy`, both nullable, so stored graphs open as before.

**What settles a choice without asking.** Every reading saying the same; a gender the text has established; an article's title; a text about a kind going on about that kind; a phrase that says where something was put; a verb whose molecule takes a tool; having and being, which use no tool. Being the subject only makes a reading the first guess.

**Behaviour that changed on purpose**

- "John met Bill. He was happy." no longer stores that John was happy. It asks.
- "Dustin put the book on the table" says the book is on the table. It used to say Dustin was.
- "A dog with brown hair" gives the dog hair. It used to be stored as a tool.
- "The cup on the table is red" now also stores where the cup is.

**Tests.** `InterpretationTests`, the three ambiguous sentences in `DemonstrationTests`, and the examples inside the new and changed scripts.

**Acceptance, met:** the telescope and "she was tired" sentences each show both readings, no fact that depends on an open choice is stored as plain, and a person's choice shows in the provenance.

**Known limits**

- "They" after "John and Bill" means the last one named, not both.
- "He" after two people in two different sentences means the most recent subject, unless the other is still at least as much in focus (milestone 3).
- A sentence with more than 24 readings is held whole and must be said more simply.
- Two open sentences are combined only when they wait for the same answer ("the same Dustin"). Otherwise a question is tried against each by itself.
- Taking a choice back removes its facts. The loose association it left between the two kinds stays, with no source and no say in answers, as after a retraction in review.
- Noun phrases with other prepositions ("the man from Ohio") still store nothing.

## Milestone 3: who is meant. Implemented

**Scope.** A name is a label that many can share. Each one who bears it has an entry of its own, and what the conversation is attending to helps tell which of them is meant.

**Focus.** Each conversation and document has a working memory of seven things (`ReinforcementConfig.FocusCapacity`; Miller's seven, plus or minus two. Later research suggests about four). A mention brings a thing forward, each sentence lets the rest fade, and the faintest makes room for a new one. What drops out is still in memory. Focus says who is meant and never what is true: a question about Dustin searches everything known about him, in focus or not.

**How a name is resolved** (`IdentityService.DecideAsync`)

1. Nobody has the name: someone new. The first bearer keeps the plain id (`dustin`), so stored graphs open and read as before.
2. "Another Dustin", "a different Dustin": someone new.
3. One is known: that one. In a conversation that has not spoken of him yet this is an assumption, shown as one and recorded on the facts (`ProvenanceInfo.Assumed`). A description that differs from what is known ("my brother Dustin", when the one known is a doctor) is asked about instead.
4. Several are known: whoever the description fits ("Dustin the teacher", "Dustin from Ohio"); otherwise whoever is clearly closest to the focus. Without a clear lead the choice stays open, as in milestone 2: "Which Dustin?"

How well known somebody is never decides. Candidates are found from what is in focus, not by going through everyone with the name, so thousands of them stay cheap.

**Carrying on.** A later "Dustin" or "he" that rests on an open choice is settled together with it, and reopened together with it (`Choice.Follows`).

**Documents.** Two articles that both name a Dustin are no proof of one person. They stay apart unless two things said of him agree, or it is the same article read again. Places and other things keep one entry per name.

**Corrections.** `POST /api/identity/split`, `join` and `separate`. They move what was said, with its sentence and time. A join is marked on every fact it moved, so it can be undone.

**Interfaces.** `Focus`, `IdentityService`, `IReadingService.CompileAsync`, `IFactReader.FindNamedAsync`, `/api/identity`, `assumed` on sidecar sentences, `sharedNames` on the memory view.

**Data.** `ProvenanceInfo.Assumed` and `JoinedFrom`, both nullable. SQLite gets an index on names when it opens.

**Tests.** `IdentityTests`, `FocusTests`, two in `LearningTests`, and two cases in the demonstration.

**Known limits**

- Dustins already mixed into one entry of a saved graph are not separated by themselves. A person can split off a conversation or document from a given sentence on.
- Only the exact name is matched: "Dustin" and "Dustin Smith" are two names.
- A new occupation counts as a difference: after "John is a doctor", "my brother John" is asked about, though he could be both.
- Focus is not saved: after a restart a conversation starts with nothing in focus.
- `GET /api/query/about/{name}` shows the first bearer of a name only. `GET /api/identity?name=` lists all of them.
- "Dustin, a doctor, lives in Ohio" is still only partly read. "Dustin the doctor" is understood.

## Milestone 4: place and history. Implemented

**Scope.** Moving changes where something is, and what was so before can still be asked. Nothing is deleted: every earlier place keeps its sentence and its time.

**Movement.** Six molecules write a place with `since` and the place left with `until`: RELOCATE (move), GO, CARRY (take, bring, move something), LEAVE, ENTER and PUT. Only what is plainly said to have happened counts, so "wants to go", "did not go" and "will go" change nothing. A place to be in is a place noun or a name known as a place, or the goal of a motion verb: "went to Rome" says where someone is, "left Maria" does not.

**One place at a time** (`FactTimeline`)

1. A change of place ends every earlier place, unless one is known to lie in the other. After "Anna went to Austin" she is still in Texas, when Austin is known to be in Texas.
2. Leaving a place also ends being anywhere inside it. Leaving the garden says nothing about the city the garden is in.
3. Two plain statements ("John is in Texas", "John is in Austin") both stand, since one may lie in the other.
4. The old place is then *unknown*, not *no*, unless he is said to have left it: we may not know that Rome is not in Ohio.
5. Living somewhere is ended by moving house, not by a visit. "Where does John live?" and "Where is John?" can have different answers.

**Questions.** "Where was John before?" gives the last place that ended. "What did John own before?" gives what has ended. "When did John stop owning the truck?" and "When did he start living in Rome?" give the date of the event, or "by" the day it was told when no date was given. "Where was John two weeks ago?" uses the changes on both sides of that day.

**As of a date.** `POST /api/query/ask` takes `knownAsOf`. The question is answered from what had been read by then, with the confidence it had then and without later reviews (`MemoryAsOf`). It records nothing.

**Interfaces.** `AskRequest.KnownAsOf`, `MemoryAsOf`, `FactHistory`, `TimeLens.Living`, `Earlier` and `Latest`, the `place:` reference in molecules.

**Data.** None: both times were already stored.

**Tests.** `PlaceHistoryTests`, the examples of the six molecules, and "John moved to Texas" in the demonstration.

**Known limits**

- Sentences read before this milestone wrote no change of place. They have to be read again to count as a move.
- "Went home" names no place that can be looked up.
- Companions are not moved: after "Bill went to Paris with Anna", where Anna is stays unknown. Neither are things someone has with them.
- Containment has no history of its own when it is used to compare two places.
- A sentence is taken in the order it was told: "John moved to Texas last year", told after "John is in Rome", counts as the later one.
- `knownAsOf` covers facts and open choices. Splitting or joining people is applied as it stands today, and an earlier version of a corrected fact is not rebuilt.
- `knownAsOf` is available through the API, not yet as a question in words ("What did we believe on 3 March?") or on the page.

## Milestone 5: relations between people, and molecule contracts

- **Scope.** Brother, mother, friend, owner as relations with two ends. Required, optional and typed parts for molecules.
- **Interfaces.** `PrimeMolecule.Inputs` (name, type, required); a relational-noun list in the lexicon.
- **Data.** New relation types, additive. User molecules without `Inputs` load as before.
- **Tests.** "My brother John" answers "Who is my brother?" and does not say that I am his brother, since my gender is unknown; a molecule with a wrong input type is refused, with the reason.
- **Accepted when** gap 4 in the demonstration is gone and all built-in molecules have contracts.

## Milestone 6: conditionals and fuller explanations

- **Scope.** If P then Q, and P: conclude Q, with confidence and both sentences as evidence. "Why do you think ...?" as a question in chat.
- **Architecture.** Conclusions are drawn when asked and never stored, like the other inferences.
- **Tests.** P gives Q. Not-P gives nothing. Q gives nothing about P. Chains stop at a fixed depth. An exception beats the rule.
- **Accepted when** "It rains" makes the wet-ground question a yes that shows both sentences, and "Why does John no longer own the truck?" names the sale.
- **Watch for.** "If" that is not a condition ("if you ask me").

## Milestone 7: firmer foundations

- **Scope.** A typed `Relation` inside the code; scripts checked at startup; a rule-set version in provenance; `QuestionAnswerer` split into goals, solving and wording; `ProvenanceRecorder` and the old payload retired after a deprecation notice.
- **Data.** Stored relation text stays the same.
- **Accepted when** every stored type survives a round trip through the new type, and a misspelt condition stops the program at startup with the script's name.

## Milestone 8: suggestions from a language model

- **Scope.** The proposer described in the assessment, section 8. It depends on milestone 2.
- **Tests.** With a fake model: made-up words, a wrong shape, a refusal and a timeout all leave memory exactly as it was.
- **Accepted when** nothing a model proposes becomes a fact without a person or a rule agreeing, and the whole suite passes with no model connected.

## Why this order

Milestone 1 stops wrong facts from getting in. Milestone 2 stops guesses from getting in. Milestone 3 stops one person's facts from becoming another's. Only then is it worth drawing more conclusions (4 to 6), because each one multiplies whatever is already wrong. Milestone 7 can be done in pieces at any time. A model comes last, when there is a layer that can hold its suggestions apart from the facts.
