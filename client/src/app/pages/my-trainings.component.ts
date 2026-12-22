import { Component, inject } from '@angular/core';
import { Api, statusName, TrainingRow, TYPE_NAMES } from '../core/api';
import { Auth } from '../core/auth';
import { UI } from '../core/ui';

@Component({
  standalone: true, imports: [UI],
  template: `
  <app-hero [title]="'שלום, ' + auth.me?.fullName" [sub]="sub"></app-hero>
  <main class="w" *ngIf="rows">
    <ng-container *ngFor="let g of groups">
      <h2>{{g.title}}</h2><p *ngIf="!g.rows.length">{{g.empty}}</p>
      <div class="les" *ngFor="let t of g.rows"><div><b>{{t.name}}</b><span class="tag" [class.y]="t.type === 'Course' || t.type === 'Protocol'" [class.n]="t.type === 'NewEmployee'">{{types[t.type]}}</span>
        <span *ngIf="t.status !== 'Open'" class="tag" [class.ok]="t.status === 'Passed'" [class.bad]="t.status === 'Failed'" style="margin-inline-start:6px">{{statusName(t)}}</span>
        <small>{{t.hasVideo ? 'סרטון וטקסט' : 'טקסט'}} · {{t.questionCount ? t.questionCount + ' שאלות' : 'אישור קריאה'}} · נשלח {{t.sentAt | date:'dd/MM/yyyy'}}<ng-container *ngIf="t.correctAnswers != null"> · {{t.correctAnswers}} מתוך {{t.totalQuestions}} תשובות נכונות</ng-container><ng-container *ngIf="t.completedAt"> · הושלם {{t.completedAt | date:'dd/MM/yyyy'}}</ng-container><ng-container *ngIf="t.renewalDate"> · ייפתח לחידוש {{t.renewalDate | date:'dd/MM/yyyy'}}</ng-container></small></div>
        <a class="b" [class.o]="t.status === 'Passed'" [routerLink]="['/training', t.id]">{{t.status === 'Passed' ? 'צפייה בנוהל' : t.status === 'Failed' ? 'לימוד מחדש' : 'התחלה'}}</a></div>
    </ng-container>
  </main>`
})
export class MyTrainingsComponent {
  auth = inject(Auth); types = TYPE_NAMES; statusName = statusName;
  rows?: TrainingRow[]; sub = ''; groups: { title: string; empty: string; rows: TrainingRow[] }[] = [];
  constructor() {
    inject(Api).get<TrainingRow[]>('trainings').subscribe(r => {
      const open = r.filter(x => x.status !== 'Passed');
      this.rows = r;
      this.sub = open.length === 1 ? 'נשארה לך הדרכה אחת להשלמה.' : open.length ? `נשארו לך ${open.length} הדרכות להשלמה.` : 'אין הדרכות שמחכות לך.';
      this.groups = [{ title: 'להשלמה', empty: 'אין הדרכות פתוחות.', rows: open }, { title: 'הושלמו', empty: 'עדיין לא הושלמו הדרכות.', rows: r.filter(x => x.status === 'Passed') }];
    });
  }
}
