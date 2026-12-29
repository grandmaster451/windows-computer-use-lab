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
await assert.rejects(withWindowsPhase(() => ({
  async close() { throw Error('release failed'); },
}), signal, () => { throw Error('action failed'); }), error =>
  error instanceof AggregateError && error.errors.map(e => e.message).join('/') === 'action failed/release failed');
console.log('PASS: two multi-action phases, closed-client rejection, action error, stop, pre-cancel and cleanup error.');
