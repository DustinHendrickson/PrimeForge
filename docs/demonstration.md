# Demonstration

What PrimeForge does with 29 sentences, step by step. This file is produced by running them, and a test fails when it is out of date
(`tests/PrimeForge.Tests/Demonstration/DemonstrationTests.cs`). Only the interpretation notes and the known gaps are written by hand.

How to read it:

- Each sentence starts with an empty memory, except for what is listed under **Said before**. The speaker is `alice`; the first sentence is said on 2026-01-01 at 00:00 UTC, and each later one an hour after.
- A **prime** is one of the 65 basic meanings everything is built from (HAVE, KNOW, NOT, BEFORE...). A **Prime Script** is a rule that turns a grammatical pattern into primes. A **molecule** is a verb spelled out in primes: to *sell* is to have something until then and not since.
- `HAS: {John, truck}` is one fact. Operators wrap it: `NOT(HAS)`, `THINK(HAS)`. `[until ...]` and `[since ...]` say when it held; `[undated]` means a phrase only identified something ("John's truck"), claiming no time.
- `unknown` is an answer: nothing stored settles the question. **Refuses to infer** marks questions where a careless reader would have said more.
- Confidence 0.70 is what one ordinary speaker's word is worth; answers resting on two separate sentences multiply.

| # | Kind | Sentence | Known gap |
|---|------|----------|-----------|
| 1 | Simple declarative | Sundance is a dog. |  |
| 2 | Entity description | Dustin has a big brown dog named Rex. |  |
| 3 | Possession | Dustin's car is red. |  |
| 4 | Relationship | My brother John owns a red truck. | yes |
| 5 | Action | Dustin gave the book to Maria. |  |
| 6 | Event with a time | Dustin sold his blue car to Maria yesterday. |  |
| 7 | Event with a direction | John moved to Texas. |  |
| 8 | Simple negation | Dustin does not have a cat. |  |
| 9 | Negated event | John did not sell the truck. |  |
| 10 | Negated proposition | It is not true that Max owns a car. |  |
| 11 | Double negation | It is not true that Max does not own a car. |  |
| 12 | Belief | Dustin believes that John is wealthy. |  |
| 13 | Knowledge | Anna knows that Max owns a red car. |  |
| 14 | Negated knowledge | Maria does not know that Rex is a dog. |  |
| 15 | Nested belief | Anna thinks that Dustin believes that John is poor. |  |
| 16 | Report | Dustin told Maria that John is tired. |  |
| 17 | Attempt | Dustin tried to buy a car. |  |
| 18 | Ambiguous attachment | Dustin saw the man with the telescope. |  |
| 19 | Ambiguous pronoun | Anna told Maria that she was tired. |  |
| 20 | Ambiguous pronoun, stated | He was happy. |  |
| 21 | Shared name | Another Dustin is a teacher. |  |
| 22 | Shared name, unsettled | My brother Dustin lives in Texas. |  |
| 23 | Temporal: past state | Anna was happy. |  |
| 24 | Temporal: change | John sold his truck. |  |
| 25 | Temporal: no longer | John no longer owns the truck. |  |
| 26 | Temporal: future | John will sell his truck. |  |
| 27 | Conditional | If it rains, the ground is wet. | yes |
| 28 | Generic and exception | Penguins cannot fly. |  |
| 29 | Contradiction | John does not own the truck. |  |

## 1. Simple declarative

**Said before:** Dogs are animals.

**Input:** Sundance is a dog.

**RG Tree** (who does what, after grammar)

```text
clause: be (present)
  subject: Sundance
  complement: dog [a]
```

**Interpretation chosen:** "is a" with a noun puts the subject in a kind.

**Scripts run:** `is_noun_complement`

**Primes:** `BE`, `BE_SOMEONE_SOMETHING`

**Molecules:** none

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `IS: {Sundance, dog}` | as stated | `is_noun_complement#0` | `story:t.s2` |
| event `be`: ACTOR sundance, ATTRIBUTE dog | present | `story_instance` | `story:t.s2` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s2`) and the time it was said (2026-01-01 01:00 UTC).

**Graph changes:** 4 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Is Sundance a dog? | **yes** (0.70) | Yes: IS: {Sundance, dog} |
| Is Sundance an animal? | **yes** (0.49) | Yes: IS: {Sundance, dog}; KIND: {dog, animal} |
| Is Sundance a cat? | **unknown**<br>Refuses to infer | Unknown. |

## 2. Entity description

**Input:** Dustin has a big brown dog named Rex.

**RG Tree** (who does what, after grammar)

```text
clause: have (present)
  subject: Dustin
  object: Rex [described as dog [big; brown]]
```

**Interpretation chosen:** "named Rex" and "a dog" are one individual, Rex; big and brown describe him, and not dogs in general.

**Scripts run:** `apposition`, `big_descriptor`, `hair_color_descriptor`, `has_possession`

**Primes:** `BE_SOMEONE_SOMETHING`, `HAVE`, `MINE`

**Molecules:** none

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `IS: {Rex, dog}` | undated | `apposition#0` | `story:t.s1` |
| `HAS: {Dustin, Rex}` | as stated | `has_possession#0` | `story:t.s1` |
| `DESCRIPTOR: {Rex, big}` | undated | `hair_color_descriptor#0` | `story:t.s1` |
| `DESCRIPTOR: {Rex, brown}` | undated | `hair_color_descriptor#0` | `story:t.s1` |
| event `have`: ACTOR dustin, OBJECT rex | present | `story_instance` | `story:t.s1` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s1`) and the time it was said (2026-01-01 00:00 UTC).

**Graph changes:** 12 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| What color is Rex? | **brown** (0.63) | KIND: {brown, color}; DESCRIPTOR: {Rex, brown} |
| Does Dustin have a dog? | **yes** (0.70) | Yes: IS: {Rex, dog}; HAS: {Dustin, Rex} |
| Are dogs brown? | **unknown**<br>Refuses to infer | Unknown. |

## 3. Possession

**Input:** Dustin's car is red.

**RG Tree** (who does what, after grammar)

```text
clause: be (present)
  subject: car [of Dustin]
  complement: red
```

**Interpretation chosen:** The possessive says whose car it is; the claim is its color.

**Scripts run:** `adjective_complement`, `possessive_s`, `referent`

**Primes:** `BE`, `BE_SOMEONE_SOMETHING`, `MINE`

**Molecules:** none

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `IS: {car, car}` | as stated | `referent#0` | `story:t.s1` |
| `HAS: {Dustin, car}` | undated | `possessive_s#0` | `story:t.s1` |
| `DESCRIPTOR: {car, red}` | as stated | `adjective_complement#0` | `story:t.s1` |
| event `be`: ACTOR car#t.1, ATTRIBUTE red | present | `story_instance` | `story:t.s1` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s1`) and the time it was said (2026-01-01 00:00 UTC).

**Graph changes:** 9 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Does Dustin have a car? | **yes** (0.70) | Yes: HAS: {Dustin, car} |
| What color is Dustin's car? | **red** (0.63) | HAS: {Dustin, car}; KIND: {red, color}; DESCRIPTOR: {car, red} |
| Is Dustin red? | **unknown**<br>Refuses to infer | Unknown. |

## 4. Relationship

**Input:** My brother John owns a red truck.

**RG Tree** (who does what, after grammar)

```text
clause: own (present)
  subject: John [of My; described as brother]
  object: truck [a; red]
```

**Interpretation chosen:** "My brother" describes John. The speaker (alice) is "I".
- "My" was taken as I (rule: `deixis:speaker`)

**Known gap:** "Brother" is read as a kind John belongs to, plus a possession between the speaker and John. That he is *the speaker's* brother, and so the speaker his sibling, is not represented (evolution plan, milestone 5).

**Scripts run:** `apposition`, `hair_color_descriptor`, `has_possession`, `possessive_s`, `referent`

**Primes:** `BE_SOMEONE_SOMETHING`, `HAVE`, `MINE`

**Molecules:** none

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `IS: {truck, truck}` | as stated | `referent#0` | `story:t.s1` |
| `IS: {John, brother}` | undated | `apposition#0` | `story:t.s1` |
| `HAS: {John, truck}` | as stated | `has_possession#0` | `story:t.s1` |
| `HAS: {I, John}` | undated | `possessive_s#0` | `story:t.s1` |
| `DESCRIPTOR: {truck, red}` | undated | `hair_color_descriptor#0` | `story:t.s1` |
| event `own`: ACTOR john, OBJECT truck#t.1 | present | `story_instance` | `story:t.s1` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s1`) and the time it was said (2026-01-01 00:00 UTC).

**Graph changes:** 14 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Who owns the truck? | **John** (0.70) | HAS: {John, truck} |
| Is John a brother? | **yes** (0.70) | Yes: IS: {John, brother} |
| Who is John's brother? | **unknown**<br>Refuses to infer | Unknown. |

## 5. Action

**Input:** Dustin gave the book to Maria.

**RG Tree** (who does what, after grammar)

```text
clause: give (past)
  subject: Dustin
  object: book [the]
  to: Maria
```

**Interpretation chosen:** Giving happened, so the state of having changed hands.

**Scripts run:** `do_action`, `referent`

**Primes:** `BE_SOMEONE_SOMETHING`, `DO`

**Molecules:** `GIVE`

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `IS: {book, book}` | as stated | `referent#0` | `story:t.s1` |
| `GIVE: {Dustin, book}` | as stated | `do_action#1` | `story:t.s1` |
| `HAS: {Dustin, book}` | until | `molecule:GIVE#0` | `story:t.s1` |
| `NOT(HAS): {Dustin, book}` | since | `molecule:GIVE#0` | `story:t.s1` |
| `HAS: {Maria, book}` | since | `molecule:GIVE#0` | `story:t.s1` |
| event `give`: ACTOR dustin, OBJECT book#t.1, TARGET maria | past | `story_instance` | `story:t.s1` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s1`) and the time it was said (2026-01-01 00:00 UTC).

**Graph changes:** 11 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Who gave the book to Maria? | **Dustin** (0.70) | GIVE: {Dustin, book} |
| Does Maria have the book? | **yes** (0.70) | Yes: HAS: {Maria, book} (since: "Dustin gave the book to Maria.") |
| Does Dustin have the book? | **no** (0.70) | No: NOT(HAS): {Dustin, book} (since: "Dustin gave the book to Maria.") |
| Did Dustin have the book? | **yes** (0.70) | Yes: HAS: {Dustin, book} (until: "Dustin gave the book to Maria.") |

## 6. Event with a time

**Input:** Dustin sold his blue car to Maria yesterday.

**RG Tree** (who does what, after grammar)

```text
clause: sell (past)
  subject: Dustin
  object: car [of his; blue]
  to: Maria
  time: yesterday (before)
```

**Interpretation chosen:** "His" is Dustin. The sale ended his having the car and began hers; "yesterday" is counted from the day it was said.
- "his" was taken as Dustin (rule: `pronoun:he→dustin`)

**Scripts run:** `do_action`, `hair_color_descriptor`, `possessive_s`, `referent`

**Primes:** `BE_SOMEONE_SOMETHING`, `DO`, `MINE`

**Molecules:** `SELL`

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `IS: {car, car}` | as stated | `referent#0` | `story:t.s1` |
| `SELL: {Dustin, car}` | as stated | `do_action#1` | `story:t.s1` |
| `HAS: {Dustin, car}` | until yesterday (2025-12-31) | `possessive_s#0` | `story:t.s1` |
| `DESCRIPTOR: {car, blue}` | undated | `hair_color_descriptor#0` | `story:t.s1` |
| `NOT(HAS): {Dustin, car}` | since yesterday (2025-12-31) | `molecule:SELL#0` | `story:t.s1` |
| `HAS: {Maria, car}` | since yesterday (2025-12-31) | `molecule:SELL#0` | `story:t.s1` |
| event `sell`: ACTOR dustin, OBJECT car#t.1, TARGET maria, TIME yesterday | past | `story_instance` | `story:t.s1` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s1`) and the time it was said (2026-01-01 00:00 UTC).

**Graph changes:** 16 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Does Dustin own the car? | **no** (0.70) | No: NOT(HAS): {Dustin, car} (since: "Dustin sold his blue car to Maria yesterday.", yesterday (2025-12-31)) |
| Did Dustin own the car? | **yes** (0.70) | Yes: HAS: {Dustin, car} (until: "Dustin sold his blue car to Maria yesterday.", yesterday (2025-12-31)) |
| Who owns the car? | **Maria** (0.70) | HAS: {Maria, car} (since: "Dustin sold his blue car to Maria yesterday.", yesterday (2025-12-31)) |
| When did Dustin sell the car? | **yesterday** (0.70) | SELL: {Dustin, car} |
| Does Dustin own a car? | **unknown**<br>Refuses to infer | Unknown; at another time: HAS: {Dustin, car} (until: "Dustin sold his blue car to Maria yesterday.", yesterday (2025-12-31)) |

## 7. Event with a direction

**Said before:** John is in Ohio.

**Input:** John moved to Texas.

**RG Tree** (who does what, after grammar)

```text
clause: move (past)
  subject: John
  to: Texas
```

**Interpretation chosen:** "To" with a verb of motion is where the motion went.

**Scripts run:** `move_motion`

**Primes:** `MOVE`

**Molecules:** `RELOCATE`

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `MOVE: {John, story:move}` | as stated | `move_motion#1` | `story:t.s2` |
| `MOVE_TO: {John, Texas}` | as stated | `move_motion#2` | `story:t.s2` |
| `BE_SOMEWHERE: {John, Texas}` | since | `molecule:RELOCATE#0` | `story:t.s2` |
| `INSIDE: {John, Texas}` | since | `molecule:RELOCATE#0` | `story:t.s2` |
| event `move`: ACTOR john, TARGET texas | past | `story_instance` | `story:t.s2` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s2`) and the time it was said (2026-01-01 01:00 UTC).

**Graph changes:** 8 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Where did John move? | **Texas** (0.70) | John move |
| Did John move? | **yes** (0.70) | Yes: John move |
| Where is John? | **Texas** (0.70) | BE_SOMEWHERE: {John, Texas} (since: "John moved to Texas."); INSIDE: {John, Texas} (since: "John moved to Texas.") |
| Is John in Ohio? | **unknown**<br>Refuses to infer | Unknown; at another time: BE_SOMEWHERE: {John, Ohio} (until: "John moved to Texas."); INSIDE: {John, Ohio} (until: "John moved to Texas.") |
| Was John in Ohio? | **yes** (0.70) | Yes: BE_SOMEWHERE: {John, Ohio} (until: "John moved to Texas."); INSIDE: {John, Ohio} (until: "John moved to Texas.") |
| Where was John before? | **Ohio** (0.70) | BE_SOMEWHERE: {John, Ohio} (until: "John moved to Texas."); INSIDE: {John, Ohio} (until: "John moved to Texas.") |

## 8. Simple negation

**Input:** Dustin does not have a cat.

**RG Tree** (who does what, after grammar)

```text
clause: have (present, negated)
  subject: Dustin
  object: cat [a]
```

**Interpretation chosen:** NOT applies to the claim itself; it is a fact of its own, not an attribute of another.

**Scripts run:** `has_possession`, `not_negation`, `referent`

**Primes:** `BE_SOMEONE_SOMETHING`, `HAVE`, `MINE`, `NOT`

**Molecules:** none

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `IS: {cat, cat}` | as stated | `referent#0` | `story:t.s1` |
| `NOT(HAS): {Dustin, cat}` | as stated | `has_possession#0` | `story:t.s1` |
| event `NOT have`: ACTOR dustin, OBJECT cat#t.1 | present | `story_instance` | `story:t.s1` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s1`) and the time it was said (2026-01-01 00:00 UTC).

**Graph changes:** 6 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Does Dustin have a cat? | **no** (0.70) | No: NOT(HAS): {Dustin, cat} |
| Does Dustin have a dog? | **unknown**<br>Refuses to infer | Unknown. |

## 9. Negated event

**Said before:** John owns a truck.

**Input:** John did not sell the truck.

**RG Tree** (who does what, after grammar)

```text
clause: sell (past, negated)
  subject: John
  object: truck [the]
```

**Interpretation chosen:** An event that did not happen changes nothing.

**Scripts run:** `do_action`, `not_negation`

**Primes:** `DO`, `NOT`

**Molecules:** none

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `NOT(SELL): {John, truck}` | as stated | `do_action#1` | `story:t.s2` |
| event `NOT sell`: ACTOR john, OBJECT truck#t.1 | past | `story_instance` | `story:t.s2` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s2`) and the time it was said (2026-01-01 01:00 UTC).

**Graph changes:** 5 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Did John sell the truck? | **no** (0.70) | No: NOT(SELL): {John, truck} |
| Does John own the truck? | **yes** (0.70) | Yes: HAS: {John, truck} |

## 10. Negated proposition

**Input:** It is not true that Max owns a car.

**RG Tree** (who does what, after grammar)

```text
clause: be (present, negated)
  subject: It
  complement: true
  ccomp "that": own (present)
    subject: Max
    object: car [a]
```

**Interpretation chosen:** The denial falls on the clause inside.
- "It" was taken as it (rule: `pronoun-unresolved`)

**Scripts run:** `adjective_complement`, `has_possession`, `not_negation`, `not_true_content`, `referent`, `true_descriptor`

**Primes:** `BE`, `BE_SOMEONE_SOMETHING`, `HAVE`, `MINE`, `NOT`, `TRUE`

**Molecules:** none

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `IS: {it, it}` | as stated | `referent#0` | `story:t.s1` |
| `IS: {car, car}` | as stated | `referent#0` | `story:t.s1.1` |
| `NOT(HAS): {Max, car}` | as stated | `has_possession#0` | `story:t.s1.1` |
| `NOT(DESCRIPTOR): {it, true}` | as stated | `true_descriptor#0` | `story:t.s1` |
| event `NOT be`: ACTOR it#t.1, ATTRIBUTE true, CONTENT story:t.s1.1 | present | `story_instance` | `story:t.s1` |
| event `NOT own`: ACTOR max, OBJECT car#t.2 | present | `story_instance` | `story:t.s1.1` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s1`) and the time it was said (2026-01-01 00:00 UTC).

**Graph changes:** 13 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Does Max own a car? | **no** (0.70) | No: NOT(HAS): {Max, car} |

## 11. Double negation

**Input:** It is not true that Max does not own a car.

**RG Tree** (who does what, after grammar)

```text
clause: be (present, negated)
  subject: It
  complement: true
  ccomp "that": own (present, negated)
    subject: Max
    object: car [a]
```

**Interpretation chosen:** The outer denial and the inner one cancel.
- "It" was taken as it (rule: `pronoun-unresolved`)

**Scripts run:** `adjective_complement`, `has_possession`, `not_negation`, `not_true_content`, `referent`, `true_descriptor`

**Primes:** `BE`, `BE_SOMEONE_SOMETHING`, `HAVE`, `MINE`, `NOT`, `TRUE`

**Molecules:** none

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `IS: {it, it}` | as stated | `referent#0` | `story:t.s1` |
| `IS: {car, car}` | as stated | `referent#0` | `story:t.s1.1` |
| `HAS: {Max, car}` | as stated | `has_possession#0` | `story:t.s1.1` |
| `NOT(DESCRIPTOR): {it, true}` | as stated | `true_descriptor#0` | `story:t.s1` |
| event `NOT be`: ACTOR it#t.1, ATTRIBUTE true, CONTENT story:t.s1.1 | present | `story_instance` | `story:t.s1` |
| event `own`: ACTOR max, OBJECT car#t.2 | present | `story_instance` | `story:t.s1.1` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s1`) and the time it was said (2026-01-01 00:00 UTC).

**Graph changes:** 13 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Does Max own a car? | **yes** (0.70) | Yes: HAS: {Max, car} |

## 12. Belief

**Input:** Dustin believes that John is wealthy.

**RG Tree** (who does what, after grammar)

```text
clause: believe (present)
  subject: Dustin
  ccomp "that": be (present)
    subject: John
    complement: wealthy
```

**Interpretation chosen:** What is believed is stored inside THINK, and never as a fact.

**Scripts run:** `adjective_complement`, `think_content`

**Primes:** `BE`, `THINK`

**Molecules:** none

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `THINK(DESCRIPTOR): {John, wealthy}` | as stated | `adjective_complement#0` | `story:t.s1.1` |
| `THINK: {Dustin, story:be}` | as stated | `think_content#2` | `story:t.s1` |
| event `believe`: ACTOR dustin, CONTENT story:t.s1.1 | present | `story_instance` | `story:t.s1` |
| event `THINK be`: ACTOR john, ATTRIBUTE wealthy | present | `story_instance` | `story:t.s1.1` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s1`) and the time it was said (2026-01-01 00:00 UTC).

**Graph changes:** 8 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Does Dustin believe that John is wealthy? | **yes** (0.70) | Yes: Dustin think: John be wealthy |
| Who believes that John is wealthy? | **Dustin** (0.70) | John think be wealthy; Dustin think: John be wealthy |
| Is John wealthy? | **unknown**<br>Refuses to infer | Unknown; only reported: THINK(DESCRIPTOR): {John, wealthy} |
| Does Maria believe that John is wealthy? | **unknown**<br>Refuses to infer | Unknown. |

## 13. Knowledge

**Input:** Anna knows that Max owns a red car.

**RG Tree** (who does what, after grammar)

```text
clause: know (present)
  subject: Anna
  ccomp "that": own (present)
    subject: Max
    object: car [a; red]
```

**Interpretation chosen:** Knowing asserts what is known: it is stored as a fact, and as what Anna knows.

**Scripts run:** `hair_color_descriptor`, `has_possession`, `know_content`, `referent`

**Primes:** `BE_SOMEONE_SOMETHING`, `HAVE`, `KNOW`, `MINE`

**Molecules:** none

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `IS: {car, car}` | as stated | `referent#0` | `story:t.s1.1` |
| `HAS: {Max, car}` | as stated | `has_possession#0` | `story:t.s1.1` |
| `DESCRIPTOR: {car, red}` | undated | `hair_color_descriptor#0` | `story:t.s1.1` |
| `KNOW: {Anna, story:own}` | as stated | `know_content#1` | `story:t.s1` |
| event `know`: ACTOR anna, CONTENT story:t.s1.1 | present | `story_instance` | `story:t.s1` |
| event `own`: ACTOR max, OBJECT car#t.1 | present | `story_instance` | `story:t.s1.1` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s1`) and the time it was said (2026-01-01 00:00 UTC).

**Graph changes:** 13 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Does Max own a car? | **yes** (0.70) | Yes: HAS: {Max, car} |
| Does Anna know that Max owns a car? | **yes** (0.70) | Yes: Anna know: Max own red car |
| Does Maria know that Max owns a car? | **unknown**<br>Refuses to infer | Unknown. |

## 14. Negated knowledge

**Input:** Maria does not know that Rex is a dog.

**RG Tree** (who does what, after grammar)

```text
clause: know (present, negated)
  subject: Maria
  ccomp "that": be (present)
    subject: Rex
    complement: dog [a]
```

**Interpretation chosen:** NOT applies to the knowing. That Rex is a dog is still taken for granted.

**Scripts run:** `is_noun_complement`, `know_content`, `not_negation`

**Primes:** `BE`, `BE_SOMEONE_SOMETHING`, `KNOW`, `NOT`

**Molecules:** none

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `IS: {Rex, dog}` | as stated | `is_noun_complement#0` | `story:t.s1.1` |
| `NOT(KNOW): {Maria, story:be}` | as stated | `know_content#1` | `story:t.s1` |
| event `NOT know`: ACTOR maria, CONTENT story:t.s1.1 | present | `story_instance` | `story:t.s1` |
| event `be`: ACTOR rex, ATTRIBUTE dog | present | `story_instance` | `story:t.s1.1` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s1`) and the time it was said (2026-01-01 00:00 UTC).

**Graph changes:** 9 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Does Maria know that Rex is a dog? | **no** (0.70) | No: Maria not know: Rex be dog |
| Is Rex a dog? | **yes** (0.70) | Yes: IS: {Rex, dog} |

## 15. Nested belief

**Input:** Anna thinks that Dustin believes that John is poor.

**RG Tree** (who does what, after grammar)

```text
clause: think (present)
  subject: Anna
  ccomp "that": believe (present)
    subject: Dustin
    ccomp "that": be (present)
      subject: John
      complement: poor
```

**Interpretation chosen:** Two minds, one inside the other. It says nothing certain about Dustin, and less about John.

**Scripts run:** `adjective_complement`, `think_content`

**Primes:** `BE`, `THINK`

**Molecules:** none

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `THINK(DESCRIPTOR): {John, poor}` | as stated | `adjective_complement#0` | `story:t.s1.2` |
| `THINK(THINK): {Dustin, story:be}` | as stated | `think_content#2` | `story:t.s1.1` |
| `THINK: {Anna, story:believe}` | as stated | `think_content#2` | `story:t.s1` |
| event `think`: ACTOR anna, CONTENT story:t.s1.1 | present | `story_instance` | `story:t.s1` |
| event `THINK believe`: ACTOR dustin, CONTENT story:t.s1.2 | present | `story_instance` | `story:t.s1.1` |
| event `THINK be`: ACTOR john, ATTRIBUTE poor | present | `story_instance` | `story:t.s1.2` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s1`) and the time it was said (2026-01-01 00:00 UTC).

**Graph changes:** 12 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Does Anna think that Dustin believes that John is poor? | **yes** (0.70) | Yes: Anna think: Dustin believe: John be poor |
| Does Dustin believe that John is poor? | **unknown**<br>Refuses to infer | Unknown; only reported: Dustin reportedly think: John be poor |
| Is John poor? | **unknown**<br>Refuses to infer | Unknown; only reported: THINK(DESCRIPTOR): {John, poor} |

## 16. Report

**Input:** Dustin told Maria that John is tired.

**RG Tree** (who does what, after grammar)

```text
clause: tell (past)
  subject: Dustin
  recipient: Maria
  ccomp "that": be (present)
    subject: John
    complement: tired
```

**Interpretation chosen:** What someone says is stored as said, with who said it to whom.

**Scripts run:** `adjective_complement`, `say_content`

**Primes:** `BE`, `SAY`

**Molecules:** none

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `SAY(DESCRIPTOR): {John, tired}` | as stated | `adjective_complement#0` | `story:t.s1.1` |
| `SAY: {Dustin, story:be}` | as stated | `say_content#2` | `story:t.s1` |
| event `tell`: ACTOR dustin, RECIPIENT maria, CONTENT story:t.s1.1 | past | `story_instance` | `story:t.s1` |
| event `SAY be`: ACTOR john, ATTRIBUTE tired | present | `story_instance` | `story:t.s1.1` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s1`) and the time it was said (2026-01-01 00:00 UTC).

**Graph changes:** 10 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Did Dustin tell Maria that John is tired? | **yes** (0.70) | Yes: Dustin say: John be tired |
| Is John tired? | **unknown**<br>Refuses to infer | Unknown; only reported: SAY(DESCRIPTOR): {John, tired} |
| Does Maria know that John is tired? | **unknown**<br>Refuses to infer | Unknown. |

## 17. Attempt

**Input:** Dustin tried to buy a car.

**RG Tree** (who does what, after grammar)

```text
clause: try (past)
  subject: Dustin
  xcomp "to": buy (present)
    subject: Dustin
    object: car [a]
```

**Interpretation chosen:** Trying is not doing: the buying is only what he was after.

**Scripts run:** `do_action`, `other_infinitive`, `referent`

**Primes:** `BE_SOMEONE_SOMETHING`, `DO`, `WANT`

**Molecules:** none

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `IS: {car, car}` | as stated | `referent#0` | `story:t.s1.1` |
| `WANT(BUY): {Dustin, car}` | as stated | `do_action#1` | `story:t.s1.1` |
| `TRY: {Dustin, story:try}` | as stated | `do_action#1` | `story:t.s1` |
| event `try`: ACTOR dustin, CONTENT story:t.s1.1 | past | `story_instance` | `story:t.s1` |
| event `WANT buy`: ACTOR dustin, OBJECT car#t.1 | past | `story_instance` | `story:t.s1.1` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s1`) and the time it was said (2026-01-01 00:00 UTC).

**Graph changes:** 11 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Did Dustin buy a car? | **unknown**<br>Refuses to infer | Unknown. |
| Does Dustin own a car? | **unknown**<br>Refuses to infer | Unknown. |

## 18. Ambiguous attachment

**Input:** Dustin saw the man with the telescope.

**RG Tree** (who does what, after grammar)

```text
clause: see (past)
  subject: Dustin
  object: man [the]
  with: telescope [the]
```

**Interpretation chosen:** None yet. The telescope is what he saw with, or what the man has. The seeing is stored; the rest waits for someone to say.

**Readings kept open** (nothing here is stored until someone chooses)

- If it means “saw with the telescope”: `INSTRUMENT: {story:see, telescope}`
- If it means “the man with the telescope”: `HAS: {man, telescope}`

**Scripts run:** `referent`, `see_object`

**Primes:** `BE_SOMEONE_SOMETHING`, `SEE`

**Molecules:** none

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `IS: {man, man}` | as stated | `referent#0` | `story:t.s1` |
| `IS: {telescope, telescope}` | as stated | `referent#0` | `story:t.s1` |
| `SEE: {Dustin, man}` | as stated | `see_object#1` | `story:t.s1` |
| event `see`: ACTOR dustin, OBJECT man#t.1 | past | `story_instance` | `story:t.s1` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s1`) and the time it was said (2026-01-01 00:00 UTC).

**Graph changes:** 8 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Did Dustin see the man? | **yes** (0.70) | Yes: SEE: {Dustin, man} |
| Does the man have the telescope? | **depends**<br>Refuses to infer | Depends: unknown if it means “saw with the telescope”; yes if it means “the man with the telescope” (in "Dustin saw the man with the telescope.") |

## 19. Ambiguous pronoun

**Input:** Anna told Maria that she was tired.

**RG Tree** (who does what, after grammar)

```text
clause: tell (past)
  subject: Anna
  recipient: Maria
  ccomp "that": be (past)
    subject: she
    complement: tired
```

**Interpretation chosen:** None yet. "She" could be Anna or Maria. That Anna told Maria something is stored; what she said waits. Even then it stays a report, not a fact.

**Readings kept open** (nothing here is stored until someone chooses)

- If “she” is Anna: `SAY(DESCRIPTOR): {Anna, tired}`, `ACTOR: {story:be, Anna}`
- If “she” is Maria: `SAY(DESCRIPTOR): {Maria, tired}`, `ACTOR: {story:be, Maria}`

**Scripts run:** `say_content`

**Primes:** `BE`, `SAY`

**Molecules:** none

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `SAY: {Anna, story:be}` | as stated | `say_content#2` | `story:t.s1` |
| event `tell`: ACTOR anna, RECIPIENT maria, CONTENT story:t.s1.1 | past | `story_instance` | `story:t.s1` |
| event `SAY be`: ATTRIBUTE tired | past | `story_instance` | `story:t.s1.1` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s1`) and the time it was said (2026-01-01 00:00 UTC).

**Graph changes:** 9 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Is Anna tired? | **unknown**<br>Refuses to infer | Unknown: only reported: SAY(DESCRIPTOR): {Anna, tired} if “she” is Anna; unknown if “she” is Maria (in "Anna told Maria that she was tired.") |
| Was Maria tired? | **unknown**<br>Refuses to infer | Unknown: unknown if “she” is Anna; only reported: SAY(DESCRIPTOR): {Maria, tired} if “she” is Maria (in "Anna told Maria that she was tired.") |

## 20. Ambiguous pronoun, stated

**Said before:** John met Bill.

**Input:** He was happy.

**RG Tree** (who does what, after grammar)

```text
clause: be (past)
  subject: He
  complement: happy
```

**Interpretation chosen:** None yet. "He" could be John or Bill.

**Readings kept open** (nothing here is stored until someone chooses)

- If “he” is John: `DESCRIPTOR: {John, happy}`, `ACTOR: {story:be, John}`
- If “he” is Bill: `DESCRIPTOR: {Bill, happy}`, `ACTOR: {story:be, Bill}`

**Scripts run:** none

**Primes:** `BE`

**Molecules:** none

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| event `be`: ATTRIBUTE happy | past | `story_instance` | `story:t.s2` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s2`) and the time it was said (2026-01-01 00:00 UTC).

**Graph changes:** 3 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Was John happy? | **depends**<br>Refuses to infer | Depends: yes if “he” is John; unknown if “he” is Bill (in "He was happy.") |
| Did John meet Bill? | **yes** (0.70) | Yes: MEET: {John, Bill} |

## 21. Shared name

**Said before:** Dustin is a doctor. Dustin lives in Ohio.

**Input:** Another Dustin is a teacher.

**RG Tree** (who does what, after grammar)

```text
clause: be (present)
  subject: Dustin [another]
  complement: teacher [a]
```

**Interpretation chosen:** "Another" says it is someone else, so he gets an entry of his own.

**Scripts run:** `is_noun_complement`, `other_another`

**Primes:** `BE`, `BE_SOMEONE_SOMETHING`, `OTHER`

**Molecules:** none

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `IS: {Dustin, teacher}` | as stated | `is_noun_complement#0` | `story:t.s3` |
| `OTHER: {Dustin, Dustin}` | as stated | `other_another#0` | `story:t.s3` |
| event `be`: ACTOR dustin#t.1, ATTRIBUTE teacher | present | `story_instance` | `story:t.s3` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s3`) and the time it was said (2026-01-01 02:00 UTC).

**Graph changes:** 7 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Is Dustin the doctor a teacher? | **unknown**<br>Refuses to infer | Unknown: IS: {Dustin (doctor, Ohio), doctor} |
| Where does Dustin the doctor live? | **Ohio** (0.49) | IS: {Dustin (doctor, Ohio), doctor}; BE_SOMEWHERE: {Dustin (doctor, Ohio), Ohio}; INSIDE: {Dustin (doctor, Ohio), Ohio} |
| Does the teacher live in Ohio? | **unknown**<br>Refuses to infer | Unknown. |

## 22. Shared name, unsettled

**Said before:** Dustin is a doctor.

**Input:** My brother Dustin lives in Texas.

**RG Tree** (who does what, after grammar)

```text
clause: live (present)
  subject: Dustin [of My; described as brother]
  in: Texas
```

**Interpretation chosen:** None yet. The only Dustin known is a doctor, and nothing says he is the speaker's brother. It could be him or another Dustin.
- "My" was taken as I (rule: `deixis:speaker`)

**Readings kept open** (nothing here is stored until someone chooses)

- If “Dustin” is Dustin (doctor): `IS: {Dustin, brother}`, `HAS: {I, Dustin}`, `LIVE: {Dustin, story:live}`, `BE_SOMEWHERE: {Dustin, Texas}`, `INSIDE: {Dustin, Texas}`, `ACTOR: {story:live, Dustin}`
- If “Dustin” is another Dustin: `IS: {Dustin, brother}`, `HAS: {I, Dustin}`, `LIVE: {Dustin, story:live}`, `BE_SOMEWHERE: {Dustin, Texas}`, `INSIDE: {Dustin, Texas}`, `ACTOR: {story:live, Dustin}`

**Scripts run:** none

**Primes:** `LIVE`

**Molecules:** none

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| event `live`: LOCATION texas | present | `story_instance` | `story:t.s2` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s2`) and the time it was said (2026-01-01 00:00 UTC).

**Graph changes:** 5 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Does Dustin the doctor live in Texas? | **depends**<br>Refuses to infer | Depends: yes if “Dustin” is Dustin (doctor); unknown if “Dustin” is another Dustin (in "My brother Dustin lives in Texas.") |

## 23. Temporal: past state

**Input:** Anna was happy.

**RG Tree** (who does what, after grammar)

```text
clause: be (past)
  subject: Anna
  complement: happy
```

**Interpretation chosen:** Past tense says it was so then, and nothing about now.

**Scripts run:** `adjective_complement`

**Primes:** `BE`

**Molecules:** none

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `DESCRIPTOR: {Anna, happy}` | past | `adjective_complement#0` | `story:t.s1` |
| event `be`: ACTOR anna, ATTRIBUTE happy | past | `story_instance` | `story:t.s1` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s1`) and the time it was said (2026-01-01 00:00 UTC).

**Graph changes:** 5 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Was Anna happy? | **yes** (0.70) | Yes: DESCRIPTOR: {Anna, happy} (in the past) |
| Is Anna happy? | **unknown**<br>Refuses to infer | Unknown; at another time: DESCRIPTOR: {Anna, happy} (in the past) |

## 24. Temporal: change

**Said before:** My brother John owns a red truck. John moved to Texas.

**Input:** John sold his truck.

**RG Tree** (who does what, after grammar)

```text
clause: sell (past)
  subject: John
  object: truck [of his]
```

**Interpretation chosen:** The new sentence ends what the earlier one said, without erasing it.
- "his" was taken as John (rule: `pronoun:he→john`)

**Scripts run:** `do_action`, `possessive_s`

**Primes:** `DO`, `MINE`

**Molecules:** `SELL`

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `SELL: {John, truck}` | as stated | `do_action#1` | `story:t.s3` |
| `HAS: {John, truck}` | until | `possessive_s#0` | `story:t.s3` |
| `NOT(HAS): {John, truck}` | since | `molecule:SELL#0` | `story:t.s3` |
| event `sell`: ACTOR john, OBJECT truck#t.1 | past | `story_instance` | `story:t.s3` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s3`) and the time it was said (2026-01-01 02:00 UTC).

**Graph changes:** 8 edges added, 1 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Does John own the truck? | **no** (0.70) | No: NOT(HAS): {John, truck} (since: "John sold his truck.") |
| Did John own the truck? | **yes** (0.70) | Yes: HAS: {John, truck} (until: "John sold his truck.") |
| Who owned the truck? | **John** (0.70) | HAS: {John, truck} (until: "John sold his truck.") |
| What color is the truck? | **red** (0.63) | KIND: {red, color}; DESCRIPTOR: {truck, red} |
| Who owns the truck? | **unknown**<br>Refuses to infer | Unknown. |

## 25. Temporal: no longer

**Input:** John no longer owns the truck.

**RG Tree** (who does what, after grammar)

```text
clause: own (present, no longer)
  subject: John
  object: truck [the]
```

**Interpretation chosen:** "No longer" says two things: not now, and so before.

**Scripts run:** `has_possession`, `not_negation`, `referent`

**Primes:** `BE_SOMEONE_SOMETHING`, `HAVE`, `MINE`, `NOT`

**Molecules:** none

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `IS: {truck, truck}` | as stated | `referent#0` | `story:t.s1` |
| `NOT(HAS): {John, truck}` | since | `has_possession#0` | `story:t.s1` |
| `HAS: {John, truck}` | until | `has_possession#0` | `story:t.s1` |
| event `NOT own`: ACTOR john, OBJECT truck#t.1 | present | `story_instance` | `story:t.s1` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s1`) and the time it was said (2026-01-01 00:00 UTC).

**Graph changes:** 7 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Does John own the truck? | **no** (0.70) | No: NOT(HAS): {John, truck} (since: "John no longer owns the truck.") |
| Did John own the truck? | **yes** (0.70) | Yes: HAS: {John, truck} (until: "John no longer owns the truck.") |

## 26. Temporal: future

**Input:** John will sell his truck.

**RG Tree** (who does what, after grammar)

```text
clause: sell (future, will)
  subject: John
  object: truck [of his]
```

**Interpretation chosen:** What is expected has not changed anything yet.
- "his" was taken as John (rule: `pronoun:he→john`)

**Scripts run:** `do_action`, `possessive_s`, `referent`

**Primes:** `BE_SOMEONE_SOMETHING`, `DO`, `MINE`

**Molecules:** `SELL`

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `IS: {truck, truck}` | as stated | `referent#0` | `story:t.s1` |
| `SELL: {John, truck}` | as stated | `do_action#1` | `story:t.s1` |
| `HAS: {John, truck}` | undated | `possessive_s#0` | `story:t.s1` |
| `NOT(HAS): {John, truck}` | future | `molecule:SELL#0` | `story:t.s1` |
| event `sell`: ACTOR john, OBJECT truck#t.1 | future | `story_instance` | `story:t.s1` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s1`) and the time it was said (2026-01-01 00:00 UTC).

**Graph changes:** 9 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Does John own the truck? | **yes** (0.70) | Yes: HAS: {John, truck} |

## 27. Conditional

**Input:** If it rains, the ground is wet.

**RG Tree** (who does what, after grammar)

```text
clause: be (present)
  subject: ground [the]
  complement: wet
  advcl "if": rain (present)
    subject: it
```

**Interpretation chosen:** Both halves are wrapped in IF: neither is asserted.
- "it" was taken as weather (rule: `expletive-it`)

**Known gap:** Told later that it rains, the system does not conclude that the ground is wet: it does not apply conditionals (milestone 6).

**Scripts run:** `adjective_complement`, `do_action`, `if_condition`, `referent`

**Primes:** `BE`, `BE_SOMEONE_SOMETHING`, `DO`, `IF`

**Molecules:** none

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `IS: {ground, ground}` | as stated | `referent#0` | `story:t.s1` |
| `IF(RAIN): {weather, story:rain}` | as stated | `do_action#1` | `story:t.s1.1` |
| `IF(DESCRIPTOR): {ground, wet}` | as stated | `adjective_complement#0` | `story:t.s1` |
| event `IF be`: ACTOR ground#t.1, ATTRIBUTE wet | present | `story_instance` | `story:t.s1` |
| event `IF rain`: ACTOR weather | present | `story_instance` | `story:t.s1.1` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s1`) and the time it was said (2026-01-01 00:00 UTC).

**Graph changes:** 11 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Is the ground wet? | **unknown**<br>Refuses to infer | Unknown; only reported: IF(DESCRIPTOR): {ground, wet} |
| Does it rain? | **unknown**<br>Refuses to infer | Unknown; only reported: EVENT: {story:rain, rain} |

## 28. Generic and exception

**Said before:** Birds can fly. Penguins are birds. Pingu is a penguin.

**Input:** Penguins cannot fly.

**RG Tree** (who does what, after grammar)

```text
clause: fly (present, negated, can)
  subject: Penguins
```

**Interpretation chosen:** Said of the kind. The more specific kind wins over the more general one.

**Scripts run:** `can_modal`, `move_motion`, `not_negation`

**Primes:** `CAN`, `MOVE`, `NOT`

**Molecules:** none

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `NOT(CAN(MOVE)): {penguin, story:fly}` | as stated | `move_motion#1` | `story:t.s4` |
| event `NOT CAN fly`: ACTOR penguin | present | `story_instance` | `story:t.s4` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s4`) and the time it was said (2026-01-01 01:00 UTC).

**Graph changes:** 3 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Can Pingu fly? | **no** (0.49) | No: IS: {Pingu, penguin}; penguin cannot fly |
| Can birds fly? | **yes** (0.70) | Yes: bird can fly |

## 29. Contradiction

**Said before:** John owns the truck.

**Input:** John does not own the truck.

**RG Tree** (who does what, after grammar)

```text
clause: own (present, negated)
  subject: John
  object: truck [the]
```

**Interpretation chosen:** Two plain statements disagree. Neither tells of a change, so neither wins.

**Scripts run:** `has_possession`, `not_negation`

**Primes:** `HAVE`, `MINE`, `NOT`

**Molecules:** none

**Representation and provenance**

| Fact | Holds | Read by | Clause |
|------|-------|---------|--------|
| `NOT(HAS): {John, truck}` | as stated | `has_possession#0` | `story:t.s2` |
| event `NOT own`: ACTOR john, OBJECT truck#t.1 | present | `story_instance` | `story:t.s2` |

Every one of them is stored with its source (`alice`), the sentence, its id (`t.s2`) and the time it was said (2026-01-01 01:00 UTC).

**Graph changes:** 4 edges added, 0 existing edges given another assertion, 0 removed.

**Questions it can now answer**

| Question | Answer | Why |
|----------|--------|-----|
| Does John own the truck? | **conflicting** (0.70) | Conflicting: HAS: {John, truck}; NOT(HAS): {John, truck} |
