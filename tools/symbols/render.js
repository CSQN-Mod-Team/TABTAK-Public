// Renders every 2525C letter-SIDC that milsymbol knows (air, ground, equipment, installations,
// sea surface, subsurface, SOF, and the single-point tactical graphics such as decision points)
// for friend/hostile/neutral/unknown to PNG via Chromium.
const fs = require('fs'), path = require('path');
const { chromium } = require('playwright');
const [out, size] = [process.argv[2], +(process.argv[3] || 64)];
const src = path.dirname(require.resolve('milsymbol/package.json'));
const ids = new Set();
for (const f of ['air','ground','equipment','installations','sea','subsurface','sof'])
  for (const m of fs.readFileSync(path.join(src,'src/lettersidc/sidc',f+'.js'),'utf8').matchAll(/sId\["(S-[A-Z]-[A-Z0-9-]{6})"\]/g)) ids.add(m[1]);
for (const m of fs.readFileSync(path.join(src,'src/lettersidc/sidc/tactical-points-2525.js'),'utf8').matchAll(/sidc\["(G-[A-Z]-[A-Z0-9-]{6})"\]/g)) ids.add(m[1]);
(async () => {
  const b = await chromium.launch(); const p = await b.newPage();
  await p.addScriptTag({ path: path.join(src, 'dist/milsymbol.js') });
  const res = await p.evaluate(async ({ ids, size }) => {
    const r = {};
    for (const id of ids) for (const a of 'FHNU') {
      const sidc = id[0] + a + id[2] + 'P' + id.slice(4);
      const s = new ms.Symbol(sidc, { size: size * 0.55, fill: true, frame: true, outlineWidth: 3, outlineColor: 'white' });
      if (!s.isValid()) continue;
      const c = s.asCanvas(); const o = s.getAnchor();
      r[a.toLowerCase() + '|' + id] = [c.toDataURL('image/png').split(',')[1], o.x, o.y, c.width, c.height];
    }
    // TABTAK's own signs, made from 2525C parts, keyed with an X for the S (see src/VehicleSigns.cs).
    const make = sidc => new ms.Symbol(sidc, { size: size * 0.55, fill: true, frame: true, outlineWidth: 3, outlineColor: 'white' });
    // What a symbol draws inside its frame: everything after the drawing of an equipment frame with nothing in it.
    const inside = (a, id) => {
      const frame = make('S' + a + 'GPE-----').asSVG().slice(0, -6), svg = make('S' + a + 'GP' + id).asSVG();
      if (!svg.startsWith(frame)) throw new Error('frame differs: ' + a + id);
      return { frame, icon: svg.slice(frame.length, -6) };
    };
    const draw = async (key, base, svg) => {
      const img = new Image();
      img.src = 'data:image/svg+xml;charset=utf-8,' + encodeURIComponent(svg);
      await img.decode();
      const s = make(base), o = s.getAnchor(), z = s.getSize();
      const c = document.createElement('canvas');
      c.width = z.width; c.height = z.height;
      c.getContext('2d').drawImage(img, 0, 0, c.width, c.height);
      r[key] = [c.toDataURL('image/png').split(',')[1], o.x, o.y, c.width, c.height];
    };
    // The mark 2525C draws under a self-propelled howitzer (milsymbol's "GR.EQ.HOWITZER TRACKED").
    const tracks = '<path d="M 70,120 l 60,0 c10,0 10,10 0,10 l -60,0 c-10,0 -10,-10 0,-10" stroke-width="3" stroke="black" fill="none"></path>';
    for (const a of 'FHNU') {
      // Mortars and rocket launchers on a vehicle: 2525C has no self-propelled ones among its equipment.
      for (const id of ids.filter(i => /^S-G-EW[OX]/.test(i))) {
        const { frame, icon } = inside(a, id.slice(4));
        // Moved up and made smaller as the SP howitzer's gun is.
        await draw(a.toLowerCase() + '|X' + id.slice(1), 'S' + a + 'GPE-----', frame + '<g transform="translate(20,5) scale(0.8)">' + icon + '</g>' + tracks + '</svg>');
      }
      // A vehicle with both AA guns and AA missiles: the two signs side by side in one frame.
      const gun = inside(a, 'EWA---'), missile = inside(a, 'EWMA--');
      const beside = (part, x) => '<g transform="translate(' + x + ' 100) scale(0.9) translate(-100 -100)">' + part.icon + '</g>';
      await draw(a.toLowerCase() + '|X-G-2S6---', 'S' + a + 'GPE-----', gun.frame + beside(gun, 83) + beside(missile, 117) + '</svg>');
      // A special operations helicopter with its weight: the L of S-A-MHUL, the M of S-A-MHUM or the H of S-A-MHCH
      // under the rotor.
      const sof = 'S' + a + 'APMHM---';
      for (const [weight, from] of [['L', 'MHUL--'], ['M', 'MHUM--'], ['H', 'MHCH--']]) {
        const mark = make('S' + a + 'AP' + from).asSVG().match(new RegExp('<text [^>]*>' + weight + '</text>'));
        if (!mark) throw new Error('no ' + weight + ' in ' + from);
        await draw(a.toLowerCase() + '|X-A-MHM' + weight + '--', sof, make(sof).asSVG().replace('</svg>', () => mark[0] + '</svg>'));
      }
    }
    return r;
  }, { ids: [...ids], size });
  await b.close();
  fs.mkdirSync(out, { recursive: true });
  fs.writeFileSync(path.join(out, 'symbols.json'), JSON.stringify(res));
  console.log(ids.size, 'function ids,', Object.keys(res).length, 'symbols');
})();
