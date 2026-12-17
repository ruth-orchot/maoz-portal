import { Routes } from '@angular/router';
import { allow, goHome } from './core/auth';
import { DictionaryComponent } from './pages/dictionary.component';
import { LoginComponent } from './pages/login.component';
import { MyTrainingsComponent } from './pages/my-trainings.component';
import { ProcedureComponent, unsavedGuard } from './pages/procedure.component';
import { ProceduresComponent } from './pages/procedures.component';
import { SetPasswordComponent } from './pages/set-password.component';
import { TopicsComponent } from './pages/topics.component';
import { TrainingComponent } from './pages/training.component';
import { UsersComponent } from './pages/users.component';

const manage = [allow('Admin', 'ProcedureManager')];

export const routes: Routes = [
  { path: 'login', component: LoginComponent },
  { path: 'set-password', component: SetPasswordComponent },
  { path: 'procedures', component: ProceduresComponent, canActivate: manage },
  { path: 'procedures/:id', component: ProcedureComponent, canActivate: manage, canDeactivate: [unsavedGuard] },
  { path: 'users', component: UsersComponent, canActivate: [allow('Admin')] },
  { path: 'topics', component: TopicsComponent, canActivate: manage },
  { path: 'dictionary', component: DictionaryComponent, canActivate: manage },
  { path: 'my', component: MyTrainingsComponent, canActivate: [allow()] },
  { path: 'training/:id', component: TrainingComponent, canActivate: [allow()] },
  { path: '**', canActivate: [goHome], children: [] }
];
