// A small menu for development. Type "dev" anywhere on the page, or hold the big heading for a moment.
let typed = '';
addEventListener('keydown', e => {
  if (e.ctrlKey || e.metaKey || e.altKey || e.key.length !== 1 || e.target.closest?.('input, dialog')) return;
  typed = (typed + e.key.toLowerCase()).slice(-3);
  if (typed === 'dev') { typed = ''; e.preventDefault(); menu(); }
});
const heading = document.querySelector('h1');
heading.style.cssText += '-webkit-user-select:none;user-select:none;-webkit-touch-callout:none;touch-action:manipulation';
let held, from;
const release = () => { clearTimeout(held); held = 0; };
heading.addEventListener('pointerdown', e => {
  release();
  if (!e.isPrimary || e.button) return;
  from = [e.clientX, e.clientY];
  held = setTimeout(menu, 1200);
});
// A finger is never quite still. Scrolling lets go by itself: the browser then sends pointercancel.
addEventListener('pointermove', e => { if (held && Math.hypot(e.clientX - from[0], e.clientY - from[1]) > 24) release(); });
for (const e of ['pointerup', 'pointercancel']) addEventListener(e, release);
heading.addEventListener('contextmenu', e => e.preventDefault());

async function menu() {
  if (document.getElementById('dev')) return;
  const { keyOf, open, remember, known } = await import('./dev/unlock.js');
  if (known().length) { location.href = 'dev/'; return; }
  const box = document.createElement('dialog');
  box.id = 'dev';
  box.innerHTML = `<form><h2>Developer menu</h2><label>Code<input name="code" inputmode="numeric" autocomplete="off" autocapitalize="off" enterkeyhint="go" required></label><p role="alert"></p><div><button type="button">Close</button><button type="submit">Open</button></div></form>
<style>#dev{border:1px solid var(--line);border-radius:8px;background:var(--bg);color:var(--text);padding:20px;width:min(320px,calc(100vw - 40px))}#dev::backdrop{background:rgba(0,0,0,.5)}#dev h2{margin:0 0 12px;font-size:19px}#dev input{display:block;width:100%;font:inherit;font-size:16px;color:inherit;background:var(--code);border:1px solid var(--line);border-radius:4px;padding:8px 10px;margin-top:4px}#dev p{min-height:1.6em;margin:8px 0;font-size:14px}#dev div{display:flex;justify-content:flex-end;gap:8px}#dev button{font:inherit;font-weight:600;min-height:40px;padding:7px 14px;border-radius:4px;border:1px solid var(--line);background:none;color:inherit}#dev button[type=submit]{background:var(--btn);border-color:var(--btn);color:#fff}</style>`;
  const form = box.querySelector('form'), says = box.querySelector('p'), [close, go] = box.querySelectorAll('button');
  close.addEventListener('click', () => box.close());
  box.addEventListener('close', () => box.remove());
  form.addEventListener('submit', async e => {
    e.preventDefault();
    go.disabled = true;
    says.textContent = '';
    try {
      const key = await keyOf(form.code.value.trim());
      if (await open(key)) { remember(key); location.href = 'dev/'; return; }
      says.textContent = 'That code does not open anything.';
      form.code.select();
    } catch { says.textContent = 'This could not be loaded. Try again.'; }
    go.disabled = false;
  });
  document.body.append(box);
  box.showModal();
}
