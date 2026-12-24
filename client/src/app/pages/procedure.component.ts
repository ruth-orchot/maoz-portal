import { HttpEventType } from '@angular/common/http';
import { Component, HostListener, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, CanDeactivateFn, Router } from '@angular/router';
import { EditorModule } from 'primeng/editor';
import { forkJoin, of, switchMap } from 'rxjs';
import { Api, AudienceInput, Definition, Employee, FileInfo, isEmptyHtml, PASS_PERCENT, Procedure, ProcedureInput, ProcedureType, Question, requiresQuiz, statusName, Topic, Tracking, TYPE_NAMES } from '../core/api';
import { Auth } from '../core/auth';
import { Toast, UI } from '../core/ui';

type Tab = 'content' | 'media' | 'quiz' | 'send' | 'track';
type RichField = 'general' | 'purpose' | 'definitions' | 'responsibility' | 'appliesTo' | 'process';
const iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;

export const unsavedGuard: CanDeactivateFn<ProcedureComponent> = c => !c.dirty || confirm('יש שינויים שלא נשמרו. לצאת בלי לשמור?');

@Component({ standalone: true, imports: [UI, FormsModule, EditorModule], templateUrl: './procedure.component.html' })
export class ProcedureComponent {
  private api = inject(Api); private router = inject(Router); private toast = inject(Toast); auth = inject(Auth);
  id = 0; p?: Procedure; d?: ProcedureInput; private saved = '';
  topics: Topic[] = []; employees: Employee[] = []; definitions: Definition[] = [];
  tab: Tab = 'content'; busy = false; tried = false; uploading = -1; dictionary = false; dictionaryQuery = '';
  tracking?: Tracking[]; previous = false; confirmSend = false;
  statusName = statusName; types = TYPE_NAMES; typeKeys = Object.keys(TYPE_NAMES) as ProcedureType[];
  tabs: [Tab, string][] = [['content', 'תוכן הנוהל'], ['media', 'סרטון ונספחים'], ['quiz', 'שאלון'], ['send', 'קהל ושליחה'], ['track', 'מעקב ביצוע']];
  fields: [RichField, string][] = [['general', 'כללי'], ['purpose', 'מטרות הנוהל'], ['definitions', 'הגדרות'], ['responsibility', 'אחריות וסמכות (שם ותפקיד בארגון)'], ['appliesTo', 'הנוהל חל על'], ['process', 'תהליך העבודה']];

  constructor() {
    const route = inject(ActivatedRoute);
    const tab = route.snapshot.queryParamMap.get('tab') as Tab | null;
    route.paramMap.pipe(switchMap(m => {
      this.id = Number(m.get('id')) || 0;
      return forkJoin({
        topics: this.api.get<Topic[]>('lookups/topics'), employees: this.api.get<Employee[]>('lookups/employees'),
        definitions: this.api.get<Definition[]>('lookups/definitions'),
        p: this.id ? this.api.get<Procedure>('procedures/' + this.id) : of(undefined)
      });
    })).subscribe(r => {
      [this.topics, this.employees, this.definitions] = [r.topics, r.employees, r.definitions];
      if (r.p) this.set(r.p); else this.blank();
      if (tab && r.p) this.open(tab);
    });
  }

  private blank() {
    const now = new Date();
    this.p = undefined;
    this.d = {
      name: '', topic1Id: 0, topic2Id: null, topic3Id: null,
      effectiveDate: iso(now), expirationDate: iso(new Date(now.getFullYear() + 2, now.getMonth(), now.getDate())),
      general: '', purpose: '', definitions: '', responsibility: '', appliesTo: '', process: '', type: 'Policy', audience: [], questions: [], videoSummary: '', noQuiz: false
    };
    this.saved = this.snapshot();
  }
  private set(p: Procedure) { this.p = p; this.d = p.data; this.saved = this.snapshot(); }
  /** העורך מחזיר null לשדה ריק, ולכן מנרמלים לפני השוואה ושמירה. */
  private clean(): ProcedureInput { const d = { ...this.d! }; for (const [f] of this.fields) d[f] = d[f] ?? ''; return d; }
  private snapshot() { return JSON.stringify(this.clean()); }
  get dirty() { return !!this.d && this.saved !== this.snapshot(); }
  @HostListener('window:beforeunload', ['$event']) leave(e: BeforeUnloadEvent) { if (this.dirty) e.preventDefault(); }

  open(t: Tab) { this.tab = t; if (t === 'track' && this.id) this.loadTracking(); }
  /** כל שדות הטקסט הם חובה, חוץ מהגדרות. */
  isRequired(f: RichField) { return f !== 'definitions'; }
  isMissing(f: RichField) { return this.isRequired(f) && isEmptyHtml(this.d?.[f]); }
  save() {
    // חסר שדה חובה: לא שומרים, ומסמנים מה חסר
    const missing = this.fields.filter(([f]) => this.isMissing(f)).map(([, name]) => name);
    if (!this.d!.name.trim()) missing.unshift('שם הנוהל');
    if (missing.length) {
      this.tried = true;
      this.open('content');
      this.toast.error('יש למלא את כל שדות החובה. חסר: ' + missing.join(', ') + '.');
      return;
    }
    const empty = this.d!.audience.filter(a => a.userIds && !a.userIds.length).map(a => this.departmentName(a.departmentId));
    if (empty.length) {
      this.open('send');
      this.toast.error('צריך לבחור לפחות עובד אחד, או לשלוח לכל עובדי המחלקה: ' + empty.join(', ') + '.');
      return;
    }
    this.busy = true;
    const body = this.clean();
    (this.id ? this.api.put<number>('procedures/' + this.id, body) : this.api.post<number>('procedures', body)).subscribe({
      next: id => {
        this.toast.show('הנוהל נשמר');
        this.saved = JSON.stringify(body);
        if (this.id) this.refresh();
        else { this.saved = this.snapshot(); this.busy = false; this.router.navigate(['/procedures', id], { replaceUrl: true }); }
      }, error: () => this.busy = false
    });
  }
  private refresh() { this.api.get<Procedure>('procedures/' + this.id).subscribe({ next: p => { this.set(p); this.busy = false; }, error: () => this.busy = false }); }

  // ---------- תוכן ----------
  get isGeneral() { return !!this.topics.find(t => t.id === this.d?.topic1Id)?.isGeneral; }
  /** בנוהל כללי: התכנים של כל המחלקות, מקובצים לפי מחלקה. */
  get contents() {
    const current = this.d!.topic2Id;
    return this.departments.map(t => ({ id: t.id, name: t.name, items: this.options(2, t.id, current) })).filter(g => g.items.length);
  }
  byId(_: number, x: { id: number }) { return x.id; }
  options(level: number, parent: number | null, current: number | null) {
    return this.topics.filter(t => t.level === level && (t.parentId ?? null) === parent && (t.isActive || t.id === current));
  }
  topicChanged(level: number) {
    if (level === 1) this.d!.topic2Id = null;
    this.d!.topic3Id = null;
    // בחירה בכללי היא כמו בחירת כל המחלקות. אחריה אפשר לצמצם בלשונית "קהל ושליחה"
    if (level === 1 && this.isGeneral) this.d!.audience = [];
  }
  get foundDefinitions() { const q = this.dictionaryQuery.trim(); return this.definitions.filter(x => !q || x.term.includes(q) || x.text.includes(q)); }
  addDefinition(x: Definition) {
    const doc = new DOMParser().parseFromString(this.d!.definitions ?? '', 'text/html');
    const item = doc.createElement('li');
    item.textContent = `${x.term}: ${x.text}`;
    const list = doc.querySelector('ol') ?? doc.body.appendChild(doc.createElement('ol'));
    list.append(item);
    this.d!.definitions = doc.body.innerHTML;
    this.dictionary = false;
  }

  // ---------- קבצים ----------
  get video() { return this.p?.files.find(f => f.kind === 'Video'); }
  get attachments() { return this.p?.files.filter(f => f.kind === 'Attachment') ?? []; }
  upload(kind: FileInfo['kind'], input: HTMLInputElement) {
    const file = input.files?.[0];
    if (!file) return;
    input.value = '';
    if (file.size >= 2 ** 30) { this.toast.error('הקובץ גדול מ־1GB.'); return; }
    this.uploading = 0;
    this.api.upload<FileInfo>(`procedures/${this.id}/files/${kind}`, file).subscribe({
      next: e => {
        if (e.type === HttpEventType.UploadProgress && e.total) this.uploading = Math.round(e.loaded / e.total * 100);
        if (e.type === HttpEventType.Response) {
          this.p!.files = [...this.p!.files.filter(f => kind !== 'Video' || f.kind !== 'Video'), e.body!];
          this.uploading = -1;
          this.toast.show('הקובץ הועלה');
        }
      }, error: () => this.uploading = -1
    });
  }
  removeFile(f: FileInfo) {
    if (confirm(`להסיר את הקובץ "${f.fileName}"?`)) this.api.delete(`procedures/${this.id}/files/${f.id}`).subscribe(() => this.p!.files = this.p!.files.filter(x => x !== f));
  }

  // ---------- שאלון ----------
  get quizRequired() { return requiresQuiz(this.d!.type); }
  get required() { return Math.ceil(this.d!.questions.length * PASS_PERCENT / 100); }
  addQuestion() { this.d!.noQuiz = false; this.d!.questions.push({ text: '', options: [0, 1, 2, 3].map(i => ({ text: '', isCorrect: i === 0 })) }); }
  mark(q: Question, i: number) { q.options.forEach((o, n) => o.isCorrect = n === i); }
  removeOption(q: Question, i: number) { const [o] = q.options.splice(i, 1); if (o.isCorrect) q.options[0].isCorrect = true; }

  // ---------- שליחה ומעקב ----------
  /** המחלקות הן הנושאים ברמה 1. */
  get departments() { return this.topics.filter(t => t.level === 1); }
  departmentName(id: number) { return this.topics.find(t => t.id === id)?.name ?? ''; }
  inAudience(id: number) { return this.d!.audience.some(a => a.departmentId === id); }
  toggleDepartment(id: number, on: boolean) {
    this.d!.audience = on ? [...this.d!.audience, { departmentId: id, userIds: null }] : this.d!.audience.filter(a => a.departmentId !== id);
  }
  /** עובדי המחלקה לבחירה: הפעילים, ומי שכבר נבחר גם אם הושבת. */
  staff(a: AudienceInput) { return this.employees.filter(e => e.departmentId === a.departmentId && (e.isActive || a.userIds?.includes(e.id))); }
  activeStaff(a: AudienceInput) { return this.employees.filter(e => e.departmentId === a.departmentId && e.isActive); }
  toggleUser(a: AudienceInput, id: number, on: boolean) { a.userIds = on ? [...a.userIds ?? [], id] : (a.userIds ?? []).filter(x => x !== id); }
  selectAll(a: AudienceInput, on: boolean) { a.userIds = on ? this.activeStaff(a).map(e => e.id) : []; }
  get audienceText() {
    return this.d!.audience.map(a => this.departmentName(a.departmentId) + (a.userIds ? ` (${a.userIds.length} עובדים)` : '')).join(', ') || 'כל העובדים';
  }
  send() {
    this.confirmSend = false; this.busy = true;
    this.api.post<number>(`procedures/${this.id}/send`).subscribe({
      next: n => { this.toast.show(n ? `הנוהל נשלח ל־${n} עובדים` : 'כל העובדים המתאימים כבר קיבלו את הנוהל'); this.refresh(); this.open('track'); }, error: () => this.busy = false
    });
  }
  loadTracking() { this.api.get<Tracking[]>(`procedures/${this.id}/tracking`).subscribe(t => this.tracking = t); }
  /** הסבב האחרון של כל עובד. */
  get latest() {
    const last = new Map<string, number>();
    for (const t of this.tracking ?? []) last.set(t.email, Math.max(t.cycle, last.get(t.email) ?? 0));
    return (this.tracking ?? []).filter(t => t.cycle === last.get(t.email));
  }
  get shown() { return this.previous ? this.tracking ?? [] : this.latest; }
  get passed() { return this.latest.filter(t => t.status === 'Passed').length; }
  get openCount() { return this.tracking?.filter(t => t.status === 'Open' || t.status === 'Failed').length ?? 0; }
  remind() {
    this.busy = true;
    this.api.post<number>(`procedures/${this.id}/remind`).subscribe({
      next: n => { this.busy = false; this.toast.show(`נשלחה תזכורת ל־${n} עובדים`); this.loadTracking(); }, error: () => this.busy = false
    });
  }
}
