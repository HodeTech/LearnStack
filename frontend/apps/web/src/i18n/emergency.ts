// A root layout failure can leave no request catalogue or provider. These
// labels are the complete client fallback, checked against public.page.error.
export const emergencyLabels = {
  en: {
    title: 'Something went wrong',
    retry: 'Try again',
    reference: 'Share this reference with support',
  },
  tr: {
    title: 'Bir sorun oluştu',
    retry: 'Tekrar dene',
    reference: 'Bu kodu destek ekibine iletin',
  },
} as const;
