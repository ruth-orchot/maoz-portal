import { Component, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { Api, FileInfo, LibraryItem, LibraryRow, textSections, TYPE_NAMES } from '../core/api';
import { UI } from '../core/ui';

/** כל הנהלים והפרוטוקולים שבתוקף, לקריאה בלבד ולכל העובדים. */
@Component({
  standalone: true, imports: [UI, FormsModule],
  template: `
  <app-hero title="ספריית נהלים" sub="כל הנהלים והפרוטוקולים שבתוקף, לעיון בכל עת."></app-hero>
  <main class="w" *ngIf="rows">
    <div class="row bar"><input id="q" aria-label="חיפוש בספרייה" placeholder="חיפוש לפי שם, מספר או מחלקה" [(ngModel)]="q">
      <select id="type" aria-label="סוג" [(ngModel)]="type"><option value="">נהלים ופרוטוקולים</option><option value="Policy">נהלים</option><option value="Protocol">פרוטוקולים</option></select></div>
    <p *ngIf="!list.length">{{rows.length ? 'לא נמצאו נהלים שמתאימים לחיפוש.' : 'עדיין אין נהלים בספרייה.'}}</p>
    <div class="les" *ngFor="let p of list"><div><b>{{p.name}}</b><span class="tag" [class.y]="p.type === 'Protocol'">{{types[p.type]}}</span>
      <small>{{p.number}} · {{p.department}} · {{p.audience.join(', ') || 'כל העובדים'}} · אחראי: {{p.manager}}</small></div>
      <a class="b o" [routerLink]="['/library', p.id]" [attr.aria-label]="'צפייה ב' + p.name">צפייה</a></div>
  </main>`
})
export class LibraryComponent {
  rows?: LibraryRow[]; q = ''; type = ''; types = TYPE_NAMES;
  constructor() { inject(Api).get<LibraryRow[]>('library').subscribe(r => this.rows = r); }
  get list() {
    const q = this.q.trim();
    return (this.rows ?? []).filter(p => (!this.type || p.type === this.type) && (!q || p.name.includes(q) || p.number.includes(q) || p.department.includes(q)));
  }
}

@Component({
  standalone: true, imports: [UI],
  template: `
  <ng-container *ngIf="p">
    <app-hero [title]="p.name" [sub]="types[p.type] + ' ' + p.number + ' · אחראי: ' + p.manager + ' · בתוקף עד ' + (p.expirationDate | date:'dd/MM/yyyy')"><a class="b gh" [href]="'/api/procedures/' + p.id + '/pdf'">הורדת PDF</a><a class="b gh" routerLink="/library">חזרה לספרייה</a></app-hero>
    <main class="w">
      <video *ngIf="video" controls preload="metadata" [src]="'/api/files/' + video.id"></video>
      <div class="txt"><ng-container *ngFor="let s of sections"><h3>{{s.title}}</h3><div class="rich" [innerHTML]="s.html"></div></ng-container>
        <ng-container *ngIf="attachments.length"><h3>נספחים</h3><p *ngFor="let f of attachments" style="margin:0"><a class="l" [href]="'/api/files/' + f.id">{{f.fileName}}</a></p></ng-container></div>
    </main>
  </ng-container>`
})
export class LibraryItemComponent {
  p?: LibraryItem; types = TYPE_NAMES; video?: FileInfo; attachments: FileInfo[] = []; sections: { title: string; html: string }[] = [];
  constructor() {
    inject(Api).get<LibraryItem>('library/' + inject(ActivatedRoute).snapshot.paramMap.get('id')).subscribe(p => {
      this.p = p; this.sections = textSections(p);
      this.video = p.files.find(f => f.kind === 'Video'); this.attachments = p.files.filter(f => f.kind === 'Attachment');
    });
  }
}
