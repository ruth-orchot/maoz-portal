import { CommonModule } from '@angular/common';
import { Component, ElementRef, EventEmitter, inject, Injectable, Input, OnChanges, Output, ViewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import { MARK } from './images';

@Injectable({ providedIn: 'root' })
export class Toast {
  text = ''; visible = false; bad = false;
  private timer?: ReturnType<typeof setTimeout>;
  show(text: string, bad = false) {
    [this.text, this.bad, this.visible] = [text, bad, true];
    clearTimeout(this.timer);
    this.timer = setTimeout(() => this.visible = false, bad ? 6000 : 3500);
  }
  error(text: string) { this.show(text, true); }
}

@Component({
  selector: 'app-dialog', standalone: true, imports: [CommonModule],
  template: `<dialog #d tabindex="-1" (close)="closed.emit()" [attr.aria-label]="title"><h2>{{title}}</h2><p class="err" role="alert" *ngIf="toast.visible && toast.bad">{{toast.text}}</p><ng-content></ng-content></dialog>`
})
export class DialogComponent implements OnChanges {
  toast = inject(Toast);
  @Input() open = false;
  @Input() title = '';
  @Output() closed = new EventEmitter<void>();
  @ViewChild('d', { static: true }) d!: ElementRef<HTMLDialogElement>;
  ngOnChanges() {
    const el = this.d.nativeElement;
    if (this.open && !el.open) { el.showModal(); el.focus(); el.scrollTop = 0; }
    if (!this.open && el.open) el.close();
  }
}

@Component({
  selector: 'app-hero', standalone: true,
  template: `<div class="hero"><img [src]="mark" alt=""><div class="w"><div class="t"><h1>{{title}}</h1><p>{{sub}}</p></div><div class="row"><ng-content></ng-content></div></div></div>`
})
export class HeroComponent { mark = MARK; @Input() title = ''; @Input() sub = ''; }

export const UI = [CommonModule, RouterLink, DialogComponent, HeroComponent] as const;
