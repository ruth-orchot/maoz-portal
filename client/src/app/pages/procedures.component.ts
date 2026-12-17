import { Component, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, Classification, ProcedureRow, ProcedureType, TYPE_NAMES } from '../core/api';
import { UI } from '../core/ui';

@Component({ standalone: true, imports: [UI, FormsModule], templateUrl: './procedures.component.html' })
export class ProceduresComponent {
  rows?: ProcedureRow[]; classes: Classification[] = []; types = TYPE_NAMES; typeKeys = Object.keys(TYPE_NAMES) as ProcedureType[];
  q = ''; type = ''; cls = 0; force = ''; year = false; sort: keyof ProcedureRow = 'number'; desc = false;
  columns: [keyof ProcedureRow, string][] = [['number', 'מספר'], ['name', 'שם הנוהל'], ['department', 'מחלקה'], ['manager', 'אחראי'], ['type', 'סוג']];

  constructor() {
    const api = inject(Api);
    api.get<ProcedureRow[]>('procedures').subscribe(r => this.rows = r);
    api.get<Classification[]>('lookups/classifications').subscribe(c => this.classes = c);
  }
  get list() {
    const q = this.q.trim();
    return (this.rows ?? []).filter(p => (!q || p.name.includes(q) || p.number.includes(q) || p.manager.includes(q)) && (!this.type || p.type === this.type)
      && (!this.cls || !p.audienceIds.length || p.audienceIds.includes(this.cls)) && (!this.force || p.inForce === (this.force === '1')))
      .sort((a, b) => String(a[this.sort] ?? '').localeCompare(String(b[this.sort] ?? ''), 'he') * (this.desc ? -1 : 1));
  }
  sortBy(k: keyof ProcedureRow) { this.desc = this.sort === k && !this.desc; this.sort = k; }
  quarter(n: number) {
    return this.list.filter(p => p.type === 'Annual' && Math.ceil(p.annualMonth! / 3) === n).sort((a, b) => a.annualMonth! - b.annualMonth! || a.annualDay! - b.annualDay!);
  }
  audience(p: ProcedureRow) { return p.audience.join(', ') || 'כל העובדים'; }
  when(p: ProcedureRow) {
    if (p.type === 'Annual') return (p.autoSend ? 'כל שנה ב־' : 'ידני, מתוכנן ל־') + p.annualDay + '/' + p.annualMonth;
    return p.type === 'NewEmployee' ? 'עם קליטת העובד' : p.lastSentAt ? 'נשלח' : 'טרם נשלח';
  }
}
