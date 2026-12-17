import { Component, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, Definition } from '../core/api';
import { UI } from '../core/ui';

@Component({
  standalone: true, imports: [UI, FormsModule],
  template: `
  <app-hero title="מילון הגדרות" sub="מונחים משותפים שאפשר להוסיף לכל נוהל בלחיצה."><button class="b" (click)="form = {id: 0, term: '', text: ''}">הוספת הגדרה</button></app-hero>
  <main class="w" *ngIf="all"><div class="row bar"><input id="q" aria-label="חיפוש הגדרה" placeholder="חיפוש הגדרה" [(ngModel)]="q"></div><p *ngIf="!list.length">{{all.length ? 'לא נמצאו הגדרות.' : 'עדיין אין הגדרות במילון.'}}</p>
    <div class="les" *ngFor="let d of list"><div><b>{{d.term}}</b>{{d.text}}</div><div class="row"><button class="l" (click)="form = {id: d.id, term: d.term, text: d.text}">עריכה</button><button class="l d" (click)="remove(d)">מחיקה</button></div></div></main>
  <app-dialog [title]="form?.id ? 'עריכת הגדרה' : 'הוספת הגדרה'" [open]="!!form" (closed)="form = undefined"><form *ngIf="form as f" (ngSubmit)="save()">
    <label class="f">מונח<input id="dt" name="dt" maxlength="70" [(ngModel)]="f.term"></label><br><label class="f">הגדרה<textarea id="dd" name="dd" maxlength="512" [(ngModel)]="f.text"></textarea></label>
    <div class="end"><button class="b o" type="button" (click)="form = undefined">ביטול</button><button class="b" [disabled]="!f.term.trim() || !f.text.trim()">שמירה</button></div></form></app-dialog>`
})
export class DictionaryComponent {
  private api = inject(Api);
  all?: Definition[]; q = ''; form?: Definition;
  constructor() { this.load(); }
  load() { this.api.get<Definition[]>('lookups/definitions').subscribe(d => this.all = d); }
  get list() { const q = this.q.trim(); return this.all!.filter(d => !q || d.term.includes(q) || d.text.includes(q)); }
  save() { const f = this.form!; (f.id ? this.api.put('lookups/definitions/' + f.id, f) : this.api.post('lookups/definitions', f)).subscribe(() => { this.form = undefined; this.load(); }); }
  remove(d: Definition) { if (confirm(`למחוק את ההגדרה "${d.term}"? נהלים שכבר כוללים אותה לא ישתנו.`)) this.api.delete('lookups/definitions/' + d.id).subscribe(() => this.load()); }
}
