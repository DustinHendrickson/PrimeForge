# PrimeForge - Residential Grammar Semantic System

PrimeForge is a deterministic, explainable C# system that parses English sentences to RG Trees, transforms them into a required JSON structure, feeds them to a semantics engine built on Prime Scripts, outputs semantic graphs to Neo4j, and exposes API endpoints for querying and LLM grounding payloads.

## Overview

This system provides:
- Deterministic parsing of English sentences into syntax trees
- Mapping to Residential Grammar (RG) Trees
- Rule-based semantic compilation using Prime Scripts
- Graph persistence with full provenance tracking: in a SQLite file (nothing to install), in Neo4j, or in memory
- Query APIs for semantic facts and grounding payloads

## Try It: the Demo App

Download `PrimeForge-<version>-win-x64.zip` from the [releases page](https://github.com/DustinHendrickson/PrimeForge/releases),
unzip it, and double-click `PrimeForge.exe`. Nothing else needs installing. A console window opens and your browser
shows a chat at http://localhost:5288:

- **Teach it** facts in plain sentences, **ask** questions it can only answer by inference, and watch the **Memory**
  panel list every fact with its sources and confidence.
- **Fool it**: switch the speaker to *As the LLM* and type `Pingu can fly.` PrimeForge holds the claim back, because
  memory says otherwise.
- **Connect a real model** in *Settings*: Claude (an Anthropic API key, or `ANTHROPIC_API_KEY` in the environment) or
  a local [Ollama](https://ollama.com) model. Each prompt carries PrimeForge's grounding, and each reply is checked
  sentence by sentence before anything is remembered.

The **Read**, **Review** and **Scripts** tabs teach it from vetted human writing; see
[Teaching It by Reading](#teaching-it-by-reading).

The build is not code-signed, so Windows may warn about an unknown publisher (*More info* → *Run anyway*). What it
learns is saved in `data/graph.db` beside the exe, so it is still there next time; *Start over* in the app wipes it.
Start it with `--PrimeForge:GraphStore=memory` to keep nothing on disk.

To build it yourself (any [runtime identifier](https://learn.microsoft.com/dotnet/core/rid-catalog), e.g. `linux-x64`):
```
./scripts/publish-demo.ps1 -Runtime win-x64
```
This writes `artifacts/PrimeForge-<version>-<runtime>.zip`. The demo switch is compiled in, so the app defaults to a
SQLite graph file, answers only on localhost, and opens the browser (`--PrimeForge:OpenBrowser=false` stops that).

## Architecture

The system consists of the following modules:
- Normalizer/Tokenizer: Input normalization and tokenization
- SyntaxParser: Deterministic syntax tree parsing
- RgTreeBuilder: Maps syntax trees to RG Trees
- PrimeScriptRepo: Repository of Prime Scripts for semantic rules
- ScriptEngine: Evaluates Prime Scripts against RG Trees
- SemanticCompiler: Compiles semantic triples and graphs
- Neo4jGraphRepository: Graph persistence with MERGE/upsert logic
- ProvenanceRecorder: Tracks rule application provenance
- QueryService: Cypher-based query interface
- GroundingPayloadBuilder: Builds LLM grounding payloads
- REST API Layer: Public endpoints for processing and querying

## Setup Instructions

1. Ensure .NET 8.0 SDK is installed
2. Clone the repository
3. Restore NuGet packages: `dotnet restore`
4. Build the solution: `dotnet build`
5. Run tests: `dotnet test`
6. For Neo4j integration, ensure a Neo4j instance is running (use TestContainers for testing)

## Dependencies

- .NET 8.0
- Neo4j.Driver 5.14.0
- Microsoft.Data.Sqlite 8.0.11 (the SQLite graph store)
- Newtonsoft.Json 13.0.3
- System.Text.Json 10.0.16
- Anthropic 13.21.0 (the demo chat's Claude client)
- Microsoft.Extensions.FileProviders.Embedded 8.0.11 (the web interface, embedded in the assembly)
- Stanford.NLP.NET 4.0.0
- xUnit 2.4.2 (for testing)
- TestContainers 3.4.0 (for integration tests)

## Usage

Start the API server (uses Neo4j at `bolt://localhost:7687`):
```
dotnet run --project PrimeForge.csproj
```

Without a database server, keep the graph in a SQLite file. Nothing to install: the engine ships inside the app.
The file is `graph.db` in the data folder (`PrimeForge:DataDirectory`, default `data/` beside the app), or
`PrimeForge:GraphFile`:
```
PrimeForge__GraphStore=sqlite dotnet run --project PrimeForge.csproj
```

Or keep it in process only (nothing persists between runs):
```
PrimeForge__GraphStore=memory dotnet run --project PrimeForge.csproj
```

The SQLite file holds nodes and edges as JSON with their lookup columns indexed; any SQLite viewer can open it. One
PrimeForge at a time should use a file. Each run marks the ids it creates (`dog#chat-7~k3f9a2.1`), so a graph that
outlives the process never mistakes a new individual for an old one.

The web interface (the demo chat) is served at the root, e.g. http://localhost:5000/. Its API: `POST /api/chat`
`{ conversationId, text, speaker: "user" | "llm" }`, `GET|POST /api/chat/settings`, `GET /api/memory`,
`POST /api/memory/reset` (SQLite or in-memory graph; a Neo4j graph cannot be wiped from here).

Send a POST request to `/api/parse` with a sentence to process it.

Query endpoints available under `/api/query/`.

## Testing

Run unit tests:
```
dotnet test tests/PrimeForge.Tests/PrimeForge.Tests.csproj --filter Category=Unit
```

Run every test against the SQLite store instead of the in-memory one:
```
PRIMEFORGE_TEST_STORE=sqlite dotnet test tests/PrimeForge.Tests/PrimeForge.Tests.csproj
```

Run integration tests (set `PRIMEFORGE_NEO4J_URI`, and optionally `PRIMEFORGE_NEO4J_USER` / `PRIMEFORGE_NEO4J_PASSWORD`, to a disposable Neo4j 5 database; skipped otherwise):
```
dotnet test tests/PrimeForge.Tests/PrimeForge.Tests.csproj --filter Category=Integration
```

## Teaching It by Reading

PrimeForge learns from plain human writing, and a person can check everything it learns. The full design is in
[docs/learning.md](docs/learning.md): the source curriculum and licences, reinforcement, the reading gate, review,
and the plan for many instances reaching consensus.

- **Read**: fetch a page from a vetted source, or paste text. The catalog has:
  - Simple English Wikipedia and Wikijunior (CC BY-SA, credited per page);
  - USGS Water Science School, NASA Space Place and MedlinePlus health topics (US public domain);
  - GenericsKB, a weak machine-mined source.

  A **reading gate** keeps only sentences the reader understands: short ones, without subordinate clauses or unclear
  pronouns. In strict mode that is about one sentence in six from encyclopedia prose. Each skipped sentence is kept
  with its reason, and the gaps report says which verbs to teach next. Every stored fact records its document, URL,
  sentence and Prime Script.
- **Reinforcement**: reading a fact again makes it easier to recall (strength). Only a new *independent* source makes
  it more believed (confidence, a noisy-OR over witnesses). Simple Wikipedia and Wikijunior are one origin, so their
  agreement counts once.
- **Review**: on any fact, a named reviewer can do one of these:
  - **Confirm** it (adds a strong witness);
  - **Overrule** it (it stays on record but never decides answers; the opposite is stored);
  - mark it **Misread** (the reader's evidence is withdrawn);
  - **Undo** their verdict.

  Disputed sentences queue for review. Reviewers can also **teach** sentences directly and re-weigh a whole source.
- **Scripts**: try a sentence without storing it, or write a prime molecule for a new verb (LICK = TOUCH +
  INSTRUMENT tongue) with example sentences. It is saved only if every example passes, to `molecules.json` in the
  data directory.

## Working with Prime Scripts

All 65 NSM primes are implemented as data in [`src/PrimeScript/PrimeScripts.json`](src/PrimeScript/PrimeScripts.json)
(inventory in `NsmPrimes.cs`). Each script declares conditions over the RG Tree, actions that write meaning, and
example sentences with the Prime Story Storage lines they must (`expect`) and must not (`reject`) produce:

```json
{ "scriptId": "not_negation", "primeType": "NOT", "phase": 0,
  "conditions": [ { "test": "negated" } ],
  "actions": [ { "operator": "NOT" } ],
  "examples": [ { "sentence": "Sundance is not a cat.", "expect": [ "NOT(IS): {Sundance, cat}" ], "reject": [ "IS: {Sundance, cat}" ] } ] }
```

- Operators (NOT, MAYBE, CAN, IF, THINK/SAY/WANT content, VERY, SOME/ALL/MANY/FEW, QUESTION) wrap relation types, so
  negated, hypothetical, reported or asked facts are stored apart from plain facts: `THINK(NOT(IS))`.
- What a noun phrase refers to is taken for granted, not asserted: in "Dustin's hair is not black" or "The big dog is
  not brown" the NOT reaches the claim only (`HAS: {Dustin, hair}`, `DESCRIPTOR: {dog, big}` stay plain). Scripts that
  read a relation off a phrase say so with `"presupposed": true`; attributive adjectives always do. A predicate
  ("Sundance is not a great dog") or something introduced under the operator ("does not have brown hair") stays denied.
- Prime molecules (WALK, RUN, DRINK, EAT, CUT, GIVE, TAKE, COME) live in the same file under `molecules`.
- `dotnet test` runs every example through the full pipeline and fails if any prime lacks a script with an example.

## Reading API

- `POST /api/parse` — read text into the graph: `{ "sentence", "sourceId", "role": "user|llm|document|system", "conversationId" }`.
  Role sets default source reliability (an LLM restating itself is weak evidence); a conversation id keeps referents and pronouns across messages.
- `POST /api/parse/preview` — same pipeline, nothing written: syntax tree, RG Tree, Prime Story Storage.
- `POST /api/sidecar/user`, `POST /api/sidecar/model` — the LLM sidecar loop, one turn at a time (see below).
- `POST /api/query/ask` — answer questions from what has been read (see below).
- `POST /api/query/check` — check statements against what has been read, writing nothing (see below).
- `POST /api/query/context` — grounding context for an LLM prompt: activated concepts and facts with confidence, strength and sources.
- `GET /api/query/about/{name}`, `associations/{name}`, `suspect`, `activate`, `POST /api/query/feedback`.
- Library: `GET /api/library/sources`, `POST /api/library/sources`, `POST /api/library/sources/{id}/reliability`,
  `POST /api/library/fetch` (`{ "sourceId", "title", "strictness" }`), `POST /api/library/read` (pasted text),
  `GET /api/library/documents`, `documents/{id}`, `gaps`.
- Review: `GET /api/review/queue`, `POST /api/review/queue/{id}/dismiss`,
  `POST /api/review/{confirm|overrule|retract|misread}` (`{ "edgeId", "reviewer", "note" }`),
  `POST /api/review/teach` (`{ "text", "reviewer" }`), `GET /api/review/misreads`.
- Scripts: `GET /api/scripts`, `POST /api/scripts/try` (`{ "sentence", "strictness", "topic" }`),
  `POST /api/scripts/molecules`, `DELETE /api/scripts/molecules/{name}`.

## Asking Questions

`POST /api/query/ask` with `{ "question", "conversationId", "reinforce" }` reads the question through the same pipeline
(nothing is written), turns its `QUESTION(...)` facts into goals over the graph, and answers each question sentence:

```
Birds can fly. Penguins are birds. Penguins cannot fly. Pingu is a penguin. Tweety is a bird.

Can Pingu fly?   → no  (0.49)  No: IS: {Pingu, penguin}; penguin cannot fly
Can Tweety fly?  → yes (0.49)  Yes: IS: {Tweety, bird}; bird can fly
```

- Verdicts: `yes`, `no`, `maybe` (MAYBE, might), `partly` (SOME / MANY / FEW), `conflicting` (equally specific evidence
  both ways), `unknown`; wh-questions return `answered` with `items` (who / what / where / when / why).
- Wh-phrases ask for a typed unknown:

  ```
  Which dog does Dustin have?      → Rex, Max            (members of dog; not "dog" itself)
  What animal is Fifi?             → poodle              (the most specific kind, not dog or animal)
  What kind of dog does Anna have? → poodle              (an individual answers with its kind)
  What color is Dustin's hair?     → brown               (DESCRIPTOR + KIND: {brown, color})
  How big is Dumbo?                → huge                (inherited from elephants)
  How many cats does Dustin have?  → two                 (count 2, from QUANTITY: {cat, two})
  How many legs do dogs have?      → four                (the QUANTITY read with "dogs have legs")
  How many cars does Dustin have?  → none                (count 0, from the denial)
  ```

  Color, size, age, height, length, weight, speed and temperature adjectives get lexical `KIND` edges when read
  (`KIND: {brown, color}`), so the dimension is part of the evidence. Several matches add up
  ("two (Max, Rex)"); a number that was never stated stays vague ("some", "many", "at least three").
- Only asserted edges are evidence. `THINK` / `SAY` / `IF` / `WANT` / `QUESTION` facts are someone's report or a
  hypothesis: returned as `context`, never deciding.
- Inference, each step labelled on the evidence: **subsumption** (Sundance IS dog, dog KIND animal → an animal; a kind
  denied higher up is denied below), **inheritance** (what holds of a kind holds of its members; the most specific level
  with any evidence decides, so penguins override birds), **containment** (in the garden, the garden in the city → in
  the city), adjective meanings (huge → big, so not small), and events matched against stored stories
  ("Did Rex eat?", "When did Rex eat the bone?" → the TIME of the story that fact was read in).
- `confidence` is how far the deciding edges hold together: edges from one sentence count once; separate sentences multiply.
- With a `conversationId`, "it", "the dog" and "Dustin's dog" mean what they meant in that conversation; the
  conversation itself is not changed. `reinforce: true` records a SuccessfulUse on the deciding edges (Strength only).
- Values on one scale exclude each other: brown hair is not black, four legs are not three. Read only when nothing
  bears on the asked value itself (so a red and white flag is still white), labelled `other-value`.
- A kind's number belongs to the sentence that gave it: "Dogs have four legs" and "Spiders have eight legs" both number
  the kind `leg`, so "Do dogs have eight legs?" is no.

## Checking Statements

`POST /api/query/check` with `{ "text", "conversationId" }` checks each statement as the yes/no question about it would
be answered, writing nothing. Each fact the sentence asserts is a claim; the sentence takes the worst verdict among them:

```
Dustin has brown hair. Penguins cannot fly. Pingu is a penguin.

Dustin has black hair.  → contradicted  DESCRIPTOR: {hair, brown}
Pingu can fly.          → contradicted  IS: {Pingu, penguin}; penguin cannot fly
Pingu is a bird.        → new           IS: {Pingu, bird}
```

Verdicts: `supported`, `contradicted`, `possible`, `partly`, `disputed`, `new` (nothing read bears on it), `empty`
(nothing to check). For an LLM's statement, `contradicted` is a likely hallucination.

## The Sidecar Loop

PrimeForge sits beside an LLM and reads both sides of a conversation, in order:

1. `POST /api/sidecar/user` `{ "conversationId", "sourceId": "dustin", "text" }` before calling the model. Statements are
   checked, then remembered (the user is a primary source; conflicts are remembered and reported). Questions are
   answered from memory, including what the message said before them. `grounding` is a block for the prompt: answers,
   conflicts, and the facts the message calls to mind. Facts the message itself just stated are left out.
2. `POST /api/sidecar/model` `{ "conversationId", "text" }` with the reply. Each statement is checked before anything is
   written:
   - **contradicted** → held back, never remembered (`writeContradicted: true` keeps it at the model's reliability);
   - **supported** → an echo, not a second witness: the facts it used gain Strength, Confidence does not move;
   - **new** → remembered as the model's, at LLM reliability (0.2 by default).

   `grounding` lists what memory contradicts, to show next to the reply or send back for a correction.

```
user:  I have a dog named Rex. My hair is black. Dogs have four legs.
model: Rex is a dog. Your hair is brown. Rex has three legs. Rex likes bones.
       echoed · held back (DESCRIPTOR: {hair, black}) · held back (QUANTITY: {leg, four}) · remembered (0.20)
user:  What color is my hair? Does Rex like bones?
       → black (0.63) · Yes: FEEL(GOOD): {Rex, bone} (0.20)
```

The sidecar remembers who the two sides are, so the model's "you" is the user and the user's "I" is their `sourceId`.

## Milestones

- v0: Syntax parsing and RG Tree building
- v1: Core semantics and Neo4j persistence
- v2: Word-sense disambiguation and logical operators
- v3: Semantic time and location support

---

## Research Motivation

Large Language Models (LLMs) are extremely strong at fluent generation, but fluency is not the same thing as grounded meaning.

In real systems, LLMs often fail in predictable ways:
- They produce answers that sound correct but are not supported by a stable internal truth model.
- They struggle with persistent, queryable memory.
- They do not provide a clear explanation of *why* an answer is true.
- They are non-deterministic and can drift across sessions.

PrimeForge is designed to solve those issues by building a pipeline that produces deterministic, inspectable meaning.

---

## Core Research Idea

PrimeForge treats language understanding like a compiler.

Instead of “predicting the next token,” the system attempts to:
1) extract syntactic structure,
2) enforce compositional constraints,
3) and write meaning as explicit relationships.

The result is intended to be used in two ways:
- As a standalone semantic truth/query layer for users or applications.
- As a grounding payload that can be fed into an LLM to reduce hallucinations and improve consistency.

---

## Current Research Pipeline (Conceptual)

### 1) Sentence Input
A single natural language sentence is provided as input.

Example:
> “Dustin has brown hair.”

### 2) Residential Grammar Tree (Syntax Tree)
A “Residential Grammar Tree” is treated as a standard **syntax tree / parse tree** that represents the hierarchical structure of the sentence:
- Nodes (constituents like NP/VP or dependency relations)
- Branches (parent-child grammatical structure)
- Terminal words at the bottom
- Phrase structure boundaries

This syntax tree exists as a required intermediate representation and is meant to be explicit and inspectable.

### 3) RG Tree Representation
The syntax tree is transformed into a machine-friendly RG Tree JSON representation that captures:
- verbs (tense, aspect, voice)
- subjects
- direct objects
- complements / verb complements
- modifiers (adjectives, adverbs)

This RG Tree becomes the canonical input to the semantic system.

### 4) Semantic Prime Compilation
The semantic engine uses **Semantic Primes** as minimal meaning operators and types.

Instead of embedding meaning implicitly, PrimeForge models meaning explicitly through:
- typed semantic relationships (edges)
- entity typing (node classifications)
- story instances (events and actions)

Semantics are applied using deterministic rule objects called **Prime Scripts**.

---

## Semantic Primes (Current Inventory Direction)

Semantic Primes are grouped in categories that serve as the project’s semantic vocabulary foundation, including:
- Substantives (I, YOU, SOMEONE, THING)
- Mental predicates (THINK, KNOW, WANT)
- Actions/events/movement (DO, HAPPEN, MOVE)
- Time and space primitives (WHEN, WHERE)
- Logical operators (NOT, IF, BECAUSE, MAYBE)
- Existence and possession patterns (BE, HAVE)

This inventory is the conceptual foundation for building compositional meaning instead of statistical approximation.

---

## Prime Molecules and Interaction Atoms

In addition to minimal primes, PrimeForge research includes “Prime Molecules” and “Physical Interaction Atoms” as compositional building blocks.

Examples under consideration include decompositions like:
- WALK (MOVE + legs + ground contact)
- DRINK (MOVE liquid into mouth/body)
- CUT (CONTACT + tool + material separation)

These molecules are intended to bridge the gap between ultra-minimal primes and real-world language coverage.

---

## Prime Scripts (Executable Semantics)

Prime Scripts are deterministic semantics rules that combine:
- **conditions**: syntactic requirements (subject exists, complement exists, complement type is noun, etc.)
- **actions**: semantic writes (create links, add story instances, add types)

Prime Scripts are designed to allow meaning extraction to be:
- deterministic
- auditable
- testable
- explainable

This transforms semantics into an engineering system rather than a prompting strategy.

---

## Prime Story Storage (Current Meaning Output Format)

The research currently targets a human-readable, fact-like output form called **Prime Story Storage**.

Example sentence:
> “Dustin is human, he has brown hair.”

Example semantic storage output:
- `IS: {Dustin, Human}`
- `HAS: {Dustin, Hair}`
- `DESCRIPTOR: {Hair, Brown}`

This format demonstrates the intended direction:
- stable relationships
- explicit meaning links
- queryable truth

---

## StoryInstance Direction (Events + Micro-Stories)

PrimeForge research is not limited to simple triples.

The system is also designed to represent event-level meaning using **StoryInstances**, including:
- verb/event identity
- argument roles (actor, object, target)
- optional time chunk
- optional location chunk
- optional source/provenance metadata

This supports expanding from static facts into actions, consequences, and narratives.

---

## Semantic Time and Location Management (Planned Subsystems)

Two major subsystems are planned as dedicated semantic layers:

### Semantic Time Management
- timestamps and time anchoring
- “yesterday / tomorrow / last week” normalization
- duration and ordering
- time arithmetic
- timezone and calendar edge cases

### Semantic Location Management
- geographic hierarchy
- containment and adjacency
- distance and proximity operators
- spatial relationships (in/on/under/etc.)

These are not fully implemented yet, but are considered required for “real world meaning.”

---

## Why This Matters (Compared to LLM-Only Systems)

PrimeForge is designed to beat LLM-only approaches in specific, high-value dimensions:

### Pros
- Deterministic output
- Explicit meaning representation
- Strong memory consistency
- Queryable fact base
- Explainability and traceability (provenance)
- Debuggable failures (rule missing, parse incomplete, ambiguity unresolved)

### Cons
- Coverage is earned through engineering (scripts and molecules), not pretraining
- Word sense routing is hard (prepositions and polysemy)
- Scaling scripts requires careful design to avoid rule explosion
- Requires reliable parsing and structure extraction

This is not meant to replace LLMs as generators.
It is meant to be a semantic backbone that provides truth and structure.

---

## Current Research Goals

The next milestones for the research are:

1) Build a deterministic pipeline:
   - sentence → syntax tree → RG tree → semantic compilation

2) Implement v1 semantics:
   - “is” linking
   - “has/have” possession
   - adjective descriptors
   - “of” possessive relationships

3) Persist meaning to a graph database:
   - Neo4j node/edge structure for IS/HAS/DESCRIPTOR
   - provenance stored on every semantic edge

4) Support user questions and LLM grounding:
   - answer queries directly from the graph
   - export compact grounding payloads for an LLM

---

## Status

This repository currently represents:
- the research direction
- the semantic modeling strategy
- the planned implementation architecture

It is expected to evolve rapidly as Prime Scripts, prime molecules, and semantic subsystems mature.

---

## Author

Dustin Hendrickson
