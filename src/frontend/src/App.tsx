import { lazy } from 'react';
import { Navigate, Route, Routes } from 'react-router';
import { AppLayout } from './components/AppLayout';
import { isDemoMode } from './config';

// Route-level code splitting (D46, D96): each page loads on first visit; the shared layout (header, footer) stays mounted.
const EmployeeListPage = lazy(() => import('./pages/employees/EmployeeListPage').then((m) => ({ default: m.EmployeeListPage })));
const EmployeeDetailPage = lazy(() => import('./pages/employees/EmployeeDetailPage').then((m) => ({ default: m.EmployeeDetailPage })));
const EmployeeFormPage = lazy(() => import('./pages/employees/EmployeeFormPage').then((m) => ({ default: m.EmployeeFormPage })));
const ProjectListPage = lazy(() => import('./pages/projects/ProjectListPage').then((m) => ({ default: m.ProjectListPage })));
const ProjectDetailPage = lazy(() => import('./pages/projects/ProjectDetailPage').then((m) => ({ default: m.ProjectDetailPage })));
const ProjectFormPage = lazy(() => import('./pages/projects/ProjectFormPage').then((m) => ({ default: m.ProjectFormPage })));
const ComparePage = lazy(() => import('./pages/compare/ComparePage').then((m) => ({ default: m.ComparePage })));
const EvaluationPage = lazy(() => import('./pages/evaluation/EvaluationPage').then((m) => ({ default: m.EvaluationPage })));
const StatusPage = lazy(() => import('./pages/StatusPage').then((m) => ({ default: m.StatusPage })));
const NotFoundPage = lazy(() => import('./pages/NotFoundPage').then((m) => ({ default: m.NotFoundPage })));

export function App() {
  const demo = isDemoMode();
  return (
    <Routes>
      <Route element={<AppLayout />}>
        <Route index element={<Navigate to="/employees" replace />} />
        <Route path="employees" element={<EmployeeListPage />} />
        <Route path="employees/new" element={demo ? <Navigate to="/employees" replace /> : <EmployeeFormPage />} />
        <Route path="employees/:id" element={<EmployeeDetailPage />} />
        <Route path="employees/:id/edit" element={demo ? <Navigate to="/employees" replace /> : <EmployeeFormPage />} />
        <Route path="projects" element={<ProjectListPage />} />
        <Route path="projects/new" element={demo ? <Navigate to="/projects" replace /> : <ProjectFormPage />} />
        <Route path="projects/:id" element={<ProjectDetailPage />} />
        <Route path="projects/:id/edit" element={demo ? <Navigate to="/projects" replace /> : <ProjectFormPage />} />
        <Route path="compare" element={<ComparePage />} />
        <Route path="evaluation" element={<EvaluationPage />} />
        <Route path="status" element={<StatusPage />} />
        <Route path="*" element={<NotFoundPage />} />
      </Route>
    </Routes>
  );
}
