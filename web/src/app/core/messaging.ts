import { Injectable, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { HubConnection, HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import { Subject } from 'rxjs';
import { Api } from './api';
import { Auth } from './auth';

export interface Toast { id: number; title: string; body: string; channelId?: number; link?: string; }

/** Real-time channel messages over SignalR, plus app-wide pop-up notifications. */
@Injectable({ providedIn: 'root' })
export class Messaging {
  private auth = inject(Auth);
  private api = inject(Api);
  private router = inject(Router);
  private conn?: HubConnection;
  private seq = 0;
  readonly toasts = signal<Toast[]>([]);
  /** Unread messages across the user's channels (menu badge). */
  readonly unread = signal(0);
  /** Channels where someone @mentioned the user since they last opened them (important unread). */
  readonly mentions = signal(0);
  readonly messages$ = new Subject<any>();
  readonly events$ = new Subject<{ type: string; data: any }>();
  /** Channel currently on screen: its messages don't pop up. */
  openChannelId: number | null = null;

  async start() {
    if (this.conn && this.conn.state !== HubConnectionState.Disconnected) return;
    this.conn = new HubConnectionBuilder()
      .withUrl('/hubs/messaging', { accessTokenFactory: () => this.auth.token() ?? '' })
      .withAutomaticReconnect()
      .configureLogging(LogLevel.Warning)
      .build();
    this.conn.on('message', m => this.messages$.next(m));
    this.conn.on('notify', n => {
      this.events$.next({ type: 'notify', data: n });
      if (n.channelId === this.openChannelId && document.visibilityState === 'visible') return;
      this.refreshUnread();
      this.toast(n.mention ? `${n.from} mentioned you in ${n.channelName}` : `${n.from} in ${n.channelName}`, n.preview || 'sent an attachment', n.channelId);
    });
    // A message edited or marked deleted.
    this.conn.on('messageUpdated', m => this.events$.next({ type: 'messageUpdated', data: m }));
    this.conn.on('relationshipRequested', d => { this.events$.next({ type: 'relationship', data: d }); this.toast('Please confirm', d.text, undefined, '/'); });
    this.conn.on('relationshipAnswered', d => { this.events$.next({ type: 'relationship', data: d }); this.toast(d.accepted ? 'Confirmed' : 'Declined', d.text); });
    for (const type of ['channelStatus', 'membersChanged', 'channelAdded', 'channelRemoved'])
      this.conn.on(type, data => {
        this.events$.next({ type, data });
        if (type === 'channelAdded') this.toast('Added to channel', data.name, data.channelId);
        if (type === 'channelRemoved') {
          this.toast(data.deleted ? 'Channel deleted' : 'Removed from channel',
            data.deleted ? `${data.by} deleted ${data.name}.` : `${data.by} removed you from ${data.name}.`);
          this.refreshUnread();
        }
      });
    this.conn.onreconnected(() => { if (this.openChannelId) this.join(this.openChannelId); });
    try { await this.conn.start(); } catch (e) { console.warn('Messaging unavailable', e); }
    this.refreshUnread();
  }

  async stop() { await this.conn?.stop(); this.unread.set(0); this.mentions.set(0); }

  async refreshUnread() {
    try {
      const r = await this.api.get<{ total: number; mentions: number }>('/api/channels/unread');
      this.unread.set(r.total); this.mentions.set(r.mentions ?? 0);
    } catch { /* signed out */ }
  }

  /** Records that the open channel has been seen. */
  async markRead(channelId: number) {
    await this.api.post(`/api/channels/${channelId}/read`).catch(() => {});
    this.refreshUnread();
  }

  async join(channelId: number) {
    this.openChannelId = channelId;
    if (this.conn?.state === HubConnectionState.Connected) await this.conn.invoke('JoinChannel', channelId).catch(() => {});
  }

  async leave(channelId: number) {
    if (this.openChannelId === channelId) this.openChannelId = null;
    if (this.conn?.state === HubConnectionState.Connected) await this.conn.invoke('LeaveChannel', channelId).catch(() => {});
  }

  toast(title: string, body: string, channelId?: number, link?: string) {
    const t = { id: ++this.seq, title, body, channelId, link };
    this.toasts.update(l => [...l.slice(-4), t]);
    setTimeout(() => this.dismiss(t.id), 8000);
  }

  dismiss(id: number) { this.toasts.update(l => l.filter(t => t.id !== id)); }

  open(t: Toast) {
    this.dismiss(t.id);
    if (t.channelId) this.router.navigate(['/channels', t.channelId]);
    else if (t.link) this.router.navigateByUrl(t.link);
  }
}
