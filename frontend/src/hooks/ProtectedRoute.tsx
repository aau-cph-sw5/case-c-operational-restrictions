import { useEffect, useState } from "react";
import { Navigate, Outlet } from "react-router-dom";
import { authService } from "../services/authService";
import { RegisterProvider } from "../context/RegisterProvider";
import type { UserDto } from "../types/userDto";

export function ProtectedRoute() {
  const [user, setUser] = useState<UserDto | null>(null);
  const [loading, setLoading] = useState(true);

  useEffect(() => {
    let cancelled = false;

    authService
      .getCurrentUser()
      .then((currentUser) => {
        if (!cancelled) setUser(currentUser);
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });

    return () => {
      cancelled = true;
    };
  }, []);

  if (loading) {
    return <p className="container">Checking session...</p>;
  }

  if (!user) {
    return <Navigate to="/login" replace />;
  }

  return (
    <RegisterProvider userId={user.id}>
      <Outlet />
    </RegisterProvider>
  );
}
