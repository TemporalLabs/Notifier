using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Notifier
{
    public partial class NotificationWindow : Window
    {
        public NotificationWindow(NotificationType type, string title, string message, int timeOut = 0)
        {
            InitializeComponent();

            TitleText.Text = title;
            MessageText.Text = message;
            Color baseColor = Colors.Transparent;

            // Set background and icon based on type
            switch (type)
            {
                case NotificationType.MessageSent:
                    baseColor = Color.FromRgb(66, 133, 244); // Blue
                    IconImage.Source = LoadIcon("sent.png");
                    break;
                case NotificationType.Approved:
                    baseColor = Color.FromRgb(52, 168, 83); // Green
                    IconImage.Source = LoadIcon("accept.png");
                    break;
                case NotificationType.Rejected:
                    baseColor = Color.FromRgb(234, 67, 53); // Red
                    IconImage.Source = LoadIcon("reject.png");
                    break;
                case NotificationType.Info:
                    baseColor = Color.FromRgb(251, 188, 4); // Yellow
                    IconImage.Source = LoadIcon("info.png");
                    break;
                case NotificationType.Revoked:
                    baseColor = Color.FromRgb(245, 124, 0); // Orange (distinct from red Rejected)
                    IconImage.Source = LoadIcon("reject.png");
                    break;
            }

            LeftSection.Background = new SolidColorBrush(baseColor);
            Footer.Background = new SolidColorBrush(DarkenColor(baseColor));

            // Set position and show with animation
            Left = SystemParameters.WorkArea.Right - Width - 12;
            Top = SystemParameters.WorkArea.Bottom; // start off-screen
            Show();
            ShowWithAnimation(timeOut);
        }

        private ImageSource LoadIcon(string fileName)
        {
            // Replace "Notifier" with your actual assembly name if different
            var uri = new Uri($"pack://application:,,,/Notifier;component/Assets/{fileName}", UriKind.Absolute);
            return new BitmapImage(uri);
        }

        private Color DarkenColor(Color color, double factor = 0.8)
        {
            return Color.FromRgb(
                (byte)(color.R * factor),
                (byte)(color.G * factor),
                (byte)(color.B * factor));
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            CloseWithAnimation();
        }

        private void ShowWithAnimation(int timeOut)
        {
            // Slide in from bottom
            var targetTop = SystemParameters.WorkArea.Bottom - Height - 12;

            var slide = new DoubleAnimation
            {
                From = SystemParameters.WorkArea.Bottom,
                To = targetTop,
                Duration = TimeSpan.FromMilliseconds(400),
                EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
            };
            BeginAnimation(TopProperty, slide);

            // Fade in
            Opacity = 0;
            var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300));
            BeginAnimation(OpacityProperty, fadeIn);

            // Only auto-close if timeout is greater than 0
            if (timeOut > 0)
            {
                Task.Delay(timeOut).ContinueWith(_ =>
                {
                    Dispatcher.Invoke(() =>
                    {
                        CloseWithAnimation();
                    });
                });
            }
        }

        private void CloseWithAnimation()
        {
            // Don't start new animation if one is already running
            if (IsClosing) return;
            IsClosing = true;

            var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(300));
            fadeOut.Completed += (s, ev) => Close();
            BeginAnimation(OpacityProperty, fadeOut);
        }

        private bool IsClosing { get; set; } = false;
    }
}