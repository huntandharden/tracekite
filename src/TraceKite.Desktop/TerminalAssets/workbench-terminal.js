'use strict';

window.createGaiaTerminal = function createGaiaTerminal(surface, send) {
  let password = false;
  const terminal = new Terminal({
    fontFamily: 'Cascadia Mono, Consolas, monospace', fontSize: 14, lineHeight: 1.24,
    cursorStyle: 'bar', cursorBlink: true, disableStdin: true, scrollback: 4500,
    theme: {
      background: '#120f1b', foreground: '#e6dff6', cursor: '#ffda72', selectionBackground: '#513969',
      black: '#251d33', red: '#ff8ba9', green: '#bce98b', yellow: '#ffda72', blue: '#a9b8ff',
      magenta: '#c3a1ff', cyan: '#9bdfdf', white: '#e6dff6'
    }
  });
  terminal.open(surface);
  const fit = new FitAddon.FitAddon();
  terminal.loadAddon(fit);
  const resize = () => {
    if (surface.clientWidth > 0 && surface.clientHeight > 0) {
      fit.fit();
      send('terminal.resize', { cols: terminal.cols, rows: terminal.rows });
    }
  };
  new ResizeObserver(resize).observe(surface);
  terminal.parser.registerOscHandler(52, () => true);
  terminal.parser.registerOscHandler(8, () => true);
  terminal.onData(text => send('terminal.input', { text }));
  const multiLine = /[\r\n\x00-\x1f\x7f]/;
  surface.addEventListener('paste', event => {
    const text = event.clipboardData?.getData('text') ?? '';
    if (terminal.options.disableStdin || multiLine.test(text) || password) {
      event.preventDefault();
      event.stopImmediatePropagation();
      if (password && text && !terminal.options.disableStdin && !multiLine.test(text))
        send('terminal.input', { text });
    }
  }, true);

  function copy() {
    const buffer = terminal.buffer.active;
    const lines = [];
    for (let row = Math.max(0, buffer.length - 4500); row < buffer.length; row++)
      lines.push(buffer.getLine(row)?.translateToString(true) ?? '');
    const text = (terminal.getSelection() || lines.join('\n').trimEnd()).slice(-262144);
    if (text) send('clipboard.copy', { text });
  }

  terminal.attachCustomKeyEventHandler(event => {
    if (event.type !== 'keydown' || !event.ctrlKey || !event.shiftKey) return true;
    if (event.code === 'KeyC') { copy(); event.preventDefault(); return false; }
    if (event.code === 'KeyV') { send('terminal.paste'); event.preventDefault(); return false; }
    return true;
  });

  return {
    copy, resize,
    reset(text) { terminal.reset(); if (text) terminal.write(text); },
    write(text) { terminal.write(text); },
    clear() { terminal.clear(); },
    focus() { terminal.focus(); },
    configure(enabled, awaitingPassword) {
      terminal.options.disableStdin = !enabled;
      password = awaitingPassword;
    },
    paste(text) {
      if (terminal.options.disableStdin || !text || multiLine.test(text)) return;
      if (password) send('terminal.input', { text }); else terminal.paste(text);
    }
  };
};
