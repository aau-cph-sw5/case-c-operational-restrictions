import { afterEach, describe, expect, it, vi } from "vitest";
import { subscribeToRestrictionEvents } from "../services/restrictionEventsApi";
import * as tokenStorage from "../services/tokenStorage";

describe("restrictionEventsApi", () => {
  afterEach(() => {
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
  });

  it("connects with Bearer token and parses restriction-updated SSE frames", async () => {
    vi.spyOn(tokenStorage, "getStoredToken").mockReturnValue("jwt-token");

    const encoder = new TextEncoder();
    let streamController: ReadableStreamDefaultController<Uint8Array> | null =
      null;

    const stream = new ReadableStream<Uint8Array>({
      start(controller) {
        streamController = controller;
      },
    });

    const fetchMock = vi.fn().mockResolvedValue(
      new Response(stream, {
        status: 200,
        headers: { "Content-Type": "text/event-stream" },
      }),
    );
    vi.stubGlobal("fetch", fetchMock);

    const received: unknown[] = [];
    const unsubscribe = subscribeToRestrictionEvents((event) => {
      received.push(event);
    });

    await vi.waitFor(() => {
      expect(fetchMock).toHaveBeenCalledTimes(1);
    });

    expect(fetchMock).toHaveBeenCalledWith(
      "/api/restrictions/events",
      expect.objectContaining({
        method: "GET",
        headers: expect.objectContaining({
          Authorization: "Bearer jwt-token",
          Accept: "text/event-stream",
        }),
      }),
    );

    streamController!.enqueue(encoder.encode(": connected\n\n"));
    streamController!.enqueue(
      encoder.encode(
        'event: restriction-updated\ndata: {"eventType":"created","restrictionId":"abc-123","occurredAt":"2026-11-30T12:00:00Z"}\n\n',
      ),
    );

    await vi.waitFor(() => {
      expect(received).toHaveLength(1);
    });

    expect(received[0]).toEqual({
      eventType: "created",
      restrictionId: "abc-123",
      occurredAt: "2026-11-30T12:00:00Z",
    });

    unsubscribe();
  });

  it("reconnects after an unexpected disconnect", async () => {
    vi.spyOn(tokenStorage, "getStoredToken").mockReturnValue("jwt-token");

    const encoder = new TextEncoder();
    let firstStreamController: ReadableStreamDefaultController<Uint8Array> | null =
      null;
    let secondStreamController: ReadableStreamDefaultController<Uint8Array> | null =
      null;

    const firstStream = new ReadableStream<Uint8Array>({
      start(controller) {
        firstStreamController = controller;
      },
    });
    const secondStream = new ReadableStream<Uint8Array>({
      start(controller) {
        secondStreamController = controller;
      },
    });

    const fetchMock = vi
      .fn()
      .mockResolvedValueOnce(new Response(firstStream, { status: 200 }))
      .mockResolvedValueOnce(new Response(secondStream, { status: 200 }));
    vi.stubGlobal("fetch", fetchMock);

    const onReconnect = vi.fn();
    const received: unknown[] = [];
    const unsubscribe = subscribeToRestrictionEvents(
      (event) => {
        received.push(event);
      },
      { onReconnect, reconnectDelayMs: 10 },
    );

    await vi.waitFor(() => {
      expect(fetchMock).toHaveBeenCalledTimes(1);
    });
    expect(onReconnect).not.toHaveBeenCalled();

    firstStreamController!.error(new TypeError("network error"));

    await vi.waitFor(() => {
      expect(fetchMock).toHaveBeenCalledTimes(2);
    });
    await vi.waitFor(() => {
      expect(onReconnect).toHaveBeenCalledTimes(1);
    });

    secondStreamController!.enqueue(
      encoder.encode(
        'event: restriction-updated\ndata: {"eventType":"signed","restrictionId":"def-456","occurredAt":"2026-11-30T12:05:00Z"}\n\n',
      ),
    );

    await vi.waitFor(() => {
      expect(received).toHaveLength(1);
    });
    expect(received[0]).toEqual({
      eventType: "signed",
      restrictionId: "def-456",
      occurredAt: "2026-11-30T12:05:00Z",
    });

    unsubscribe();
  });

  it("does not reconnect when unauthorized (401)", async () => {
    vi.spyOn(tokenStorage, "getStoredToken").mockReturnValue("expired-token");
    const fetchMock = vi
      .fn()
      .mockResolvedValue(new Response(null, { status: 401 }));
    vi.stubGlobal("fetch", fetchMock);

    const unsubscribe = subscribeToRestrictionEvents(() => {}, {
      reconnectDelayMs: 10,
    });

    await vi.waitFor(() => {
      expect(fetchMock).toHaveBeenCalledTimes(1);
    });

    await new Promise((resolve) => setTimeout(resolve, 40));
    expect(fetchMock).toHaveBeenCalledTimes(1);

    unsubscribe();
  });
});
