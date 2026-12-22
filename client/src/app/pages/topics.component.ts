import { Component, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, Topic } from '../core/api';
import { UI } from '../core/ui';

@Component({
  standalone: true, imports: [UI, FormsModule],
  template: `
  <app-hero title="מחלקות ונושאים" sub="שלוש הרמות שמהן מורכב מספר הנוהל."><button class="b" (click)="edit()">הוספת מחלקה</button></app-hero>
  <main class="w" *ngIf="topics"><p *ngIf="!topics.length">עדיין לא הוגדרו מחלקות.</p><ng-container *ngTemplateOutlet="tree; context: {$implicit: null}"></ng-container></main>
  <ng-template #tree let-parent><ul class="tree"><li *ngFor="let t of children(parent)"><div><code>{{t.code}}</code><span style="flex:1">{{t.name}}</span><span class="tag" *ngIf="t.isGeneral">כל המחלקות</span><span class="tag" *ngIf="!t.isActive">לא פעיל</span>
    <button class="l" *ngIf="t.level < 3 && t.isActive" (click)="edit(undefined, t)">הוספת {{names[t.level]}}</button><button class="l" (click)="edit(t)">עריכה</button></div>
    <ng-container *ngIf="children(t.id).length"><ng-container *ngTemplateOutlet="tree; context: {$implicit: t.id}"></ng-container></ng-container></li></ul></ng-template>
  <app-dialog [title]="title" [open]="!!form" (closed)="form = undefined"><form *ngIf="form as f" (ngSubmit)="save()">
    <div class="g"><label class="f">שם<input id="tn" name="tn" maxlength="30" [(ngModel)]="f.name"></label><label class="f">מספר מוביל, שתי ספרות<input id="tc" name="tc" maxlength="2" inputmode="numeric" placeholder="01" [(ngModel)]="f.code"></label></div>
    <ng-container *ngIf="id && !general"><label class="ck"><input type="checkbox" id="ta" name="ta" [(ngModel)]="f.isActive">פעיל</label><small *ngIf="!f.isActive">גם כל מה שמתחתיו יושבת. נהלים קיימים יישארו כפי שהם.</small></ng-container>
    <div class="end"><button class="b o" type="button" (click)="form = undefined">ביטול</button><button class="b" [disabled]="!f.name || f.code.length !== 2">שמירה</button></div></form></app-dialog>`
})
export class TopicsComponent {
  private api = inject(Api);
  topics?: Topic[]; names = ['מחלקה', 'תוכן', 'תת תוכן']; title = ''; id?: number; general = false;
  form?: { name: string; code: string; parentId: number | null; isActive: boolean };
  constructor() { this.load(); }
  load() { this.api.get<Topic[]>('lookups/topics').subscribe(t => this.topics = t); }
  children(parent: number | null) { return this.topics!.filter(t => (t.parentId ?? null) === parent); }
  edit(t?: Topic, parent?: Topic) {
    this.id = t?.id; this.general = !!t?.isGeneral;
    this.title = t ? 'עריכת ' + t.name : 'הוספת ' + this.names[parent?.level ?? 0] + (parent ? ' תחת ' + parent.name : '');
    this.form = t ? { name: t.name, code: t.code, parentId: t.parentId ?? null, isActive: t.isActive } : { name: '', code: '', parentId: parent?.id ?? null, isActive: true };
  }
  save() { (this.id ? this.api.put('lookups/topics/' + this.id, this.form) : this.api.post('lookups/topics', this.form)).subscribe(() => { this.form = undefined; this.load(); }); }
}
