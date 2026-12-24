import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';

export type ProcedureType = 'NewEmployee' | 'Course' | 'Policy' | 'Protocol';
export type Status = 'Open' | 'Failed' | 'Passed' | 'Superseded';

export interface Me { id: number; fullName: string; email: string; isManager: boolean; department?: string; }
export interface UserInput { fullName: string; email: string; departmentId: number; isNewEmployee: boolean; isManager: boolean; isActive: boolean; sendInvitation: boolean; }
export interface User extends Omit<UserInput, 'sendInvitation' | 'departmentId'> { id: number; departmentId?: number; department?: string; hasPassword: boolean; completed: number; total: number; }
export interface UserHistory { procedure: string; cycle: number; sentAt: string; status: Status; correctAnswers?: number; totalQuestions?: number; completedAt?: string; }
export interface ImportRow { row: number; fullName: string; email: string; department: string; isNew: string; error?: string; }
export interface ImportResult { added: number; assigned: number; rejected: ImportRow[]; }
export interface Named { id: number; name: string; }
/** isGeneral: מחלקת "כללי", שנוהל שלה מיועד כברירת מחדל לכל המחלקות. */
export interface Topic extends Named { isActive: boolean; isGeneral: boolean; parentId?: number; level: number; code: string; }
/** מחלקה בקהל היעד. userIds ריק (null) פירושו כל עובדי המחלקה. */
export interface AudienceInput { departmentId: number; userIds: number[] | null; }
export interface Employee { id: number; fullName: string; departmentId?: number; isActive: boolean; }
export interface Definition { id: number; term: string; text: string; }
export interface Option { text: string; isCorrect: boolean; }
export interface Question { text: string; options: Option[]; }
export interface FileInfo { id: number; kind: 'Video' | 'Attachment'; fileName: string; size: number; }
export interface ProcedureInput {
  name: string; topic1Id: number; topic2Id: number | null; topic3Id: number | null; effectiveDate: string; expirationDate: string;
  general: string; purpose: string; definitions: string; responsibility: string; appliesTo: string; process: string;
  type: ProcedureType; audience: AudienceInput[]; questions: Question[]; videoSummary: string; noQuiz: boolean;
}
export interface ProcedureRow {
  id: number; number: string; name: string; department: string; manager: string; type: ProcedureType; audience: string[]; audienceIds: number[];
  lastSentAt?: string; hasVideo: boolean; questionCount: number;
  effectiveDate: string; expirationDate: string; inForce: boolean; missing: string[];
}
export interface Procedure { id: number; number: string; data: ProcedureInput; manager: string; files: FileInfo[]; lastSentAt?: string; missing: string[]; }
export interface LibraryRow { id: number; number: string; name: string; type: ProcedureType; department: string; audience: string[]; manager: string; expirationDate: string; }
export interface ProcedureText { general: string; purpose: string; definitions: string; responsibility: string; appliesTo: string; process: string; }
export interface LibraryItem extends ProcedureText { id: number; number: string; name: string; type: ProcedureType; manager: string; effectiveDate: string; expirationDate: string; files: FileInfo[]; }
export interface Tracking {
  assignmentId: number; fullName: string; email: string; department?: string; cycle: number; sentAt: string; status: Status; correctAnswers?: number;
  totalQuestions?: number; attempts: number; completedAt?: string; reminderCount: number; lastReminderAt?: string; mailFailed: boolean; renewalDate?: string;
}
export interface TrainingRow { id: number; name: string; type: ProcedureType; hasVideo: boolean; questionCount: number; sentAt: string; status: Status; correctAnswers?: number; totalQuestions?: number; completedAt?: string; renewalDate?: string; }
export interface Training extends ProcedureText {
  id: number; procedureId: number; name: string; number: string; status: Status; videoWatched: boolean; learned: boolean; questionCount: number; requiredCorrect: number; videoSummary: string;
  files: FileInfo[];
}
export interface QuizQuestion { id: number; text: string; options: { id: number; text: string }[]; }
export interface QuizResult { correct: number; total: number; percent: number; passed: boolean; }

export const TYPE_NAMES: Record<ProcedureType, string> = { NewEmployee: 'הדרכה לעובד חדש', Course: 'לומדה', Policy: 'נוהל', Protocol: 'פרוטוקול' };
export const STATUS_NAMES: Record<Status, string> = { Open: 'טרם הושלם', Failed: 'לא עבר, לומד מחדש', Passed: 'עבר', Superseded: 'לא הושלם, הוחלף' };
/** מי שהשלים בלי שאלון אישר קריאה בלבד. */
export const statusName = (r: { status: Status; correctAnswers?: number | null }) => r.status === 'Passed' && r.correctAnswers == null ? 'הקריאה אושרה' : STATUS_NAMES[r.status];
/** הדרכה לעובד חדש ולומדה מחייבות שאלון, אלא אם הכותב סימן noQuiz. בנוהל ובפרוטוקול הוא לא חובה. */
export const requiresQuiz = (t: ProcedureType) => t === 'NewEmployee' || t === 'Course';
/** בלי טקסט גלוי ובלי תמונה (למשל <p><br></p> שהעורך משאיר). */
export const isEmptyHtml = (html?: string | null) => !/<img/i.test(html ?? '')
  && !(new DOMParser().parseFromString(html ?? '', 'text/html').body.textContent ?? '').replace(/[\s\u200B\uFEFF]/g, '');
export const PASS_PERCENT = 80;
export const textSections = (t: ProcedureText) => [['כללי', t.general], ['מטרות הנוהל', t.purpose], ['הגדרות', t.definitions], ['אחריות וסמכות', t.responsibility], ['הנוהל חל על', t.appliesTo], ['תהליך העבודה', t.process]]
  .filter(([, html]) => !isEmptyHtml(html)).map(([title, html]) => ({ title, html }));

@Injectable({ providedIn: 'root' })
export class Api {
  private http = inject(HttpClient);
  get<T>(url: string) { return this.http.get<T>('/api/' + url); }
  post<T = void>(url: string, body: unknown = {}) { return this.http.post<T>('/api/' + url, body); }
  put<T = void>(url: string, body: unknown) { return this.http.put<T>('/api/' + url, body); }
  delete(url: string) { return this.http.delete<void>('/api/' + url); }
  upload<T>(url: string, file: File) {
    const form = new FormData();
    form.append('file', file);
    return this.http.post<T>('/api/' + url, form, { reportProgress: true, observe: 'events' });
  }
}
