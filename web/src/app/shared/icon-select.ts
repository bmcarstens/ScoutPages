import { Component, ElementRef, HostListener, computed, forwardRef, inject, input, signal } from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';

export interface IconOption { value: any; label: string; iconUrl?: string | null }

/**
 * A drop-down that shows each choice's icon (ranks, dens/patrols, awards, question options). Browsers can't put
 * images in a native select, so this is a button with a list; when none of the choices has an icon it renders a
 * plain select instead. Works with ngModel.
 */
@Component({
  selector: 'app-icon-select',
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => IconSelect), multi: true }],
  template: `
  @if (!hasIcons()) {
    <select [disabled]="disabled()" [attr.aria-label]="ariaLabel()" (change)="pickIndex($any($event.target).value)">
      @if (placeholder() !== null) { <option value="" [selected]="selectedIndex() < 0">{{ placeholder() }}</option> }
      @for (o of options(); track $index) { <option [value]="$index" [selected]="selectedIndex() === $index">{{ o.label }}</option> }
    </select>
  } @else {
    <div class="icon-select">
      <button type="button" class="icon-select-btn" [disabled]="disabled()" aria-haspopup="listbox" [attr.aria-expanded]="open()"
        [attr.aria-label]="ariaLabel()" (click)="$event.preventDefault(); toggle()" (keydown)="key($event)">
        @if (selected(); as s) { @if (s.iconUrl) { <img class="patch" [src]="s.iconUrl" alt=""> }<span>{{ s.label }}</span> }
        @else { <span class="muted">{{ placeholder() ?? '' }}</span> }
        <span class="icon-select-caret" aria-hidden="true">▾</span>
      </button>
      @if (open()) {
        <ul class="icon-select-list" role="listbox" [attr.aria-label]="ariaLabel()">
          @if (placeholder() !== null) {
            <li role="option" [class.active]="active() === -1" [attr.aria-selected]="selectedIndex() < 0"
              (mousedown)="$event.preventDefault()" (click)="$event.preventDefault(); pickIndex('')"><span class="muted">{{ placeholder() }}</span></li>
          }
          @for (o of options(); track $index) {
            <li role="option" [class.active]="active() === $index" [class.selected]="selectedIndex() === $index" [attr.aria-selected]="selectedIndex() === $index"
              (mousedown)="$event.preventDefault()" (click)="$event.preventDefault(); pickIndex($index)" (mouseenter)="active.set($index)">
              @if (o.iconUrl) { <img class="patch" [src]="o.iconUrl" alt=""> } @else { <span class="patch-space"></span> }<span>{{ o.label }}</span>
            </li>
          }
        </ul>
      }
    </div>
  }`,
})
export class IconSelect implements ControlValueAccessor {
  private host = inject(ElementRef<HTMLElement>);
  options = input<IconOption[]>([]);
  /** Text for the empty choice; null when a choice is required (no empty entry). */
  placeholder = input<string | null>('—');
  /** The value the empty choice stands for (null or undefined). */
  emptyValue = input<any>(null);
  ariaLabel = input<string | null>(null);

  value = signal<any>(null);
  open = signal(false);
  active = signal(-1);
  disabled = signal(false);
  hasIcons = computed(() => this.options().some(o => !!o.iconUrl));
  selectedIndex = computed(() => this.options().findIndex(o => o.value === this.value()));
  selected = computed(() => this.options()[this.selectedIndex()] ?? null);

  private onChange: (v: any) => void = () => {};
  private onTouched: () => void = () => {};
  writeValue(v: any) { this.value.set(v); }
  registerOnChange(fn: (v: any) => void) { this.onChange = fn; }
  registerOnTouched(fn: () => void) { this.onTouched = fn; }
  setDisabledState(d: boolean) { this.disabled.set(d); }

  toggle() { this.open() ? this.close() : this.show(); }
  private show() { this.active.set(this.selectedIndex()); this.open.set(true); }
  private close() { this.open.set(false); this.onTouched(); }

  /** '' is the empty choice; otherwise an index into options. */
  pickIndex(i: number | string) {
    const v = i === '' ? this.emptyValue() : this.options()[+i]?.value;
    this.value.set(v);
    this.onChange(v);
    this.close();
  }

  key(e: KeyboardEvent) {
    const min = this.placeholder() !== null ? -1 : 0, max = this.options().length - 1;
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault();
      if (!this.open()) { this.show(); return; }
      this.active.set(Math.min(max, Math.max(min, this.active() + (e.key === 'ArrowDown' ? 1 : -1))));
    } else if ((e.key === 'Enter' || e.key === ' ') && this.open()) {
      e.preventDefault();
      this.pickIndex(this.active() < 0 ? '' : this.active());
    } else if (e.key === 'Escape' && this.open()) { e.preventDefault(); this.close(); }
  }

  @HostListener('document:click', ['$event'])
  outside(e: MouseEvent) { if (this.open() && !this.host.nativeElement.contains(e.target as Node)) this.close(); }
}

/** Builds options from lookup items (title or name, icon). */
export const iconOptions = (items: { id: number; title?: string; name?: string; iconUrl?: string | null }[]): IconOption[] =>
  items.map(x => ({ value: x.id, label: x.title ?? x.name ?? '', iconUrl: x.iconUrl }));
