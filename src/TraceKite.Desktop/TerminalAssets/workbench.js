'use strict';

const bridge = window.chrome.webview;
const el = id => document.getElementById(id);
const value = id => el(id).value;
const text = (id, content) => { el(id).textContent = content ?? ''; };
const show = (id, visible) => { el(id).hidden = !visible; };
const disable = (id, disabled) => { el(id).disabled = Boolean(disabled); };
const listen = (id, event, handler) => el(id).addEventListener(event, handler);
const send = (op, fields = {}) => bridge.postMessage({ op, ...fields });
const label = (...parts) => parts.filter(Boolean).join(' · ');

let view = 'terminal';
let state = {};
let catalog = { topics: [], entries: [], workflows: [] };
let command = null;
let staged = null;
let record = null;
let fileBusy = false;
let modelBusy = false;
let capture = null;
let captureTimer = 0;
let listsKey = '';
let catalogTimer = 0;
let lastRecordId = '';
let updateState = null;
let appVersion = '';
let lastFileState = '';
let lastModelStatus = '';
let modelSource = null;
const terminal = window.createGaiaTerminal(el('terminal'), send);

function node(tag, content, className) {
  const element = document.createElement(tag);
  if (content != null) element.textContent = content;
  if (className) element.className = className;
  return element;
}

function row(title, subtitle, selected, action, disabled = false) {
  const button = node('button', null, 'row');
  button.type = 'button';
  button.setAttribute('aria-pressed', String(Boolean(selected)));
  button.disabled = disabled;
  button.append(node('span', title), node('small', subtitle));
  button.addEventListener('click', action);
  return button;
}

function go(next) {
  const navigation = [...document.querySelectorAll('.rail [data-nav]')];
  const item = navigation.find(button => button.dataset.nav === next);
  if (!item) return;
  const changed = next !== view;
  view = next;
  document.querySelectorAll('[data-view]').forEach(section => { section.hidden = section.dataset.view !== next; });
  navigation.forEach(button => {
    if (button === item) button.setAttribute('aria-current', 'page');
    else button.removeAttribute('aria-current');
  });
  text('crumb', item.lastChild.textContent);
  if (changed) document.querySelector('main').scrollTop = 0;
  terminal.configure(state.canSendTerminalInput && view === 'terminal', state.expertPasswordPending);
  if (next === 'terminal') requestAnimationFrame(() => {
    terminal.resize();
    if (state.hasOpenSession && !staged) terminal.focus();
  });
}

document.addEventListener('click', event => {
  const navigation = event.target.closest('[data-nav]');
  if (navigation) { go(navigation.dataset.nav); return; }
  const operation = event.target.closest('[data-op]');
  if (operation && !operation.disabled) send(operation.dataset.op);
});

const profileIds = { name: 'profile-name', host: 'profile-host', port: 'profile-port',
  username: 'profile-user', publicKey: 'profile-key', auth: 'profile-auth' };
function renderEditor(editor) {
  for (const [field, id] of Object.entries(profileIds)) el(id).value = editor[field] || '';
  el('ssh-secret').value = '';
  secretLabel();
}
function secretLabel() {
  text('ssh-secret-label', t(value('profile-auth') === 'Password' ? 'SSH parolası' : 'Anahtar parolası (varsa)'));
}
listen('profile-auth', 'change', secretLabel);
listen('profile-form', 'submit', event => {
  event.preventDefault();
  send('profile.save', Object.fromEntries(Object.entries(profileIds).map(([field, id]) => [field, value(id)])));
});
listen('connect-form', 'submit', event => {
  event.preventDefault();
  if (el('connect').disabled) return;
  send('session.connect', { secret: value('ssh-secret') });
  el('ssh-secret').value = '';
});

function renderLists() {
  const signature = JSON.stringify([state.profiles, state.selected, state.canEditProfile, state.history,
    state.release, state.build, state.kernel, state.edition, state.records, record?.id]);
  if (signature === listsKey) return;
  listsKey = signature;
  const profiles = state.profiles ?? [];
  el('profile-list').replaceChildren(...profiles.map(item => row(item.name, label(item.host, item.port),
    item.id === state.selected, () => send('profile.select', { id: item.id }), !state.canEditProfile)));
  if (profiles.length === 0) el('profile-list').append(node('p', t('Bağlanmak için bir cihaz profili ekle.')));
  el('version-result').replaceChildren(...[
    ['Sürüm', state.release], ['Build', state.build], ['Kernel', state.kernel], ['Mimari', state.edition]
  ].map(([name, detail]) => {
    const cell = node('div');
    cell.append(node('small', t(name)), node('b', detail ?? '—'));
    return cell;
  }));
  el('run-history').replaceChildren(...(state.history ?? []).map(item => node('p', label(item.time, t(item.source), t(item.status), item.release))));
  const records = state.records ?? [];
  el('record-list').replaceChildren(...records.map(item => row(item.command, label(item.device, t(item.status), item.time), item.id === record?.id,
    () => send('record.read', { id: item.id }))));
  if (!records.length) el('record-list').append(node('p', t('Çalıştırılan komutlar burada görünür.')));
  disable('save-records', records.length === 0);
}

function renderState(next) {
  const previous = state;
  state = next;
  text('status', t(state.notice));
  text('rail-device', state.host ? state.activeDevice : t(state.activeDevice));
  text('rail-host', state.host ?? t(state.sessionStatus));
  text('live-mode', state.hasOpenSession ? (state.inExpert ? 'Expert' : 'Clish') : t('Çevrimdışı'));
  text('prompt-state', t(state.expertPasswordPending ? 'Expert parola istemi' : state.sessionStatus));
  text('terminal-context', state.host ? label(state.activeDevice, state.host) : t('Cihazın canlı CLI oturumu ve komut çıktıları.'));
  text('terminal-hint', t(state.expertPasswordPending ? 'Expert parolasını terminale yaz ve Enter’a bas.' : 'Enter gönderir · Ctrl+C durdurur'));
  ['rail-dot', 'header-dot'].forEach(id => el(id).classList.toggle('live', Boolean(state.hasOpenSession)));
  show('disconnect', state.hasOpenSession);
  disable('disconnect', !state.canDisconnect);
  show('expert', state.hasOpenSession && !state.inExpert);
  show('clish', state.inExpert);
  show('cancel-query', state.canCancel);
  disable('expert', !state.canEnterExpert);
  disable('clish', !state.canReturnClish);
  show('terminal-empty', !state.hasTerminalTranscript && !state.hasOpenSession);
  for (const id of ['terminal-clear', 'terminal-copy', 'terminal-save', 'terminal-review']) disable(id, !state.hasTerminalTranscript);
  disable('profile-fields', !state.canEditProfile);
  disable('new-profile', !state.canEditProfile);
  disable('run-sample', state.isBusy);
  disable('run-live', !state.canRunSsh);
  disable('ssh-secret', !state.canConnect);
  disable('connect', !state.canConnect);
  show('last-record', Boolean(lastRecordId));
  terminal.configure(state.canSendTerminalInput && view === 'terminal', state.expertPasswordPending);
  if (state.expertPasswordPending && !previous.expertPasswordPending && view === 'terminal') terminal.focus();
  if (previous.hasOpenSession && !state.hasOpenSession) {
    el('transfer-secret').value = '';
    el('transfer-user').value = '';
  }
  text('transfer-device', t(state.transferDevice));
  renderLists();
  triage.onState(previous, state);
  updateFileActions();
  updateCatalogActions();
  updateStaged();
  renderUpdates();
}

function renderUpdates() {
  const locked = state.hasOpenSession || state.isBusy || fileBusy || modelBusy;
  show('update-lock', locked);
  const disabled = !updateState || updateState.busy || locked;
  disable('update-install', disabled);
  disable('update-checksum', !updateState || updateState.busy);
  disable('update-restart', disabled);
  disable('update-rollback', disabled);
  disable('guide-import', !updateState || updateState.busy);
  if (!updateState) return;
  text('update-root', updateState.root);
  text('update-version', label(updateState.running && t('Çalışan sürüm') + ' ' + updateState.running,
    updateState.restartPending && (updateState.selected ? t('Yeniden başlatmada') + ' ' + updateState.selected : t('Yeniden başlatma gerekiyor'))));
  text('update-package', updateState.file && label(t('Seçilen paket'), updateState.file));
  show('update-package', Boolean(updateState.file));
  text('update-notice', t(updateState.notice));
  show('update-notice', Boolean(updateState.notice));
  text('guide-revision', label(t('Revizyon') + ' ' + updateState.guideRevision, countLabel(updateState.guideCount, 'vaka', 'case')));
  show('update-restart', updateState.restartPending);
  show('update-rollback', updateState.canRollback);
}

listen('update-form', 'submit', event => {
  event.preventDefault();
  if (!el('update-install').disabled) send('updates.install', { hash: value('update-hash').trim() });
});
listen('ui-language', 'change', () => send('language.set', { language: value('ui-language') }));

listen('terminal-copy', 'click', terminal.copy);
listen('terminal-clear', 'click', terminal.clear);
listen('last-record', 'click', () => {
  go('records');
  send('record.read', { id: lastRecordId });
});

function renderCatalog(data) {
  catalog = data;
  el('catalog-topic').replaceChildren(...data.topics.map((topic, index) => new Option(t(topic.name), index)));
  triage.loadWorkflows(data.workflows);
  filterCatalog();
}

function filterCatalog() {
  const shell = value('catalog-shell');
  const search = value('catalog-search').trim().toLocaleLowerCase('tr');
  const categories = catalog.topics[Number(value('catalog-topic'))]?.categories ?? [];
  const matching = catalog.entries.filter(item =>
    (!shell || (item.shell ?? 'reference') === shell) &&
    (categories.length === 0 || categories.includes(item.category)) &&
    (!search || [item.title, item.purpose, item.command, item.category].some(part => part?.toLocaleLowerCase('tr').includes(search))));
  if (!matching.some(item => item.id === command?.id)) {
    command = matching[0] ?? null;
    show('catalog-output', false);
  }
  text('catalog-count', countLabel(matching.length, 'kayıt', 'entry', 'entries'));
  el('catalog-list').replaceChildren(...matching.map(item => row(item.title, label(item.category, item.mode), item.id === command?.id,
    () => { command = item; show('catalog-output', false); filterCatalog(); })));
  renderCommand();
}

function openCatalogEntry(entry) {
  command = entry;
  el('catalog-topic').selectedIndex = Math.max(0, catalog.topics.findIndex((topic, index) => index > 0 && topic.categories.includes(entry.category)));
  el('catalog-shell').selectedIndex = 0;
  el('catalog-search').value = '';
  el('catalog-tools').open = true;
  show('catalog-output', false);
  filterCatalog();
  const detail = el('catalog-detail');
  detail.tabIndex = -1;
  detail.focus();
}

function renderCommand() {
  const pane = el('catalog-detail');
  pane.replaceChildren();
  if (command) {
    pane.append(node('h2', command.title), node('p', t(command.mode), 'tag'), node('p', command.purpose));
    if (appLanguage === 'en') pane.append(node('small', t('İçerik kaynak dilinde')));
    if (command.command) pane.append(node('code', command.command, 'command-text'));
    if (command.related?.length) {
      const related = node('div', null, 'actions related-commands');
      related.append(node('small', t('İlgili kontroller')));
      for (const query of command.related) {
        const match = catalog.entries.find(item => item.command === query && item.id !== command.id);
        if (!match) continue;
        const link = node('button', query, 'quiet mono');
        link.type = 'button';
        link.addEventListener('click', () => openCatalogEntry(match));
        related.append(link);
      }
      pane.append(related);
    }
  } else pane.append(node('h2', t('Eşleşen komut yok')));
  updateCatalogActions();
}
function updateCatalogActions() {
  show('catalog-actions', Boolean(command));
  disable('catalog-run', !command?.run || !state.canRunSsh || (!state.hasOpenSession && !command?.runWithoutSession));
  text('catalog-run', t(command?.shell === 'Expert' && state.hasOpenSession && !state.inExpert ? 'Expert’e Geç' : 'Çalıştır'));
  disable('catalog-stage', !command?.prepare);
  disable('catalog-source', !command?.source);
}
for (const id of ['catalog-shell', 'catalog-topic']) listen(id, 'change', filterCatalog);
listen('catalog-search', 'input', () => { clearTimeout(catalogTimer); catalogTimer = setTimeout(filterCatalog, 130); });
listen('catalog-run', 'click', () => command && send('catalog.run', { id: command.id }));
listen('catalog-source', 'click', () => command && send('catalog.source', { id: command.id }));
listen('catalog-stage', 'click', () => command && stage(command.command, command));

function stage(textToRun, entry = null) {
  staged = { id: entry?.id ?? '', shell: entry?.shell, manual: entry?.manual };
  el('staged-command').value = textToRun;
  show('staged', true);
  go('terminal');
  updateStaged();
  el('staged-command').focus();
}
function updateStaged() {
  if (!staged) return;
  const active = state.inExpert ? 'Expert' : 'Clish';
  const mismatch = staged.shell && staged.shell !== active;
  const placeholder = staged.manual && /<(arayuz|hedef|sar_dosyasi|dizin)>/i.test(value('staged-command'));
  text('staged-mode', mismatch ? staged.shell + t(' kabuğu gerekiyor. Üst şeritten kabuğu değiştir.') :
    placeholder ? t('Komut taslağındaki yer tutucuları doldur.') : '');
  disable('staged-run', mismatch || placeholder || !state.canRunTransferredCommand || !value('staged-command').trim());
}
function closeStage() {
  staged = null;
  el('staged-command').value = '';
  show('staged', false);
  if (view === 'terminal' && state.hasOpenSession) terminal.focus();
}
listen('staged-close', 'click', closeStage);
listen('staged-command', 'input', updateStaged);
listen('staged', 'submit', event => {
  event.preventDefault();
  if (staged && !el('staged-run').disabled) send('terminal.run', { id: staged.id, text: value('staged-command') });
});

function renderRecord(data) {
  record = data;
  text('record-title', data.command);
  text('record-status', label(t(data.status), data.time));
  text('record-output', data.output);
  show('record-actions', true);
  renderLists();
}
listen('record-copy', 'click', () => record && send('clipboard.copy', { text: (window.getSelection()?.toString() || record.output).slice(0, 262144) }));
listen('record-save', 'click', () => record && send('record.save', { id: record.id }));
listen('record-review', 'click', () => record && send('record.review', {
  id: record.id, selection: (window.getSelection()?.toString() ?? '').slice(0, 23500)
}));
listen('record-stage', 'click', () => record && stage(record.command));

function updateFileActions() {
  const enabled = state.canTransferFiles && !fileBusy && value('file-path').trim().length > 0;
  document.querySelectorAll('[data-file]').forEach(button => { button.disabled = !enabled; });
  for (const id of ['capture-local', 'file-path', 'file-protocol', 'transfer-user', 'transfer-auth', 'transfer-secret'])
    disable(id, fileBusy);
  show('file-cancel', fileBusy);
}
listen('file-path', 'input', updateFileActions);
listen('capture-local', 'click', () => send('capture.local'));
document.querySelectorAll('[data-file]').forEach(button => button.addEventListener('click', () => {
  send(button.dataset.file, {
    path: value('file-path'), protocol: value('file-protocol'), user: value('transfer-user'),
    auth: value('transfer-auth'), secret: value('transfer-secret')
  });
  el('transfer-secret').value = '';
}));
function renderCapture(data, clearDetails = true) {
  capture = data;
  text('capture-name', label(data.name, data.format, data.hasMore && t('İlk 50.000 paket')));
  text('packet-page', label(countLabel(data.count, 'paket', 'packet'), (data.page + 1) + ' / ' + data.pages));
  disable('packet-filter', false);
  disable('packet-prev', data.page <= 0);
  disable('packet-next', data.page + 1 >= data.pages);
  if (value('packet-filter') !== data.filter) el('packet-filter').value = data.filter;
  if (clearDetails) text('packet-detail', '');
  el('packet-rows').replaceChildren(...data.packets.map(packet => {
    const tr = node('tr');
    const button = node('button', String(packet.number));
    button.setAttribute('aria-label', appLanguage === 'en' ? 'Packet ' + packet.number + ' details' : 'Paket ' + packet.number + ' ayrıntıları');
    button.addEventListener('click', () => send('capture.read', { number: packet.number }));
    const first = node('td');
    first.append(button);
    tr.append(first, ...[packet.time, packet.source, packet.destination, packet.protocol, packet.originalLength, packet.info].map(value => node('td', value)));
    return tr;
  }));
}
function findPackets(page) { if (capture) send('capture.find', { filter: value('packet-filter'), page }); }
listen('packet-filter', 'input', () => { clearTimeout(captureTimer); captureTimer = setTimeout(() => findPackets(0), 170); });
listen('packet-prev', 'click', () => findPackets(capture.page - 1));
listen('packet-next', 'click', () => findPackets(capture.page + 1));

function modelPreset(address) {
  el('model-endpoint').value = address;
  el('model-key').value = '';
}
listen('ollama', 'click', () => modelPreset('http://127.0.0.1:11434/v1/chat/completions'));
listen('openai', 'click', () => modelPreset('https://api.openai.com/v1/chat/completions'));
listen('model-endpoint', 'input', () => { el('model-key').value = ''; });
listen('model-form', 'submit', event => {
  event.preventDefault();
  if (modelBusy) return;
  send('model.send', { endpoint: value('model-endpoint'), model: value('model-name'), key: value('model-key'),
    question: value('model-question'), context: value('model-context') });
  el('model-key').value = '';
});
function renderModel(data) {
  modelBusy = data.busy;
  show('model-cancel', modelBusy);
  for (const id of ['model-send', 'model-endpoint', 'model-name', 'model-key', 'model-question', 'model-context', 'ollama', 'openai', 'model-last-status'])
    disable(id, modelBusy);
  lastModelStatus = data.text;
  text('model-status', t(lastModelStatus));
  text('model-answer', data.answer);
  renderUpdates();
}

function renderLanguage(language) {
  setLanguage(language);
  listsKey = '';
  secretLabel();
  [...el('catalog-topic').options].forEach((option, index) => { option.text = t(catalog.topics[index].name); });
  filterCatalog();
  triage.languageChanged();
  renderState(state);
  text('crumb', document.querySelector('.rail [aria-current="page"]').lastChild.textContent);
  if (appVersion) text('app-version', t('Sürüm') + ' ' + appVersion);
  if (record) text('record-status', label(t(record.status), record.time));
  if (capture) renderCapture(capture, false);
  text('file-state', t(lastFileState));
  text('model-status', t(lastModelStatus));
  if (modelSource) text('model-source', label(t(modelSource.source), modelSource.excerpt && t('kesit')));
}

bridge.addEventListener('message', ({ data }) => {
  switch (data.kind) {
    case 'state': renderState(data.value); break;
    case 'editor': renderEditor(data.value); break;
    case 'catalog': renderCatalog(data.value); break;
    case 'version':
      appVersion = data.value;
      text('app-version', t('Sürüm') + ' ' + appVersion);
      break;
    case 'language': renderLanguage(data.value); break;
    case 'navigate': go(data.value); break;
    case 'terminalOpened':
      lastRecordId = '';
      closeStage();
      el('file-path').value = '';
      el('transfer-secret').value = '';
      el('transfer-user').value = '';
      terminal.reset(data.value);
      go(triage.connected() ? 'catalog' : 'terminal');
      break;
    case 'output': terminal.write(data.value); break;
    case 'paste': terminal.paste(data.value); break;
    case 'stagedDone':
      lastRecordId = data.value;
      show('last-record', true);
      closeStage();
      break;
    case 'record': renderRecord(data.value); break;
    case 'catalogResult':
      if (command?.id === data.value.entry) {
        text('catalog-output', data.value.result.output || t(data.value.result.status));
        show('catalog-output', true);
      }
      break;
    case 'triageResult': triage.accept(data.value); break;
    case 'community': triage.loadCases(data.value); break;
    case 'updateChecksum': el('update-hash').value = data.value; break;
    case 'updateState': updateState = data.value; renderUpdates(); break;
    case 'fileState':
      fileBusy = data.value.busy;
      lastFileState = data.value.text;
      text('file-state', t(lastFileState));
      updateFileActions();
      renderUpdates();
      break;
    case 'capture': renderCapture(data.value); break;
    case 'packet': text('packet-detail', data.value); break;
    case 'review':
      go('model');
      if (modelBusy) break;
      el('model-context').value = data.value.text;
      modelSource = data.value;
      text('model-source', label(t(modelSource.source), modelSource.excerpt && t('kesit')));
      el('model-question').focus();
      break;
    case 'model': renderModel(data.value); break;
  }
});
triage.bind();
send('ready');
