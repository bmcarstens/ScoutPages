import { Directive, ElementRef, inject, input } from '@angular/core';
import { Router } from '@angular/router';

/**
 * Makes a whole box (an event or post in a list) open its page when clicked anywhere, or with Enter.
 * Links and buttons inside the box still do their own thing, selecting text doesn't navigate, and
 * Ctrl/Cmd-click or middle-click opens a new tab.
 */
@Directive({
  selector: '[cardLink]',
  host: {
    role: 'link', tabindex: '0', class: 'card-link',
    '(click)': 'go($event)', '(auxclick)': 'go($event)', '(keydown.enter)': 'go($event)',
  },
})
export class CardLink {
  private router = inject(Router);
  private el = inject<ElementRef<HTMLElement>>(ElementRef);
  cardLink = input.required<unknown[]>();

  go(e: Event) {
    const host = this.el.nativeElement;
    const inner = (e.target as HTMLElement).closest('a, button, input, select, textarea, label, summary');
    if (inner && inner !== host && host.contains(inner)) return;
    if (e.type === 'click' && window.getSelection()?.toString()) return;
    const mouse = e as MouseEvent;
    if (e.type === 'auxclick' && mouse.button !== 1) return;
    const url = this.router.createUrlTree(this.cardLink());
    if (mouse.ctrlKey || mouse.metaKey || mouse.button === 1) { window.open(this.router.serializeUrl(url), '_blank'); return; }
    this.router.navigateByUrl(url);
  }
}
