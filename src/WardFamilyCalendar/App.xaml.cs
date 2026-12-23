using WardFamilyCalendar.Services;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace WardFamilyCalendar;

public partial class App : Application
{
    public const string StartupTaskId = "WardFamilyCalendarStartup";

    public App()
    {
        // Application.RequestedTheme must be set before InitializeComponent so the first
        // resource load uses the saved Light/Dark/Automatic choice.
        RequestedTheme = ThemeService.ResolveStartupTheme();
        InitializeComponent();
        Suspending += OnSuspending;
        ApplicationView.PreferredLaunchWindowingMode = ApplicationViewWindowingMode.FullScreen;
    }

    protected override void OnLaunched(LaunchActivatedEventArgs e)
    {
        ShowMainPage(e.Arguments, e.PrelaunchActivated);
    }

    protected override void OnActivated(IActivatedEventArgs args)
    {
        string arguments = args as ILaunchActivatedEventArgs is { } launch ? launch.Arguments : "";
        ShowMainPage(arguments, prelaunch: false);
        base.OnActivated(args);
    }

    private static void ShowMainPage(string arguments, bool prelaunch)
    {
        if (Window.Current.Content is not Frame rootFrame)
        {
            rootFrame = new Frame();
            rootFrame.NavigationFailed += OnNavigationFailed;
            rootFrame.RequestedTheme = ThemeService.CurrentElementTheme;
            Window.Current.Content = rootFrame;
        }

        if (!prelaunch)
        {
            if (rootFrame.Content == null)
            {
                rootFrame.Navigate(typeof(MainPage), arguments);
            }

            Window.Current.Activate();
            EnterKioskFullScreen();
        }
    }

    internal static void EnterKioskFullScreen()
    {
        ApplicationView view = ApplicationView.GetForCurrentView();
        // Standard lets a swipe from the top edge, or the pointer at the top, reveal the system title bar.
        view.FullScreenSystemOverlayMode = FullScreenSystemOverlayMode.Standard;
        ApplicationView.PreferredLaunchWindowingMode = ApplicationViewWindowingMode.FullScreen;
        if (!view.IsFullScreenMode)
        {
            view.TryEnterFullScreenMode();
        }

        ThemeService.ApplyTitleBar(ThemeService.IsDark);
    }

    internal static void RevealSystemTitleBar()
    {
        try
        {
            ApplicationView view = ApplicationView.GetForCurrentView();
            view.FullScreenSystemOverlayMode = FullScreenSystemOverlayMode.Standard;
            if (view.IsFullScreenMode)
            {
                view.ShowStandardSystemOverlays();
            }
        }
        catch
        {
        }
    }

    internal static async Task EnsureStartupTaskAsync()
    {
        try
        {
            StartupTask task = await StartupTask.GetAsync(StartupTaskId);
            if (task.State == StartupTaskState.Disabled)
            {
                await task.RequestEnableAsync();
            }
        }
        catch
        {
        }
    }

    private static void OnNavigationFailed(object sender, NavigationFailedEventArgs e)
    {
        throw new Exception("Failed to load page " + e.SourcePageType.FullName);
    }

    private void OnSuspending(object sender, SuspendingEventArgs e)
    {
        SuspendingDeferral deferral = e.SuspendingOperation.GetDeferral();
        deferral.Complete();
    }
}
