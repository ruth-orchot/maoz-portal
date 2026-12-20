import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { Api } from '../core/api';
import { errorText } from '../core/auth';
import { LOGO } from '../core/images';
import { UI } from '../core/ui';

@Component({
  standalone: true, imports: [UI, FormsModule],
  template: `
  <main class="enter"><img [src]="logo" alt="מעוז, רפואה מקצועית בגישה אנושית">
    <form *ngIf="!done" (ngSubmit)="save()"><h1>קביעת סיסמה</h1><p>לפחות 10 תווים.</p>
      <label class="f">סיסמה חדשה<input id="p1" name="p1" type="password" dir="ltr" autocomplete="new-password" [(ngModel)]="p1"></label>
      <label class="f">הסיסמה שוב<input id="p2" name="p2" type="password" dir="ltr" autocomplete="new-password" [(ngModel)]="p2"></label>
      <p class="err" *ngIf="p2 && p1 !== p2">הסיסמאות אינן זהות.</p><p class="err" *ngIf="error" role="alert">{{error}}</p>
      <button class="b" [disabled]="busy || p1.length < 10 || p1 !== p2">שמירה</button></form>
    <div *ngIf="done"><h1>הסיסמה נקבעה</h1><p style="margin:12px 0">אפשר להיכנס לפורטל עם המייל והסיסמה החדשה.</p><a class="b" routerLink="/login">לכניסה</a></div>
  </main>`
})
export class SetPasswordComponent {
  logo = LOGO;
  private api = inject(Api); private token = inject(ActivatedRoute).snapshot.fragment ?? '';
  p1 = ''; p2 = ''; error = ''; busy = false; done = false;
  save() {
    this.busy = true; this.error = '';
    this.api.post('auth/set-password', { token: this.token, password: this.p1 }).subscribe({
      next: () => this.done = true, error: (e: HttpErrorResponse) => { this.busy = false; this.error = errorText(e); }
    });
  }
}
