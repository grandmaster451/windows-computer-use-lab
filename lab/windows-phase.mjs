// Host-side integration example. The owner of one approved UI phase calls this
// once around all its actions and the final readback. Pass a fresh Windows client.
export async function withWindowsPhase(createClient, signal, interact) {
  signal.throwIfAborted();
  const client = createClient();
  if (typeof client?.close !== 'function') {
    throw new TypeError('Windows phase requires a client with close() before input');
  }
  let interrupt;
  const stopped = new Promise((_, reject) => { interrupt = reject; });
  const onStop = () => interrupt(signal.reason);
  signal.addEventListener('abort', onStop, { once: true });
  let actionError;
  let failed = false;
  try {
    // Register both rejection handlers before an action can cancel and throw synchronously.
    const action = Promise.resolve().then(() => {
      signal.throwIfAborted();
      return interact(client, signal);
    });
    return await Promise.race([stopped, action]);
  } catch (error) {
    failed = true;
    actionError = error;
    throw error;
  } finally {
    signal.removeEventListener('abort', onStop);
    try {
      await client.close();
    } catch (cleanupError) {
      if (failed) throw new AggregateError([actionError, cleanupError], 'Action and cleanup failed');
      throw cleanupError;
    }
  }
}
