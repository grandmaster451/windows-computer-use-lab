// Host-side integration example. The owner of one approved UI phase calls this
// once around all its actions and the final readback. Pass a fresh Windows client.
export async function withWindowsPhase(createClient, signal, interact) {
  signal.throwIfAborted();
  const client = createClient();
  let interrupt;
  const stopped = new Promise((_, reject) => { interrupt = reject; });
  const onStop = () => interrupt(signal.reason);
  signal.addEventListener('abort', onStop, { once: true });
  let actionError;
  let failed = false;
  try {
    signal.throwIfAborted();
    return await Promise.race([stopped, interact(client, signal)]);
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
