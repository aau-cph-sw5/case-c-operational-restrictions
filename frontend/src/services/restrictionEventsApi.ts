// API:
// Subscribes to the backend's Server-Sent Events stream (GET /api/restrictions/events)
// using fetch + ReadableStream so JWT Bearer authentication headers are sent.
import type { RestrictionEventDto } from "../types/restrictionEvent";
import { getAuthHeaders } from "./authApi";

export interface SubscribeRestrictionEventsOptions {
  onReconnect?: () => void;
  reconnectDelayMs?: number;
}

const DEFAULT_RECONNECT_DELAY_MS = 3000;

function parseSseBlock(block: string): RestrictionEventDto | null {
  const dataLines: string[] = [];

  for (const line of block.split("\n")) {
    if (line.startsWith(":") || line.trim() === "") {
      continue;
    }
    if (line.startsWith("data:")) {
      dataLines.push(line.slice(5).trimStart());
    }
  }

  if (dataLines.length === 0) {
    return null;
  }

  try {
    const parsed: unknown = JSON.parse(dataLines.join("\n"));
    if (
      parsed !== null &&
      typeof parsed === "object" &&
      "eventType" in parsed &&
      "restrictionId" in parsed &&
      "occurredAt" in parsed
    ) {
      return parsed as RestrictionEventDto;
    }
  } catch {
    // Ignore malformed event payloads.
  }

  return null;
}

export function subscribeToRestrictionEvents(
  onEvent: (event: RestrictionEventDto) => void,
  options: SubscribeRestrictionEventsOptions = {},
): () => void {
  const reconnectDelayMs =
    options.reconnectDelayMs ?? DEFAULT_RECONNECT_DELAY_MS;
  let closed = false;
  let hasConnectedOnce = false;
  let activeController: AbortController | null = null;
  let reconnectTimer: ReturnType<typeof setTimeout> | null = null;

  const scheduleReconnect = () => {
    if (closed) return;
    reconnectTimer = setTimeout(() => {
      reconnectTimer = null;
      void connect();
    }, reconnectDelayMs);
  };

  const connect = async () => {
    if (closed) return;

    const controller = new AbortController();
    activeController = controller;

    try {
      const response = await fetch("/api/restrictions/events", {
        method: "GET",
        headers: {
          ...getAuthHeaders(),
          Accept: "text/event-stream",
        },
        signal: controller.signal,
      });

      if (response.status === 401 || response.status === 403) {
        return;
      }

      if (!response.ok || !response.body) {
        scheduleReconnect();
        return;
      }

      if (hasConnectedOnce) {
        options.onReconnect?.();
      }
      hasConnectedOnce = true;

      const reader = response.body.getReader();
      const decoder = new TextDecoder();
      let buffer = "";

      while (!closed) {
        const { done, value } = await reader.read();
        if (done) break;

        buffer += decoder
          .decode(value, { stream: true })
          .replace(/\r\n/g, "\n");

        let delimiterIndex = buffer.indexOf("\n\n");
        while (delimiterIndex !== -1) {
          const block = buffer.slice(0, delimiterIndex);
          buffer = buffer.slice(delimiterIndex + 2);

          const event = parseSseBlock(block);
          if (event !== null) {
            onEvent(event);
          }

          delimiterIndex = buffer.indexOf("\n\n");
        }
      }

      if (!closed) {
        scheduleReconnect();
      }
    } catch {
      if (!closed && !controller.signal.aborted) {
        scheduleReconnect();
      }
    }
  };

  void connect();

  return () => {
    closed = true;
    if (reconnectTimer !== null) {
      clearTimeout(reconnectTimer);
      reconnectTimer = null;
    }
    activeController?.abort();
  };
}
