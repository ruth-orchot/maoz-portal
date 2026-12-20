import { Component, inject } from '@angular/core';
import { Router, RouterLinkActive, RouterOutlet } from '@angular/router';
import { Auth } from './core/auth';
import { ICONS, LOGO } from './core/images';
import { Toast, UI } from './core/ui';

@Component({
  selector: 'app-root', standalone: true, imports: [UI, RouterOutlet, RouterLinkActive],
  template: `
    <header *ngIf="auth.me as me"><div class="w">
      <img [src]="logo" alt="מעוז, רפואה מקצועית בגישה אנושית">
      <nav aria-label="ראשי">
        <ng-container *ngIf="auth.canManage">
          <a routerLink="/procedures" routerLinkActive="on">ניהול נהלים</a>
          <a routerLink="/users" routerLinkActive="on">עובדים</a>
          <a routerLink="/topics" routerLinkActive="on">מחלקות ונושאים</a>
          <a routerLink="/dictionary" routerLinkActive="on">מילון הגדרות</a>
        </ng-container>
        <a routerLink="/library" routerLinkActive="on">ספריית נהלים</a>
        <a routerLink="/my" routerLinkActive="on">ההדרכות שלי</a>
      </nav>
      <div class="who">{{me.fullName}} · {{me.isManager ? 'מנהל' : me.classification}} <button class="l" (click)="logout()">יציאה</button></div>
    </div></header>
    <div class="page"><router-outlet></router-outlet></div>
    <footer><img [src]="icons" alt="">שירותי מעוז מוגשים בפריסה ארצית · זאב ז'בוטינסקי 61, פ"ת<br>לפניות: 03-3788888 · <span dir="ltr">moked24&#64;maoz-med.com</span></footer>
    <div class="toast" role="status" [class.on]="toast.visible" [style.background]="toast.bad ? 'var(--bad)' : ''">{{toast.text}}</div>`
})
export class AppComponent {
  auth = inject(Auth); toast = inject(Toast); logo = LOGO; icons = ICONS;
  private router = inject(Router);
  logout() { this.router.navigateByUrl('/login').then(ok => { if (ok) this.auth.logout().subscribe(); }); }
}
