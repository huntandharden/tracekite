'use strict';

const triage = (() => {
  let workflows = [];
  let flow = null;
  let step = null;
  let result = null;
  let baseline = null;
  let comparison = '';
  let history = [];
  let conclusion = null;
  let manual = false;
  let pending = '';
  let error = '';
  let sequence = 0;
  let returnAfterConnection = false;
  let flowListKey = '';
  let cases = [];
  let indexedWorkflows = [];
  let filtering = false;
  const openGroups = new Map();
  const groups = [
    ['Ağ ve yönlendirme', ['Ağ ve yönlendirme', 'Paket yakalama ve debug']],
    ['Portlar, VLAN ve kuyruklar', ['Fiziksel ağ ve NIC']],
    ['CPU ve performans', ['Performans ve QoS']],
    ['Firewall, oturum ve NAT', ['Firewall, bağlantı ve NAT']],
    ['Küme ve VPN', ['ClusterXL ve HA', 'VPN']],
    ['Blade ve inceleme', ['Blade ve kimlik']],
    ['Sistem, log ve yedek', ['Sistem ve donanım', 'Yönetim ve günlükler', 'Yedek, destek ve lisans']]
  ];

  function reset() {
    step = flow?.steps[0] ?? null;
    result = null;
    baseline = null;
    comparison = '';
    history = [];
    conclusion = null;
    manual = false;
    pending = '';
    error = '';
    el('triage-evidence').open = false;
    el('triage-baseline').open = false;
    render();
  }

  function select(next) {
    if (pending || flow?.id === next.id) return;
    flow = next;
    el('catalog-topic').selectedIndex = Math.max(0, catalog.topics.findIndex(topic => topic.name === flow.topic));
    el('catalog-search').value = '';
    el('catalog-shell').selectedIndex = 0;
    el('catalog-tools').open = false;
    renderReferences();
    renderCases();
    show('catalog-output', false);
    filterCatalog();
    reset();
  }

  function loadWorkflows(data) {
    workflows = data ?? [];
    indexWorkflows();
    render();
  }

  function loadCases(data) {
    cases = data?.cases ?? [];
    indexWorkflows();
    render();
    renderCases();
  }

  function normalize(value) {
    return value.toLocaleLowerCase('tr').replaceAll('ı', 'i').normalize('NFD')
      .replace(/\p{M}/gu, '').replace(/[^\p{L}\p{N}]+/gu, ' ').trim();
  }

  function flowWords(item) { return appLanguage === 'en' && item ? englishTriage[item.id] : null; }
  function stepWords(current) { return flowWords(flow)?.[2][current.id]; }
  function outcomeWords(current, outcome) {
    return stepWords(current)?.[2][current.outcomes.indexOf(outcome)] ?? [outcome.label, outcome.conclusion];
  }

  function indexWorkflows() {
    indexedWorkflows = workflows.map(item => {
      const related = (item.references ?? []).map(id => catalog.entries.find(entry => entry.id === id)?.title);
      const examples = cases.filter(example => example.workflow === item.id).map(example => example.title);
      const steps = item.steps.flatMap(step => [step.title, step.instruction]);
      const translated = englishTriage[item.id];
      const english = translated ? [translated[0], translated[1], ...Object.values(translated[2]).flatMap(step => step.slice(0, 2))] : [];
      return { item, terms: normalize([item.title, item.topic, t(item.topic), item.description, ...steps, ...related, ...examples, ...english].join(' ')),
        caseCount: examples.length };
    });
    flowListKey = '';
  }

  function renderReferences() {
    const related = (flow?.references ?? []).map(id => catalog.entries.find(entry => entry.id === id)).filter(Boolean);
    show('triage-references', related.length > 0);
    el('triage-references').open = false;
    el('triage-reference-list').replaceChildren(...related.map(entry => {
      const button = node('button', entry.title, 'quiet');
      button.type = 'button';
      button.addEventListener('click', () => openCatalogEntry(entry));
      return button;
    }));
  }

  function renderList() {
    const search = normalize(value('triage-search'));
    const listKey = [search, Boolean(pending)].join('|');
    if (listKey !== flowListKey) {
      flowListKey = listKey;
      if (!filtering) {
        for (const group of el('triage-flows').children) {
          if (group.dataset.group) openGroups.set(group.dataset.group, group.open);
        }
      }
      filtering = search.length > 0;
      const words = search.split(' ').filter(Boolean);
      const matches = indexedWorkflows.filter(candidate => words.every(word => candidate.terms.includes(word)));
      const assigned = new Set(groups.flatMap(([, topics]) => topics));
      const sections = [...groups, ['Diğer belirtiler', [...new Set(workflows.map(item => item.topic))].filter(topic => !assigned.has(topic))]];
      const count = countLabel(workflows.length, 'belirti', 'symptom');
      text('triage-count', filtering ? label(countLabel(matches.length, 'eşleşme', 'match', 'matches'), count) : count);
      el('triage-flows').replaceChildren(...sections.flatMap(([title, topics], index) => {
        const rows = matches.filter(candidate => topics.includes(candidate.item.topic)).map(({ item, caseCount }) => {
          const button = row(flowWords(item)?.[0] ?? item.title, caseCount ? countLabel(caseCount, 'benzer vaka', 'similar case') : null,
            flow?.id === item.id, () => select(item), Boolean(pending));
          button.dataset.workflow = item.id;
          return button;
        });
        if (!rows.length) return [];
        const group = node('details', null, 'triage-group');
        group.dataset.group = title;
        group.open = filtering || (openGroups.get(title) ?? (index === 0 || rows.some(button => button.dataset.workflow === flow?.id)));
        const summary = node('summary', t(title));
        summary.append(node('small', String(rows.length)));
        const list = node('div', null, 'scroll-list');
        list.append(...rows);
        group.append(summary, list);
        return [group];
      }));
      if (filtering && matches.length === 0)
        el('triage-flows').append(node('p', t('Eşleşme bulunamadı. Cihaz belirtisi veya kısa bir terimle ara.')));
    }
    for (const button of el('triage-flows').querySelectorAll('[data-workflow]'))
      button.setAttribute('aria-pressed', String(button.dataset.workflow === flow?.id));
  }

  function renderCases(keepOpen = false) {
    const matches = cases.filter(item => item.workflow === flow?.id);
    show('triage-community', matches.length > 0);
    if (!keepOpen) el('triage-community').open = false;
    text('triage-community-title', t('Benzer vakalar') + ' (' + matches.length + ')');
    el('triage-cases').replaceChildren(...matches.map(item => {
      const card = node('details', null, 'triage-case');
      card.dataset.case = item.id;
      const source = node('button', t('CheckMates’te Aç'), 'quiet');
      source.type = 'button';
      source.addEventListener('click', () => send('community.open', { id: item.id }));
      const [title, symptom, check, outcome] = appLanguage === 'en' && englishCase(item) || [item.title, item.symptom, item.check, item.outcome];
      card.append(node('summary', title), node('p', symptom),
        node('p', label(t('İlk kontrol'), check)), node('p', label(t('Vakada'), outcome)), source);
      return card;
    }));
  }

  function checkEntry() {
    return step?.entryId ? catalog.entries.find(entry => entry.id === step.entryId) : null;
  }

  function render() {
    renderList();
    const localized = flowWords(flow);
    text('triage-title', localized?.[0] ?? flow?.title ?? t('Bir belirti seç'));
    text('triage-description', localized?.[1] ?? flow?.description ?? t('Seçtiğin belirti için ilk kontrol burada açılır.'));
    text('triage-device', state.hasOpenSession ? state.activeDevice : t('Çevrimdışı'));
    show('triage-current', Boolean(flow));
    show('triage-back', Boolean(flow));
    if (!flow) return;

    const query = checkEntry();
    const needExpert = query?.shell === 'Expert' && !state.inExpert;
    const hasOutput = result?.status === 'Çıktı alındı';
    const needsSample = hasOutput && step.compareSamples && !baseline;
    const displayedStep = stepWords(step);
    text('triage-step-title', conclusion ? t('Sonraki işlem') : label(t('Kontrol') + ' ' + (history.length + 1), displayedStep?.[0] ?? step.title));
    text('triage-instruction', conclusion ? outcomeWords(step, conclusion)[1] : displayedStep?.[1] ?? step.instruction);
    show('triage-run', !conclusion && Boolean(query) && state.hasOpenSession);
    show('triage-connect', !conclusion && Boolean(query) && !state.hasOpenSession);
    show('triage-manual', !conclusion && Boolean(query) && !hasOutput && !pending && !manual);
    show('triage-cancel', Boolean(pending));
    disable('triage-run', Boolean(pending) || !state.canRunSsh || needExpert && !state.canEnterExpert);
    text('triage-run', t(needExpert ? 'Expert’e Geç' : needsSample ? 'İkinci Örneği Al' : result ? 'Kontrolü Tekrarla' : 'Kontrolü Çalıştır'));
    text('triage-hint', t(conclusion ? '' : pending ? 'Kontrol çalışıyor…' : error ||
      (manual ? 'Kendi ölçümünü değerlendir.' : !query ? 'Gözlemine uyan bulguyu seç.' :
        !state.hasOpenSession ? 'Cihaza bağlanabilir veya kendi ölçümünle ilerleyebilirsin.' :
          needExpert ? 'Bu kontrol için Expert oturumunu aç, ardından incelemeye dön.' :
            !state.canRunSsh ? 'Terminal isteminin hazır olmasını bekle.' :
              needsSample ? 'Kontrol aralığı sonunda ikinci örneği al ve sayaç farkına bak.' : '')));

    show('triage-evidence', !conclusion && Boolean(result));
    if (result) {
      text('triage-evidence-title', label(t(result.status), result.time));
      text('triage-output', result.output || t(result.status));
    }
    show('triage-baseline', !conclusion && Boolean(baseline));
    if (baseline) {
      text('triage-baseline-title', label(t('İlk örnek'), baseline.time));
      text('triage-baseline-output', baseline.output);
    }
    show('triage-comparison', !conclusion && Boolean(comparison));
    text('triage-delta', t(comparison));
    const canDecide = !conclusion && !pending && (!query || (hasOutput && !needsSample) || manual);
    show('triage-observations', canDecide);
    text('triage-observations-title', t(!query || manual ? 'Ne gözlemledin?' : 'Çıktıda ne gördün?'));
    const outcomesKey = [appLanguage, flow.id, step.id].join('/');
    if (!canDecide) el('triage-outcomes').replaceChildren();
    else if (el('triage-outcomes').dataset.key !== outcomesKey || !el('triage-outcomes').childElementCount) {
      el('triage-outcomes').dataset.key = outcomesKey;
      el('triage-outcomes').replaceChildren(...step.outcomes.map(outcome => {
        const button = node('button', outcomeWords(step, outcome)[0]);
        button.type = 'button';
        button.addEventListener('click', () => decide(outcome));
        return button;
      }));
    }

    show('triage-notes', history.length > 0);
    el('triage-history').replaceChildren(...history.map(item => node('li', finding(item))));
    show('triage-undo', history.length > 0 && !pending);
    show('triage-reset', !!(history.length || result || manual) && !pending);
    show('triage-copy', history.length > 0 && !pending);
  }

  function finding(item) {
    return label(stepWords(item.step)?.[0] ?? item.step.title, outcomeWords(item.step, item.choice)[0],
      item.manual ? t('Kullanıcı gözlemi') : item.result?.time);
  }

  function decide(outcome) {
    history.push({ step, result, baseline, comparison, manual, choice: outcome });
    if (outcome.nextStep) {
      step = flow.steps.find(candidate => candidate.id === outcome.nextStep);
      result = null;
      baseline = null;
      comparison = '';
      manual = false;
      error = '';
      el('triage-evidence').open = false;
      el('triage-baseline').open = false;
    } else conclusion = outcome;
    render();
    el('triage-step-title').tabIndex = -1;
    el('triage-step-title').focus();
  }

  function onState(previous, current) {
    if (flow && previous.selected && current.selected && previous.selected !== current.selected)
      reset();
    else render();
  }

  function connected() {
    const shouldReturn = Boolean(flow && returnAfterConnection);
    returnAfterConnection = false;
    if (flow && (history.length || result || pending)) reset();
    return shouldReturn;
  }

  function accept(message) {
    if (!pending || message.request !== pending) return;
    pending = '';
    result = message.result ?? null;
    comparison = message.comparison ?? '';
    error = message.error ?? (result?.status === 'Çıktı alındı' ? '' : 'Bu kontrolden doğrulanabilir çıktı alınmadı.');
    el('triage-evidence').open = Boolean(result);
    el('triage-baseline').open = Boolean(baseline) && !comparison;
    render();
  }

  function bind() {
    listen('triage-search', 'input', renderList);
    listen('triage-run', 'click', () => {
      const query = checkEntry();
      if (!query || !state.hasOpenSession || !state.canRunSsh || pending) return;
      if (query.shell === 'Expert' && !state.inExpert) {
        go('terminal');
        send('terminal.expert');
        return;
      }
      pending = String(++sequence);
      if (step.compareSamples && !baseline && result?.status === 'Çıktı alındı') baseline = result;
      result = null;
      comparison = '';
      manual = false;
      error = '';
      send('triage.run', { workflow: flow.id, step: step.id, request: pending, baseline: baseline?.id ?? '' });
      render();
    });
    listen('triage-connect', 'click', () => { returnAfterConnection = true; go('devices'); });
    listen('triage-manual', 'click', () => { manual = true; error = ''; render(); });
    listen('triage-undo', 'click', () => {
      const previous = history.pop();
      if (!previous || pending) return;
      ({ step, result, baseline, comparison, manual } = previous);
      conclusion = null;
      error = '';
      el('triage-evidence').open = Boolean(result);
      el('triage-baseline').open = false;
      render();
    });
    listen('triage-reset', 'click', reset);
    listen('triage-export', 'click', () => result && send('record.save', { id: result.id }));
    listen('triage-record', 'click', () => {
      if (!result) return;
      go('records');
      send('record.read', { id: result.id });
    });
    listen('triage-copy', 'click', () => {
      const findings = history.map(item => '- ' + finding(item));
      const summary = [flowWords(flow)?.[0] ?? flow.title, state.hasOpenSession ? state.activeDevice : t('Çevrimdışı'),
        ...findings, conclusion && outcomeWords(step, conclusion)[1]].filter(Boolean).join('\n');
      send('clipboard.copy', { text: summary });
    });
  }

  function languageChanged() {
    indexWorkflows();
    renderCases(true);
    render();
  }

  return { bind, loadWorkflows, loadCases, onState, connected, accept, languageChanged };
})();
