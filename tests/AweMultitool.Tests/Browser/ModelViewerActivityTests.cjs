'use strict';

// Runs only when explicitly admitted by the maintained build/test coordinator. This harness uses
// the actual owned page functions with narrow clock/input/mixer doubles; it does not launch WebView2.
const assert = require('node:assert/strict');
const crypto = require('node:crypto');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const pagePath = path.resolve(__dirname, '../../../src/AweMultitool/Assets/mesh-viewer.html');
const pageBytes = fs.readFileSync(pagePath);
const page = pageBytes.toString('utf8').replaceAll('\r\n', '\n');

/** Extracts one bounded existing block; these selected page blocks contain no braces inside string literals. */
function blockAt(open) {
  assert.ok(open >= 0 && page[open] === '{');
  let depth = 0;
  for (let index = open; index < page.length; index++) {
    if (page[index] === '{') depth++;
    if (page[index] === '}' && --depth === 0) return page.slice(open, index + 1);
  }
  throw new Error('The selected page block has no closing brace.');
}

/** Extracts the actual declaration instead of maintaining a parallel activity implementation. */
function declaration(name) {
  const start = page.indexOf(`function ${name}(`);
  assert.ok(start >= 0, name);
  const open = page.indexOf('{', start);
  return page.slice(start, open) + blockAt(open);
}

/** Names an existing callback body so its inactive input behavior can be exercised directly. */
function callback(name, marker, parameters) {
  const start = page.indexOf(marker);
  assert.ok(start >= 0, marker);
  return `function ${name}(${parameters}) ` + blockAt(page.indexOf('{', start));
}

const declarations = ['setAnimating', 'setPresentationActive', 'setAnimationTime',
  'cancelPointerInteraction', 'cancelAllPointerInteractions', 'endLookDrag', 'buttonMask', 'setControlMode'];
const extracted = declarations.map(declaration).join('\n') + '\n' + [
  callback('tick', 'renderer.setAnimationLoop(timestamp => {', 'timestamp'),
  callback('pointerDown', "canvas.addEventListener('pointerdown', e => {", 'e'),
  callback('pointerMove', "canvas.addEventListener('pointermove', e => {\n  if (!presentationActive", 'e'),
  callback('wheel', "canvas.addEventListener('wheel', e => {", 'e'),
  callback('keyDown', "window.addEventListener('keydown', e => {", 'e'),
].join('\n');
assert.match(page, /window\.setPresentationActive = setPresentationActive;/u);
assert.match(page, /if \(presentationActive\) canvas\.focus\(\);/u);
const activityDefault = page.match(/^let presentationActive = (true|false);$/mu)?.[0];
const animationDefault = page.match(/^let animating = (true|false);$/mu)?.[0];
assert.equal(activityDefault, 'let presentationActive = true;');
assert.equal(animationDefault, 'let animating = true;');

const context = vm.createContext({});
vm.runInContext(`
${activityDefault}
${animationDefault}
let animationTime = 2;
let contextLost = false;
let controlMode = 'orbit';
let lookPointerId = 7;
let lastPointer = { x: 10, y: 20 };
let airborne = false;
let verticalVelocity = 0;
let flySpeed = 3;
let walkSpeed = 2;
let framingRadius = 10;
let cameraPosition = 5;
const keysDown = new Set(['keyw']);
const activePointers = new Map([[7, 1]]);
const counts = { timers: 0, controls: 0, moves: 0, renders: 0, resets: 0, flips: 0,
  cancels: 0, releases: 0, captures: 0, focus: 0, looks: 0, posts: 0 };
const timer = { update() { counts.timers++; }, getDelta() { return 0.05; } };
const controls = { enabled: true, update() { counts.controls++; cameraPosition++; } };
const mixer = { time: 2, update(dt) { this.time += dt; }, setTime(value) { this.time = value; counts.resets++; } };
const renderer = { render() { counts.renders++; } };
const scene = {};
const camera = {};
const canvas = {
  dispatchEvent(event) { counts.cancels++; endLookDrag(event); },
  hasPointerCapture() { return true; },
  releasePointerCapture() { counts.releases++; },
  setPointerCapture() { counts.captures++; },
  focus() { counts.focus++; }
};
class PointerEvent { constructor(type, values) { this.type = type; Object.assign(this, values); } }
function updateFlipbooks() { counts.flips++; }
function updateBillboards() {}
function updateSky() {}
function updateFlyWalk() { counts.moves++; cameraPosition++; }
function applyLook() { counts.looks++; cameraPosition++; }
function syncYawPitchFromCamera() {}
function post() { counts.posts++; }
function postCameraPose() { counts.posts++; }
${extracted}
`, context, { filename: pagePath });

/** Evaluates state/assertion setup in the isolated doubles context, without browser or filesystem effects. */
function run(code) { return vm.runInContext(code, context); }

// 1. Existing standalone/headless defaults still advance the actual page animation loop.
run('tick(1)');
assert.equal(run('animationTime'), 2.05);
assert.equal(run('counts.renders'), 1);

// 2. Departure retains time and camera, releases held interaction, and consumes clock ticks while hidden.
const pose = run('cameraPosition');
const time = run('animationTime');
const flips = run('counts.flips');
run('setPresentationActive(false); tick(2); tick(3)');
assert.equal(run('cameraPosition'), pose);
assert.equal(run('animationTime'), time);
assert.equal(run('mixer.time'), time);
assert.equal(run('counts.flips'), flips);
assert.equal(run('counts.resets'), 0);
assert.equal(run('counts.renders'), 1);
assert.equal(run('counts.timers'), 3);
assert.equal(run('keysDown.size + activePointers.size'), 0);
assert.equal(run('lookPointerId'), null);
assert.equal(run('lastPointer'), null);
assert.equal(run('counts.releases'), 1);
assert.equal(run('controls.enabled'), false);

// 3. Late input/play intent and load-selected control modes cannot reactivate the hidden viewer.
run(`setAnimating(true); setControlMode('orbit');
pointerDown({ button: 0, pointerId: 9, clientX: 100, clientY: 100 });
pointerMove({ pointerId: 9, clientX: 110, clientY: 110 });
wheel({ deltaY: 1, preventDefault() { throw new Error('Inactive wheel consumed.'); } });
keyDown({ code: 'KeyW' }); keyDown({ code: 'KeyF' }); tick(4);`);
assert.equal(run('animating'), false);
assert.equal(run('controls.enabled'), false);
assert.equal(run('keysDown.size'), 0);
assert.equal(run('counts.focus + counts.captures + counts.looks'), 0);
assert.equal(run('cameraPosition'), pose);

// 4. Returning to the pane leaves playback stopped; an explicit Play continues the retained time.
run('setPresentationActive(true); tick(5)');
assert.equal(run('animating'), false);
assert.equal(run('animationTime'), time);
run('setAnimating(true); tick(6)');
assert.equal(run('animationTime'), time + 0.05);

// 5. Existing explicit stop-to-rest and capture seek APIs retain their distinct behavior.
run('setAnimating(false)');
assert.equal(run('animationTime'), 0);
assert.equal(run('mixer.time'), 0);
run('setAnimationTime(7.25); tick(7)');
assert.equal(run('animationTime'), 7.25);
assert.equal(run('mixer.time'), 7.25);
assert.equal(run('animating'), false);

console.log(JSON.stringify({ suite: 'awt-model-viewer-activity-v1', cases: 5, status: 'passed',
  pageSha256: crypto.createHash('sha256').update(pageBytes).digest('hex'),
  node: process.version, nativeBrowserExecuted: false,
  limitation: 'Actual page functions with input/mixer doubles; no WebView2, GPU, decoder or screenshot parity.' }));
