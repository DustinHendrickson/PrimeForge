// The Read, Review and Scripts tabs. Talks to /api/library, /api/review and /api/scripts.
// Uses the helpers app.js defines: $, el, api, pct, badge, reasoning, forgeMessage, reviewButtons, memoryChanged, state.
'use strict';

const learn = {
  sources: [],
  report: null,
  reportFilter: 'all',
  readMode: 'fetch',
  queue: [],
  scripts: null,
  loaded: new Set(),
};

const OUTCOMES = {
  learned: ['Learned', 'accent'],
  known: ['Already known', 'good'],
  disputed: ['Disputed', 'bad'],
  'not-understood': ['Not read', ''],
  skipped: ['Skipped', ''],
};

const GAP_LABELS = {
  'too-long': 'Too long',
  'complex-clauses': 'Subordinate clause',
  'complex-punctuation': 'Punctuation or opening phrase',
  'nothing-to-learn': 'No script matched',
  'unknown-verb': 'Unknown verb',
  'unclear-reference': 'Unclear pronoun',
  misparsed: 'Came out wrong-shaped',
  question: 'Question',
  instruction: 'Instruction',
};

// Articles known to exist, to start from
const SUGGESTIONS = {
  'simple-wikipedia': ['Penguin', 'Cat', 'Dog', 'Bird', 'Fish', 'Horse', 'Moon', 'Sun', 'Tree', 'Water'],
  wikijunior: ['Wikijunior:Solar System/Earth'],
};

const plural = (n, word, many = `${word}s`) => `${n} ${n === 1 ? word : many}`;

function emptyItem(text) {
  return el('li', { class: 'empty', text });
}

function factCodes(lines) {
  return el('div', { class: 'fact-codes' }, lines.map((line) => el('code', { text: line })));
}

/** One fact as "from REL to", for lists outside the memory panel. */
function factLine(fact) {
  return el('span', { class: 'fact-line' },
    el('span', { class: 'node', text: fact.from }), el('span', { class: 'rel', text: fact.type }), el('span', { class: 'node', text: fact.to }),
    el('span', { class: 'conf', text: fact.confidence.toFixed(2) }),
    fact.review ? el('span', { class: `review-tag ${fact.review}`, text: REVIEW_LABELS[fact.review] || fact.review }) : null);
}

// ------------------------------------------------------------------------------------------------------- tabs

const tabs = [...document.querySelectorAll('[role="tab"]')];
const loaders = {
  read: () => Promise.all([loadSources(), loadDocuments(), loadGaps()]),
  review: () => Promise.all([loadQueue(), loadMisreads()]),
  scripts: () => loadScripts(),
};

function showView(name, { focus = false, scroll = true } = {}) {
  if (!loaders[name] && name !== 'chat') name = 'chat';
  for (const tab of tabs) {
    const selected = tab.dataset.view === name;
    tab.setAttribute('aria-selected', String(selected));
    tab.tabIndex = selected ? 0 : -1;
    document.getElementById(tab.getAttribute('aria-controls')).hidden = !selected;
    if (selected && focus) tab.focus();
  }
  document.body.dataset.view = name;
  history.replaceState(null, '', name === 'chat' ? location.pathname : `#${name}`);
  if (scroll && name !== 'chat') document.getElementById(`view-${name}`).scrollTop = 0;
  if (loaders[name]) {
    learn.loaded.add(name);
    loaders[name]().catch((error) => console.error(error));
  }
}

tabs.forEach((tab, index) => {
  tab.addEventListener('click', () => showView(tab.dataset.view));
  tab.addEventListener('keydown', (event) => {
    const step = { ArrowRight: 1, ArrowLeft: -1 }[event.key];
    if (!step) return;
    event.preventDefault();
    showView(tabs[(index + step + tabs.length) % tabs.length].dataset.view, { focus: true });
  });
});

// Memory changed (a document read, a review, a reset): refresh what is on show
document.addEventListener('primeforge:changed', () => {
  loadQueue().catch(() => {});
  if (learn.loaded.has('read')) Promise.all([loadDocuments(), loadGaps()]).catch(() => {});
  if (learn.loaded.has('review')) loadMisreads().catch(() => {});
});

// ------------------------------------------------------------------------------------------------------- read

const readForm = $('#read-form');
const sourceSelect = $('#read-source');

const currentSource = () => learn.sources.find((s) => s.id === sourceSelect.value);

async function loadSources() {
  learn.sources = await api('/api/library/sources');
  const selected = sourceSelect.value || 'simple-wikipedia';
  sourceSelect.replaceChildren(...learn.sources.map((s) => el('option', { value: s.id, text: `${s.name} · trusted ${s.reliability}` })));
  sourceSelect.value = learn.sources.some((s) => s.id === selected) ? selected : learn.sources[0]?.id;
  renderSourceNote();
  renderSourcesTable();
}

function renderSourceNote() {
  const source = currentSource();
  if (!source) return;
  $('#read-source-note').replaceChildren(
    source.url ? el('a', { href: source.url, target: '_blank', rel: 'noopener', text: source.name }) : source.name,
    source.license ? ` · ${source.license}` : '',
    source.notes ? el('span', { class: 'block', text: source.notes }) : null);
  const canFetch = Boolean(source.fetcher);
  document.querySelector('[data-read-mode="fetch"]').disabled = !canFetch;
  setReadMode(canFetch ? learn.readMode : 'paste', false);
  $('#read-title').placeholder = SUGGESTIONS[source.id]?.[0] || 'Article title';
  $('#read-suggestions').replaceChildren(...(SUGGESTIONS[source.id] || []).map((title) => el('button', {
    type: 'button',
    class: 'chip',
    title: `Fetch “${title}” and read it`,
    text: title.replace(/^Wikijunior:/, ''),
    onclick: () => {
      $('#read-title').value = title;
      readForm.requestSubmit();
    },
  })));
}

function setReadMode(mode, remember = true) {
  if (remember) learn.readMode = mode;
  document.querySelectorAll('[data-read-mode]').forEach((b) => b.setAttribute('aria-pressed', String(b.dataset.readMode === mode)));
  $('#read-fetch').hidden = mode !== 'fetch';
  $('#read-paste').hidden = mode !== 'paste';
}

sourceSelect.addEventListener('change', renderSourceNote);
document.querySelectorAll('[data-read-mode]').forEach((b) => b.addEventListener('click', () => setReadMode(b.dataset.readMode)));

readForm.addEventListener('submit', async (event) => {
  event.preventDefault();
  const source = currentSource();
  if (!source) return;
  const status = $('#read-status');
  const strictness = $('#read-strictness').value;
  let request;
  if (!$('#read-fetch').hidden) {
    const title = $('#read-title').value.trim();
    if (!title) {
      status.textContent = 'Type the title of an article.';
      $('#read-title').focus();
      return;
    }
    status.textContent = `Fetching “${title}” from ${source.name} and reading it…`;
    request = () => api('/api/library/fetch', { method: 'POST', body: JSON.stringify({ sourceId: source.id, title, strictness }) });
  } else {
    const text = $('#read-text').value.trim();
    if (!text) {
      status.textContent = 'Paste the text to read.';
      $('#read-text').focus();
      return;
    }
    status.textContent = 'Reading…';
    request = () => api('/api/library/read', {
      method: 'POST',
      body: JSON.stringify({ sourceId: source.id, title: $('#read-paste-title').value.trim(), url: $('#read-url').value.trim() || null, text, strictness }),
    });
  }
  $('#read-go').disabled = true;
  try {
    const report = await request();
    status.textContent = '';
    memoryChanged();
    learn.reportFilter = 'all';
    showReport(report);
  } catch (error) {
    status.textContent = error.message;
  } finally {
    $('#read-go').disabled = false;
  }
});

function showReport(report) {
  learn.report = report;
  renderReport();
  $('#read-result').scrollIntoView({ behavior: 'smooth', block: 'start' });
}

function renderReport() {
  const report = learn.report;
  const container = $('#read-result');
  if (!report) {
    container.replaceChildren();
    return;
  }
  const s = report.summary;
  const used = s.learned + s.known + s.disputed;
  const counts = { all: s.sentences, learned: s.learned, known: s.known, disputed: s.disputed, 'not-understood': s.notUnderstood, skipped: s.skipped };
  const filters = el('div', { class: 'segmented', role: 'group', 'aria-label': 'Show sentences' },
    Object.entries(counts).filter(([key, n]) => key === 'all' || n > 0).map(([key, n]) => el('button', {
      type: 'button',
      'aria-pressed': String(learn.reportFilter === key),
      text: `${key === 'all' ? 'All' : OUTCOMES[key][0]} ${n}`,
      onclick: () => {
        learn.reportFilter = key;
        renderReport();
      },
    })));
  const rows = report.sentences.filter((x) => learn.reportFilter === 'all' || x.outcome === learn.reportFilter).map(sentenceOutcomeRow);
  container.replaceChildren(el('article', { class: 'report', 'aria-label': `What PrimeForge read in ${report.title}` },
    el('header', { class: 'report-head' },
      el('h2', null, report.url ? el('a', { href: report.url, target: '_blank', rel: 'noopener', text: report.title }) : report.title),
      el('p', { class: 'note', text: [report.sourceName, report.license, `${report.strictness} reading`].filter(Boolean).join(' · ') }),
      el('div', { class: 'summary' },
        el('span', { class: 'good', text: `Used ${used} of ${plural(s.sentences, 'sentence')} (${pct(s.sentences ? used / s.sentences : 0)})` }),
        el('span', { text: `${plural(s.factsWritten, 'fact')} written` }),
        s.known ? el('span', { text: `${s.known} already known` }) : null,
        s.disputed ? el('span', { class: 'bad', text: `${s.disputed} sent to Review` }) : null)),
    filters,
    el('div', { class: 'card' }, rows.length ? rows : el('div', { class: 'row' }, el('span'), el('div', { class: 'meta', text: 'No sentences here.' })))));
}

function sentenceOutcomeRow(sentence) {
  const used = ['learned', 'known', 'disputed'].includes(sentence.outcome);
  return el('div', { class: 'row' },
    badge(OUTCOMES[sentence.outcome] || [sentence.outcome, '']),
    el('div', null,
      el('div', { class: 'said', text: sentence.text }),
      used && sentence.facts.length ? factCodes(sentence.facts) : null,
      choicesBlock(sentence.unclear),
      sentence.check && sentence.outcome !== 'learned' ? el('div', { class: 'meta' }, 'Memory: ', el('code', { text: reasoning(sentence.check) })) : null,
      sentence.reason ? el('div', { class: 'meta' }, sentence.explanation || sentence.reason, sentence.detail ? el('span', { class: 'tag', text: ` (${sentence.detail})` }) : null) : null,
      !used && sentence.facts.length ? el('details', { class: 'more' }, el('summary', { text: 'What it would have taken from it' }), factCodes(sentence.facts)) : null,
      sentence.outcome === 'not-understood'
        ? el('button', { type: 'button', class: 'link small', text: 'Try it in Scripts', onclick: () => tryInScripts(sentence.text, learn.report?.title) })
        : null));
}

async function loadDocuments() {
  const documents = await api('/api/library/documents');
  // After "Start over" the report on show is of a document memory no longer has
  if (learn.report && !documents.some((d) => d.id === learn.report.id)) {
    learn.report = null;
    renderReport();
  }
  $('#documents').replaceChildren(...(documents.length
    ? documents.map((d) => {
      const used = d.summary.learned + d.summary.known + d.summary.disputed;
      return el('li', null, el('button', {
        type: 'button',
        class: 'doc-link',
        onclick: async () => showReport(await api(`/api/library/documents/${encodeURIComponent(d.id)}`)),
      }, el('b', { text: d.title }), el('span', { class: 'note block', text: `${d.sourceName} · used ${used} of ${d.summary.sentences} · ${plural(d.summary.factsWritten, 'fact')}` })));
    })
    : [emptyItem('Nothing read yet. Pick a suggested article above.')]));
}

async function loadGaps() {
  const gaps = await api('/api/library/gaps');
  $('#gaps').replaceChildren(...(gaps.length ? gaps.slice(0, 12).map(gapItem) : [emptyItem('No gaps yet: they appear as PrimeForge reads.')]));
}

function gapItem(gap) {
  const label = gap.reason === 'unknown-verb' ? `Unknown verb “${gap.detail}”` : GAP_LABELS[gap.reason] || gap.reason;
  return el('li', { class: 'gap' },
    el('div', { class: 'gap-head' }, el('b', { text: label }), el('span', { class: 'count-badge', text: String(gap.count) })),
    el('div', { class: 'note', text: gap.explanation }),
    el('details', { class: 'more' },
      el('summary', { text: 'Examples' }),
      el('ul', null, gap.examples.map((x) => el('li', null, el('span', { text: x }), ' ',
        el('button', { type: 'button', class: 'link small', text: 'Try', onclick: () => tryInScripts(x) }))))),
    gap.reason === 'unknown-verb'
      ? el('button', { type: 'button', class: 'link small', text: `Write a molecule for “${gap.detail}”`, onclick: () => newMoleculeFor(gap.detail, gap.examples[0]) })
      : null);
}

function renderSourcesTable() {
  const head = el('thead', null, el('tr', null, ['Source', 'Kind', 'License', 'Witness', 'Reliability'].map((h) => el('th', { scope: 'col', text: h }))));
  const body = el('tbody', null, learn.sources.map((source) => {
    const input = el('input', { type: 'number', min: '0', max: '1', step: '0.05', value: String(source.reliability), 'aria-label': `Reliability of ${source.name}` });
    const set = el('button', {
      type: 'button',
      text: 'Set',
      onclick: async () => {
        const status = $('#sources-status');
        const reliability = Number(input.value);
        if (!(reliability >= 0 && reliability <= 1)) {
          status.textContent = 'Reliability is a number from 0 to 1.';
          return;
        }
        set.disabled = true;
        try {
          const result = await api(`/api/library/sources/${encodeURIComponent(source.id)}/reliability`, { method: 'POST', body: JSON.stringify({ reliability }) });
          status.textContent = `${source.name} is now trusted ${reliability}: ${plural(result.factsChanged, 'fact')} re-weighed.`;
          memoryChanged();
          await loadSources();
        } catch (error) {
          status.textContent = error.message;
        } finally {
          set.disabled = false;
        }
      },
    });
    return el('tr', null,
      el('td', null, source.url ? el('a', { href: source.url, target: '_blank', rel: 'noopener', text: source.name }) : source.name,
        source.vetting ? el('div', { class: 'note', text: source.vetting }) : null),
      el('td', { text: source.kind }),
      el('td', { text: source.license || '' }),
      el('td', { text: source.sameOriginAs ? `Shares ${source.sameOriginAs}'s` : 'Its own' }),
      el('td', null, el('div', { class: 'reliability' }, input, set)));
  }));
  $('#sources-table').replaceChildren(head, body);
}

// ----------------------------------------------------------------------------------------------------- review

const reviewerInput = $('#reviewer-name');
reviewerInput.value = reviewerName();
reviewerInput.addEventListener('input', () => localStorage.setItem('primeforge.reviewer', reviewerInput.value.trim()));

async function loadQueue() {
  learn.queue = await api('/api/review/queue');
  const count = learn.queue.length;
  $('#review-badge').textContent = String(count);
  $('#review-badge').hidden = count === 0;
  $('#queue-count').textContent = count ? `${count} open` : '';
  renderQueue();
}

function renderQueue() {
  $('#queue').replaceChildren(...(learn.queue.length
    ? learn.queue.map(queueItem)
    : [emptyItem('Nothing to review. A sentence lands here when a source says the opposite of what memory holds.')]));
}

function queueItem(item) {
  // Both read from the graph by the server: what this sentence added, and what memory held against it
  const facts = item.added;
  const opposed = item.held;
  const reviewable = (fact) => el('li', { class: 'queue-fact' }, factLine(fact), reviewButtons(fact.edgeId, () => loadQueue(), fact));
  return el('li', { class: 'panel-card queue-item' },
    el('div', { class: 'said', text: item.sentence }),
    el('div', { class: 'note', text: [item.sourceId, item.documentTitle].filter(Boolean).join(' · ') }),
    item.note ? el('div', { class: 'why' }, 'Memory said: ', el('code', { text: reasoning(item.note) })) : null,
    facts.length
      ? [el('h3', { text: 'What this sentence added' }), el('ul', { class: 'queue-facts' }, facts.map(reviewable))]
      : el('div', { class: 'meta', text: 'Its facts are no longer in memory.' }),
    opposed.length ? [el('h3', { text: 'What memory held' }), el('ul', { class: 'queue-facts' }, opposed.map(reviewable))] : null,
    el('div', { class: 'row-actions' }, el('button', {
      type: 'button',
      class: 'link small',
      text: 'Dismiss',
      onclick: async () => {
        await api(`/api/review/queue/${encodeURIComponent(item.id)}/dismiss`, { method: 'POST' });
        await loadQueue();
      },
    })));
}

$('#teach-form').addEventListener('submit', async (event) => {
  event.preventDefault();
  const text = $('#teach-text').value.trim();
  const status = $('#teach-status');
  if (!text) {
    $('#teach-text').focus();
    return;
  }
  status.textContent = 'Reading…';
  try {
    const turn = await api('/api/review/teach', { method: 'POST', body: JSON.stringify({ text, reviewer: reviewerName() || null }) });
    $('#teach-result').replaceChildren(forgeMessage(turn));
    $('#teach-text').value = '';
    status.textContent = `Stored as ${turn.sourceId}.`;
    memoryChanged();
  } catch (error) {
    status.textContent = error.message;
  }
});

async function loadMisreads() {
  const misreads = await api('/api/review/misreads');
  $('#misreads').replaceChildren(...(misreads.length
    ? misreads.map((m) => el('li', { class: 'panel-card' },
      el('code', { text: m.fact }),
      m.sentences.map((s) => el('div', null, el('q', { text: s }), ' ',
        el('button', { type: 'button', class: 'link small', text: 'Try it in Scripts', onclick: () => tryInScripts(s, m.documents[0]) }))),
      el('div', { class: 'note', text: [m.scripts.length ? `Script: ${m.scripts.join(', ')}` : null, m.documents.length ? `From ${m.documents.join(', ')}` : null, `Marked by ${m.reviewer}`, m.note].filter(Boolean).join(' · ') })))
    : [emptyItem('No misreads yet.')]));
}

// ---------------------------------------------------------------------------------------------------- scripts

async function loadScripts(force = false) {
  if (learn.scripts && !force) return;
  learn.scripts = await api('/api/scripts');
  const { references, moleculeFile, molecules, scripts } = learn.scripts;
  $('#mol-references').textContent = references.join(', ');
  $('#molecule-file').textContent = moleculeFile
    ? `Saved molecules are kept in ${moleculeFile} and loaded when PrimeForge starts.`
    : 'Saving to disk is off: saved molecules last until PrimeForge closes.';
  const custom = molecules.filter((m) => m.custom);
  const builtIn = molecules.filter((m) => !m.custom);
  $('#custom-molecules').replaceChildren(...(custom.length ? custom.map((m) => moleculeItem(m, true)) : [emptyItem('None yet. Write one above.')]));
  $('#builtin-molecules').replaceChildren(...builtIn.map((m) => moleculeItem(m, false)));
  $('#builtin-count').textContent = String(builtIn.length);
  $('#scripts-count').textContent = String(scripts.length);
  renderScriptsList();
  if (!document.querySelector('#mol-components .component')) resetMoleculeEditor();
}

function moleculeItem(molecule, custom) {
  return el('li', { class: 'molecule' },
    el('div', { class: 'gap-head' }, el('b', { text: molecule.name }), el('span', { class: 'note', text: molecule.verbs.join(', ') })),
    molecule.description ? el('div', { class: 'note', text: molecule.description }) : null,
    factCodes(molecule.components.map((c) => `${c.relation}: {${c.from}, ${c.to}}`)),
    el('div', { class: 'row-actions' },
      el('button', { type: 'button', class: 'link small', text: custom ? 'Edit' : 'Copy into the editor', onclick: () => editMolecule(molecule, !custom) }),
      custom ? el('button', {
        type: 'button',
        class: 'link small danger',
        text: 'Delete',
        onclick: async () => {
          if (!confirm(`Delete the molecule ${molecule.name}? The reader stops using it.`)) return;
          await api(`/api/scripts/molecules/${encodeURIComponent(molecule.name)}`, { method: 'DELETE' });
          await loadScripts(true);
        },
      }) : null));
}

function renderScriptsList() {
  if (!learn.scripts) return;
  const filter = $('#scripts-filter').value.trim().toLowerCase();
  const scripts = learn.scripts.scripts.filter((s) => !filter || `${s.scriptId} ${s.primeType} ${s.category} ${s.description}`.toLowerCase().includes(filter));
  $('#scripts-list').replaceChildren(...(scripts.length
    ? scripts.slice(0, 200).map((s) => el('li', { class: 'molecule' },
      el('div', { class: 'gap-head' }, el('b', { text: s.scriptId }), el('span', { class: 'rel', text: s.primeType }), el('span', { class: 'note', text: s.category })),
      el('div', { class: 'note', text: s.description }),
      s.examples.length ? el('details', { class: 'more' }, el('summary', { text: plural(s.examples.length, 'example') }),
        el('ul', null, s.examples.map((x) => el('li', null, el('q', { text: x.sentence }), ' → ', x.expect.map((line) => el('code', { text: line }))))))
        : null))
    : [emptyItem('No script matches.')]));
}
$('#scripts-filter').addEventListener('input', renderScriptsList);

// Try a sentence

const tryForm = $('#try-form');

tryForm.addEventListener('submit', async (event) => {
  event.preventDefault();
  const sentence = $('#try-text').value.trim();
  if (!sentence) {
    $('#try-text').focus();
    return;
  }
  try {
    const results = await api('/api/scripts/try', {
      method: 'POST',
      body: JSON.stringify({ sentence, topic: $('#try-topic').value.trim() || null, strictness: $('#try-strictness').value }),
    });
    $('#try-result').replaceChildren(el('div', { class: 'card' }, results.map(tryRow)));
  } catch (error) {
    $('#try-result').replaceChildren(el('p', { class: 'error-text', text: error.message }));
  }
});

function tryRow(result) {
  const facts = result.facts.filter((f) => !f.lexical);
  const lexical = result.facts.filter((f) => f.lexical);
  const skipped = result.reason === 'question' || result.reason === 'instruction';
  return el('div', { class: 'row' },
    badge(result.understood ? ['Would learn', 'good'] : skipped ? ['Skipped', ''] : ['Would not read', 'warn']),
    el('div', null,
      el('div', { class: 'said', text: result.text }),
      result.understood ? null : el('div', { class: 'meta' }, result.explanation || result.reason, result.detail ? el('span', { class: 'tag', text: ` (${result.detail})` }) : null),
      facts.length
        ? el('ul', { class: 'script-facts' }, facts.map((f) => el('li', null, el('code', { text: f.line }), el('span', { class: 'tag', text: [f.script, f.also].filter(Boolean).join(', ') }))))
        : el('div', { class: 'meta', text: 'No script produced a fact from it.' }),
      el('div', { class: 'meta', text: [`Verbs: ${[...new Set(result.verbs)].join(', ') || 'none'}`, result.pronouns?.length ? `Pronouns: ${result.pronouns.join(', ')}` : null].filter(Boolean).join(' · ') }),
      result.reason === 'unknown-verb'
        ? el('button', { type: 'button', class: 'link small', text: `Write a molecule for “${result.detail}”`, onclick: () => newMoleculeFor(result.detail, result.text) })
        : null,
      lexical.length ? el('details', { class: 'more' }, el('summary', { text: 'Word meanings from the lexicon' }), factCodes(lexical.map((f) => f.line))) : null,
      el('details', { class: 'more' }, el('summary', { text: 'How it was parsed' }), el('pre', { class: 'parse', text: result.syntaxTree }))));
}

function tryInScripts(text, topic) {
  showView('scripts');
  $('#try-text').value = text;
  $('#try-topic').value = topic || '';
  tryForm.requestSubmit();
  tryForm.scrollIntoView({ behavior: 'smooth', block: 'start' });
}

// The molecule editor

const moleculeForm = $('#molecule-form');
const lines = (text) => text.split('\n').map((l) => l.trim()).filter(Boolean);
const field = (row, name) => row.querySelector(`[data-field="${name}"]`).value.trim();

moleculeForm.append(el('datalist', { id: 'mol-refs' },
  ['subject', 'object', 'indirect_object', 'complement', 'story', '#', 'pobj:with'].map((value) => el('option', { value }))));

function removeButton() {
  return el('button', { type: 'button', class: 'remove', 'aria-label': 'Remove', title: 'Remove', text: '×', onclick: (event) => event.currentTarget.parentElement.remove() });
}

function componentRow(c = { relation: '', from: 'subject', to: 'object' }) {
  return el('div', { class: 'edit-row component' },
    el('input', { 'aria-label': 'Relation', placeholder: 'Relation, e.g. TOUCH', value: c.relation, 'data-field': 'relation', spellcheck: 'false' }),
    el('input', { 'aria-label': 'From', placeholder: 'from', value: c.from, 'data-field': 'from', list: 'mol-refs', spellcheck: 'false' }),
    el('input', { 'aria-label': 'To', placeholder: 'to', value: c.to, 'data-field': 'to', list: 'mol-refs', spellcheck: 'false' }),
    removeButton());
}

function exampleRow(x = { sentence: '', expect: [], reject: [] }) {
  return el('div', { class: 'edit-row example' },
    el('input', { 'aria-label': 'Example sentence', placeholder: 'Example sentence, e.g. Dogs lick hands.', value: x.sentence, 'data-field': 'sentence' }),
    el('textarea', { 'aria-label': 'Facts it must produce, one per line', placeholder: 'Must produce, one per line:\nTOUCH: {dog, hand}', rows: '2', 'data-field': 'expect', spellcheck: 'false' }, (x.expect || []).join('\n')),
    el('textarea', { 'aria-label': 'Facts it must not produce, one per line', placeholder: 'Must not produce (optional)', rows: '2', 'data-field': 'reject', spellcheck: 'false' }, (x.reject || []).join('\n')),
    removeButton());
}

function resetMoleculeEditor(molecule) {
  const m = molecule || { name: '', description: '', verbs: [], components: [], examples: [] };
  $('#mol-name').value = m.name;
  $('#mol-description').value = m.description || '';
  $('#mol-verbs').value = m.verbs.join(', ');
  $('#mol-components').replaceChildren(...(m.components.length ? m.components.map(componentRow) : [componentRow()]));
  $('#mol-examples').replaceChildren(...(m.examples.length ? m.examples.map(exampleRow) : [exampleRow()]));
  $('#molecule-result').replaceChildren();
  $('#molecule-status').textContent = '';
}

function readMolecule() {
  return {
    name: $('#mol-name').value.trim(),
    description: $('#mol-description').value.trim(),
    verbs: $('#mol-verbs').value.split(/[,\s]+/).map((v) => v.trim()).filter(Boolean),
    components: [...document.querySelectorAll('#mol-components .component')]
      .map((row) => ({ relation: field(row, 'relation'), from: field(row, 'from'), to: field(row, 'to') }))
      .filter((c) => c.relation),
    examples: [...document.querySelectorAll('#mol-examples .example')]
      .map((row) => ({ sentence: field(row, 'sentence'), expect: lines(field(row, 'expect')), reject: lines(field(row, 'reject')) }))
      .filter((x) => x.sentence),
  };
}

function editMolecule(molecule, copy) {
  resetMoleculeEditor({ ...molecule, name: copy ? '' : molecule.name });
  $('#molecule-status').textContent = copy ? `Copied from ${molecule.name}: give it a new name and its own verbs.` : '';
  moleculeForm.scrollIntoView({ behavior: 'smooth', block: 'start' });
  $(copy ? '#mol-name' : '#mol-verbs').focus({ preventScroll: true });
}

async function newMoleculeFor(verb, example) {
  showView('scripts');
  await loadScripts();
  resetMoleculeEditor({ name: verb.toUpperCase(), description: '', verbs: [verb], components: [], examples: example ? [{ sentence: example, expect: [], reject: [] }] : [] });
  moleculeForm.scrollIntoView({ behavior: 'smooth', block: 'start' });
  document.querySelector('#mol-components [data-field="relation"]').focus({ preventScroll: true });
}

$('#mol-add-component').addEventListener('click', () => $('#mol-components').append(componentRow()));
$('#mol-add-example').addEventListener('click', () => $('#mol-examples').append(exampleRow()));

moleculeForm.addEventListener('submit', async (event) => {
  event.preventDefault();
  const save = event.submitter?.value === 'save';
  const status = $('#molecule-status');
  status.textContent = 'Running its examples…';
  try {
    const result = await api('/api/scripts/molecules', { method: 'POST', body: JSON.stringify({ molecule: readMolecule(), save }) });
    renderMoleculeResult(result, save);
    if (result.saved) await loadScripts(true);
  } catch (error) {
    status.textContent = error.message;
  }
});

function renderMoleculeResult(result, save) {
  const rows = [];
  if (result.problems.length) {
    rows.push(el('div', { class: 'row' }, badge(['Fix first', 'bad']), el('ul', { class: 'problems' }, result.problems.map((p) => el('li', { text: p })))));
  }
  for (const x of result.examples) {
    rows.push(el('div', { class: 'row' },
      badge(x.passed ? ['Passes', 'good'] : ['Fails', 'bad']),
      el('div', null,
        el('div', { class: 'said', text: x.sentence }),
        x.missing.length ? el('div', { class: 'why' }, 'Missing: ', x.missing.map((m) => el('code', { text: m }))) : null,
        x.unwanted.length ? el('div', { class: 'why' }, 'Should not produce: ', x.unwanted.map((m) => el('code', { text: m }))) : null,
        el('details', { class: 'more', open: !x.passed }, el('summary', { text: `Everything it produced (${x.produced.length})` }), factCodes(x.produced)))));
  }
  if (result.sharedVerbs.length) {
    rows.push(el('div', { class: 'row' }, badge(['Note', 'warn']),
      el('div', { class: 'meta', text: `Another molecule also defines ${result.sharedVerbs.join(', ')}. Both will apply.` })));
  }
  $('#molecule-status').textContent = result.saved
    ? 'Saved. The reader uses it from now on.'
    : result.valid ? (save ? 'Not saved.' : 'Every example passes. Use Test and save to keep it.') : 'Not saved: see below.';
  $('#molecule-result').replaceChildren(rows.length ? el('div', { class: 'card' }, rows) : '');
}

// ------------------------------------------------------------------------------------------------------ start

loadQueue().catch(() => {});
showView(location.hash.slice(1) || 'chat', { scroll: false });
window.addEventListener('hashchange', () => showView(location.hash.slice(1) || 'chat'));
