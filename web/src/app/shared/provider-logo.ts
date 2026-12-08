import { Component, input } from '@angular/core';

/**
 * A sign-in provider's mark on its buttons: Google's four-colour G, Microsoft's four squares and Facebook's f (drawn, so
 * they're sharp at any size on a transparent background).
 */
@Component({
  selector: 'app-provider-logo',
  template: `
  @switch (provider()) {
    @case ('Google') {
      <svg class="provider-logo" viewBox="0 0 48 48" aria-hidden="true" focusable="false">
        <path fill="#EA4335" d="M24 9.5c3.54 0 6.71 1.22 9.21 3.6l6.85-6.85C35.9 2.38 30.47 0 24 0 14.62 0 6.51 5.38 2.56 13.22l7.98 6.19C12.43 13.72 17.74 9.5 24 9.5z"/>
        <path fill="#4285F4" d="M46.98 24.55c0-1.57-.15-3.09-.38-4.55H24v9.02h12.94c-.58 2.96-2.26 5.48-4.78 7.18l7.73 6c4.51-4.18 7.09-10.36 7.09-17.65z"/>
        <path fill="#FBBC05" d="M10.53 28.59c-.48-1.45-.76-2.99-.76-4.59s.27-3.14.76-4.59l-7.98-6.19C.92 16.46 0 20.12 0 24c0 3.88.92 7.54 2.56 10.78l7.97-6.19z"/>
        <path fill="#34A853" d="M24 48c6.48 0 11.93-2.13 15.89-5.81l-7.73-6c-2.15 1.45-4.92 2.3-8.16 2.3-6.26 0-11.57-4.22-13.47-9.91l-7.98 6.19C6.51 42.62 14.62 48 24 48z"/>
      </svg>
    }
    @case ('Microsoft') {
      <svg class="provider-logo" viewBox="0 0 23 23" aria-hidden="true" focusable="false">
        <rect x="1" y="1" width="10" height="10" fill="#F35325"/>
        <rect x="12" y="1" width="10" height="10" fill="#81BC06"/>
        <rect x="1" y="12" width="10" height="10" fill="#05A6F0"/>
        <rect x="12" y="12" width="10" height="10" fill="#FFBA08"/>
      </svg>
    }
    @case ('Facebook') {
      <svg class="provider-logo" viewBox="0 0 24 24" aria-hidden="true" focusable="false">
        <circle cx="12" cy="12" r="11.6" fill="#FFFFFF"/>
        <path fill="#0866FF" d="M9.101 23.691v-7.98H6.627v-3.667h2.474v-1.58c0-4.085 1.848-5.978 5.858-5.978.401 0 .955.042 1.468.103a8.68 8.68 0 0 1 1.141.195v3.325a8.623 8.623 0 0 0-.653-.036 26.805 26.805 0 0 0-.733-.009c-.707 0-1.259.096-1.675.309a1.686 1.686 0 0 0-.679.622c-.258.42-.374.995-.374 1.752v1.297h3.919l-.386 2.103-.287 1.564h-3.246v8.245C19.396 23.238 24 18.179 24 12.044c0-6.627-5.373-12-12-12s-12 5.373-12 12c0 5.628 3.874 10.35 9.101 11.647Z"/>
      </svg>
    }
  }`,
  styles: [`
    :host { display: inline-flex; vertical-align: middle; }
    .provider-logo { width: 18px; height: 18px; display: inline-flex; align-items: center; justify-content: center; line-height: 1; }
  `],
})
export class ProviderLogo {
  provider = input.required<string>();
}
