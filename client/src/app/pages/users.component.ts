import { HttpEventType } from '@angular/common/http';
import { Component, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, Classification, ImportResult, ImportRow, STATUS_NAMES, User, UserHistory, UserInput } from '../core/api';
import { Toast, UI } from '../core/ui';

@Component({ standalone: true, imports: [UI, FormsModule], templateUrl: './users.component.html' })
export class UsersComponent {
  private api = inject(Api); private toast = inject(Toast);
  users?: User[]; classes: Classification[] = []; statuses = STATUS_NAMES;
  q = ''; cls = 0; state = ''; page = 0; readonly size = 50; busy = false;
  form?: UserInput; editing?: User; history?: { user: User; rows: UserHistory[] };
  importing = false; preview?: ImportRow[]; invite = true; manageClasses = false; newClass = '';

  constructor() { this.load(); this.loadClasses(); }
  load() { this.api.get<User[]>('users').subscribe(u => this.users = u); }
  loadClasses() { this.api.get<Classification[]>('lookups/classifications').subscribe(c => this.classes = c); }
  get list() {
    const q = this.q.trim().toLowerCase();
    return (this.users ?? []).filter(u => (!q || u.fullName.toLowerCase().includes(q) || u.email.includes(q)) && (!this.cls || u.classificationId === this.cls)
      && (!this.state || (this.state === 'new' ? u.isNewEmployee : this.state === 'off' ? !u.isActive : u.completed < u.total)));
  }
  get pages() { return Math.ceil(this.list.length / this.size); }
  get shown() { return this.list.slice(this.page * this.size, (this.page + 1) * this.size); }

  open(u?: User) {
    this.editing = u;
    this.form = u ? { fullName: u.fullName, email: u.email, classificationId: u.classificationId, isNewEmployee: u.isNewEmployee, isManager: u.isManager, isActive: u.isActive, sendInvitation: false }
      : { fullName: '', email: '', classificationId: this.classes.find(c => c.isActive)?.id ?? 0, isNewEmployee: true, isManager: false, isActive: true, sendInvitation: true };
  }
  save() {
    this.busy = true;
    (this.editing ? this.api.put<{ assigned: number }>('users/' + this.editing.id, this.form) : this.api.post<{ assigned: number }>('users', this.form)).subscribe({
      next: r => { this.busy = false; this.form = undefined; this.toast.show('העובד נשמר' + (r.assigned ? `, ונשלחו אליו ${r.assigned} הדרכות` : '')); this.load(); }, error: () => this.busy = false
    });
  }
  sendInvite(u: User) { this.api.post(`users/${u.id}/invite`).subscribe(() => this.toast.show('ההזמנה נשלחה אל ' + u.email)); }
  showHistory(user: User) { this.api.get<UserHistory[]>(`users/${user.id}/history`).subscribe(rows => this.history = { user, rows }); }

  get valid() { return this.preview?.filter(r => !r.error).length ?? 0; }
  readFile(input: HTMLInputElement) {
    const f = input.files?.[0];
    if (!f) return;
    // השרת מגביל את הבקשה כולה ל־10,000,000 בתים; הדפדפן לא מקבל את תשובת ה־413 אם הקובץ כבר נשלח, ולכן בודקים לפני השליחה
    if (f.size > 9_990_000) { input.value = ''; this.toast.error('הקובץ גדול מ־10MB.'); return; }
    this.api.upload<ImportRow[]>('users/import/preview', f).subscribe(e => { if (e.type === HttpEventType.Response) this.preview = e.body!; });
    input.value = '';
  }
  import() {
    this.busy = true;
    this.api.post<ImportResult>('users/import', { rows: this.preview!.filter(r => !r.error), sendInvitation: this.invite }).subscribe({
      next: r => {
        this.busy = false;
        this.toast.show(`${r.added} עובדים נקלטו` + (r.assigned ? `, ונשלחו ${r.assigned} הדרכות לחדשים` : ''), r.rejected.length > 0);
        if (r.rejected.length) this.preview = r.rejected; else this.closeImport();
        this.load();
      }, error: () => this.busy = false
    });
  }
  closeImport() { this.importing = false; this.preview = undefined; }

  saveClass(name: string, isActive: boolean, id?: number) {
    (id ? this.api.put('lookups/classifications/' + id, { name, isActive }) : this.api.post('lookups/classifications', { name, isActive })).subscribe({
      next: () => { if (!id) this.newClass = ''; this.toast.show('הסיווג נשמר'); this.loadClasses(); this.load(); }, error: () => this.loadClasses()
    });
  }
}
