import { Outlet } from "react-router-dom";
import { BottomNav } from "./ui/bottom-nav";
import { RequiredSignaturesGate } from "./RequiredSignatures/RequiredSignaturesGate";

export function AppLayout() {
  return (
    <div className="flex h-svh flex-col bg-[#F8FAFC]">
      <RequiredSignaturesGate>
        <main className="min-h-0 flex-1 overflow-y-auto">
          <Outlet />
        </main>
        <BottomNav />
      </RequiredSignaturesGate>
    </div>
  );
}
