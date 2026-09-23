// Runtime gate for the matrix-animation code embedded in mesh-viewer.html.
// Run from any directory with: node tools/verification/verify-matrix-viewer.mjs

import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

const viewerUrl = new URL('../../src/AweMultitool/Assets/mesh-viewer.html', import.meta.url);
const threeCoreUrl = new URL(
  '../../src/AweMultitool/Assets/three/three.core.min.js', import.meta.url);

const [viewer, threeCore] = await Promise.all([
  readFile(viewerUrl, 'utf8'),
  readFile(threeCoreUrl, 'utf8')
]);

const bridgeStart = viewer.indexOf('class GrannyMatrixInterpolant');
const bridgeEnd = viewer.indexOf(
  '// Morph targets and standard skeletal channels', bridgeStart);
assert.ok(bridgeStart >= 0 && bridgeEnd > bridgeStart, 'matrix viewer bridge was not found');

const threeModuleUrl = `data:text/javascript;base64,${Buffer.from(threeCore).toString('base64')}`;
const THREE = await import(threeModuleUrl);
globalThis.__AWE_MATRIX_TEST_THREE__ = THREE;
const bridgeSource = [
  'const THREE = globalThis.__AWE_MATRIX_TEST_THREE__;',
  viewer.slice(bridgeStart, bridgeEnd),
  'export { GrannyMatrixInterpolant, matrixAnimationPlugin };'
].join('\n');
const bridgeModuleUrl =
  `data:text/javascript;base64,${Buffer.from(bridgeSource).toString('base64')}`;
const { matrixAnimationPlugin } = await import(bridgeModuleUrl);
delete globalThis.__AWE_MATRIX_TEST_THREE__;

const controlsStart = viewer.indexOf('function setAnimating');
const controlsEnd = viewer.indexOf('// ------------------------------------------------------------- billboards', controlsStart);
assert.ok(controlsStart >= 0 && controlsEnd > controlsStart,
  'animation viewer controls were not found');
const controlSource = [
  'let presentationActive = true;',
  'let animating = true;',
  'let animationTime = 0;',
  'let sampled = null;',
  'let sampledFlipbook = null;',
  'const mixer = { setTime(value) { sampled = value; } };',
  'function updateFlipbooks(value) { sampledFlipbook = value; }',
  viewer.slice(controlsStart, controlsEnd),
  'export { setAnimating, setAnimationTime, readAnimating, readAnimationTime, readSampled, readFlipbook };',
  'function readAnimating() { return animating; }',
  'function readAnimationTime() { return animationTime; }',
  'function readSampled() { return sampled; }',
  'function readFlipbook() { return sampledFlipbook; }'
].join('\n');
const controlModuleUrl =
  `data:text/javascript;base64,${Buffer.from(controlSource).toString('base64')}`;
const animationControls = await import(controlModuleUrl);

animationControls.setAnimationTime(1.25);
assert.equal(animationControls.readAnimating(), false,
  'an absolute animation sample must stop the free-running clock');
assert.equal(animationControls.readSampled(), 1.25,
  'an absolute animation sample must seek the shared mixer');
assert.equal(animationControls.readFlipbook(), 1250,
  'an absolute animation sample must seek level flipbooks on the same clock');
assert.equal(animationControls.readAnimationTime(), 1.25,
  'the reproducible pose clock must retain an absolute flipbook-only sample');
assert.throws(() => animationControls.setAnimationTime(-1), /finite, non-negative/);

animationControls.setAnimating(true);
animationControls.setAnimating(false);
assert.equal(animationControls.readSampled(), 0,
  'pausing must return model animation to its rest pose');
assert.equal(animationControls.readFlipbook(), 0,
  'pausing must return level flipbooks to their rest pose');
assert.equal(animationControls.readAnimationTime(), 0,
  'pausing must reset the pose clock reported to capture');

const boundsStart = viewer.indexOf('function modelBounds');
const boundsEnd = viewer.indexOf('function frameModel', boundsStart);
assert.ok(boundsStart >= 0 && boundsEnd > boundsStart, 'model-bounds helper was not found');
const boundsSource = [
  'const THREE = globalThis.__AWE_MATRIX_TEST_THREE__;',
  viewer.slice(boundsStart, boundsEnd),
  'export { modelBounds };'
].join('\n');
globalThis.__AWE_MATRIX_TEST_THREE__ = THREE;
const boundsModuleUrl =
  `data:text/javascript;base64,${Buffer.from(boundsSource).toString('base64')}`;
const { modelBounds } = await import(boundsModuleUrl);
delete globalThis.__AWE_MATRIX_TEST_THREE__;

let skeletonUpdates = 0;
const raw = new THREE.Box3(new THREE.Vector3(0, 0, 0), new THREE.Vector3(1, 1, 1));
const deformed = new THREE.Box3(new THREE.Vector3(10, 20, 30), new THREE.Vector3(11, 21, 31));
const skinned = {
  isMesh: true,
  isSkinnedMesh: true,
  userData: {},
  geometry: { boundingBox: raw },
  skeleton: { update() { skeletonUpdates++; } },
  computeBoundingBox() { this.boundingBox = deformed; },
  matrixWorld: new THREE.Matrix4()
};
const fakeRoot = {
  updateWorldMatrix() {},
  traverse(callback) { callback(skinned); }
};
const measured = modelBounds(fakeRoot);
assert.equal(skeletonUpdates, 1, 'skinned framing must update the skeleton first');
assert.deepEqual(measured.min.toArray(), [10, 20, 30],
  'skinned framing must use deformed rather than raw geometry bounds');

const reframeStart = viewer.indexOf('function frameCurrentModel');
const reframeEnd = viewer.indexOf('function captureCamera', reframeStart);
assert.ok(reframeStart >= 0 && reframeEnd > reframeStart,
  'sampled-pose reframing helper was not found');
const reframeSource = [
  'let modelRoot = null;',
  'let framed = null, billboardsUpdated = 0, skyUpdated = 0;',
  'function frameModel(root, isLevel) { framed = { root, isLevel }; }',
  'function updateBillboards() { billboardsUpdated++; }',
  'function updateSky() { skyUpdated++; }',
  viewer.slice(reframeStart, reframeEnd),
  'export { frameCurrentModel, setRoot, readState };',
  'function setRoot(value) { modelRoot = value; }',
  'function readState() { return { framed, billboardsUpdated, skyUpdated }; }'
].join('\n');
const reframeModuleUrl =
  `data:text/javascript;base64,${Buffer.from(reframeSource).toString('base64')}`;
const reframe = await import(reframeModuleUrl);
assert.equal(reframe.frameCurrentModel(false), false,
  'reframing without a loaded model must be a no-op');
const sampledRoot = {};
reframe.setRoot(sampledRoot);
assert.equal(reframe.frameCurrentModel(true), true,
  'a sampled model must be reframed');
assert.deepEqual(reframe.readState(), {
  framed: { root: sampledRoot, isLevel: true },
  billboardsUpdated: 1,
  skyUpdated: 1
}, 'sampled-pose reframing must refresh camera-following content');

const nativeTimes = new Float32Array([-1, 0, 0, 2]);
const nativeMatrices = matrixValues([1, 2, 3, 5]);

{
  const root = new THREE.Object3D();
  const node = new THREE.Object3D();
  root.add(node);
  root.matrixAutoUpdate = false;
  const standard = new THREE.AnimationClip('wave', 1, []);
  const gltf = makeGltf(root, [node], [standard], [
    clip('wave', [track(0, 0, 1, 'LINEAR')], 0)
  ]);

  await matrixAnimationPlugin(dependencyParser([node], nativeTimes, nativeMatrices))
    .afterRoot(gltf);

  assert.equal(gltf.animations.length, 1, 'the matrix track must merge into its standard clip');
  assert.equal(standard.tracks.length, 1);
  assert.deepEqual(gltf.userData.aweMatrixAnimationStats, { clips: 1, tracks: 1 });
  assert.equal(node.matrixAutoUpdate, false);

  const mixer = new THREE.AnimationMixer(root);
  mixer.clipAction(standard).play();
  mixer.setTime(0.5);
  assertNear(node.matrix.elements[12], 3.5, 'elementwise linear matrix interpolation');
  assert.equal(node.matrixWorldNeedsUpdate, true, 'mixer must dirty matrixWorld');
  root.updateMatrixWorld(false);
  assertNear(node.matrixWorld.elements[12], 3.5, 'matrixWorld through a static parent');
}

{
  const root = new THREE.Object3D();
  const node = new THREE.Object3D();
  root.add(node);
  const gltf = makeGltf(root, [node], [], [
    clip('matrix-only', [track(0, 0, 1, 'STEP_NEXT')])
  ]);

  await matrixAnimationPlugin(dependencyParser([node], nativeTimes, nativeMatrices))
    .afterRoot(gltf);

  const created = assertSingle(gltf.animations);
  assert.equal(created.name, 'matrix-only');
  const interpolant = assertSingle(created.tracks).createInterpolant(new Float32Array(16));
  assertNear(interpolant.evaluate(0)[12], 5, 'StepNext must select the first later knot');
}

await assert.rejects(
  () => runMalformed([
    clip('duplicate', [track(0, 0, 1, 'LINEAR')]),
    clip('duplicate', [track(0, 0, 1, 'LINEAR')])
  ]),
  /duplicated/);

await assert.rejects(
  () => runMalformed([
    clip('duplicate-target', [
      track(0, 0, 1, 'LINEAR'),
      track(0, 0, 1, 'STEP_NEXT')
    ])
  ]),
  /targets node 0 twice/);

// The same Three mixer used by retained capture must evaluate original quadratic controls.
// Analytic translation values distinguish the retained three-second terminal interval from the
// final-knot fallback; a sampled linear channel cannot produce these intermediate positions.
for (const [curveDuration, expected] of [[3, [1, 8, 12, 20]], [0, [1, 9, 16, 36]]]) {
  const root = new THREE.Object3D(), node = new THREE.Object3D();
  root.add(node);
  const definition = { ...track(0, 0, 1, 'GRANNY2_QUADRATIC'), curveDuration };
  const declaration = { ...clip('quadratic', [definition]), duration: 4 };
  const gltf = makeGltf(root, [node], [], [declaration]);
  await matrixAnimationPlugin(dependencyParser([node], new Float32Array([0, 1, 2]), matrixValues([0, 8, 16])))
    .afterRoot(gltf);
  const created = assertSingle(gltf.animations);
  const mixer = new THREE.AnimationMixer(root);
  mixer.clipAction(created).play();
  for (const [index, time] of [.5, 1.5, 2, 3, .5].entries()) {
    mixer.setTime(time);
    assertNear(node.matrix.elements[12], expected[index % expected.length],
      `quadratic mixer with curve interval ${curveDuration} at ${time}`);
  }
  const interpolant = assertSingle(created.tracks).createInterpolant(new Float32Array(16));
  assert.equal(interpolant.evaluate(-1)[12], 0, 'quadratic pre-roll preserves the first control');
  assert.equal(created.duration, 4, 'curve interval must not replace the playback duration');
}

{
  const root = new THREE.Object3D(), node = new THREE.Object3D();
  root.add(node);
  const definition = { ...track(0, 0, 1, 'GRANNY2_QUADRATIC'), curveDuration: 4 };
  const gltf = makeGltf(root, [node], [], [clip('repeated quadratic', [definition])]);
  await matrixAnimationPlugin(dependencyParser([node], nativeTimes, nativeMatrices)).afterRoot(gltf);
  const interpolant = assertSingle(assertSingle(gltf.animations).tracks).createInterpolant(new Float32Array(16));
  assert.equal(interpolant.evaluate(-2)[12], 1, 'negative quadratic knots preserve pre-roll');
  assert.equal(interpolant.evaluate(0)[12], 2, 'coincident quadratic knots retain source control selection');
  assert.equal(interpolant.evaluate(1)[12], Math.fround(37 / 12), 'quadratic repeated knots retain exact float evaluation');
  assert.equal(interpolant.evaluate(0)[12], 2, 'backward sampling must not accumulate matrix deformation');
}

for (const value of [undefined, null, -1, -1e-50, 1e40, '3']) {
  const definition = { ...track(0, 0, 1, 'GRANNY2_QUADRATIC'), curveDuration: value };
  await assert.rejects(() => runMalformed([clip('invalid quadratic duration', [definition])]), /quadratic curve duration/);
}
await assert.rejects(() => runMalformed([clip('duration on linear', [
  { ...track(0, 0, 1, 'LINEAR'), curveDuration: 0 }
])]), /quadratic curve duration/);

console.log('matrix viewer bridge: step, linear, quadratic, retained endpoint duration and malformed inputs ok');

function makeGltf(root, nodes, animations, clips) {
  return {
    scene: root,
    animations,
    userData: {
      aweMatrixAnimations: { version: 1, clips }
    },
    nodes
  };
}

function dependencyParser(nodes, times, matrices) {
  return {
    async getDependency(kind, index) {
      if (kind === 'node') return nodes[index];
      if (kind === 'accessor' && index === 0) {
        return { itemSize: 1, count: times.length, array: times };
      }
      if (kind === 'accessor' && index === 1) {
        return { itemSize: 16, count: times.length, array: matrices };
      }
      return undefined;
    }
  };
}

async function runMalformed(clips) {
  const root = new THREE.Object3D();
  const node = new THREE.Object3D();
  root.add(node);
  const gltf = makeGltf(root, [node], [], clips);
  await matrixAnimationPlugin(dependencyParser([node], nativeTimes, nativeMatrices))
    .afterRoot(gltf);
}

function clip(name, tracks, animation) {
  const value = { name, duration: 1, tracks };
  if (animation !== undefined) value.animation = animation;
  return value;
}

function track(node, input, output, interpolation) {
  return { node, input, output, interpolation };
}

function matrixValues(translations) {
  const values = new Float32Array(translations.length * 16);
  translations.forEach((translation, index) => {
    new THREE.Matrix4().makeTranslation(translation, 0, 0).toArray(values, index * 16);
  });
  return values;
}

function assertSingle(values) {
  assert.equal(values.length, 1);
  return values[0];
}

function assertNear(actual, expected, description) {
  assert.ok(Math.abs(actual - expected) <= 1e-6,
    `${description}: expected ${expected}, got ${actual}`);
}
