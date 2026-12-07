// Renders the MSIX logo assets (tiles, taskbar/Start icons, Store logo) into src/ExchangeMail.App/Assets/.
// The icon is drawn from the SVGs at each pixel size, centered on a transparent canvas; 16–32 px use the
// simplified drawing. File names carry the MRT qualifiers (scale-*, targetsize-*) Windows picks from.
const { chromium } = require('playwright');
const fs = require('fs');
const path = require('path');

const out = path.join(__dirname, '..', '..', 'src', 'ExchangeMail.App', 'Assets');
const large = fs.readFileSync(path.join(__dirname, 'postaci.svg'), 'utf8');
const small = fs.readFileSync(path.join(__dirname, 'postaci-small.svg'), 'utf8');

// [file, canvas width, canvas height, icon size]
const jobs = [];
for (const [q, s] of [['scale-100', 44], ['scale-125', 55], ['scale-150', 66], ['scale-200', 88], ['scale-400', 176]])
  jobs.push([`Square44x44Logo.${q}.png`, s, s, s]);
// The target sizes Windows asks for (taskbar, Start, Explorer, Alt+Tab at each display scale).
for (const s of [16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256])
  for (const alt of ['', '_altform-unplated', '_altform-lightunplated'])
    jobs.push([`Square44x44Logo.targetsize-${s}${alt}.png`, s, s, s]);
for (const [q, k] of [['scale-100', 1], ['scale-125', 1.25], ['scale-150', 1.5], ['scale-200', 2], ['scale-400', 4]]) {
  const r = (n) => Math.round(n * k); // 62.5 → 63, as in Windows' own size table
  jobs.push([`Square150x150Logo.${q}.png`, r(150), r(150), r(100)]);
  jobs.push([`Wide310x150Logo.${q}.png`, r(310), r(150), r(100)]);
  jobs.push([`StoreLogo.${q}.png`, r(50), r(50), r(50)]);
  jobs.push([`SplashScreen.${q}.png`, r(620), r(300), r(160)]);
}

(async () => {
  const browser = await chromium.launch();
  const page = await browser.newPage();
  for (const [file, w, h, icon] of jobs) {
    const svg = (icon <= 32 ? small : large).replace('width="256" height="256"', `width="${icon}" height="${icon}"`);
    await page.setViewportSize({ width: w, height: h });
    await page.setContent(`<html><body style="margin:0;background:transparent;width:${w}px;height:${h}px;display:flex;align-items:center;justify-content:center">${svg}</body></html>`);
    await page.screenshot({ path: path.join(out, file), omitBackground: true, clip: { x: 0, y: 0, width: w, height: h } });
  }
  await browser.close();
  console.log(`${jobs.length} files in ${out}`);
})();
