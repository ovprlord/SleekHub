/*
  DOWNLOAD ADDRESSES. Fill these in once the files are public, then publish the site again.
  While one is empty, the page says that download is coming soon. Once it has an address, a button appears.

    DOWNLOAD      where SleekHub.exe can be downloaded
    MOD_DOWNLOAD  where the Sleek Host .jar can be downloaded

  Use a full https:// address, for example the file's link on a public release page.
  Or put the file next to index.html and write its name, for example "SleekHub.exe".
*/
const DOWNLOAD = "https://github.com/ovprlord/SleekHub/releases/latest/download/SleekHub.zip";
const MOD_DOWNLOAD = "https://github.com/ovprlord/SleekHub/releases/latest/download/sleek-host.jar";

for (const [name, address] of Object.entries({ app: DOWNLOAD, mod: MOD_DOWNLOAD })) {
  if (!address.trim()) continue;
  for (const place of document.querySelectorAll(`[data-download="${name}"]`)) {
    const button = document.createElement("a");
    button.className = "button";
    button.href = address.trim();
    button.textContent = place.dataset.label;
    place.querySelector("[data-soon]").replaceWith(button);
    const note = place.querySelector("[data-note]");
    if (note) note.textContent = note.dataset.noteReady;
  }
}

// Says so while the page is ahead of the newest release. This only asks for the version and downloads nothing.
const ahead = document.querySelector("[data-until]"), others = document.querySelector("[data-from]");
if (ahead || others) fetch("https://api.github.com/repos/ovprlord/SleekHub/releases/latest").then(r => r.ok ? r.json() : null).then(r => {
  const number = v => v.replace(/^v/, "").split(".").reduce((n, p) => n * 1000 + parseInt(p), 0);
  if (!r?.tag_name) return;
  if (ahead) ahead.hidden = !(number(r.tag_name) < number(ahead.dataset.until));
  if (others) others.hidden = number(r.tag_name) < number(others.dataset.from);
}).catch(() => {});
