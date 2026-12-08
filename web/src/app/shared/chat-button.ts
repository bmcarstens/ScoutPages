import { Component, computed, inject, input, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Api, errorText } from '../core/api';
import { Auth } from '../core/auth';
import { BrandingService } from '../core/branding';
import { UserType } from '../core/enums';

/**
 * "Chat": opens a chat with a member (the one you already have with the same people, or a new one). Youth protection:
 * a youth member's guardians are added to it automatically (the server does it), so it's never one-on-one with a youth.
 * Shown to approved members who can use messaging, on someone else's page.
 */
@Component({
  selector: 'app-chat-button',
  template: `
  @if (show()) {
    <button class="small" (click)="start()" [disabled]="busy()" [title]="hint()">💬 Chat</button>
    @if (err()) { <div class="error small" style="margin-top:.3rem">{{ err() }}</div> }
  }`,
})
export class ChatButton {
  private api = inject(Api);
  private router = inject(Router);
  private auth = inject(Auth);
  private brand = inject(BrandingService);
  userId = input.required<number>();
  /** Their member type, to explain who's added. */
  userType = input<number>();
  busy = signal(false);
  err = signal('');
  show = computed(() => {
    const me = this.auth.me();
    return !!me && this.auth.approved() && me.id !== this.userId() && this.brand.messagingFor(me.userType);
  });
  hint = computed(() => this.userType() === UserType.Scout || this.auth.me()?.userType === UserType.Scout
    ? 'Youth protection: youth members\' guardians are added to the chat' : 'Start a chat');

  async start() {
    this.busy.set(true); this.err.set('');
    try {
      const r = await this.api.post<{ id: number }>(`/api/channels/direct/${this.userId()}`);
      this.router.navigate(['/channels', r.id]);
    } catch (e) { this.err.set(errorText(e)); }
    finally { this.busy.set(false); }
  }
}
