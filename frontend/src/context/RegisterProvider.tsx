import {
  createContext,
  useContext,
  type ReactNode,
} from "react";
import {
  useOfflineRegister,
} from "../hooks/useOfflineRegister";
import type {
  OfflineRegisterResult,
} from "../types/offlineRegister";


const RegisterContext =
  createContext<OfflineRegisterResult | undefined>(
    undefined,
  );

interface RegisterProviderProps {
  children: ReactNode;
  userId: string | undefined;
}

export function RegisterProvider({
  children,
  userId,
}: RegisterProviderProps) {
  const register = useOfflineRegister(userId);

  return (
    <RegisterContext.Provider value={register}>
      {children}
    </RegisterContext.Provider>
  );
}

export function useRegister(): OfflineRegisterResult {
  const context = useContext(RegisterContext);

  if (!context) {
    throw new Error(
      "useRegister must be used within RegisterProvider.",
    );
  }

  return context;
}