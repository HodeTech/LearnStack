export function formatSessionDeadline(locale: string, expiresAt: number): string {
  return new Intl.DateTimeFormat(locale, {
    timeZone: 'UTC',
    dateStyle: 'medium',
    timeStyle: 'long',
  }).format(expiresAt);
}
