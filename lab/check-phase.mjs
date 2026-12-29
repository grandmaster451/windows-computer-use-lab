import assert from 'node:assert/strict';
import { pathToFileURL } from 'node:url';
import { withWindowsPhase } from './windows-phase.mjs';

// Use the installed Windows client with an inert transport. No helper is started.
const { WindowsComputerUseClientBase } = await import(pathToFileURL(process.argv[2]));
const kernelMarker = {};
let closed = 0;
let requests = 0;
function createClient() {
  return new WindowsComputerUseClientBase({ transport: {
    async request() { requests++; return []; },
    async close() { closed++; },
  } });
}
const signal = new AbortController().signal;
let actions = 0;
await assert.rejects(withWindowsPhase(
  () => ({ target: 'windows' }), signal, () => { actions++; },
), /requires a client with close/);
assert.equal(actions, 0);
let previous;
for (let phase = 0; phase < 2; phase++) {
  const result = await withWindowsPhase(createClient, signal, async client => {
    assert.notEqual(client, previous);
    previous = client;
    assert.equal(Object.keys(client).includes('close'), false);
    await client.list_apps();
    await client.list_apps();
    assert.equal(closed, phase);
    return kernelMarker;
  });
  assert.equal(result, kernelMarker);
  assert.equal(closed, phase + 1);
  await assert.rejects(previous.list_apps());
}
assert.equal(requests, 4);
await assert.rejects(withWindowsPhase(createClient, signal, () => { throw Error('readback failed'); }), /readback failed/);
const stop = new AbortController();
await assert.rejects(withWindowsPhase(createClient, stop.signal, () => {
  stop.abort(Error('owner stopped'));
  return new Promise(() => {});
}), /owner stopped/);
await assert.rejects(withWindowsPhase(createClient, stop.signal, () => assert.fail()), /owner stopped/);
assert.equal(closed, 4);
const interrupt = new AbortController();
await assert.rejects(withWindowsPhase(createClient, interrupt.signal, () => {
  interrupt.abort(Error('interrupted'));
  throw Error('simultaneous input error');
}), /interrupted/);
assert.equal(closed, 5);
const early = new AbortController();
const pending = withWindowsPhase(createClient, early.signal, () => { actions++; });
early.abort(Error('before input'));
await assert.rejects(pending, /before input/);
assert.equal(actions, 0);
assert.equal(closed, 6);

// A closed JS object alone is insufficient. Wait for the underlying transport.
let finishClose;
let settled = false;
const delayed = withWindowsPhase(() => new WindowsComputerUseClientBase({ transport: {
  close() { return new Promise(resolve => { finishClose = resolve; }); },
} }), signal, () => kernelMarker).then(value => { settled = true; return value; });
await new Promise(resolve => setImmediate(resolve));
assert.equal(typeof finishClose, 'function');
assert.equal(settled, false);
finishClose();
assert.equal(await delayed, kernelMarker);
await assert.rejects(withWindowsPhase(() => new WindowsComputerUseClientBase({ transport: {
  async close() { throw Error('transport failed'); },
} }), signal, () => kernelMarker), /transport failed/);
await assert.rejects(withWindowsPhase(() => ({
  async close() { throw Error('release failed'); },
}), signal, () => { throw Error('action failed'); }), error =>
  error instanceof AggregateError && error.errors.map(e => e.message).join('/') === 'action failed/release failed');
console.log('PASS: client preflight, two phases, stale handles, cancellation races and delayed or failed close.');
