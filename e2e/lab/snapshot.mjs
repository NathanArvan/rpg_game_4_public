#!/usr/bin/env node
/**
 * Scene Lab snapshots (docs/design/SCENE_LAB.md): screenshots scenes × UX variant comparisons × beats from /lab and
 * writes a contact sheet (index.html) beside them, so a person or an agent can review every option in one place.
 *
 *   npm run lab:snapshot                                    # every scene, compared on every area, at its start and last beat
 *   npm run lab:snapshot -- --scenes elevation --compare elevation
 *   npm run lab:snapshot -- --scenes preview-field --compare none --beats all --view gm
 *
 * Options:
 *   --base-url <url>   where the app runs (default $E2E_BASE_URL or http://localhost:4200; no API needed)
 *   --scenes a,b       scene ids (default: every scene in the lab's list)
 *   --compare a,b      UX areas to compare, "all" (default) or "none" (the normal board, current look)
 *   --variant a:v,…    draw the board in these variants (with --compare none)
 *   --beats <list>     "start" (the board before the round), "last", "all", or beat numbers; default "start,last"
 *   --view player|gm   default: the scene's own
 *   --focus <id>       focus on one combatant
 *   --out <dir>        default lab-shots/<timestamp>
 *   --camera fit|auto  fit: press Fit (linked cameras carry it to every compare pane) before each shot (default);
 *                      auto: leave the camera where start framing and playback follow put it
 *   --size WxH         browser size, default 1600x900
 */
import { chromium } from '@playwright/test';
import { mkdirSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';

const args = parseArgs(process.argv.slice(2));
const baseUrl = (args['base-url'] ?? process.env.E2E_BASE_URL ?? 'http://localhost:4200').replace(/\/$/, '');
const [width, height] = (args.size ?? '1600x900').split('x').map(Number);
const out = resolve(args.out ?? join('lab-shots', new Date().toISOString().slice(0, 19).replace(/[-:T]/g, '')));
mkdirSync(out, { recursive: true });

const browser = await chromium.launch();
const page = await browser.newPage({ viewport: { width, height } });
const errors = [];
page.on('pageerror', e => errors.push(e.message));

await page.goto(`${baseUrl}/lab`);
await page.waitForSelector('[data-testid=lab-title]');
const allScenes = await testIds(page, 'lab-scene-');
const allAreas = await testIds(page, 'lab-compare-');
const scenes = list(args.scenes) ?? allScenes;
const compares = args.compare === 'none' ? [null] : (list(args.compare === 'all' ? undefined : args.compare) ?? allAreas);
for (const s of scenes) if (!allScenes.includes(s)) fail(`Unknown scene "${s}". Scenes: ${allScenes.join(', ')}`);
for (const c of compares) if (c && !allAreas.includes(c)) fail(`Unknown area "${c}". Areas: ${allAreas.join(', ')}`);

const shots = [];
for (const scene of scenes) {
  await page.goto(labUrl({ scene }));
  await page.waitForSelector('[data-testid=lab-title]');
  const beatCount = (await testIds(page, 'lab-beat-')).length;
  const labels = await page.$$eval('.beat-list .beat-heading', els => els.map(e => e.textContent.trim()));
  for (const compare of compares) {
    for (const beat of beatsFor(args.beats ?? 'start,last', beatCount)) {
      const url = labUrl({ scene, compare, beat, view: args.view, focus: args.focus, variant: args.variant });
      await page.goto(url);
      await page.waitForSelector('[data-testid=lab-title]');
      if (beat !== null) await page.waitForSelector(`[data-testid=lab-beat-${beat}].current`, { timeout: 15_000 });
      const fit = page.locator('.lab-board button', { hasText: /^Fit$/ }).first(); // a report scene has no map
      if ((args.camera ?? 'fit') === 'fit' && await fit.count()) await fit.click({ force: true }); // an ending's overlay covers it
      await page.waitForTimeout(beat !== null ? 700 : 400); // tokens glide, auras and floating text appear, the canvas draws
      const file = `${scene}__${compare ?? 'board'}__${beat === null ? 'start' : `beat-${beat}`}.png`;
      await page.locator('.lab-board').screenshot({ path: join(out, file) });
      shots.push({ scene, compare, beat, label: beat === null ? 'Before the round' : labels[beat] ?? `Beat ${beat}`, file, url });
      console.log(`📸 ${file}`);
    }
  }
}
await browser.close();

writeFileSync(join(out, 'index.html'), contactSheet(shots));
console.log(`\n${shots.length} screenshots and a contact sheet: ${join(out, 'index.html')}`);
if (errors.length) console.log(`Page errors:\n  ${[...new Set(errors)].join('\n  ')}`);

// ----- helpers -----

function labUrl(params) {
  const q = new URLSearchParams();
  for (const [k, v] of Object.entries(params)) if (v !== null && v !== undefined) q.set(k, String(v));
  return `${baseUrl}/lab?${q}`;
}

async function testIds(page, prefix) {
  return page.$$eval(`[data-testid^="${prefix}"]`, (els, p) => els.map(e => e.getAttribute('data-testid').slice(p.length)), prefix);
}

function beatsFor(spec, count) {
  const beats = [];
  for (const part of spec.split(',').map(s => s.trim())) {
    if (part === 'start') beats.push(null);
    else if (count === 0) continue;
    else if (part === 'last') beats.push(count - 1);
    else if (part === 'all') for (let i = 0; i < count; i++) beats.push(i);
    else if (/^\d+$/.test(part) && Number(part) < count) beats.push(Number(part));
  }
  return [...new Set(beats)];
}

function contactSheet(shots) {
  const esc = s => String(s).replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);
  const groups = new Map();
  for (const s of shots) {
    const key = `${s.scene} — ${s.compare ? `comparing ${s.compare}` : 'board'}`;
    if (!groups.has(key)) groups.set(key, []);
    groups.get(key).push(s);
  }
  const sections = [...groups].map(([title, items]) => `
  <section>
    <h2>${esc(title)}</h2>
    ${items.map(s => `<figure>
      <figcaption>${esc(s.label)} · <a href="${esc(s.url)}">open in the lab</a></figcaption>
      <a href="${esc(s.file)}"><img src="${esc(s.file)}" alt="${esc(title)}: ${esc(s.label)}"></a>
    </figure>`).join('\n    ')}
  </section>`).join('\n');
  return `<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<title>Scene Lab snapshots</title>
<style>
  body { font: 14px system-ui, sans-serif; margin: 24px; color: #222; background: #f6f6f9; }
  h1 { margin: 0 0 4px; } h2 { margin: 28px 0 8px; font-size: 16px; }
  .meta { color: #666; }
  figure { margin: 0 0 16px; } figcaption { margin-bottom: 4px; font-weight: 600; }
  figcaption a { font-weight: normal; }
  img { max-width: 100%; border: 1px solid #ccc; border-radius: 4px; }
</style>
</head>
<body>
<h1>Scene Lab snapshots</h1>
<p class="meta">${shots.length} screenshots · ${esc(new Date().toLocaleString())} · ${esc(baseUrl)}</p>
${sections}
</body>
</html>
`;
}

function parseArgs(argv) {
  const parsed = {};
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i];
    if (!a.startsWith('--')) fail(`Unexpected argument "${a}"`);
    const [key, inline] = a.slice(2).split('=');
    parsed[key] = inline ?? argv[++i];
  }
  return parsed;
}

function list(value) {
  return value ? value.split(',').map(s => s.trim()).filter(Boolean) : null;
}

function fail(message) {
  console.error(message);
  process.exit(1);
}
