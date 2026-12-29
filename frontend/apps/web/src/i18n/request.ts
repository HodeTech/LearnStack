import 'server-only';

import { notFound } from 'next/navigation';
import { getRequestConfig } from 'next-intl/server';

import { optionalPreparedPage } from '@/server/auth/page';
import { assertPublicRequestActive, getPublicRequest } from '@/server/public-request';

import { getAdministrationCatalogue, preferredPageLocale } from './administration-catalogues';
import { getAuthCatalogue } from './auth-catalogues';
import { getPublicCatalogue, publicFormattingOptions } from './catalogues';

export default getRequestConfig(async () => {
  const request = await getPublicRequest();
  if (!request) notFound();
  const prepared = await optionalPreparedPage();
  prepared?.assertActive();
  assertPublicRequestActive(request);
  // English applies only to an admitted non-localized scaffold, never a refusal.
  const contentLocale = prepared
    ? preferredPageLocale(prepared.snapshot)
    : (request.locale ?? 'en');
  const catalogue = getPublicCatalogue(contentLocale);
  const options = publicFormattingOptions(contentLocale);
  if (!prepared)
    return { locale: catalogue.locale, messages: { public: catalogue.messages }, ...options };

  const messages = {
    public: catalogue.messages,
    auth: getAuthCatalogue(contentLocale).messages,
    ...getAdministrationCatalogue(contentLocale).messages,
  };
  return {
    locale: catalogue.locale,
    messages,
    onError: options.onError,
    getMessageFallback({ namespace }) {
      switch (namespace?.split('.', 1)[0]) {
        case 'auth':
          return messages.auth.error.description;
        case 'admin':
          return messages.admin.failure.unavailable;
        case 'profile':
          return messages.profile.unavailable;
        case 'data':
          return messages.data.error.unavailable;
        default:
          return options.getMessageFallback();
      }
    },
  };
});
