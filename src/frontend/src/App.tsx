import { Navigate, Route, Routes } from 'react-router';
import { AppLayout } from './components/AppLayout';
import { PlaceholderPage } from './pages/PlaceholderPage';
import { StatusPage } from './pages/StatusPage';

export function App() {
  return (
    <Routes>
      <Route element={<AppLayout />}>
        <Route index element={<Navigate to="/status" replace />} />
        <Route path="employees" element={<PlaceholderPage title="Employees" milestone="SM-02" />} />
        <Route path="projects" element={<PlaceholderPage title="Projects" milestone="SM-02" />} />
        <Route path="compare" element={<PlaceholderPage title="Compare Matches" milestone="SM-03/SM-04" />} />
        <Route path="evaluation" element={<PlaceholderPage title="Evaluation" milestone="SM-06" />} />
        <Route path="status" element={<StatusPage />} />
        <Route path="*" element={<PlaceholderPage title="Page not found" milestone="no milestone" />} />
      </Route>
    </Routes>
  );
}
