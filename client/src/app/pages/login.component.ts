import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { Observable, switchMap } from 'rxjs';
import { Api } from '../core/api';
import { Auth, errorText } from '../core/auth';
import { LOGO } from '../core/images';
import { UI } from '../core/ui';

@Component({
  standalone: true, imports: [UI, FormsModule],
  template: `
  <main class="enter"><img [src]="logo" alt="מעוז, רפואה מקצועית בגישה אנושית">
    <form *ngIf="step === 'password'" (ngSubmit)="login()"><h1>כניסה לפורטל הנהלים</h1>
      <label class="f">מייל<input id="email" name="email" type="email" dir="ltr" autocomplete="username" required [(ngModel)]="email"></label>
      <label class="f">סיסמה<input id="password" name="password" type="password" dir="ltr" autocomplete="current-password" required [(ngModel)]="password"></label>
      <p class="err" *ngIf="error" role="alert">{{error}}</p>
      <button class="b" [disabled]="busy || !email || !password">כניסה</button>
      <button class="l" type="button" (click)="go('forgot')">כניסה ראשונה או שכחתי סיסמה</button></form>
    <form *ngIf="step === 'code'" (ngSubmit)="verify()"><h1>קוד אימות</h1><p>שלחנו קוד בן 6 ספרות אל <span dir="ltr">{{email}}</span>. הקוד תקף ל־10 דקות.</p>
      <label class="f">הקוד שקיבלת<input id="code" name="code" dir="ltr" inputmode="numeric" maxlength="6" autocomplete="one-time-code" required [(ngModel)]="code"></label>
      <p class="err" *ngIf="error" role="alert">{{error}}</p>
      <button class="b" [disabled]="busy || code.length !== 6">אישור</button>
      <button class="l" type="button" [disabled]="busy" (click)="login()">שליחת קוד חדש</button></form>
    <form *ngIf="step === 'forgot'" (ngSubmit)="request()"><h1>קביעת סיסמה</h1><p>נשלח אליך קישור לקביעת סיסמה, אם המייל רשום במערכת.</p>
      <label class="f">מייל<input id="femail" name="femail" type="email" dir="ltr" required [(ngModel)]="email"></label>
      <p class="err" *ngIf="error" role="alert">{{error}}</p>
      <button class="b" [disabled]="busy || !email">שליחת קישור</button>
      <button class="l" type="button" (click)="go('password')">חזרה לכניסה</button></form>
    <div *ngIf="step === 'sent'"><h1>הבקשה התקבלה</h1><p style="margin:12px 0">אם המייל רשום במערכת, הקישור יגיע אליו תוך כמה דקות. הוא תקף לשעה.</p>
      <button class="l" (click)="go('password')">חזרה לכניסה</button></div>
  </main>`
})
export class LoginComponent {
  logo = LOGO;
  private api = inject(Api); private auth = inject(Auth); private router = inject(Router); private route = inject(ActivatedRoute);
  step: 'password' | 'code' | 'forgot' | 'sent' = 'password';
  email = ''; password = ''; code = ''; error = ''; busy = false;

  constructor() { this.auth.me = null; }
  go(step: LoginComponent['step']) { this.step = step; this.error = ''; }
  login() { this.run(this.api.post('auth/login', { email: this.email, password: this.password }), () => { this.code = ''; this.go('code'); }); }
  request() { this.run(this.api.post('auth/request-password', { email: this.email }), () => this.go('sent')); }
  verify() {
    this.run(this.api.post('auth/code', { email: this.email, code: this.code }).pipe(switchMap(() => this.auth.load())), () => {
      const url = this.route.snapshot.queryParamMap.get('returnUrl');
      this.router.navigateByUrl(url && /^\/(?!\/|login)/.test(url) ? url : this.auth.home);
    });
  }
  private run<T>(call: Observable<T>, done: () => void) {
    this.busy = true; this.error = '';
    call.subscribe({ next: () => { this.busy = false; done(); }, error: (e: HttpErrorResponse) => { this.busy = false; this.error = errorText(e); } });
  }
}
