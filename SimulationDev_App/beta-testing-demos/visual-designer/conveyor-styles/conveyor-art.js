// Original conveyor artwork for design review, top view. Not product code. Units: 1 = one canvas pixel at 100%.
// conveyorArt({id, style, points, width, theme, state, travelled, label}) returns SVG markup for a <svg> you provide.
//   id      unique per drawing on the page          style  'belt' | 'roller' | 'slat'
//   points  centerline [[x,y],...], start to end. Never changed by style or width.
//   width   across the centerline, default 32       theme  'light' | 'dark'
//   state   'running' | 'stopped' | 'none' (editing, or state not recorded: direction only)
//   travelled  px the surface has moved, from conveyorTexture()      label  false hides the state word
const CONVEYOR_THEMES = {
  light: { floor: '#ffffff', line: '#26343c', face: '#dfe5e8', frame: '#8d9aa2' },
  dark: { floor: '#26343c', line: '#e9edef', face: '#4f5d66', frame: '#8d9aa2' }
};
const CONVEYOR_PITCH = { belt: 48, roller: 16, slat: 24 };
const CONVEYOR_PART = 'M4 10 L16 4 L28 10 V23 L16 29 L4 23 Z M4 10 L16 16 L28 10 M16 16 V29 M10 7 L22 13';

// The texture holds still above 3 repeats per second, which would flicker or seem to run backward.
function conveyorTexture(style, travelled, pxPerSecond, reducedMotion) {
  return reducedMotion || pxPerSecond > 3 * CONVEYOR_PITCH[style] ? 0 : travelled;
}

// The point at a distance along the centerline, the same for every style and width.
function conveyorPoint(points, distance) {
  let left = Math.max(0, distance);
  for (let i = 1; i < points.length; i++) {
    const [ax, ay] = points[i - 1], [bx, by] = points[i], len = Math.hypot(bx - ax, by - ay);
    if (left <= len && len > 0) return [ax + (bx - ax) * left / len, ay + (by - ay) * left / len];
    left -= len;
  }
  return points[points.length - 1];
}

function conveyorPart(x, y) {
  return `<path transform="translate(${x - 11} ${y - 11}) scale(.6875)" d="${CONVEYOR_PART}" fill="#f3f1fb" stroke="#4b3f8f" stroke-width="2.2" stroke-linejoin="round"/>`;
}

function conveyorArt({ id, style, points, width: W = 32, theme = 'light', state = 'none', travelled = 0, label = true }) {
  const c = CONVEYOR_THEMES[theme], h = W / 2, P = CONVEYOR_PITCH[style];
  const segs = points.slice(1).map((b, i) => {
    const a = points[i];
    return { a, b, len: Math.hypot(b[0] - a[0], b[1] - a[1]), angle: Math.atan2(b[1] - a[1], b[0] - a[0]) };
  }).filter(s => s.len > 0);
  let defs = '', body = '', plates = '', marks = '';

  // A bend needs a plain corner plate, so that the repeat on one side does not overlap the other.
  segs.forEach((s, i) => {
    s.from = i ? segs[i - 1].to2 : 8;
    const next = segs[i + 1];
    if (!next) { s.to = 8; return; }
    let turn = Math.abs(next.angle - s.angle);
    if (turn > Math.PI) turn = 2 * Math.PI - turn;
    s.to = s.to2 = Math.min(h * Math.tan(turn / 2), s.len / 2, next.len / 2);
    if (s.to < .01) return;
    const u = [Math.cos(s.angle), Math.sin(s.angle)], v = [Math.cos(next.angle), Math.sin(next.angle)], r = s.to;
    const d = `M${s.b[0] - u[0] * r} ${s.b[1] - u[1] * r}L${s.b[0]} ${s.b[1]}L${s.b[0] + v[0] * r} ${s.b[1] + v[1] * r}`;
    plates += `<path d="${d}" fill="none" stroke="${c.line}" stroke-width="${W}"/><path d="${d}" fill="none" stroke="${c.face}" stroke-width="${W - 3}"/>`;
  });

  segs.forEach((s, i) => {
    const run = s.len - s.from - s.to, key = `${id}-${i}`;
    let g = '';
    if (run > 0) {
      // Rollers are fixed to the frame: fit a whole number and move only the highlight. Belt and plates travel.
      const pitch = style === 'roller' ? run / Math.max(1, Math.round(run / P)) : P;
      const at = s.from + (style === 'roller' ? 0 : travelled % P);
      let tile;
      if (style === 'belt') {
        g += `<rect x="${s.from}" y="${-h}" width="${run}" height="${W}" fill="${c.line}"/><rect x="${s.from}" y="${-h + 1.5}" width="${run}" height="${W - 3}" fill="${c.face}"/>`
          + `<path d="M${s.from} ${-h + 4.5}h${run}M${s.from} ${h - 4.5}h${run}" stroke="${c.line}"/>`;
        tile = `<path d="M16 ${h - 7}L24 ${h}L16 ${h + 7}" fill="none" stroke="${c.line}" stroke-width="2"/>`;
      } else if (style === 'roller') {
        g += `<rect x="${s.from}" y="${-h}" width="${run}" height="${W}" fill="${c.line}"/><rect x="${s.from}" y="${-h + 1.5}" width="${run}" height="${W - 3}" fill="${c.frame}"/>`
          + `<rect x="${s.from}" y="${-h + 4}" width="${run}" height="${W - 8}" fill="${c.floor}"/>`;
        const shine = (travelled + 2) % 16;
        tile = `<g transform="translate(${(pitch - 16) / 2} 0)"><path d="M8 1.5V5M8 ${W - 5}V${W - 1.5}" stroke="${c.line}" stroke-width="2"/>`
          + `<rect x="3" y="5" width="10" height="${W - 10}" rx="4" fill="${c.face}" stroke="${c.line}" stroke-width="1.2"/>`
          + (shine <= 7 ? `<path d="M${4.5 + shine} 9V${W - 9}" stroke="${c.line}"/>` : '') + '</g>';
      } else {
        tile = `<rect x="1" y="0" width="10" height="5" rx="2.5" fill="${c.line}"/><rect x="13" y="0" width="10" height="5" rx="2.5" fill="${c.line}"/>`
          + `<rect x="1" y="${W - 5}" width="10" height="5" rx="2.5" fill="${c.line}"/><rect x="13" y="${W - 5}" width="10" height="5" rx="2.5" fill="${c.line}"/>`
          + `<rect y="6" width="24" height="${W - 12}" fill="${c.face}"/><path d="M0 6.75H24M0 ${W - 6.75}H24" stroke="${c.line}" stroke-width="1.5"/>`
          + `<path d="M3 6V${h - W / 8}H9V${h + W / 8}H3V${W - 6}" fill="none" stroke="${c.line}" stroke-width="2.4"/>`;
      }
      defs += `<pattern id="${key}" patternUnits="userSpaceOnUse" x="${at}" y="${-h}" width="${pitch}" height="${W}">${tile}</pattern>`;
      g += `<rect x="${s.from}" y="${-h}" width="${run}" height="${W}" fill="url(#${key})"/>`;
    }
    const end = style === 'belt' ? `<rect x=".75" y="${-h - 2}" width="6.5" height="${W + 4}" rx="3.25" fill="${c.frame}" stroke="${c.line}" stroke-width="1.5"/>`
      : style === 'roller' ? `<rect x=".75" y="${-h + .75}" width="6.5" height="${W - 1.5}" fill="${c.frame}" stroke="${c.line}" stroke-width="1.5"/>`
      : `<rect x="2.5" y="${-h - 2}" width="3" height="${W + 4}" fill="${c.line}"/><circle cx="4" cy="${-h + 3}" r="3.25" fill="${c.frame}" stroke="${c.line}" stroke-width="1.5"/><circle cx="4" cy="${h - 3}" r="3.25" fill="${c.frame}" stroke="${c.line}" stroke-width="1.5"/>`;
    if (i === 0) g += end;
    if (i === segs.length - 1) g += `<g transform="translate(${s.len - 8} 0)">${end}</g>`;
    const place = `translate(${s.a[0]} ${s.a[1]}) rotate(${s.angle * 180 / Math.PI})`;
    body += `<g transform="${place}">${g}</g>`;

    // Direction marks stand beside the conveyor, on the left of travel, where parts never cover them.
    const n = Math.max(1, Math.floor(s.len / 192)), off = h + 12;
    for (let k = 0; k < n; k++) {
      const x = (k + .5) * s.len / n;
      marks += `<g transform="${place} translate(${x} ${-off})">` + (state === 'running' ? `<path d="M-6 -6L6 0L-6 6Z" fill="${c.line}"/>`
        : state === 'stopped' ? `<path d="M-6 -5L3 0L-6 5Z" fill="${c.floor}" stroke="${c.line}" stroke-width="2"/><path d="M7 -6V6" stroke="${c.line}" stroke-width="3"/>`
        : `<path d="M-4 -6L4 0L-4 6" fill="none" stroke="${c.line}" stroke-width="2"/>`) + '</g>';
      if (i || k || !label || state === 'none') continue;
      const sin = Math.sin(s.angle), cos = Math.cos(s.angle), side = sin < -.1 ? -1 : 1;
      marks += `<text x="${s.a[0] + cos * x + sin * off + side * 13}" y="${s.a[1] + sin * x - cos * off + 4}" text-anchor="${side < 0 ? 'end' : 'start'}" font-family="Segoe UI, Arial, sans-serif" font-size="12" fill="${c.line}">${state === 'running' ? 'Running' : 'Stopped'}</text>`;
    }
  });
  return `<defs>${defs}</defs>${body}${plates}${marks}`;
}
