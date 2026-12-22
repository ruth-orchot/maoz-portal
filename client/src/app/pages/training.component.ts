import { Component, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { switchMap } from 'rxjs';
import { Api, FileInfo, PASS_PERCENT, QuizQuestion, QuizResult, textSections, Training } from '../core/api';
import { UI } from '../core/ui';

@Component({ standalone: true, imports: [UI, FormsModule], templateUrl: './training.component.html' })
export class TrainingComponent {
  private api = inject(Api); private url = 'trainings/' + inject(ActivatedRoute).snapshot.paramMap.get('id');
  t?: Training; video?: FileInfo; attachments: FileInfo[] = []; sections: { title: string; html: string }[] = [];
  step = 0; read = false; busy = false; pass = PASS_PERCENT; names: string[] = [];
  quiz: QuizQuestion[] = []; answers: Record<number, number> = {}; result?: QuizResult;
  private furthest = 0;

  constructor() { this.load(); }
  get answered() { return this.quiz.every(q => this.answers[q.id]); }
  get mustWatch() { return !!this.video && !!this.t && !this.t.videoWatched && this.t.status !== 'Passed'; }

  load() {
    this.api.get<Training>(this.url).subscribe(t => {
      this.t = t; this.step = 0; this.names = t.questionCount ? ['לימוד', 'שאלון', 'סיום'] : ['קריאה ואישור', 'סיום']; this.read = false; this.result = undefined; this.furthest = 0;
      this.video = t.files.find(f => f.kind === 'Video');
      this.attachments = t.files.filter(f => f.kind === 'Attachment');
      this.sections = textSections(t);
      scrollTo(0, 0);
    });
  }

  /** אי אפשר לדלג קדימה לחלק שעוד לא נצפה. */
  progress(v: HTMLVideoElement) { if (!v.seeking && v.currentTime <= this.furthest + 2) this.furthest = Math.max(this.furthest, v.currentTime); }
  seeking(v: HTMLVideoElement) { if (this.mustWatch && v.currentTime > this.furthest + 1) v.currentTime = this.furthest; }
  ended() { if (this.mustWatch) this.api.post(this.url + '/video-watched').subscribe(() => this.t!.videoWatched = true); }

  startQuiz() {
    this.busy = true;
    this.api.post(this.url + '/learned').pipe(switchMap(() => this.api.get<QuizQuestion[]>(this.url + '/quiz'))).subscribe({
      next: q => { this.quiz = q; this.answers = {}; this.step = 1; this.busy = false; scrollTo(0, 0); }, error: () => this.busy = false
    });
  }
  /** נוהל בלי שאלון: אישור הקריאה משלים אותו. */
  confirm() {
    this.busy = true;
    this.api.post(this.url + '/confirm').subscribe({ next: () => { this.step = 2; this.busy = false; scrollTo(0, 0); }, error: () => this.busy = false });
  }
  /** השלב המודגש ברשימה. בלי שאלון יש רק שני שלבים. */
  get current() { return Math.min(this.step, this.names.length - 1); }
  submit() {
    this.busy = true;
    this.api.post<QuizResult>(this.url + '/quiz', this.quiz.map(q => ({ questionId: q.id, optionId: this.answers[q.id] }))).subscribe({
      next: r => { this.result = r; this.step = 2; this.busy = false; scrollTo(0, 0); }, error: () => this.busy = false
    });
  }
}
