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

console.log('matrix viewer bridge: ok');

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
