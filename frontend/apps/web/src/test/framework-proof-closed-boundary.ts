// Keep the diagnostic finite. Reject accessors, coercion, inherited values and
// unreadable objects. No message, child output, stack or cause is copied.
function exitStatus(failure: unknown): number | null {
  if (failure === null || typeof failure !== 'object') return null;
  try {
    const status: unknown = Object.getOwnPropertyDescriptor(failure, 'status')?.value;
    return typeof status === 'number' && Number.isInteger(status) && status >= 0 && status <= 255
      ? status
      : null;
  } catch {
    return null;
  }
}

export function closedFrameworkProofSync<T>(operation: () => T): T {
  try {
    return operation();
  } catch (failure) {
    throw Object.assign(new Error('Framework proof refused'), { exitStatus: exitStatus(failure) });
  }
}
