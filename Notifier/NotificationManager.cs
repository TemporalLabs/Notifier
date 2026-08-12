using System;
using System.Windows.Threading;

namespace Notifier
{
    public static class NotificationManager
    {
        public static void Show(NotificationType notificationType, string title, string message, int timeOut)
        {
            var thread = new Thread(() =>
            {
                var window = new NotificationWindow(notificationType, title, message, timeOut);
                window.Closed += (s, e) => Dispatcher.CurrentDispatcher.InvokeShutdown();
                window.Show();
                Dispatcher.Run();
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = false; // keep app alive while notification is open
            thread.Start();
        }
    }
}
