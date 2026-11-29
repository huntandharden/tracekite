'use strict';

const bridge = window.chrome.webview;
const surface = document.getElementById('terminal');
let passwordEntry = false;
const terminal = new Terminal({
  fontFamily: 'Cascadia Mono, Consolas, monospace',
  fontSize: 14,
  lineHeight: 1.2,
  cursorStyle: 'bar',
  cursorBlink: true,
  disableStdin: true,
  scrollback: 4500,
  theme: {
    background: '#202620', foreground: '#eee3c9', cursor: '#f0a36e', selectionBackground: '#5a5e43',
    black: '#282e27', red: '#e88f79', green: '#a5c89a', yellow: '#e6bd79', blue: '#9db7d1', magenta: '#c8a9c5',
    cyan: '#98c3b3', white: '#eee3c9'
  }
});
terminal.open(surface);
let fit = globalThis.FitAddon?.FitAddon ? new FitAddon.FitAddon() : null;
if (fit) terminal.loadAddon(fit);

// Untrusted terminal output cannot set the clipboard or open a link.
terminal.parser.registerOscHandler(52, () => true);
terminal.parser.registerOscHandler(8, () => true);
terminal.onData(value => bridge.postMessage({ type: 'input', value }));
terminal.onResize(({ cols, rows }) => bridge.postMessage({ type: 'size', cols, rows }));
surface.addEventListener('paste', event => {
  const value = event.clipboardData?.getData('text') ?? '';
  if (/[\r\n\x00-\x1f\x7f]/.test(value)) {
    event.preventDefault();
    event.stopImmediatePropagation();
  } else if (passwordEntry) {
    // Keep the terminal's bracketed-paste wrappers away from a password prompt.
    event.preventDefault();
    event.stopImmediatePropagation();
    if (!terminal.options.disableStdin && value) bridge.postMessage({ type: 'input', value });
  }
}, true);

function copy() {
  const buffer = terminal.buffer.active;
  const lines = [];
  for (let row = Math.max(0, buffer.length - 4500); row < buffer.length; row++) {
    lines.push(buffer.getLine(row)?.translateToString(true) ?? '');
  }
  bridge.postMessage({ type: 'copy', value: (terminal.getSelection() || lines.join('\n').trimEnd()).slice(-262144) });
}

terminal.attachCustomKeyEventHandler(event => {
  if (event.type !== 'keydown' || !event.ctrlKey || !event.shiftKey) return true;
  if (event.code === 'KeyC') {
    bridge.postMessage({ type: 'copy-key' });
    event.preventDefault();
    return false;
  }
  if (event.code === 'KeyV') {
    bridge.postMessage({ type: 'paste-key' });
    event.preventDefault();
    return false;
  }
  return true;
});

bridge.addEventListener('message', ({ data }) => {
  switch (data.type) {
    case 'write': terminal.write(data.value); break;
    case 'reset': terminal.reset(); break;
    case 'clear': terminal.clear(); break;
    case 'focus': terminal.focus(); break;
    case 'copy': copy(); break;
    case 'enabled': terminal.options.disableStdin = !data.value; break;
    case 'password': passwordEntry = data.value; break;
    case 'paste': terminal.paste(data.value); break;
  }
});

function resize() {
  try { fit?.fit(); }
  catch {
    fit?.dispose();
    fit = null;
  }
}

new ResizeObserver(resize).observe(surface);
resize();
bridge.postMessage({ type: 'ready', cols: terminal.cols, rows: terminal.rows });
