import { Navigate, Route, Routes } from 'react-router';
import { AppLayout } from './components/AppLayout';
import { ComparePage } from './pages/compare/ComparePage';
import { EmployeeDetailPage } from './pages/employees/EmployeeDetailPage';
import { EmployeeFormPage } from './pages/employees/EmployeeFormPage';
import { EmployeeListPage } from './pages/employees/EmployeeListPage';
import { EvaluationPage } from './pages/evaluation/EvaluationPage';
import { PlaceholderPage } from './pages/PlaceholderPage';
import { ProjectDetailPage } from './pages/projects/ProjectDetailPage';
import { ProjectFormPage } from './pages/projects/ProjectFormPage';
import { ProjectListPage } from './pages/projects/ProjectListPage';
import { StatusPage } from './pages/StatusPage';

export function App() {
  return (
    <Routes>
      <Route element={<AppLayout />}>
        <Route index element={<Navigate to="/employees" replace />} />
        <Route path="employees" element={<EmployeeListPage />} />
        <Route path="employees/new" element={<EmployeeFormPage />} />
        <Route path="employees/:id" element={<EmployeeDetailPage />} />
        <Route path="employees/:id/edit" element={<EmployeeFormPage />} />
        <Route path="projects" element={<ProjectListPage />} />
        <Route path="projects/new" element={<ProjectFormPage />} />
        <Route path="projects/:id" element={<ProjectDetailPage />} />
        <Route path="projects/:id/edit" element={<ProjectFormPage />} />
        <Route path="compare" element={<ComparePage />} />
        <Route path="evaluation" element={<EvaluationPage />} />
        <Route path="status" element={<StatusPage />} />
        <Route path="*" element={<PlaceholderPage title="Page not found" milestone="no milestone" />} />
      </Route>
    </Routes>
  );
}
