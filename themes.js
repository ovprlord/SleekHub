// The theme picker on the front page: one large picture that changes.
const box = document.querySelector('[data-themes]'), shot = box.querySelector('figure'), pic = shot.querySelector('img');
for (const b of box.querySelectorAll('button')) b.addEventListener('click', async () => {
  for (const o of box.querySelectorAll('button')) o.setAttribute('aria-pressed', o === b);
  const url = `img/theme-${b.dataset.pic}.webp`, next = new Image();
  next.src = url;
  try { await next.decode(); } catch { return; }
  if (b.getAttribute('aria-pressed') !== 'true') return; // another one was picked meanwhile
  pic.src = url; pic.alt = `SleekHub with the theme ${b.textContent}`; pic.parentElement.href = url;
  shot.style.setProperty('--pic', `url(${url})`);
});
