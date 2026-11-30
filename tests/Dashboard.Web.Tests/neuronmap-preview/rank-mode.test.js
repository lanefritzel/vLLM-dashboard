// Run with: node --test tests/Dashboard.Web.Tests/neuronmap-preview/rank-mode.test.js
// S5.4/S5.5: pins the ranking-mode behaviour changes (replace not accumulate, no decay,
// no hot boxes, a column window that crops but never re-shades) against the real
// Renderer, no browser needed -- same stubbing technique as palettes.test.js.
const test = require('node:test');
const assert = require('node:assert');
const path = require('node:path');

function fakeCtx() {
  return {
    fillStyle: '', strokeStyle: '', lineWidth: 0, font: '', textBaseline: '', textAlign: '',
    imageSmoothingEnabled: true,
    fillRect: () => {}, strokeRect: () => {}, fillText: () => {}, drawImage: () => {},
    putImageData: () => {}, setTransform: () => {},
    createImageData: (w, h) => ({ data: new Uint8ClampedArray(w * h * 4) }),
  };
}

function fakeCanvas() {
  var ctx = fakeCtx();
  return {
    style: {}, parentElement: { clientWidth: 900 },
    getContext: () => ctx,
  };
}

global.window = { devicePixelRatio: 1 };
global.document = { createElement: fakeCanvas };
global.performance = { now: () => 0 };
global.requestAnimationFrame = () => 0;   // never actually fires -- setSnapshot/_frame are called directly in these tests
global.atob = (s) => Buffer.from(s, 'base64').toString('binary');
require(path.join(__dirname, '../../../src/Dashboard.Web/wwwroot/js/neuronmap.js'));

const Renderer = window.NeuronMapRenderer;

function toBase64Bytes(bytes) {
  return Buffer.from(bytes).toString('base64');
}

function snapshot(layers, buckets, bytes, layerMax) {
  return { seq: 1, ts: 0, layers: layers, buckets: buckets, layer_max: layerMax || [], max: 0, data: toBase64Bytes(bytes) };
}

test('rank mode: setSnapshot replaces heat, never max-accumulates', () => {
  var r = new Renderer(fakeCanvas(), { mode: 'rank' });
  r.setSnapshot(snapshot(1, 2, [255, 20]));
  assert.ok(Math.abs(r.heat[0] - 1) < 1e-6);
  // A lower second value must REPLACE, not be ignored because it's smaller than the first
  // (activation mode's "only keep the max" rule would wrongly keep the old value here).
  r.setSnapshot(snapshot(1, 2, [20, 255]));
  assert.ok(Math.abs(r.heat[0] - 20 / 255) < 1e-6, 'expected replace, not max-accumulate');
});

test('activation mode: setSnapshot still max-accumulates (unchanged default behaviour)', () => {
  var r = new Renderer(fakeCanvas(), {});   // default mode: 'activation'
  r.setSnapshot(snapshot(1, 2, [255, 20]));
  r.setSnapshot(snapshot(1, 2, [20, 20]));
  assert.ok(Math.abs(r.heat[0] - 1) < 1e-6, 'activation mode must keep the higher value');
});

test('rank mode: never produces hot boxes', () => {
  var r = new Renderer(fakeCanvas(), { mode: 'rank' });
  r.setSnapshot(snapshot(1, 2, [255, 255]));   // both well above HOT_THRESHOLD
  assert.strictEqual(r.hot.length, 0);
});

test('activation mode: still produces hot boxes above the threshold (unchanged)', () => {
  var r = new Renderer(fakeCanvas(), {});
  r.setSnapshot(snapshot(1, 2, [255, 255]));
  assert.ok(r.hot.length > 0);
});

test('rank mode: _frame never decays heat (a rank is not a flash)', () => {
  var r = new Renderer(fakeCanvas(), { mode: 'rank' });
  r.setSnapshot(snapshot(1, 2, [255, 20]));
  r.dirty = true;
  r._frame(10000);   // a huge dt, which would fully decay an activation-mode cell
  assert.ok(Math.abs(r.heat[0] - 1) < 1e-6, 'rank-mode heat must not decay');
});

test('activation mode: _frame does decay heat over time (unchanged)', () => {
  var r = new Renderer(fakeCanvas(), {});
  r.setSnapshot(snapshot(1, 2, [255, 20]));
  // _frame clamps dt to 250ms per call (its own ~250ms-step cap), so simulate several
  // animation-frame ticks the way the real rAF loop would, rather than one huge jump.
  var t = 0;
  for (var i = 0; i < 40; i++) {
    t += 250;
    r.dirty = true;
    r._frame(t);
  }
  assert.ok(r.heat[0] < 0.01, 'activation-mode heat should have decayed to ~0 after many ticks');
});

test('setColumnWindow clamps to a valid, non-empty range', () => {
  var r = new Renderer(fakeCanvas(), { mode: 'rank' });
  r.setSnapshot(snapshot(1, 512, new Array(512).fill(100)));
  r.setColumnWindow(128, 256);
  assert.strictEqual(r.winStart, 128);
  assert.strictEqual(r.winEnd, 256);

  r.setColumnWindow(-10, 10000);   // out of range both ends
  assert.strictEqual(r.winStart, 0);
  assert.strictEqual(r.winEnd, 512);

  r.setColumnWindow(300, 300);   // zero-width request must still produce a visible window
  assert.ok(r.winEnd > r.winStart);
});

test('a resized snapshot (different layers/buckets) resets the window to the full width', () => {
  var r = new Renderer(fakeCanvas(), { mode: 'rank' });
  r.setSnapshot(snapshot(1, 512, new Array(512).fill(100)));
  r.setColumnWindow(128, 256);
  r.setSnapshot(snapshot(2, 256, new Array(512).fill(100)));   // new shape -- _alloc runs again
  assert.strictEqual(r.winStart, 0);
  assert.strictEqual(r.winEnd, 256);
});

test('layer_max is never reinterpreted by the renderer -- it draws whatever count it is given', () => {
  var r = new Renderer(fakeCanvas(), { mode: 'rank' });
  r.setSnapshot(snapshot(2, 2, [255, 255, 255, 0], [2, 1]));
  assert.deepStrictEqual(Array.from(r.layerMax), [2, 1]);
  assert.strictEqual(r.gmax, 2);
});
