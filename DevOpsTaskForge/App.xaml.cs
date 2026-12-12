using AdoMyTasks.Theming;
using System.Windows;

namespace AdoMyTasks;

public partial class App : Application
{
    public App()
    {
        // Before any XAML is read: the saved choice, or "--dark" / "--light" on the command line for one run.
        var args = Environment.GetCommandLineArgs();
        Theme.IsDark = args.Contains("--dark") || (!args.Contains("--light") && AppOptions.Current.Dark);

        DispatcherUnhandledException += (_, e) =>
        {
            MessageBox.Show(e.Exception.Message, "DevOps Task Forge", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        };
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        // Dark mode: Windows' own dark styling for the standard controls (lists, drop-downs, scroll
        // bars, title bars); the app's own colours are switched in Theme.
#pragma warning disable WPF0001 // ThemeMode is marked as an evaluation API
        if (Theme.IsDark) ThemeMode = ThemeMode.Dark;
#pragma warning restore WPF0001

        // Every window, including the dialogs built in code, shows the app icon.
        var icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/app.ico"));
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is not Window window) return;
            window.Icon ??= icon;
            // With the app's own frame, a window sized to its content is measured once too early.
            if (window.SizeToContent != SizeToContent.Manual)
            {
                var mode = window.SizeToContent;
                window.SizeToContent = SizeToContent.Manual;
                window.SizeToContent = mode;
            }
        }));

        // The buttons of the app's own title bar (style "AppWindow" in App.xaml).
        void Bind(System.Windows.Input.RoutedCommand command, Action<Window> action) =>
            System.Windows.Input.CommandManager.RegisterClassCommandBinding(typeof(Window),
                new System.Windows.Input.CommandBinding(command, (sender, _) => action((Window)sender)));
        Bind(SystemCommands.MinimizeWindowCommand, SystemCommands.MinimizeWindow);
        Bind(SystemCommands.MaximizeWindowCommand, SystemCommands.MaximizeWindow);
        Bind(SystemCommands.RestoreWindowCommand, SystemCommands.RestoreWindow);
        Bind(SystemCommands.CloseWindowCommand, SystemCommands.CloseWindow);
        base.OnStartup(e);
    }
}
