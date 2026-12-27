// PrimeForge demo chat. Talks to the local API: /api/chat, /api/chat/settings, /api/memory, /api/review.
// learn.js adds the Read, Review and Scripts tabs on top of the helpers defined here.
'use strict';

const $ = (selector) => document.querySelector(selector);

/** Builds an element; text is always set as text, never parsed as HTML. */
function el(tag, props, ...kids) {
  const node = document.createElement(tag);
  for (const [key, value] of Object.entries(props || {})) {
    if (value == null || value === false) continue;
    if (key === 'class') node.className = value;
    else if (key === 'text') node.textContent = value;
    else if (key.startsWith('on')) node.addEventListener(key.slice(2), value);
    else node.setAttribute(key, value === true ? '' : value);
  }
  for (const kid of kids.flat(Infinity)) {
    if (kid == null || kid === false) continue;
    node.append(kid instanceof Node ? kid : document.createTextNode(String(kid)));
  }
  return node;
}

async function api(path, options = {}) {
  const response = await fetch(path, {
    ...options,
    headers: { 'Content-Type': 'application/json', ...(options.headers || {}) },
  });
  const type = response.headers.get('content-type') || '';
  const body = response.status === 204 ? null : type.includes('json') ? await response.json() : await response.text();
  if (!response.ok) {
    const message = typeof body === 'string' && body ? body : body?.title || `${response.status} ${response.statusText}`;
    throw new Error(message);
  }
  return body;
}

const pct = (value) => `${Math.round((value || 0) * 100)}%`;
const newConversationId = () => `demo-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 7)}`;

const MODEL_NAMES = {
  'claude-opus-5-5': 'Claude Opus 5.5',
  'claude-sonnet-5-5': 'Claude Sonnet 5.5',
  'claude-haiku-5-5': 'Claude Haiku 5.5',
  'claude-fable-5-2': 'Claude Fable 5.2',
};

const state = {
  conversationId: sessionStorage.getItem('primeforge.conversation') || newConversationId(),
  speaker: 'user',
  busy: false,
  settings: null,
  memory: null,
  known: null, // edge id -> confidence at the last refresh (null until the first one)
  fresh: new Set(),
  open: new Set(), // facts expanded in the memory panel, kept open across refreshes
  reviewed: new Map(), // edge id -> what the last review of it said
};
sessionStorage.setItem('primeforge.conversation', state.conversationId);

const log = $('#log');
const composer = $('#composer');
const input = $('#text');
const sendButton = $('#send');

// ---------------------------------------------------------------------------------------------- what PrimeForge said

const VERDICTS = {
  yes: ['Yes', 'good'],
  no: ['No', 'bad'],
  maybe: ['Maybe', 'warn'],
  partly: ['Partly', 'warn'],
  conflicting: ['Sources disagree', 'warn'],
  unknown: ["Don't know", ''],
  depends: ['Depends', 'warn'],
  answered: ['Answer', 'accent'],
};

const CHECKS = {
  user: {
    new: ['Learned', 'accent'],
    supported: ['Already known', 'good'],
    contradicted: ['Conflicts', 'bad'],
    possible: ['Possible', 'warn'],
    partly: ['Partly known', 'warn'],
    disputed: ['Disputed', 'warn'],
    empty: ['Nothing to check', ''],
  },
  model: {
    new: ['New claim', 'warn'],
    supported: ['Checks out', 'good'],
    contradicted: ['Contradicted', 'bad'],
    possible: ['Possible', 'warn'],
    partly: ['Partly', 'warn'],
    disputed: ['Disputed', 'warn'],
    empty: ['Nothing to check', ''],
  },
};

const ACTIONS = {
  user: {
    remembered: 'Remembered.',
    echoed: 'Already in memory: the facts it used were strengthened.',
    skipped: 'Nothing to remember.',
  },
  model: {
    remembered: "Remembered at the LLM's low reliability: it cannot outweigh what you said.",
    'held-back': 'Held back: not written to memory, because memory says otherwise.',
    echoed: 'Echo of something known: strengthened the facts it used, but counts as no new evidence.',
    skipped: 'Nothing to remember.',
  },
};

const RULES = {
  direct: 'stated',
  type: 'is a',
  inherited: 'inherited from its kind',
  subsumption: 'kind of a kind',
  story: 'from a story',
  containment: 'part of',
  opposite: 'opposite',
  outweighed: 'outweighed by stronger evidence',
};

/** "No: IS: {Pingu, penguin}; penguin cannot fly" -> "IS: {Pingu, penguin}; penguin cannot fly" */
function reasoning(text) {
  return (text || '').replace(/^(yes|no|maybe|partly|conflicting|unknown|answered|supported|contradicted|new|possible|disputed|empty)\b[^:]*:\s*/i, '');
}

function badge([label, tone]) {
  return el('span', { class: `badge ${tone}`, text: label });
}

function evidenceList(evidence, title) {
  if (!evidence || evidence.length === 0) return null;
  return el('details', { class: 'more' },
    el('summary', { text: title }),
    el('ul', null, evidence.map((e) => el('li', { class: 'ev' },
      el('code', { class: e.polarity === 'negative' ? 'neg' : null, text: e.line }),
      e.note ? ` (${e.note})` : null,
      el('span', { class: 'tag', text: [RULES[e.rule] || e.rule, (e.sources || []).join(', '), e.confidence ? e.confidence.toFixed(2) : null].filter(Boolean).join(' · ') })))));
}

function answerRow(answer) {
  const verdict = VERDICTS[answer.verdict] || [answer.verdict, ''];
  const why = reasoning(answer.text);
  const known = answer.verdict !== 'unknown';
  // "How many legs do dogs have?": the answer is the number ("four"); the items only say what was counted
  const counted = known && (answer.whWord === 'how many' || answer.whWord === 'how much');
  const items = (answer.items || []).length
    ? el('div', { class: 'items' }, answer.items.map((item) =>
      el('span', { class: 'item' }, item.name, el('small', {
        text: [counted ? item.quantity : null, item.confidence ? item.confidence.toFixed(2) : null].filter(Boolean).join(' · '),
      }))))
    : null;
  const depends = (answer.readings || []).length > 0;
  let meta = depends ? readingSources(answer.readings) : known ? `Confidence ${pct(answer.confidence)}` : 'Nothing in memory bears on this.';
  if (counted && answer.count == null) meta = `No number was stated, only “${answer.text}”. ${meta}`;
  return el('div', { class: 'row' },
    badge(verdict),
    el('div', null,
      el('div', { class: 'said', text: answer.question }),
      counted ? el('div', { class: 'count', text: answer.text }) : null,
      depends ? el('ul', { class: 'readings' }, answer.readings.map((r) => el('li', null,
        el('strong', { text: r.text === r.verdict ? (VERDICTS[r.verdict] || [r.verdict])[0] : reasoning(r.text) }), ` if ${r.if}`))) : null,
      items || (why && known && !counted && !depends ? el('div', { class: 'why' }, el('code', { text: why })) : null),
      el('div', { class: 'meta', text: meta }),
      evidenceList(answer.evidence, 'How it got there'),
      evidenceList(answer.context, 'Considered, but not deciding')));
}

function readingSources(readings) {
  const sentences = [...new Set((readings || []).map((r) => r.sentence).filter(Boolean))];
  return sentences.length ? `Not settled in: ${sentences.map((s) => `“${s}”`).join(', ')}` : 'The question can be read more than one way.';
}

/** "she": Anna or Maria? Each option is a button; what depends on the choice is stored once one is picked, and can be changed. */
function choicesBlock(unclear) {
  if (!unclear) return null;
  if (unclear.tooMany) return el('div', { class: 'meta', text: 'It can be read in too many ways, so nothing was stored. Try shorter sentences.' });
  const block = el('div', { class: 'readings-ask' });
  const goesAlong = (choice) => choice.follows && (choice.status === 'open' || choice.followed);
  const draw = (choices, error) => {
    const mark = block.closest('.row')?.querySelector('.badge[data-unclear]');
    if (mark) mark.textContent = choices.every((c) => c.status === 'person') ? 'Learned' : 'Unclear';
    block.replaceChildren(...choices.map((choice) => {
      const picked = choice.status === 'person';
      // The same "Dustin" or "he" as an earlier sentence asked about: one answer there settles this too
      if (goesAlong(choice)) {
        const chosen = choice.options.find((o) => o.id === choice.chosen);
        return el('div', { class: 'meta', text: picked ? `“${choice.words}” is ${chosen ? chosen.text : choice.words}, as you said above.` : `“${choice.words}” goes with your answer above.` });
      }
      return el('div', { class: 'reading-ask', role: 'group', 'aria-label': `What does “${choice.words}” mean?` },
        el('span', { class: 'reading-ask-text', text: choice.kind === 'pronoun' ? `Who or what is “${choice.words}”?` : choice.kind === 'name' ? `Which ${choice.words}?` : 'Which do you mean?' }),
        choice.options.map((option) => el('button', {
          class: `chip${picked && choice.chosen === option.id ? ' picked' : ''}`, type: 'button', text: option.text,
          'aria-pressed': String(picked && choice.chosen === option.id),
          onclick: async () => {
            try {
              const settled = await api('/api/parse/resolve', {
                method: 'POST',
                body: JSON.stringify({ interpretationId: unclear.interpretationId, choiceId: choice.id, optionId: option.id }),
              });
              draw(settled.choices);
              refreshMemory();
              document.dispatchEvent(new CustomEvent('primeforge:settled', { detail: await api('/api/parse/interpretations?all=true') }));
            } catch (e) {
              draw(choices, e.message);
            }
          },
        })));
    }),
    error || !choices.every(goesAlong) ? el('div', { class: 'meta', text: error || (choices.every((c) => c.status === 'person')
      ? 'Stored the way you meant it. Pick another to change it.'
      : 'What depends on this is not stored until you pick.') }) : '');
  };
  draw(unclear.choices);
  if (unclear.choices.some((c) => c.follows)) {
    document.addEventListener('primeforge:settled', (event) => {
      const now = event.detail.find((i) => i.id === unclear.interpretationId);
      if (now) draw(now.choices);
    });
  }
  return block;
}

/** "Dustin" was taken to be the only Dustin known: say so, and let the user say otherwise (and take that back). */
function assumedBlock(assumed) {
  if (!(assumed || []).length) return null;
  return el('div', { class: 'readings-ask' }, assumed.map((a) => {
    const row = el('div', { class: 'reading-ask' });
    const act = (label, path, body, next) => el('button', {
      class: 'chip', type: 'button', text: label,
      onclick: async () => {
        try {
          next(await api(`/api/identity/${path}`, { method: 'POST', body: JSON.stringify(body) }));
          refreshMemory();
        } catch (e) {
          row.append(el('span', { class: 'meta', text: e.message }));
        }
      },
    });
    const taken = () => row.replaceChildren(
      el('span', { class: 'reading-ask-text', text: `Assumed to be ${a.as}, the only ${a.name} known.` }),
      act('Someone else', 'split', { entityId: a.entityId, sentenceId: a.sentenceId }, apart));
    const apart = (other) => row.replaceChildren(
      el('span', { class: 'reading-ask-text', text: `Kept as another ${a.name}, from this sentence on.` }),
      act('Same one after all', 'join', { keepId: a.entityId, otherId: other.id }, taken));
    taken();
    return row;
  }));
}

function checkRow(sentence, side) {
  const check = sentence.check;
  const certain = !sentence.unclear || (check.claims || []).some((c) => c.verdict === 'new');
  const verdict = certain ? CHECKS[side][check.verdict] || [check.verdict, ''] : ['Unclear', ''];
  const why = reasoning(check.text);
  let explanation;
  if (!certain) explanation = null;
  else if (check.verdict === 'new') explanation = why ? ['Stored as ', el('code', { text: why })] : null;
  else if (check.verdict === 'contradicted') explanation = ['Memory says otherwise: ', el('code', { text: why })];
  else if (why) explanation = ['Memory: ', el('code', { text: why })];
  let action = certain ? ACTIONS[side][sentence.action] || null : null;
  if (side === 'user' && check.verdict === 'contradicted' && sentence.action === 'remembered')
    action = 'Remembered anyway: you may be correcting it. Ask again to see which side wins.';
  const mark = badge(verdict);
  if (!certain) mark.dataset.unclear = 'true';
  return el('div', { class: 'row' },
    mark,
    el('div', null,
      el('div', { class: 'said', text: sentence.text }),
      explanation ? el('div', { class: 'why' }, explanation) : null,
      el('div', { class: 'meta', text: [action, check.verdict !== 'new' && check.confidence ? `Confidence ${pct(check.confidence)}` : null].filter(Boolean).join(' ') }),
      choicesBlock(sentence.unclear),
      assumedBlock(sentence.assumed),
      (sentence.unread || []).length ? el('div', { class: 'meta', text: `Only partly read. No place found for: ${sentence.unread.join(', ')}` }) : null,
      evidenceList(check.evidence, 'Evidence'),
      evidenceList(check.context, 'Considered, but not deciding')));
}

function sentenceRow(sentence, side) {
  if (sentence.answer) return answerRow(sentence.answer);
  if (sentence.check) return checkRow(sentence, side);
  return el('div', { class: 'row' },
    badge(['Skipped', '']),
    el('div', null, el('div', { class: 'said', text: sentence.text }), el('div', { class: 'meta', text: ACTIONS[side].skipped })));
}

const FORGE_MARK = '<svg viewBox="0 0 32 32" aria-hidden="true"><rect width="32" height="32" rx="7" fill="currentColor"/><path d="M9 22 16 9l7 13z" fill="none" stroke="#fff" stroke-width="2.6" stroke-linejoin="round"/></svg>';

function forgeWho(text) {
  const who = el('div', { class: 'who' });
  who.innerHTML = FORGE_MARK; // a constant, not user text
  who.append(text);
  return who;
}

function forgeMessage(turnResult) {
  return el('div', { class: 'msg forge' },
    forgeWho('PrimeForge'),
    el('div', { class: 'card' }, turnResult.sentences.map((s) => sentenceRow(s, 'user'))));
}

/** The model's text with each sentence marked by what PrimeForge did with it (where the sentence can be found). */
function markedText(text, sentences) {
  const bubble = el('div', { class: 'bubble' });
  const lower = text.toLowerCase();
  let cursor = 0;
  for (const sentence of sentences) {
    const candidates = [sentence.text, sentence.text.replace(/can't/gi, 'cannot'), sentence.text.replace(/n't\b/gi, ' not')]
      .map((t) => t.trim()).filter(Boolean);
    let at = -1;
    let length = 0;
    for (const candidate of candidates) {
      at = lower.indexOf(candidate.toLowerCase(), cursor);
      if (at >= 0) { length = candidate.length; break; }
    }
    if (at < 0) continue;
    if (at > cursor) bubble.append(text.slice(cursor, at));
    const tip = sentence.check ? `${sentence.action}: ${sentence.check.text}` : sentence.action;
    bubble.append(el('span', { class: `mark-${sentence.action}`, title: tip, text: text.slice(at, at + length) }));
    cursor = at + length;
  }
  bubble.append(text.slice(cursor));
  return bubble;
}

function modelSummary(summary) {
  if (!summary) return null;
  const parts = [];
  if (summary.heldBack) parts.push(['bad', `${summary.heldBack} held back`]);
  if (summary.supported) parts.push(['good', `${summary.supported} checked out`]);
  if (summary.remembered) parts.push(['warn', `${summary.remembered} remembered at low reliability`]);
  if (summary.questions) parts.push(['', `${summary.questions} question${summary.questions > 1 ? 's' : ''}`]);
  if (parts.length === 0) return null;
  return el('div', { class: 'summary' }, parts.map(([tone, text]) => el('span', { class: tone, text })));
}

function llmMessage(text, modelTurn, label, grounding) {
  const sentences = modelTurn?.sentences || [];
  const rows = sentences.filter((s) => s.check || s.answer);
  return el('div', { class: 'msg llm' },
    el('div', { class: 'who' }, label),
    markedText(text, sentences),
    modelSummary(modelTurn?.summary),
    rows.length ? el('div', { class: 'card checks' }, rows.map((s) => sentenceRow(s, 'model'))) : null,
    grounding == null ? null : el('details', { class: 'grounding' },
      el('summary', { text: grounding ? 'What PrimeForge added to the prompt' : 'PrimeForge had nothing to add to the prompt' }),
      grounding ? el('pre', { text: grounding }) : null));
}

function errorMessage(text) {
  return el('div', { class: 'msg error' },
    el('div', { class: 'bubble' }, text,
      el('button', { class: 'link', type: 'button', text: 'Settings', onclick: openSettings })));
}

function providerLabel(reply) {
  if (reply.provider === 'claude') return MODEL_NAMES[reply.model] || reply.model;
  return `${reply.model} (Ollama)`;
}

function renderTurn(container, turn, text) {
  if (turn.user) container.append(forgeMessage(turn.user));
  if (turn.error) container.append(errorMessage(turn.error));
  if (turn.reply) {
    const label = [providerLabel(turn.reply), el('small', { text: `${(turn.reply.milliseconds / 1000).toFixed(1)} s` })];
    container.append(llmMessage(turn.reply.text, turn.model, label, turn.reply.grounding));
  } else if (turn.speaker === 'llm') {
    container.append(llmMessage(text, turn.model, ['You, as the LLM']));
  }
}

// ------------------------------------------------------------------------------------------------------ sending

function scrollToEnd() {
  log.scrollTop = log.scrollHeight;
}

function setBusy(busy) {
  state.busy = busy;
  sendButton.disabled = busy;
  document.querySelectorAll('.chip').forEach((chip) => { chip.disabled = busy; });
}

async function send(text, speaker = state.speaker) {
  text = text.trim();
  if (state.busy || !text) return;
  setBusy(true);
  const turnElement = el('div', { class: 'turn' });
  if (speaker === 'user') turnElement.append(el('div', { class: 'msg user' }, el('div', { class: 'who', text: 'You' }), el('div', { class: 'bubble', text })));
  const provider = state.settings?.provider || 'none';
  const pending = el('div', { class: 'pending', text: 'PrimeForge is reading…' });
  turnElement.append(pending);
  log.append(turnElement);
  scrollToEnd();
  const waiting = speaker === 'user' && provider !== 'none'
    ? setTimeout(() => { pending.textContent = `PrimeForge has read it. Waiting for ${provider === 'claude' ? 'Claude' : 'Ollama'}…`; }, 700)
    : null;
  try {
    const turn = await api('/api/chat', {
      method: 'POST',
      body: JSON.stringify({ conversationId: state.conversationId, text, speaker }),
    });
    pending.remove();
    renderTurn(turnElement, turn, text);
  } catch (error) {
    pending.replaceWith(errorMessage(`Something went wrong: ${error.message}`));
  } finally {
    clearTimeout(waiting);
    setBusy(false);
    scrollToEnd();
    refreshMemory();
  }
}

function setSpeaker(speaker) {
  state.speaker = speaker;
  document.querySelectorAll('.speaker button').forEach((b) => b.setAttribute('aria-pressed', String(b.dataset.speaker === speaker)));
  composer.classList.toggle('as-llm', speaker === 'llm');
  input.placeholder = speaker === 'llm'
    ? 'Type what a language model might say, e.g. “Pingu can fly.”'
    : 'Tell PrimeForge something, or ask a question';
  input.focus();
}

function autosize() {
  input.style.height = 'auto';
  input.style.height = `${input.scrollHeight}px`;
}

composer.addEventListener('submit', (event) => {
  event.preventDefault();
  const text = input.value;
  if (!text.trim() || state.busy) return;
  input.value = '';
  autosize();
  send(text);
});
input.addEventListener('keydown', (event) => {
  if (event.key === 'Enter' && !event.shiftKey && !event.isComposing) {
    event.preventDefault();
    composer.requestSubmit();
  }
});
input.addEventListener('input', autosize);
document.querySelectorAll('.speaker button').forEach((b) => b.addEventListener('click', () => setSpeaker(b.dataset.speaker)));
document.querySelectorAll('[data-say]').forEach((chip) => chip.addEventListener('click', () => send(chip.dataset.say, chip.dataset.as)));

// ------------------------------------------------------------------------------------------------------- memory

const factsList = $('#facts');
const filterInput = $('#memory-filter');
const backgroundToggle = $('#memory-background');

function sourceChips(sources) {
  const byId = new Map();
  for (const source of sources) {
    const seen = byId.get(source.id);
    byId.set(source.id, { id: source.id, reliability: Math.max(seen?.reliability ?? 0, source.reliability), count: (seen?.count || 0) + 1 });
  }
  return [...byId.values()].map((s) => el('span', {
    class: `src ${s.id === 'lexicon' ? 'lexicon' : s.reliability < 0.5 ? 'low' : ''}`,
    title: `Reliability ${s.reliability}`,
    text: `${s.id} ${s.reliability}${s.count > 1 ? ` ×${s.count}` : ''}`,
  }));
}

// ------------------------------------------------------------------------------------------------------- review

const REVIEW_LABELS = { confirmed: 'Confirmed', overruled: 'Overruled', misread: 'Misread' };

function reviewerName() {
  return localStorage.getItem('primeforge.reviewer') || '';
}

/** Something changed memory: every view that shows it refreshes. */
function memoryChanged() {
  document.dispatchEvent(new CustomEvent('primeforge:changed'));
}

/** Confirm, overrule or misread one fact; returns the server's message. */
async function reviewFact(action, edgeId, note) {
  const result = await api(`/api/review/${action}`, {
    method: 'POST',
    body: JSON.stringify({ edgeId, reviewer: reviewerName() || null, note: note || null }),
  });
  memoryChanged();
  return result;
}

/** Confirm / Overrule / Misread (and Undo, once reviewed) buttons with a status line, for a fact anywhere on the page. */
function reviewButtons(edgeId, onDone, fact) {
  const status = el('span', { class: 'note', role: 'status', text: state.reviewed.get(edgeId) || '' });
  const act = (action, label) => el('button', {
    type: 'button',
    class: `review-btn ${action}`,
    text: label,
    onclick: async (event) => {
      event.stopPropagation();
      if (action === 'misread' && !confirm('Withdraw what the reader took from the source for this fact? With no reviewer behind it, the fact is removed.')) return;
      const buttons = event.currentTarget.parentElement.querySelectorAll('button');
      buttons.forEach((b) => { b.disabled = true; });
      status.textContent = 'Saving…';
      try {
        const result = await reviewFact(action, edgeId);
        status.textContent = result.message;
        state.reviewed.set(edgeId, result.message);
        if (result.opposite) state.reviewed.set(result.opposite.edgeId, `Written by the overrule of ${result.fact?.line || 'a fact'}.`);
        onDone?.(result);
      } catch (error) {
        status.textContent = error.message;
      } finally {
        buttons.forEach((b) => { b.disabled = false; });
      }
    },
  });
  const undoable = fact && ((fact.review && fact.review !== 'misread') || fact.sources.some((s) => s.id.startsWith('reviewer')));
  return el('div', { class: 'review-actions' },
    act('confirm', 'Confirm'), act('overrule', 'Overrule'), act('misread', 'Misread'), undoable ? act('retract', 'Undo review') : null, status);
}

/** When the fact held, on the card itself: without it "has" beside "not has" reads as a contradiction, not a sale. */
function whenTags(sources) {
  const said = (s) => (/^(since|until)$/.test(s.when) && s.text ? `${s.when} “${s.text}”` : s.when);
  return [...new Set(sources.filter((s) => s.when).map(said))].map((when) => el('span', { class: 'tag', text: when }));
}

function sourceLine(source) {
  const where = [source.id, source.document].filter(Boolean).join(' · ');
  return el('div', null, el('q', { text: source.text }), ' (',
    source.url ? el('a', { href: source.url, target: '_blank', rel: 'noopener', text: where }) : where,
    source.when ? el('span', { class: 'tag', text: ` · ${source.when}` }) : null,
    source.script ? el('span', { class: 'tag', text: ` · ${source.script}` }) : null, ')');
}

function factItem(fact) {
  const weak = !fact.background && (fact.confidence < 0.5 || fact.review === 'overruled');
  const seen = new Set();
  const quoted = fact.sources.filter((s) => s.text && !seen.has(`${s.id}\u0000${s.text}`) && seen.add(`${s.id}\u0000${s.text}`));
  const witnesses = fact.witnesses || 0;
  const open = state.open.has(fact.edgeId);
  const more = el('div', { class: 'fact-more', hidden: !open },
    quoted.map(sourceLine),
    el('div', { text: `${fact.scope} · ${witnesses} witness${witnesses === 1 ? '' : 'es'} · strength ${pct(fact.strength)} · reinforced ${fact.reinforcementCount}×` }),
    fact.review ? el('div', { text: `${REVIEW_LABELS[fact.review] || fact.review}${fact.reviewedBy ? ` by ${fact.reviewedBy}` : ''}` }) : null,
    el('div', null, el('code', { text: fact.line })),
    fact.background ? null : reviewButtons(fact.edgeId, null, fact));
  const head = el('button', { class: 'fact-head', type: 'button', 'aria-expanded': String(open), title: 'Show sources' },
    el('span', { class: 'fact-line' }, el('span', { class: 'node', text: fact.from }), el('span', { class: 'rel', text: fact.type }), el('span', { class: 'node', text: fact.to }),
      fact.review ? el('span', { class: `review-tag ${fact.review}`, text: REVIEW_LABELS[fact.review] || fact.review }) : null),
    el('span', { class: 'conf', title: `Confidence ${fact.confidence.toFixed(2)}` },
      el('span', { class: 'meter' }, el('span', { style: `width:${Math.round(fact.confidence * 100)}%` })),
      fact.confidence.toFixed(2)));
  head.addEventListener('click', () => {
    const open = head.getAttribute('aria-expanded') === 'true';
    head.setAttribute('aria-expanded', String(!open));
    more.hidden = open;
    if (open) state.open.delete(fact.edgeId);
    else state.open.add(fact.edgeId);
  });
  const classes = ['fact', weak ? 'weak' : '', fact.review === 'overruled' ? 'overruled' : '', fact.background ? 'background' : '', state.fresh.has(fact.edgeId) ? 'fresh' : ''];
  return el('li', { class: classes.filter(Boolean).join(' ') }, head, el('div', { class: 'sources' }, sourceChips(fact.sources), whenTags(fact.sources)), more);
}

/** Names that several go by: who they are, and "the same one" when two entries turn out to be one. */
function sharedNames(names) {
  const change = async (path, keepId, otherId) => {
    try {
      await api(`/api/identity/${path}`, { method: 'POST', body: JSON.stringify({ keepId, otherId }) });
      refreshMemory();
    } catch (e) {
      $('#shared-names').append(el('p', { class: 'meta', role: 'alert', text: e.message }));
    }
  };
  const label = (e) => (e.details ? `${e.name} (${e.details})` : e.name);
  $('#shared-names').replaceChildren(...(names || []).map((shared) => el('details', { class: 'shared-name' },
    el('summary', { text: shared.entities.length > 1 ? `${shared.entities.length} are called ${shared.name}` : `${shared.name}: joined entries` }),
    el('ul', { class: 'plain-list' }, shared.entities.map((entity, i) => el('li', null,
      el('span', { text: `${label(entity)} · ${entity.facts} fact${entity.facts === 1 ? '' : 's'}` }),
      i > 0 ? el('button', { type: 'button', class: 'link small', text: `Same as ${label(shared.entities[0])}`, onclick: () => change('join', shared.entities[0].id, entity.id) }) : null,
      entity.joinedFrom.map((id) => el('button', { type: 'button', class: 'link small', text: 'Undo joining', onclick: () => change('separate', entity.id, id) }))))))));
}

function renderMemory() {
  const view = state.memory;
  if (!view) return;
  // The server filters all of memory; this keeps the list right while the next answer is on its way
  const terms = filterInput.value.trim().toLowerCase().split(/\s+/).filter(Boolean);
  const facts = view.facts.filter((f) => terms.every((t) => `${f.from} ${f.type} ${f.to}`.toLowerCase().includes(t)));
  factsList.replaceChildren(...(facts.length
    ? facts.map(factItem)
    : [el('li', { class: 'empty', text: view.facts.length ? 'No fact matches the filter.' : 'Nothing yet. Tell PrimeForge something.' })]));
  const count = view.facts.length;
  $('#memory-count').textContent = `${count} fact${count === 1 ? '' : 's'}${view.hidden ? ` · ${view.hidden} hidden` : ''}`;
  $('#memory-badge').textContent = String(count);
  $('#reset').hidden = !view.canReset;
}

async function refreshMemory() {
  try {
    const query = filterInput.value.trim();
    const view = await api(`/api/memory?background=${backgroundToggle.checked}&limit=500${query ? `&q=${encodeURIComponent(query)}` : ''}`);
    if (query !== filterInput.value.trim()) return; // typed on since: a newer refresh is coming
    const known = new Map(view.facts.map((f) => [f.edgeId, f.confidence]));
    state.fresh = new Set(state.known == null ? [] : view.facts
      .filter((f) => !state.known.has(f.edgeId) || Math.abs(state.known.get(f.edgeId) - f.confidence) > 1e-9)
      .map((f) => f.edgeId));
    state.known = known;
    state.memory = view;
    renderMemory();
    sharedNames(view.sharedNames);
    document.dispatchEvent(new CustomEvent('primeforge:memory'));
  } catch (error) {
    factsList.replaceChildren(el('li', { class: 'empty', text: `Could not read memory: ${error.message}` }));
  }
}

let filterTimer = null;
filterInput.addEventListener('input', () => {
  state.fresh = new Set();
  renderMemory();
  clearTimeout(filterTimer);
  // A different filter shows different facts: none of them is "new"
  filterTimer = setTimeout(() => { state.known = null; refreshMemory(); }, 250);
});
document.addEventListener('primeforge:changed', () => refreshMemory());
backgroundToggle.addEventListener('change', () => { state.known = null; refreshMemory(); });

const memoryPanel = $('#memory');
function setMemoryOpen(open) {
  memoryPanel.classList.toggle('open', open);
  $('#memory-toggle').setAttribute('aria-expanded', String(open));
}
$('#memory-toggle').addEventListener('click', () => setMemoryOpen(!memoryPanel.classList.contains('open')));
$('#memory-close').addEventListener('click', () => setMemoryOpen(false));

$('#reset').addEventListener('click', async () => {
  if (state.busy || !confirm('Forget everything PrimeForge has learned, including documents read and the review queue, and start a new conversation? Saved facts are deleted and cannot be recovered. Molecules you saved are kept.')) return;
  try {
    await api('/api/memory/reset', { method: 'POST' });
  } catch (error) {
    log.append(errorMessage(`Could not reset: ${error.message}`));
    return;
  }
  state.conversationId = newConversationId();
  sessionStorage.setItem('primeforge.conversation', state.conversationId);
  log.querySelectorAll('.turn, .msg.error').forEach((node) => node.remove());
  state.known = null;
  memoryChanged();
  log.scrollTop = 0;
  input.focus();
});

// ----------------------------------------------------------------------------------------------------- settings

const dialog = $('#settings');
const form = $('#settings-form');

function renderMode() {
  const s = state.settings;
  if (!s) return;
  const mode = $('#mode');
  mode.dataset.provider = s.provider;
  $('#mode-label').textContent = s.provider === 'claude'
    ? `PrimeForge + ${MODEL_NAMES[s.claudeModel] || s.claudeModel}`
    : s.provider === 'ollama' ? `PrimeForge + ${s.ollamaModel} (Ollama)` : 'PrimeForge only';
}

function showProviderFields() {
  const provider = form.elements.provider.value;
  $('#claude-fields').hidden = provider !== 'claude';
  $('#ollama-fields').hidden = provider !== 'ollama';
  if (provider === 'ollama') loadOllamaModels();
}

async function loadOllamaModels() {
  const status = $('#ollama-status');
  status.textContent = 'Looking for Ollama…';
  try {
    const models = await api(`/api/chat/ollama-models?url=${encodeURIComponent($('#ollama-url').value)}`);
    $('#ollama-models').replaceChildren(...models.map((m) => el('option', { value: m })));
    status.textContent = models.length
      ? `Ollama is running with ${models.length} model${models.length === 1 ? '' : 's'}: ${models.join(', ')}.`
      : 'No Ollama server answered there. Install it from ollama.com, run `ollama serve`, then `ollama pull llama3.2`.';
  } catch (error) {
    status.textContent = `Could not ask Ollama: ${error.message}`;
  }
}

function renderKeyStatus() {
  const s = state.settings;
  $('#claude-key-status').textContent = {
    pasted: 'Using the key you pasted. Paste another to replace it.',
    environment: 'Using ANTHROPIC_API_KEY from the environment. Paste a key to use a different one.',
    none: 'No key found. Paste one, or start PrimeForge with ANTHROPIC_API_KEY set. An `ant auth login` sign-in also works.',
  }[s.claudeKey] || '';
  $('#claude-key-forget').hidden = s.claudeKey !== 'pasted';
}

function openSettings() {
  const s = state.settings;
  if (!s) return;
  form.elements.provider.value = s.provider;
  $('#claude-model').replaceChildren(...s.claudeModels.map((m) => el('option', { value: m, text: MODEL_NAMES[m] || m })));
  $('#claude-model').value = s.claudeModel;
  $('#claude-key').value = '';
  $('#ollama-url').value = s.ollamaUrl;
  $('#ollama-model').value = s.ollamaModel;
  $('#settings-error').textContent = '';
  renderKeyStatus();
  showProviderFields();
  dialog.showModal();
}

async function saveSettings(extra = {}) {
  const key = $('#claude-key').value.trim();
  state.settings = await api('/api/chat/settings', {
    method: 'POST',
    body: JSON.stringify({
      provider: form.elements.provider.value,
      claudeModel: $('#claude-model').value,
      claudeApiKey: key || null,
      ollamaUrl: $('#ollama-url').value,
      ollamaModel: $('#ollama-model').value,
      ...extra,
    }),
  });
  renderMode();
}

form.addEventListener('change', (event) => {
  if (event.target.name === 'provider') showProviderFields();
});
$('#ollama-url').addEventListener('change', loadOllamaModels);
$('#claude-key-forget').addEventListener('click', async () => {
  try {
    await saveSettings({ claudeApiKey: '' });
    renderKeyStatus();
  } catch (error) {
    $('#settings-error').textContent = error.message;
  }
});
form.addEventListener('submit', async (event) => {
  if (event.submitter?.value !== 'save') return;
  event.preventDefault();
  try {
    await saveSettings();
    dialog.close();
    input.focus();
  } catch (error) {
    $('#settings-error').textContent = error.message;
  }
});
$('#settings-open').addEventListener('click', openSettings);
$('#mode').addEventListener('click', openSettings);
document.querySelectorAll('[data-open-settings]').forEach((b) => b.addEventListener('click', openSettings));

// --------------------------------------------------------------------------------------------------------- start

(async () => {
  try {
    state.settings = await api('/api/chat/settings');
    renderMode();
  } catch (error) {
    log.append(errorMessage(`Could not reach PrimeForge: ${error.message}`));
  }
  await refreshMemory();
  input.focus();
})();
