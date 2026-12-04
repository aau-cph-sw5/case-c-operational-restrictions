import { Route, Routes } from "react-router-dom";
import App from "../App";
import { LoginPage } from "../pages/LoginPage";
import { SetPasswordPage } from "../pages/SetPasswordPage";
import { NotificationPage } from "../pages/NotificationPage";
import { RestrictionDetailPage } from "../pages/RestrictionDetailPage";
import { ProtectedRoute } from "../hooks/ProtectedRoute";
import { InstallButton } from "../components/InstallButton";
import { CreateRestrictionPage } from "../pages/CreateRestrictionPage";
import { OverviewPage } from "../pages/OverviewPage";
import { AppLayout } from "../components/AppLayout";
import { InviteUserPage } from "../pages/InviteUserPage";
import { SignatureOverviewPage } from "../pages/SignatureOverviewPage";

export function AppRoutes() {
  return (
    <>
      <InstallButton />
      <Routes>
        <Route path="/login" element={<LoginPage />} />
        <Route path="/" element={<LoginPage />} />
        <Route path="/set-password" element={<SetPasswordPage />} />

        <Route element={<ProtectedRoute />}>
          <Route element={<AppLayout />}>
            <Route path="/home" element={<App />} />
            <Route path="/invite" element={<InviteUserPage />} />
            <Route path="/invite-user" element={<InviteUserPage />} />
            <Route path="/notifications" element={<NotificationPage />} />
            <Route
              path="/restrictions/new"
              element={<CreateRestrictionPage />}
            />
            <Route
              path="/restrictions/:id/edit"
              element={<CreateRestrictionPage />}
            />
            <Route
              path="/restrictions/:id"
              element={<RestrictionDetailPage />}
            />

            <Route path="/restrictions" element={<OverviewPage />} />
            <Route
              path="/signatures/overview"
              element={<SignatureOverviewPage />}
            />

            <Route path="*" element={<App />} />
          </Route>
        </Route>
      </Routes>
    </>
  );
}
