import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';

export type Role = 'Employee' | 'ProcedureManager' | 'Admin';
export type ProcedureType = 'Annual' | 'NewEmployee' | 'OneTime';
export type Status = 'Open' | 'Failed' | 'Passed' | 'Superseded';

export interface Me { id: number; fullName: string; email: string; role: Role; classification: string; }
export interface UserInput { fullName: string; email: string; classificationId: number; isNewEmployee: boolean; role: Role; isActive: boolean; sendInvitation: boolean; }
export interface User extends Omit<UserInput, 'sendInvitation'> { id: number; classification: string; hasPassword: boolean; completed: number; total: number; }
export interface UserHistory { procedure: string; cycle: number; sentAt: string; status: Status; correctAnswers?: number; totalQuestions?: number; completedAt?: string; }
export interface ImportRow { row: number; fullName: string; email: string; classification: string; isNew: string; error?: string; }
export interface ImportResult { added: number; assigned: number; rejected: ImportRow[]; }
export interface Named { id: number; name: string; }
export interface Classification extends Named { isActive: boolean; }
export interface Topic extends Classification { parentId?: number; level: number; code: string; }
export interface Definition { id: number; term: string; text: string; }
export interface Option { text: string; isCorrect: boolean; }
export interface Question { text: string; options: Option[]; }
export interface FileInfo { id: number; kind: 'Video' | 'Attachment'; fileName: string; size: number; }
export interface ProcedureInput {
  name: string; topic1Id: number; topic2Id: number | null; topic3Id: number | null; managerId: number; effectiveDate: string; expirationDate: string;
  general: string; purpose: string; definitions: string; responsibility: string; appliesTo: string; process: string;
  type: ProcedureType; annualMonth: number | null; annualDay: number | null; autoSend: boolean; sendToFutureEmployees: boolean;
  audienceIds: number[]; questions: Question[];
}
export interface ProcedureRow {
  id: number; number: string; name: string; department: string; manager: string; type: ProcedureType; audience: string[]; audienceIds: number[];
  annualMonth?: number; annualDay?: number; autoSend: boolean; lastSentAt?: string; hasVideo: boolean; questionCount: number;
  effectiveDate: string; expirationDate: string; inForce: boolean; missing: string[];
}
export interface Procedure { id: number; number: string; canEdit: boolean; data: ProcedureInput; manager: string; files: FileInfo[]; lastSentAt?: string; nextSend?: string; missing: string[]; }
export interface Tracking {
  assignmentId: number; fullName: string; email: string; classification: string; cycle: number; sentAt: string; status: Status; correctAnswers?: number;
  totalQuestions?: number; attempts: number; completedAt?: string; reminderCount: number; mailFailed: boolean;
}
export interface TrainingRow { id: number; name: string; type: ProcedureType; hasVideo: boolean; questionCount: number; sentAt: string; status: Status; correctAnswers?: number; totalQuestions?: number; completedAt?: string; }
export interface Training {
  id: number; procedureId: number; name: string; number: string; status: Status; videoWatched: boolean; learned: boolean; questionCount: number; requiredCorrect: number;
  general: string; purpose: string; definitions: string; responsibility: string; appliesTo: string; process: string; files: FileInfo[];
}
export interface QuizQuestion { id: number; text: string; options: { id: number; text: string }[]; }
export interface QuizResult { correct: number; total: number; percent: number; passed: boolean; }

export const TYPE_NAMES: Record<ProcedureType, string> = { Annual: 'שנתי', NewEmployee: 'לעובד חדש', OneTime: 'חד פעמי' };
export const ROLE_NAMES: Record<Role, string> = { Employee: 'עובד', ProcedureManager: 'אחראי נהלים', Admin: 'מנהל מערכת' };
export const STATUS_NAMES: Record<Status, string> = { Open: 'טרם הושלם', Failed: 'לא עבר, לומד מחדש', Passed: 'עבר', Superseded: 'לא הושלם, הוחלף' };
export const PASS_PERCENT = 80;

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
