
import { useEffect, useState } from "react";
import { getRestrictionById } from "../services/restrictionApi";
import { useRegister } from "../context/RegisterProvider";
import type { RestrictionDto } from "../types/restrictionDto";

export interface UseRestrictionResult {
  restriction: RestrictionDto | null;
  loading: boolean;
  error: unknown;
  setRestriction: (restriction: RestrictionDto | null) => void;
}

export function useRestriction(id: string | undefined): UseRestrictionResult {
  const register = useRegister();

  const [restriction, setRestriction] = useState<RestrictionDto | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<unknown>(null);

  useEffect(() => {
    if (!id) {
      setRestriction(null);
      setError(null);
      setLoading(false);
      return;
    }

    const restrictionId: string = id;

    if (register.loading) {
      setLoading(true);
      return;
    }

    let cancelled = false;

    const cachedRestriction =
      register.data?.details[restrictionId] ?? null;

    async function loadRestriction() {
      setLoading(true);
      setError(null);

      if (!navigator.onLine) {
        setRestriction(cachedRestriction);
        setError(
          cachedRestriction
            ? null
            : new Error("Denne restriktion findes ikke i offline-cachen."),
        );
        setLoading(false);
        return;
      }

      try {
        const result = await getRestrictionById(restrictionId);

        if (!cancelled) {
          setRestriction(result);
          setError(null);
        }
      } catch (fetchError) {
        if (!cancelled) {
          if (cachedRestriction) {
            setRestriction(cachedRestriction);
            setError(null);
          } else {
            setRestriction(null);
            setError(fetchError);
          }
        }
      } finally {
        if (!cancelled) {
          setLoading(false);
        }
      }
    }

    void loadRestriction();

    return () => {
      cancelled = true;
    };
  }, [id, register.data, register.loading]);

  return { restriction, loading, error, setRestriction };
}
