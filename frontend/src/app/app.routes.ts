import { Routes } from '@angular/router';
import { MainLayout } from './layout/main-layout/main-layout';
import { Home } from './pages/home/home';
import { AiTools } from './pages/ai-tools/ai-tools';
import { Login } from './pages/login/login';
import { ConfirmEmail } from './pages/confirm-email/confirm-email';
import { ForgotPassword } from './pages/forgot-password/forgot-password';
import { ResetPassword } from './pages/reset-password/reset-password';
import { AiToolDetails } from './pages/ai-tool-details/ai-tool-details';
import { Signup } from './pages/signup/signup';
import { ToolComparison } from './pages/tool-comparison/tool-comparison';
import { CompareTools } from './pages/compare-tools/compare-tools';
import { Bookmarks } from './pages/bookmarks/bookmarks';
import { adminGuard } from './auth/auth.guard';
import { AdminDashboard } from './pages/admin-dashboard/admin-dashboard';
import { AdminTools } from './pages/admin-tools/admin-tools';
import { AdminCategories } from './pages/admin-categories/admin-categories';
import { AdminReview } from './pages/admin-review/admin-review';
import { AdminPublication } from './pages/admin-publication/admin-publication';
import { AdminAcquisition } from './pages/admin-acquisition/admin-acquisition';

export const routes: Routes = [
  {
    path: 'admin',
    canActivate: [adminGuard],
    canActivateChild: [adminGuard],
    children: [
      { path: '', component: AdminDashboard, pathMatch: 'full' },
      { path: 'tools', component: AdminTools },
      { path: 'categories', component: AdminCategories },
      { path: 'acquisition', component: AdminAcquisition },
      { path: 'review', component: AdminReview },
      { path: 'publication', component: AdminPublication },
    ],
  },
  {
    path: '',
    component: MainLayout,
    children: [
      {
        path: '',
        component: Home,
      },
      {
        path: 'bookmarks',
        component: Bookmarks,
      },
      {
        path: 'compare',
        component: ToolComparison,
      },
      {
        path: 'compare-tools',
        component: CompareTools,
      },
      {
        path: 'ai-tools/:slug',
        component: AiToolDetails,
      },
      {
        path: 'ai-tools',
        component: AiTools,
      },
      {
        path: 'login',
        component: Login,
      },
      {
        path: 'signup',
        component: Signup,
      },
      {
        path: 'confirm-email',
        component: ConfirmEmail,
      },
      {
        path: 'forgot-password',
        component: ForgotPassword,
      },
      {
        path: 'reset-password',
        component: ResetPassword,
      },
    ],
  },
  {
    path: '**',
    redirectTo: '/',
  },
];
