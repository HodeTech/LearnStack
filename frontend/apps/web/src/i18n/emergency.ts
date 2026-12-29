// A root layout failure can leave no request catalogue or provider. These two
// labels are the complete client fallback, checked against public.page.error.
export const emergencyLabels = {
  en: { title: 'Something went wrong', retry: 'Try again' },
  tr: { title: 'Bir sorun oluştu', retry: 'Tekrar dene' },
} as const;
