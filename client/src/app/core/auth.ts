import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of, tap, throwError } from 'rxjs';
import { Api, Me, Role } from './api';
import { Toast } from './ui';

@Injectable({ providedIn: 'root' })
export class Auth {
  private api = inject(Api);
  me: Me | null = null;
  get canManage() { return !!this.me && this.me.role !== 'Employee'; }
  get home() { return this.canManage ? '/procedures' : '/my'; }
  load() { return this.me ? of(this.me) : this.api.get<Me>('auth/me').pipe(tap(m => this.me = m)); }
  logout() { return this.api.post('auth/logout').pipe(tap(() => this.me = null)); }
}

/** בלי תפקידים: כל מי שנכנס. */
export const allow = (...roles: Role[]): CanActivateFn => (_, state) => {
  const auth = inject(Auth), router = inject(Router);
  return auth.load().pipe(
    map(m => !roles.length || roles.includes(m.role) ? true : router.parseUrl('/my')),
    catchError(() => of(router.createUrlTree(['/login'], { queryParams: { returnUrl: state.url } }))));
};

export const goHome: CanActivateFn = () => {
  const auth = inject(Auth), router = inject(Router);
  return auth.load().pipe(map(() => router.parseUrl(auth.home)), catchError(() => of(router.parseUrl('/login'))));
};

export const errorInterceptor: HttpInterceptorFn = (req, next) => {
  const toast = inject(Toast), router = inject(Router);
  return next(req).pipe(catchError((e: HttpErrorResponse) => {
    if (!req.url.startsWith('/api/auth/')) {
      if (e.status === 401) {
        toast.error('החיבור הסתיים. צריך להיכנס מחדש.');
        router.navigate(['/login'], { queryParams: { returnUrl: router.url } });
      } else toast.error(errorText(e));
    }
    return throwError(() => e);
  }));
};

export function errorText(e: HttpErrorResponse): string {
  if (e.error?.message) return e.error.message;
  switch (e.status) {
    case 0: return 'אין חיבור לשרת. כדאי לבדוק את הרשת ולנסות שוב.';
    case 403: return 'אין הרשאה לביצוע הפעולה.';
    case 413: return 'הקובץ גדול מדי.';
    case 429: return 'יותר מדי ניסיונות. כדאי לחכות דקה ולנסות שוב.';
    default: return 'משהו השתבש. כדאי לנסות שוב.';
  }
}
