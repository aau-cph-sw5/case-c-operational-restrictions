import {
  useEffect,
  useState,
} from "react";
import {
  getCachedRegister,
  loadOfflineRegister,
} from "../services/offlineRegisterService";
import type {
  OfflineRegisterResult,
} from "../types/offlineRegister";




const initialState: OfflineRegisterResult = {
  data: null,
  source: "none",
  lastSyncedAt: null,
  isReadOnly: true,
  loading: true,
  error: null,
};

export function useOfflineRegister(
  userId: string | undefined,
): OfflineRegisterResult {
  const [state, setState] =
    useState<OfflineRegisterResult>(initialState);

  const [ownerId, setOwnerId] =
    useState<string | undefined>();

  useEffect(() => {
    setOwnerId(userId);

    if (!userId) {
      setState({
        ...initialState,
        loading: false,
      });

      return;
    }


    const activeUserId = userId;

    let controller: AbortController | undefined;
    let disposed = false;

    async function refresh() {
      controller?.abort();

      const request = new AbortController();
      controller = request;

      setState({
        ...getCachedRegister(activeUserId),
        loading: true,
        error: null,
      });

      try {
        const result = await loadOfflineRegister(
          activeUserId,
          request.signal,
        );

        if (
          disposed ||
          request.signal.aborted
        ) {
          return;
        }

        setState({
          ...result,
          loading: false,
          error: null,
        });
      } catch (error) {
        if (
          disposed ||
          request.signal.aborted
        ) {
          return;
        }

        setState({
          ...initialState,
          loading: false,
          error,
        });
      }
    }


    function handleOffline() {
      controller?.abort();

      setState({
        ...getCachedRegister(activeUserId),
        loading: false,
        error: null,
      });
    }

    
    function handleOnline() {
      void refresh();
    }

    window.addEventListener(
      "offline",
      handleOffline,
    );

    window.addEventListener(
      "online",
      handleOnline,
    );

    void refresh();

    return () => {
      disposed = true;
      controller?.abort();

      window.removeEventListener(
        "offline",
        handleOffline,
      );

      window.removeEventListener(
        "online",
        handleOnline,
      );
    };
  }, [userId]);

  if (ownerId !== userId) {
    return initialState;
  }

  return state;
}