import { keyOf, open, remember, known, forget } from './unlock.js';

const form = document.querySelector('form'), input = form.querySelector('input'), says = document.getElementById('says'), go = form.querySelector('button');

function run(pack, key) {
  remember(key); // again each time, so it does not run out while it is used
  // An iPhone keeps the whole address when the page is added to the home screen. This way the app there opens even if the cookie did not come along.
  if ('standalone' in navigator && !navigator.standalone) history.replaceState(null, '', '#' + key);
  const style = document.createElement('style'), script = document.createElement('script');
  style.textContent = pack.css;
  script.textContent = pack.js;
  document.getElementById('look').remove();
  document.head.append(style);
  document.body.append(script);
}
function askForCode(message = '') { says.textContent = message; form.hidden = false; document.body.classList.remove('wait'); }

form.addEventListener('submit', async e => {
  e.preventDefault();
  const code = input.value.trim();
  if (!code || go.disabled) return;
  go.disabled = true;
  says.textContent = '';
  try {
    const key = await keyOf(code), pack = await open(key);
    if (pack) return run(pack, key);
    input.select();
    says.textContent = 'That code does not open anything.';
  } catch { says.textContent = 'This could not be loaded. Check your internet connection and try again.'; }
  go.disabled = false;
});

(async () => {
  const keys = known();
  try {
    for (const key of keys) { const pack = await open(key); if (pack) return run(pack, key); }
    if (keys.length) forget();
    askForCode();
  } catch {
    says.textContent = 'This could not be loaded. Check your internet connection.';
    addEventListener('online', () => location.reload(), { once: true });
    askForCode(says.textContent);
  }
})();
