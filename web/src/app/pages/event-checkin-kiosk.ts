import { Component, ElementRef, HostListener, OnDestroy, computed, effect, inject, input, signal, viewChild } from '@angular/core';
import { DatePipe, NgTemplateOutlet } from '@angular/common';
import { Api, errorText } from '../core/api';
import { BrandingService } from '../core/branding';
import { userTypeLabels } from '../core/enums';

interface KioskPerson {
  userId: number; displayName: string; userType: number; unit: string | null; going: boolean;
  checkedInAt: string | null; canUndo: boolean;
  /** Has a profile photo (signed in, it's this document; by link, it comes from the link's photo address). */
  hasPhoto?: boolean; photoDocumentId?: number | null;
}

/** How long the station waits after the last tap or keystroke before it clears the name and starts over. */
const IDLE_MS = 30_000;
/** How long "You're checked in" stays up before the next person's turn. */
const DONE_MS = 4_000;
/** How long "Check in …?" waits before checking the person in on its own and going back to the search. */
const AUTO_CHECKIN_MS = 10_000;
/** How long "… is checked in" stays above the search after an automatic check-in. */
const NOTICE_MS = 5_000;
/** How often the list is reloaded (to pick up check-ins made on phones and by leaders). */
const REFRESH_MS = 60_000;

/**
 * The check-in station: a page for a shared tablet or laptop at the sign-in table. Members start typing their name, tap
 * it, and are checked in. It covers the whole window (no menu) and offers full screen, which browsers only allow after a
 * tap. Two ways in: a signed-in member opens it in its own window from the event page (/events/:id/checkin), or a
 * locked-down computer opens the event's check-in link (/checkin/:token) without signing in; by link, people can also
 * check out.
 */
@Component({
  imports: [DatePipe, NgTemplateOutlet],
  template: `
  <div class="kiosk" (pointerdown)="touched()" (keydown)="touched()">
    <header class="kiosk-top">
      <div>
        <div class="kiosk-site">{{ brand.shown().siteName }}</div>
        @if (data(); as d) {
          <h1>{{ d.title }}</h1>
          <div class="kiosk-when">{{ d.startDateTime | date: 'EEE MMM d, h:mm a' }} · <strong>{{ presentCount() }}</strong> checked in</div>
        } @else { <h1>Check-in</h1> }
      </div>
      <div class="kiosk-tools">
        @if (canFullScreen) {
          <button type="button" class="secondary" (click)="toggleFullScreen()">{{ fullScreen() ? 'Exit full screen' : '⛶ Full screen' }}</button>
        }
        @if (!token()) { <button type="button" class="secondary" (click)="close()">Close</button> }
      </div>
    </header>

    @if (!fullScreen() && !hintDismissed()) {
      <div class="kiosk-hint">
        @if (canFullScreen) {
          <span>For the sign-in table, tap <strong>Full screen</strong> (or press <kbd>F11</kbd>) so the browser's menus are out of the way.</span>
          <span class="kiosk-hint-actions"><button type="button" (click)="toggleFullScreen()">Go full screen</button>
            <button type="button" class="secondary" (click)="hintDismissed.set(true)">Not now</button></span>
        } @else {
          <span>To fill the screen on an iPhone or iPad, use <strong>Share → Add to Home Screen</strong> and open it from there, or turn the device sideways.</span>
          <span class="kiosk-hint-actions"><button type="button" class="secondary" (click)="hintDismissed.set(true)">OK</button></span>
        }
      </div>
    }

    <section class="kiosk-body">
      @if (loadErr()) {
        <div class="kiosk-panel"><p class="error">{{ loadErr() }}</p>
          <button type="button" (click)="load()">Try again</button></div>
      } @else if (done(); as p) {
        <div class="kiosk-panel kiosk-done" role="status">
          <div class="kiosk-check" aria-hidden="true">✓</div>
          <h2>Welcome, {{ firstName(p.displayName) }}!</h2>
          <p>You're checked in.</p>
          <button type="button" class="secondary" (click)="reset()">Next person</button>
        </div>
      } @else if (chosen(); as p) {
        <div class="kiosk-panel">
          @if (p.checkedInAt) {
            <ng-container *ngTemplateOutlet="bigPhoto; context: { $implicit: p }" />
            <h2>{{ p.displayName }}</h2>
            <p>Checked in at {{ p.checkedInAt | date: 'h:mm a' }}.</p>
            <div class="kiosk-actions">
              <button type="button" (click)="reset()">OK</button>
              @if (p.canUndo) {
                <button type="button" class="secondary" [disabled]="busy()" (click)="undo(p)">{{ token() ? 'Check out' : "That wasn't me – undo" }}</button>
              }
            </div>
          } @else {
            <ng-container *ngTemplateOutlet="bigPhoto; context: { $implicit: p }" />
            <h2>Check in {{ p.displayName }}?</h2>
            @if (p.unit) { <p class="muted">{{ p.unit }}</p> }
            @if (countdown() !== null) {
              <!-- Counts down, then checks them in on its own (tap Back if it's the wrong name). -->
              <div class="kiosk-countdown" role="timer" [attr.aria-label]="'Checking in automatically in ' + countdown() + ' seconds'">
                <svg viewBox="0 0 100 100" aria-hidden="true">
                  <circle class="track" cx="50" cy="50" r="44" />
                  <circle class="ring" cx="50" cy="50" r="44" pathLength="100" [style.animation-duration.ms]="autoMs" />
                </svg>
                <span class="kiosk-countdown-n" aria-hidden="true">{{ countdown() }}</span>
              </div>
              <p class="small muted">Checking you in automatically…</p>
            }
            <div class="kiosk-actions">
              <button type="button" class="kiosk-yes" [disabled]="busy()" (click)="checkIn(p)">Yes, check me in</button>
              <button type="button" class="secondary" [disabled]="busy()" (click)="back()">Back</button>
            </div>
          }
          @if (err()) { <p class="error">{{ err() }}</p> }
        </div>
      } @else {
        @if (notice()) { <div class="kiosk-notice" role="status">{{ notice() }}</div> }
        <label class="kiosk-label" for="kiosk-q">Start typing your name</label>
        <input #search id="kiosk-q" class="kiosk-search" type="search" autocomplete="off" autocapitalize="words" spellcheck="false"
          placeholder="Your name" [value]="q()" (input)="q.set(search.value)" (keydown.enter)="enter()">
        @if (err()) { <p class="error">{{ err() }}</p> }
        @if (q().trim()) {
          <ul class="kiosk-results">
            @for (p of matches(); track p.userId) {
              <li><button type="button" class="kiosk-person" [class.in]="p.checkedInAt" (click)="choose(p)">
                @if (photos()[p.userId]; as src) { <img class="kiosk-photo" [src]="src" alt=""> }
                @else { <span class="kiosk-photo kiosk-initials" aria-hidden="true">{{ initials(p.displayName) }}</span> }
                <span class="kiosk-name">{{ p.displayName }}</span>
                <span class="kiosk-meta">{{ p.unit || types[p.userType] }}</span>
                @if (p.checkedInAt) { <span class="kiosk-badge">✓ Checked in</span> }
              </button></li>
            } @empty {
              <li class="kiosk-none">No one by that name. Check the spelling, or ask a leader to add you.</li>
            }
            @if (more()) { <li class="kiosk-none">Keep typing to see more names…</li> }
          </ul>
        } @else if (data()) {
          <p class="kiosk-tip">Type the first few letters of your first or last name, then tap your name.</p>
        } @else { <p class="kiosk-tip">Loading…</p> }
      }
    </section>
    <!-- The person's photo (or initials), large, on the confirmation screens. -->
    <ng-template #bigPhoto let-p>
      @if (photos()[p.userId]; as src) { <img class="kiosk-photo big" [src]="src" alt=""> }
      @else { <span class="kiosk-photo kiosk-initials big" aria-hidden="true">{{ initials(p.displayName) }}</span> }
    </ng-template>
  </div>`,
  styles: `
    /* Covers the site's menu bar: this window is only for checking in. */
    .kiosk { position: fixed; inset: 0; z-index: 1000; background: var(--bg); overflow: auto; display: flex; flex-direction: column; font-size: 1.15rem; }
    .kiosk-top { background: var(--header-bg); color: var(--header-text); display: flex; justify-content: space-between; align-items: center; gap: 1rem; padding: .8rem 1.4rem; flex-wrap: wrap; }
    .kiosk-top h1 { margin: .1rem 0; font-size: 1.7rem; }
    .kiosk-site { font-size: .9rem; opacity: .85; }
    .kiosk-when { font-size: 1rem; opacity: .95; }
    .kiosk-tools { display: flex; gap: .5rem; }
    .kiosk-hint { background: #fff8e1; border-bottom: 1px solid var(--line); padding: .7rem 1.4rem; display: flex; gap: 1rem; align-items: center; justify-content: space-between; flex-wrap: wrap; font-size: 1rem; }
    .kiosk-hint-actions { display: flex; gap: .5rem; }
    kbd { border: 1px solid var(--line); border-radius: 4px; padding: 0 .3rem; background: #fff; font-family: inherit; }
    .kiosk-body { flex: 1; width: 100%; max-width: 760px; margin: 0 auto; padding: 2rem 1.2rem; }
    .kiosk-label { display: block; font-size: 1.6rem; font-weight: 700; margin-bottom: .6rem; text-align: center; }
    .kiosk-search { width: 100%; font-size: 2rem; padding: .8rem 1rem; border-radius: 12px; border: 2px solid var(--line); }
    .kiosk-search:focus { border-color: var(--button-bg); outline: none; box-shadow: 0 0 0 4px rgba(0,0,0,.06); }
    .kiosk-tip { text-align: center; color: var(--muted); margin-top: 1.5rem; }
    .kiosk-results { list-style: none; padding: 0; margin: 1rem 0 0; display: flex; flex-direction: column; gap: .5rem; }
    .kiosk-person { width: 100%; display: flex; align-items: center; gap: .8rem; text-align: left; padding: 1rem 1.2rem; font-size: 1.35rem;
      background: var(--card); color: var(--ink); border: 1px solid var(--line); border-radius: 12px; cursor: pointer; }
    .kiosk-person:hover, .kiosk-person:focus-visible { border-color: var(--button-bg); }
    .kiosk-name { font-weight: 700; }
    .kiosk-photo { width: 52px; height: 52px; border-radius: 50%; object-fit: cover; flex: 0 0 auto; background: var(--bg); }
    .kiosk-photo.big { width: 120px; height: 120px; display: flex; margin: 0 auto .8rem; }
    .kiosk-initials { display: inline-flex; align-items: center; justify-content: center; font-weight: 700; font-size: 1.1rem;
      color: var(--header-text); background: var(--header-bg); }
    .kiosk-initials.big { font-size: 2.6rem; }
    .kiosk-meta { color: var(--muted); font-size: 1rem; flex: 1; }
    .kiosk-person.in { opacity: .8; }
    .kiosk-badge { color: var(--green-2); font-size: 1rem; font-weight: 600; white-space: nowrap; }
    .kiosk-none { text-align: center; color: var(--muted); padding: 1rem; }
    .kiosk-panel { background: var(--card); border-radius: 16px; padding: 2rem; text-align: center; box-shadow: 0 4px 18px rgba(0,0,0,.08); }
    .kiosk-panel h2 { font-size: 2rem; margin: 0 0 .5rem; }
    .kiosk-actions { display: flex; gap: .8rem; justify-content: center; flex-wrap: wrap; margin-top: 1.4rem; }
    .kiosk-actions button, .kiosk-done button { font-size: 1.25rem; padding: .8rem 1.6rem; }
    .kiosk-yes { font-size: 1.5rem !important; padding: 1rem 2.2rem !important; }
    .kiosk-check { font-size: 4.5rem; line-height: 1; color: var(--green-2); }
    .kiosk-countdown { position: relative; width: 112px; height: 112px; margin: 1.2rem auto .3rem; }
    .kiosk-countdown svg { width: 100%; height: 100%; transform: rotate(-90deg); }
    .kiosk-countdown circle { fill: none; stroke-width: 8; }
    .kiosk-countdown .track { stroke: var(--line); }
    /* Empties over the countdown (its length is set from the component). */
    .kiosk-countdown .ring { stroke: var(--button-bg); stroke-linecap: round; stroke-dasharray: 100; stroke-dashoffset: 0;
      animation-name: kiosk-drain; animation-timing-function: linear; animation-fill-mode: forwards; }
    @keyframes kiosk-drain { to { stroke-dashoffset: 100; } }
    @media (prefers-reduced-motion: reduce) { .kiosk-countdown .ring { animation: none; } }
    .kiosk-countdown-n { position: absolute; inset: 0; display: flex; align-items: center; justify-content: center; font-size: 2.4rem; font-weight: 700; }
    .kiosk-notice { background: #e6f4ea; color: var(--green); border: 1px solid #b7dfc3; border-radius: 12px; padding: .8rem 1rem;
      text-align: center; font-size: 1.3rem; font-weight: 600; margin-bottom: 1.2rem; }
  `,
})
export class EventCheckinKioskPage implements OnDestroy {
  api = inject(Api);
  brand = inject(BrandingService);
  /** The event, for a signed-in member's station (/events/:id/checkin). */
  id = input<string>('');
  /** The event's check-in link (/checkin/:token): no sign-in, and people can also check out. */
  token = input<string>('');
  types = userTypeLabels;
  /** Where the station's data comes from: the check-in link, or the signed-in member's station for the event. */
  private base = () => this.token() ? `/api/kiosk/${encodeURIComponent(this.token())}` : `/api/events/${this.id()}/attendance/kiosk`;

  /** Photos (object URLs) by member, loaded for the names on screen. */
  photos = signal<Record<number, string>>({});
  private photoLoading = new Set<number>();
  private loadPhotos = effect(() => {
    const people = [...this.matches()];
    const chosen = this.chosen(); if (chosen) people.push(chosen);
    for (const p of people) {
      if (!p.hasPhoto || this.photoLoading.has(p.userId)) continue;
      this.photoLoading.add(p.userId);
      const url = this.token() ? `${this.base()}/photos/${p.userId}`
        : p.photoDocumentId ? `/api/documents/${p.photoDocumentId}?inline=true` : null;
      if (url) this.api.blobUrl(url).then(u => this.photos.update(x => ({ ...x, [p.userId]: u }))).catch(() => {});
    }
  });
  initials = (name: string) => name.split(/\s+/).filter(Boolean).slice(0, 2).map(w => w[0]).join('').toUpperCase();

  data = signal<{ id: number; title: string; startDateTime: string; people: KioskPerson[] } | null>(null);
  q = signal('');
  chosen = signal<KioskPerson | null>(null);
  /** Seconds left before the chosen person is checked in automatically (null: no countdown running). */
  countdown = signal<number | null>(null);
  /** "… is checked in", above the search after an automatic check-in. */
  notice = signal('');
  readonly autoMs = AUTO_CHECKIN_MS;
  private autoTimer?: ReturnType<typeof setInterval>;
  private noticeTimer?: ReturnType<typeof setTimeout>;
  done = signal<KioskPerson | null>(null);
  busy = signal(false);
  err = signal('');
  loadErr = signal('');
  fullScreen = signal(!!document.fullscreenElement);
  hintDismissed = signal(false);
  /** iPhones don't offer full screen to pages. */
  canFullScreen = !!document.fullscreenEnabled;

  private search = viewChild<ElementRef<HTMLInputElement>>('search');
  private idle?: ReturnType<typeof setTimeout>;
  private doneTimer?: ReturnType<typeof setTimeout>;
  private refresh?: ReturnType<typeof setInterval>;
  private static readonly shown = 8;

  presentCount = computed(() => (this.data()?.people ?? []).filter(p => p.checkedInAt).length);

  /** Names where every word typed starts one of the name's words ("jo sm" finds John Smith); those coming first. */
  private allMatches = computed(() => {
    const words = this.norm(this.q()).split(' ').filter(Boolean);
    if (!words.length) return [];
    return (this.data()?.people ?? [])
      .filter(p => { const parts = this.norm(p.displayName).split(' '); return words.every(w => parts.some(n => n.startsWith(w))); })
      .sort((a, b) => Number(b.going) - Number(a.going) || a.displayName.localeCompare(b.displayName));
  });
  matches = computed(() => this.allMatches().slice(0, EventCheckinKioskPage.shown));
  more = computed(() => this.allMatches().length > EventCheckinKioskPage.shown);

  private norm = (s: string) => s.normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase().replace(/[^a-z0-9' -]/g, ' ').replace(/[-\s]+/g, ' ').trim();
  firstName = (name: string) => name.split(' ')[0];

  async ngOnInit() {
    document.title = 'Check-in';
    await this.load();
    this.focusSearch();
    this.refresh = setInterval(() => { if (!this.chosen() && !this.busy()) this.load(true); }, REFRESH_MS);
  }

  ngOnDestroy() {
    clearTimeout(this.idle); clearTimeout(this.doneTimer); clearInterval(this.refresh); this.stopCountdown(); clearTimeout(this.noticeTimer);
    for (const u of Object.values(this.photos())) URL.revokeObjectURL(u);
  }

  @HostListener('document:fullscreenchange')
  onFullScreenChange() { this.fullScreen.set(!!document.fullscreenElement); this.focusSearch(); }

  async load(quiet = false) {
    try {
      this.data.set(await this.api.get(this.base()));
      this.loadErr.set('');
    } catch (e) { if (!quiet || !this.data()) this.loadErr.set(errorText(e)); }
  }

  /** Any tap or key: starts the wait before the station clears itself. */
  touched() {
    clearTimeout(this.idle);
    this.idle = setTimeout(() => { if (!this.busy()) this.reset(); }, IDLE_MS);
  }

  focusSearch() { setTimeout(() => this.search()?.nativeElement.focus(), 0); }

  /** Asks "Check in …?"; unless they tap Back, they're checked in automatically when the countdown runs out. */
  choose(p: KioskPerson) {
    this.err.set(''); this.chosen.set(p);
    if (!p.checkedInAt) this.startCountdown(p);
  }

  back() { this.stopCountdown(); this.chosen.set(null); this.focusSearch(); }

  private startCountdown(p: KioskPerson) {
    this.stopCountdown();
    const deadline = Date.now() + AUTO_CHECKIN_MS;
    this.countdown.set(Math.ceil(AUTO_CHECKIN_MS / 1000));
    this.autoTimer = setInterval(() => {
      const left = deadline - Date.now();
      if (left > 0) { this.countdown.set(Math.ceil(left / 1000)); return; }
      this.stopCountdown();
      if (this.chosen()?.userId === p.userId && !this.busy()) this.set(p, true, true);
    }, 200);
  }

  private stopCountdown() { clearInterval(this.autoTimer); this.autoTimer = undefined; this.countdown.set(null); }

  /** Enter with just one name showing picks it. */
  enter() { const m = this.allMatches(); if (m.length === 1) this.choose(m[0]); }

  async checkIn(p: KioskPerson) { await this.set(p, true); }
  async undo(p: KioskPerson) { await this.set(p, false); }

  /** auto: the countdown ran out, so it goes straight back to the search (with a note) instead of the welcome. */
  private async set(p: KioskPerson, present: boolean, auto = false) {
    this.stopCountdown();
    this.busy.set(true); this.err.set('');
    try {
      const r = await this.api.put<any>(this.token() ? `${this.base()}/attendance/${p.userId}` : `${this.base()}/${p.userId}`, { present });
      const updated = { ...p, checkedInAt: r.checkedInAt ?? null, canUndo: !!r.canUndo };
      this.data.update(d => d && ({ ...d, people: d.people.map(x => x.userId === p.userId ? updated : x) }));
      if (present && auto) {
        this.reset();
        this.showNotice(`✓ ${p.displayName} is checked in.`);
      } else if (present) {
        this.chosen.set(null); this.q.set(''); this.done.set(updated);
        clearTimeout(this.doneTimer);
        this.doneTimer = setTimeout(() => this.reset(), DONE_MS);
      } else { this.reset(); this.showNotice(`${p.displayName} is checked out.`); }
    } catch (e) { this.err.set(errorText(e)); }
    this.busy.set(false);
  }

  private showNotice(text: string) {
    this.notice.set(text);
    clearTimeout(this.noticeTimer);
    this.noticeTimer = setTimeout(() => this.notice.set(''), NOTICE_MS);
  }

  /** Back to an empty search for the next person. */
  reset() {
    clearTimeout(this.doneTimer); this.stopCountdown();
    this.done.set(null); this.chosen.set(null); this.q.set(''); this.err.set('');
    this.focusSearch();
  }

  async toggleFullScreen() {
    try {
      if (document.fullscreenElement) await document.exitFullscreen();
      else await document.documentElement.requestFullscreen();
    } catch { /* the browser said no (e.g. not from a tap): the F11 hint stays up */ }
  }

  close() {
    if (document.fullscreenElement) document.exitFullscreen().catch(() => {});
    window.close();
    // Not opened by the event page (e.g. the address was typed in): go back to the event instead.
    setTimeout(() => { if (!window.closed) location.href = location.href.replace(/\/checkin(\?.*)?$/, ''); }, 200);
  }
}
