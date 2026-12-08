import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import qrcode from 'qrcode-generator';
import { Api, errorText } from '../core/api';
import { Auth } from '../core/auth';

interface MfaStatus { enabled: boolean; method: 'authenticator' | 'email' | null; recoveryCodesLeft: number; hasPassword: boolean; sentTo: string; canChange: boolean }

/**
 * Your two-step verification (on your profile): set it up with an authenticator app (QR code) or email codes, see the
 * recovery codes once, get new ones, or turn it off. It applies to email-and-password sign-in only.
 */
@Component({
  selector: 'app-mfa-settings',
  imports: [FormsModule],
  template: `
  @if (status(); as s) {
    <div class="card">
      <h2 style="margin-top:0">Two-step verification</h2>
      <p class="small muted">When you sign in with your email and password, also ask for a code from your phone or email. Signing in with Google,
        Microsoft, Apple or Facebook doesn't ask for it.</p>
      @if (err()) { <div class="error small">{{ err() }}</div> }
      @if (ok()) { <div class="ok small">{{ ok() }}</div> }

      @if (codes().length) {
        <div class="warn">
          <strong>Your recovery codes</strong>
          <p class="small">If you can't get a code (a lost phone, no email), each of these signs you in once. Keep them somewhere safe, like a
            password manager. They won't be shown again.</p>
          <pre class="recovery-codes">{{ codes().join('\\n') }}</pre>
          <div class="actions"><button class="small" (click)="copyCodes()">Copy</button><button class="small secondary" (click)="downloadCodes()">Download</button>
            <button class="small secondary" (click)="codes.set([])">I've saved them</button></div>
        </div>
      }

      @if (s.enabled) {
        <div class="between admin-row"><span>On, with {{ s.method === 'authenticator' ? 'an authenticator app' : 'email codes to ' + s.sentTo }}</span>
          <span class="badge green">On</span></div>
        <div class="small muted">{{ s.recoveryCodesLeft }} recovery code{{ s.recoveryCodesLeft === 1 ? '' : 's' }} left.</div>
        @if (s.canChange) {
          @if (action()) {
            <div style="margin-top:.6rem">
              <label>{{ useRecovery ? 'A recovery code' : (s.method === 'email' ? 'The code we email you' : 'The code from your authenticator app') }}
                <input [(ngModel)]="code" autocomplete="one-time-code" [attr.inputmode]="useRecovery ? 'text' : 'numeric'"></label>
              <div class="actions">
                @if (s.method === 'email' && !useRecovery) { <button class="small secondary" (click)="sendEmail()">Email me a code</button> }
                <button class="small" [class.danger]="action() === 'disable'" [disabled]="busy() || !code.trim()" (click)="confirmAction()">
                  {{ action() === 'disable' ? 'Turn off' : 'Get new recovery codes' }}</button>
                <button class="small secondary" (click)="action.set(null)">Cancel</button>
              </div>
              <a href="" class="small" (click)="$event.preventDefault(); useRecovery = !useRecovery; code = ''">{{ useRecovery ? 'Use a code instead' : 'Use a recovery code' }}</a>
            </div>
          } @else {
            <div class="actions" style="margin-top:.6rem">
              <button class="small secondary" (click)="startAction('codes')">New recovery codes</button>
              <button class="small danger" (click)="startAction('disable')">Turn off</button>
            </div>
          }
        }
      } @else if (setup(); as st) {
        @if (st.kind === 'authenticator') {
          <ol class="small" style="padding-left:1.2rem">
            <li>Open an authenticator app (Google Authenticator, Microsoft Authenticator, Authy, 1Password…) and add an account.</li>
            <li>Scan this code, or type the key.</li>
            <li>Enter the 6-digit code the app shows.</li>
          </ol>
          <img [src]="qr()" alt="QR code for your authenticator app" style="width:200px;max-width:100%;image-rendering:pixelated">
          <div class="small">Key: <code>{{ st.key }}</code></div>
        } @else {
          <p class="small">We emailed a 6-digit code to <strong>{{ st.sentTo }}</strong>. Enter it to turn on email codes.</p>
        }
        <label style="margin-top:.6rem">Code <input [(ngModel)]="code" autocomplete="one-time-code" inputmode="numeric"></label>
        <div class="actions">
          <button [disabled]="busy() || !code.trim()" (click)="confirmSetup()">Turn on</button>
          @if (st.kind === 'email') { <button class="secondary" (click)="sendEmail()">Email me another code</button> }
          <button class="secondary" (click)="setup.set(null); code = ''">Cancel</button>
        </div>
      } @else {
        <div class="between admin-row"><span>Off</span><span class="badge">Off</span></div>
        @if (!s.hasPassword) { <p class="small muted">You sign in with Google, Microsoft, Apple or Facebook only, so there's nothing to protect yet.</p> }
        @if (s.canChange) {
          <div class="actions" style="margin-top:.6rem">
            <button class="small" (click)="startAuthenticator()">Use an authenticator app</button>
            <button class="small secondary" (click)="startEmail()">Use email codes</button>
          </div>
        } @else { <p class="small muted">Two-step verification can't be changed while emulating.</p> }
      }
    </div>
  }`,
  styles: [`.recovery-codes { background: var(--card); padding: .6rem; border-radius: 6px; columns: 2; font-size: 1rem; letter-spacing: .05em; }`],
})
export class MfaSettings {
  private api = inject(Api);
  private auth = inject(Auth);
  status = signal<MfaStatus | null>(null);
  setup = signal<{ kind: 'authenticator'; key: string; uri: string } | { kind: 'email'; sentTo: string } | null>(null);
  action = signal<'disable' | 'codes' | null>(null);
  codes = signal<string[]>([]);
  err = signal(''); ok = signal(''); busy = signal(false);
  code = ''; useRecovery = false;

  /** The QR code of the authenticator key (otpauth://). */
  qr = computed(() => {
    const st = this.setup();
    if (st?.kind !== 'authenticator') return '';
    const q = qrcode(0, 'M'); q.addData(st.uri); q.make();
    return q.createDataURL(5, 2);
  });

  async ngOnInit() { await this.load(); }
  private async load() { try { this.status.set(await this.api.get<MfaStatus>('/api/auth/mfa')); } catch (e) { this.err.set(errorText(e)); } }

  /** Turning it on or off ends other sessions: the answer carries this session's new token. */
  private keepSignedIn(r: any) { if (r?.token) this.auth.setToken(r.token); }

  private async run(f: () => Promise<void>) {
    this.busy.set(true); this.err.set(''); this.ok.set('');
    try { await f(); } catch (e) { this.err.set(errorText(e)); }
    this.busy.set(false);
  }

  startAuthenticator() {
    this.run(async () => {
      const r = await this.api.post<any>('/api/auth/mfa/authenticator/start');
      this.keepSignedIn(r); this.code = '';
      this.setup.set({ kind: 'authenticator', key: r.key, uri: r.uri });
    });
  }

  startEmail() {
    this.run(async () => {
      const r = await this.api.post<any>('/api/auth/mfa/email/send');
      this.code = '';
      this.setup.set({ kind: 'email', sentTo: r.sentTo });
    });
  }

  sendEmail() {
    this.run(async () => { const r = await this.api.post<any>('/api/auth/mfa/email/send'); this.ok.set(`A code is on its way to ${r.sentTo}.`); });
  }

  confirmSetup() {
    const kind = this.setup()!.kind;
    this.run(async () => {
      const r = await this.api.post<any>(`/api/auth/mfa/${kind}/confirm`, { code: this.code });
      this.keepSignedIn(r);
      this.codes.set(r.recoveryCodes ?? []);
      this.setup.set(null); this.code = '';
      this.ok.set('Two-step verification is on.');
      await this.load();
    });
  }

  startAction(a: 'disable' | 'codes') { this.action.set(a); this.code = ''; this.useRecovery = false; this.err.set(''); this.ok.set(''); }

  confirmAction() {
    const a = this.action()!;
    this.run(async () => {
      if (a === 'disable') {
        const r = await this.api.post<any>('/api/auth/mfa/disable', { code: this.code, recovery: this.useRecovery });
        this.keepSignedIn(r);
        this.ok.set('Two-step verification is off.');
      } else {
        const r = await this.api.post<any>('/api/auth/mfa/recovery-codes', { code: this.code, recovery: this.useRecovery });
        this.codes.set(r.recoveryCodes ?? []);
      }
      this.action.set(null); this.code = '';
      await this.load();
    });
  }

  async copyCodes() {
    try { await navigator.clipboard.writeText(this.codes().join('\n')); this.ok.set('Recovery codes copied.'); } catch { this.err.set('Select the codes to copy them.'); }
  }

  downloadCodes() {
    const a = document.createElement('a');
    a.href = URL.createObjectURL(new Blob([this.codes().join('\r\n') + '\r\n'], { type: 'text/plain' }));
    a.download = 'recovery-codes.txt'; a.click();
    setTimeout(() => URL.revokeObjectURL(a.href), 1000);
  }
}
