import { useEffect, useState } from "react";
import { useNavigate } from "react-router-dom";
import {
  NotificationCard,
  type Notification,
} from "../components/notifications/NotificationCard";
import {
  NotificationTabs,
  type NotificationTab,
} from "../components/notifications/NotificationTabs";
import { NotificationDetails } from "../components/notifications/NotificationDetails";
import {
  getNotifications,
  markNotificationAsRead,
} from "../services/notificationApi";
import { toNotificationViewModel } from "../services/notificationMapper";

export function NotificationPage() {
  const navigate = useNavigate();
  const [notifications, setNotifications] = useState<Notification[]>([]);
  const [isLoading, setIsLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [activeTab, setActiveTab] = useState<NotificationTab>("all");
  const [selectedNotification, setSelectedNotification] =
    useState<Notification | null>(null);

  useEffect(() => {
    let cancelled = false;

    getNotifications()
      .then((result) => {
        if (!cancelled) setNotifications(result.map(toNotificationViewModel));
      })
      .catch((err: unknown) => {
        if (!cancelled)
          setError(
            err instanceof Error
              ? err.message
              : "Kunne ikke hente notifikationer.",
          );
      })
      .finally(() => {
        if (!cancelled) setIsLoading(false);
      });

    return () => {
      cancelled = true;
    };
  }, []);

  const counts = {
    all: notifications.length,
    unread: notifications.filter((item) => item.unread).length,
    required: notifications.filter((item) => item.required).length,
  };

  const visibleNotifications = notifications.filter((item) => {
    if (activeTab === "unread") return item.unread;
    if (activeTab === "required") return item.required;
    return true;
  });

  async function openNotification(notification: Notification) {
    if (!notification.unread) {
      setSelectedNotification(notification);
      return;
    }

    try {
      await markNotificationAsRead(notification.id);

      const updatedNotification = {
        ...notification,
        unread: false,
      };

      setNotifications((current) =>
        current.map((item) =>
          item.id === notification.id ? updatedNotification : item,
        ),
      );

      setSelectedNotification(updatedNotification);
    } catch (err) {
      console.error("Kunne ikke markere notifikationen som læst:", err);
      setSelectedNotification(notification);
    }
  }

  function closeDetails() {
    setSelectedNotification(null);
  }

  function handleSign(notification: Notification) {
    if (!notification.operationalRestrictionId) return;
    setSelectedNotification(null);
    navigate(`/restrictions/${notification.operationalRestrictionId}`);
  }

  return (
    <div className="flex h-full w-full justify-center bg-[#F8FAFC] antialiased text-foreground overscroll-none">
      <div className="flex h-full w-full max-w-md flex-col overflow-hidden border-x border-border/40 bg-white shadow-xl">
        <section className="shrink-0 border-b border-border/60 px-4 py-3">
          <p className="mb-3 text-base font-semibold text-[#475569]">
            {counts.unread} ulæste beskeder
          </p>

          <NotificationTabs
            activeTab={activeTab}
            counts={counts}
            onTabChange={setActiveTab}
          />
        </section>

        <main
          className="min-h-0 flex-1 space-y-2.5 overflow-y-auto px-3 pb-6 pt-3.5"
          aria-label="Notifikationer"
        >
          {error !== null ? (
            <p role="alert" className="py-16 text-center text-destructive">
              {error}
            </p>
          ) : isLoading ? (
            <p
              role="status"
              className="py-16 text-center text-muted-foreground"
            >
              Henter notifikationer ...
            </p>
          ) : visibleNotifications.length === 0 ? (
            <p className="py-16 text-center text-muted-foreground">
              Ingen notifikationer i denne kategori.
            </p>
          ) : (
            visibleNotifications.map((notification) => (
              <NotificationCard
                key={notification.id}
                notification={notification}
                onOpen={openNotification}
              />
            ))
          )}
        </main>

        {selectedNotification && (
          <NotificationDetails
            notification={selectedNotification}
            onClose={closeDetails}
            onSign={handleSign}
          />
        )}
      </div>
    </div>
  );
}
