/** True only in the online demo build (`VITE_DEMO_MODE=true`). Hides editing; the server blocks it as well. */
export function isDemoMode(): boolean {
  return import.meta.env['VITE_DEMO_MODE'] === 'true';
}
