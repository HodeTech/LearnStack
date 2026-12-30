import type { Config } from 'tailwindcss';

/**
 * Shared Tailwind preset. Tenant theme tokens are layered on top at the app's
 * layout level via CSS custom properties (`--ls-primary`, `--ls-bg`, …).
 * See standards 07 § Tenant Branding.
 */
export const learnstackTailwindPreset = {
  theme: {
    extend: {
      colors: {
        'ls-primary': 'var(--ls-primary)',
        'ls-bg': 'var(--ls-bg)',
        'ls-fg': 'var(--ls-fg)',
        'ls-muted': 'var(--ls-muted)',
      },
      fontFamily: {
        sans: ['var(--ls-font-sans)'],
      },
    },
  },
} satisfies Partial<Config>;
