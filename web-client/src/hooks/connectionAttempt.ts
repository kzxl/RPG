/** Cleanup belongs to one attempt, including StrictMode's discarded first mount. */
export function observeConnectionAttempt(pending: Promise<void>, onFailure: () => void) {
  let aborted = false;
  return {
    abort() { aborted = true; },
    settled: pending.catch(() => { if (!aborted) onFailure(); }),
  };
}
