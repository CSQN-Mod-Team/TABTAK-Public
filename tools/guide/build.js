// Builds the PDF button guide: node build.js <shots dir> <version> <out.pdf> [changes.html] [chat.html]
// <shots dir> is <release-check out>/feature-check/guide: the release check takes the screenshots.
// NO_UPDATER=1 builds the guide of the no-updater edition: no Updates section, no "what's new" lines about updating.
const fs = require('fs'), path = require('path'), { execFileSync } = require('child_process');
const { chromium } = require('playwright');
const [shots, version, out, changesFile, chatFile] = process.argv.slice(2);
const S = path.resolve(shots);
execFileSync('convert', [path.join(S, 'nineline-context.png'), '-crop', '460x260+440+260', '+repage', path.join(S, 'nineline-context-crop.png')]);
execFileSync('convert', [path.join(S, 'plugin-context.png'), '-crop', '460x300+440+240', '+repage', path.join(S, 'plugin-context-crop.png')]);
// Panel crops: the side panel is the right 36% of a 1200x760 shot; keep some map for context.
for (const n of ['menu', 'edit', 'maps', 'packages', 'import-choice', 'contacts', 'details', 'network', 'takserver', 'settings', 'chat', 'conversation', 'group-edit', 'marker', 'shapes', 'shape-details', 'maps-terrain', 'maps-start-satellite', 'maps-advanced', 'spi-details', 'radios', 'harris', 'harris-channels', 'waverelay', 'waverelay-mesh', 'nineline', 'nineline-mark', 'nineline-munition', 'nineline-details', 'nineline-received', 'bearings', 'player-symbols', 'mark-remove', 'bugreport', 'bugreport-done', 'iconpacks', 'plugins', 'plugin-info', 'plugin-provides', 'plugin-page', 'layer-filter', 'emergency-send', 'emergency-confirm', 'emergency-active', 'emergency', 'medevac', 'medevac-zmist', 'medevac-details', 'medevac-received', 'goto', 'manual-position-page', 'video-details', 'update-now', 'update-installed', 'measure', 'navigate-details', 'checklists', 'usage'])
  execFileSync('convert', [path.join(S, n + '.png'), '-crop', '432x760+768+0', '+repage', path.join(S, n + '-crop.png')]);
// Map close-ups.
execFileSync('convert', [path.join(S, 'team-dots.png'), '-crop', '760x300+220+270', '+repage', path.join(S, 'team-dots-crop.png')]);
execFileSync('convert', [path.join(S, 'manual-position.png'), '-crop', '700x300+500+460', '+repage', path.join(S, 'manual-position-crop.png')]);
execFileSync('convert', [path.join(S, 'tak-warning.png'), '-crop', '520x320+340+0', '+repage', path.join(S, 'tak-warning-crop.png')]);
execFileSync('convert', [path.join(S, 'emergency-alert.png'), '-crop', '768x380+0+0', '+repage', path.join(S, 'emergency-alert-crop.png')]);
execFileSync('convert', [path.join(S, '..', 'tactical-graphics.png'), '-crop', '560x620+340+90', '+repage', path.join(S, 'graphics-crop.png')]);
execFileSync('convert', [path.join(S, 'spi.png'), '-crop', '640x400+280+180', '+repage', path.join(S, 'spi-crop.png')]);
execFileSync('convert', [path.join(S, 'digital-pointer.png'), '-crop', '900x520+300+0', '+repage', path.join(S, 'digital-pointer-crop.png')]);
execFileSync('convert', [path.join(S, 'arma-markers.png'), '-crop', '440x260+360+250', '+repage', path.join(S, 'arma-markers-crop.png')]);
let html = fs.readFileSync(path.join(__dirname, 'guide.html'), 'utf8')
  .replace(/{{VERSION}}/g, 'v' + version).replace('{{ICON}}', 'file://' + path.join(__dirname, '..', 'icon', 'tabtak.png')).replace(/{{SHOTS}}/g, 'file://' + S)
  .replace('{{DATE}}', new Date().toLocaleDateString('en-GB', { day: 'numeric', month: 'long', year: 'numeric' }))
  .replace('{{CHANGES}}', changesFile ? fs.readFileSync(changesFile, 'utf8') : '')
  .replace('{{CHAT}}', chatFile ? fs.readFileSync(chatFile, 'utf8') : '');
// The chat and groups sections need the chat description (tools/guide/chat.html) as the fifth argument.
if (!chatFile) html = html.replace(/<!--chat:start-->[\s\S]*?<!--chat:end-->/g, '');
if (process.env.NO_UPDATER === '1') {
  const section = /<!--updates:start-->[\s\S]*?<!--updates:end-->/;
  if (!section.test(html)) throw new Error('guide.html has no updates markers');
  html = html.replace(section, '<h2>Updating</h2>\n<p>This is the <b>no-updater edition</b> of TABTAK: it never looks for a newer version and can\'t install one. To update, close TABTAK, copy everything in a newer no-updater zip over the old files in your TABTAK folder, then start it again. Your settings, markers, maps and plugins are kept. On the releases page, take the file ending in <b>-no-updater.zip</b>: the other zip is the edition with the updater.</p>\n')
    .replace(/<li><b>Signed updates[\s\S]*?<\/li>\s*/g, '');
}
const tmp = path.join(S, 'guide.html'); fs.writeFileSync(tmp, html);
(async () => {
  const b = await chromium.launch(); const p = await b.newPage();
  await p.goto('file://' + tmp); await p.waitForLoadState('networkidle');
  await p.pdf({ path: out, format: 'A4', printBackground: true, displayHeaderFooter: true,
    headerTemplate: '<span></span>',
    footerTemplate: `<div style="font-size:8px;width:100%;text-align:center;color:#777">TABTAK v${version} · page <span class="pageNumber"></span> of <span class="totalPages"></span></div>`,
    margin: { top: '14mm', bottom: '16mm', left: '14mm', right: '14mm' } });
  await b.close(); console.log('wrote', out);
})();
