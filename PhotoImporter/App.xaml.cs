using PhotoImporter.Services;

namespace PhotoImporter;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        // Registered before base.OnStartup so it also catches MainWindow's own Loaded
        // event, which fires during that call (StartupUri construction happens there).
        System.Windows.EventManager.RegisterClassHandler(
            typeof(System.Windows.Window),
            System.Windows.FrameworkElement.LoadedEvent,
            new System.Windows.RoutedEventHandler((sender, _) =>
            {
                if (sender is System.Windows.Window window)
                {
                    ThemeHelper.ApplyDarkTitleBar(window);
                }
            }));

        // Wire these up BEFORE calling base.OnStartup - that base call is what actually
        // constructs and shows MainWindow (via StartupUri), so any exception thrown from
        // MainWindow's constructor must be caught by handlers that already exist by then.
        DispatcherUnhandledException += (_, args) =>
        {
            System.Windows.MessageBox.Show(
                args.Exception.ToString(),
                "Lỗi không xử lý được (UI thread)",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Error);
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            System.Windows.MessageBox.Show(
                args.ExceptionObject?.ToString() ?? "Không rõ lỗi",
                "Lỗi không xử lý được (background thread)",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Error);
        };

        base.OnStartup(e);
    }
}
