using System.Globalization;
using WardFamilyCalendar.Models;
using WardFamilyCalendar.Services;
using Windows.System.Display;
using Windows.UI;
using Windows.UI.Input;
using Windows.UI.Text;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Shapes;
using Windows.Devices.Input;

namespace WardFamilyCalendar;

public sealed partial class MainPage : Page
{
    private const int DayStartHour = 8;
    private const int DayEndHour = 20;

    private readonly SettingsStore _settingsStore = new();
    private readonly DemoDataService _demo = new();
    private readonly WeatherService _weatherService = new();
    private readonly AuthService _auth = new();
    private readonly GraphService _graph;
    private readonly DisplayRequest _displayRequest = new();
    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromMinutes(10) };
    private readonly DispatcherTimer _idleTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly DispatcherTimer _slideTimer = new() { Interval = TimeSpan.FromSeconds(12) };
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromHours(1) };
    private readonly UpdateService _updates = new();

    private AppSettings _settings = SettingsStore.CreateDefault();
    private List<CalendarEvent> _events = [];
    private List<ChoreItem> _chores = [];
    private WeatherSnapshot _weather = WeatherService.Fallback();
    private List<PhotoItem> _photos = [];
    private CalendarViewKind _view = CalendarViewKind.Month;
    private DateTime _anchor = DateTime.Today;
    private bool _choresMode;
    private bool _settingsMode;
    private bool _renderingSettings;
    private bool _choresWeek;
    private DateTime _lastInput = DateTime.Now;
    private int _photoIndex;
    private CalendarEvent? _editing;
    private string _editorPersonId = "gus";
    private bool _displayRequested;
    private readonly UISettings _uiSettings = new();
    private bool? _appliedDark;
    private double _lastWidth;
    private double _lastHeight;
    private uint? _edgePointerId;
    private Windows.Foundation.Point _edgeStart;
    private bool _edgeRevealArmed;
    private string _shownSurface = "";
    private Storyboard? _surfaceStoryboard;
    private Storyboard? _thumbStoryboard;

    public MainPage()
    {
        InitializeComponent();
        RequestedTheme = ThemeService.CurrentElementTheme;
        _graph = new GraphService(_auth);
        Loaded += MainPage_Loaded;
        _uiSettings.ColorValuesChanged += UiSettings_ColorValuesChanged;
        PointerPressed += (_, _) => NoteInput();
        KeyDown += (_, _) => NoteInput();
        AddHandler(PointerPressedEvent, new PointerEventHandler(OnTitleBarEdgePointerPressed), true);
        AddHandler(PointerMovedEvent, new PointerEventHandler(RevealTitleBarFromTopEdge), true);
        AddHandler(PointerReleasedEvent, new PointerEventHandler(OnTitleBarEdgePointerReleased), true);
        AddHandler(PointerCanceledEvent, new PointerEventHandler(OnTitleBarEdgePointerReleased), true);
        AddHandler(PointerCaptureLostEvent, new PointerEventHandler(OnTitleBarEdgePointerReleased), true);
        ViewSwitcher.SizeChanged += (_, _) => LayoutViewSwitcher(animate: false);
        SizeChanged += (_, e) =>
        {
            if (!IsLoaded || _settingsMode)
            {
                return;
            }

            if (Math.Abs(e.NewSize.Width - _lastWidth) < 1 && Math.Abs(e.NewSize.Height - _lastHeight) < 1)
            {
                return;
            }

            _lastWidth = e.NewSize.Width;
            _lastHeight = e.NewSize.Height;
            ApplyCompactHeader();
            Render();
        };
    }

    private async void MainPage_Loaded(object sender, RoutedEventArgs e)
    {
        _settings = await _settingsStore.LoadAsync();
        if (!ThemeService.HasSavedPreference())
        {
            ThemeService.SavePreference(_settings.Theme);
        }
        else
        {
            _settings.Theme = ThemeService.ReadSavedPreference();
        }

        ApplyTheme(force: true);
        ApplyIconFont();
        await ApplyFamilyPhotoAsync();
        KeepAwake();
        EditorRepeat.Items.Add("Does not repeat");
        EditorRepeat.Items.Add("Weekly");
        EditorRepeat.SelectedIndex = 0;

        _clockTimer.Tick += (_, _) => TickClock();
        _refreshTimer.Tick += async (_, _) => await RefreshDataAsync();
        _idleTimer.Tick += (_, _) => CheckIdle();
        _slideTimer.Tick += (_, _) => AdvanceSlide();
        _updateTimer.Tick += async (_, _) => await CheckForUpdateAsync();
        _clockTimer.Start();
        _refreshTimer.Start();
        _idleTimer.Start();
        _updateTimer.Start();

        App.EnterKioskFullScreen();
        await App.EnsureStartupTaskAsync();
        TickClock();
        await RefreshDataAsync();
        Render();
        await CheckForUpdateAsync();
    }

    private async Task CheckForUpdateAsync()
    {
        await _updates.TryRestartForUpdateAsync();
    }

    private void KeepAwake()
    {
        try
        {
            if (!_displayRequested)
            {
                _displayRequest.RequestActive();
                _displayRequested = true;
            }
        }
        catch
        {
        }
    }

    private void OnTitleBarEdgePointerPressed(object sender, PointerRoutedEventArgs e)
    {
        PointerPoint point = e.GetCurrentPoint(this);
        PointerDeviceType device = point.PointerDevice.PointerDeviceType;
        if (device != PointerDeviceType.Touch && device != PointerDeviceType.Pen)
        {
            return;
        }

        // A finger swipe that starts on the top bezel usually lands a little below y=0.
        if (point.Position.Y <= 40)
        {
            _edgePointerId = e.Pointer.PointerId;
            _edgeStart = point.Position;
            _edgeRevealArmed = true;
        }
    }

    private void OnTitleBarEdgePointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_edgePointerId == e.Pointer.PointerId)
        {
            _edgePointerId = null;
            _edgeRevealArmed = false;
        }
    }

    private void RevealTitleBarFromTopEdge(object sender, PointerRoutedEventArgs e)
    {
        PointerPoint point = e.GetCurrentPoint(this);
        if (point.PointerDevice.PointerDeviceType == PointerDeviceType.Mouse && point.Position.Y <= 3)
        {
            App.RevealSystemTitleBar();
            return;
        }

        if (!_edgeRevealArmed || _edgePointerId != e.Pointer.PointerId)
        {
            return;
        }

        double dy = point.Position.Y - _edgeStart.Y;
        double dx = Math.Abs(point.Position.X - _edgeStart.X);
        // Require a deliberate downward pull so taps and sideways scrolling stay quiet.
        if (dy >= 24 && dy > dx * 1.15)
        {
            _edgeRevealArmed = false;
            App.RevealSystemTitleBar();
        }
    }

    private async Task ApplyFamilyPhotoAsync()
    {
        BitmapImage? photo = await FamilyPhotoService.LoadBitmapAsync();
        if (photo == null)
        {
            FamilyPhotoEllipse.Fill = null;
            FamilyPhotoEllipse.Visibility = Visibility.Collapsed;
            FamilyInitialsBadge.Visibility = Visibility.Visible;
            return;
        }

        FamilyPhotoEllipse.Fill = new ImageBrush
        {
            ImageSource = photo,
            Stretch = Stretch.UniformToFill
        };
        FamilyPhotoEllipse.Visibility = Visibility.Visible;
        FamilyInitialsBadge.Visibility = Visibility.Collapsed;
    }

    private void NoteInput()
    {
        _lastInput = DateTime.Now;
        if (SlideshowOverlay.Visibility == Visibility.Visible)
        {
            HideSlideshow();
        }
    }

    private void CheckIdle()
    {
        ApplyNightDim();
        if (ApplyTheme())
        {
            Render();
        }

        if (_settings.IdleSeconds <= 0 || SlideshowOverlay.Visibility == Visibility.Visible || EditorOverlay.Visibility == Visibility.Visible)
        {
            return;
        }

        if ((DateTime.Now - _lastInput).TotalSeconds >= _settings.IdleSeconds)
        {
            ShowSlideshow();
        }
    }

    private void ApplyNightDim()
    {
        DimOverlay.Opacity = IsNightNow() ? 0.38 : 0;
    }

    private bool IsNightNow()
    {
        if (!_settings.NightDimEnabled)
        {
            return false;
        }

        int hour = DateTime.Now.Hour;
        return _settings.NightDimStartHour > _settings.NightDimEndHour
            ? hour >= _settings.NightDimStartHour || hour < _settings.NightDimEndHour
            : hour >= _settings.NightDimStartHour && hour < _settings.NightDimEndHour;
    }

    private void UiSettings_ColorValuesChanged(UISettings sender, object args)
    {
        if (_settings.Theme != ThemePreference.Automatic)
        {
            return;
        }

        _ = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () =>
        {
            if (ApplyTheme())
            {
                Render();
            }
        });
    }

    private bool ApplyTheme(bool force = false)
    {
        bool changed = ThemeService.Apply(_settings.Theme, this);
        bool dark = ThemeService.IsDark;
        if (!force && !changed && _appliedDark == dark)
        {
            return false;
        }

        _appliedDark = dark;
        return true;
    }

    private void TickClock()
    {
        DateTime now = DateTime.Now;
        ClockText.Text = now.ToString("h:mm", CultureInfo.InvariantCulture);
        ClockPeriod.Text = now.ToString("tt", CultureInfo.InvariantCulture);
        DateText.Text = $"{now:dddd, MMMM d} · {_settings.LocationName.Replace(", WV", "")}";
        SlideClock.Text = now.ToString("h:mm", CultureInfo.InvariantCulture);
        SlidePeriod.Text = now.ToString("tt", CultureInfo.InvariantCulture);
        SlideDate.Text = now.ToString("dddd, MMMM d");
        SlidePlace.Text = $"Ward Family · {_settings.LocationName.Replace(", WV", "")}";
        ApplyNightDim();
    }

    private async Task RefreshDataAsync()
    {
        Banner.Visibility = Visibility.Collapsed;
        try
        {
            _weather = await _weatherService.GetAsync(_settings.Latitude, _settings.Longitude);
        }
        catch
        {
            _weather = WeatherService.Fallback();
            ShowBanner("Weather is offline. Showing the saved Williamstown forecast.");
        }

        bool demo = _settings.DemoMode || string.IsNullOrWhiteSpace(_settings.ClientId);
        if (demo)
        {
            DateTime start = new DateTime(_anchor.Year, _anchor.Month, 1).AddDays(-7);
            _events = _demo.Expand(start, start.AddMonths(2)).ToList();
            _chores = _demo.Chores.ToList();
            _photos =
            [
                new() { Name = "Living room", LocalPath = "ms-appx:///Assets/demo-living-room.jpg" },
                new() { Name = "Snow street", LocalPath = "ms-appx:///Assets/demo-snow-street.jpg" },
                new() { Name = "Holiday table", LocalPath = "ms-appx:///Assets/demo-holiday-table.jpg" }
            ];
            StatusText.Text = "Demo data";
        }
        else
        {
            await _auth.ConfigureAsync(_settings.ClientId, _settings.TenantId);
            string? token = await _auth.GetTokenAsync(false);
            if (token == null)
            {
                ShowBanner(string.IsNullOrWhiteSpace(_auth.LastError) ? "Microsoft sign-in is required. Open Settings." : _auth.LastError);
                StatusText.Text = "Signed out";
            }
            else
            {
                DateTime start = new DateTime(_anchor.Year, _anchor.Month, 1).AddDays(-7);
                _events = await _graph.GetEventsAsync(_settings.People, start, start.AddMonths(2));
                _chores = await _graph.GetChoresAsync(_settings.People);
                _photos = await _graph.DownloadPhotosAsync(_settings.OneDriveFolder);
                StatusText.Text = _auth.AccountName ?? "Microsoft 365";
                if (!string.IsNullOrWhiteSpace(_graph.LastError))
                {
                    ShowBanner(_graph.LastError);
                }
            }
        }

        WeatherTemp.Text = $"{Math.Round(_weather.TemperatureF)}°";
        WeatherMeta.Text = $"{_weather.Summary}\nH {Math.Round(_weather.HighF)}° · L {Math.Round(_weather.LowF)}°";
        SlideWeather.Text = $"{Math.Round(_weather.TemperatureF)}°";
        SlideWeatherMeta.Text = $"{_weather.Summary}\nTonight {Math.Round(_weather.LowF)}°";
        RenderForecast();
        ApplyCompactHeader();
        Render();
    }

    private void ApplyCompactHeader()
    {
        bool compact = ActualWidth > 0 && ActualWidth < 1280;
        ForecastPanel.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        ClockText.FontSize = compact ? 36 : 46;
        WeatherTemp.FontSize = compact ? 28 : 34;
        DateText.FontSize = compact ? 15 : 18;
        ViewSwitcher.Width = compact ? 264 : 300;
        ViewSwitcher.Height = 48;
    }

    private void RenderForecast()
    {
        ForecastPanel.Children.Clear();
        foreach (DailyForecast day in _weather.Days.Take(4))
        {
            var card = new Border
            {
                Width = 54,
                Margin = new Thickness(4, 0, 0, 0),
                Padding = new Thickness(0, 6, 0, 6),
                CornerRadius = new CornerRadius(12),
                Background = ThemeBrush("SurfaceAltBrush"),
                BorderBrush = ThemeBrush("StrokeBrush"),
                BorderThickness = new Thickness(1)
            };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = day.DayLabel,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = ThemeBrush("MutedBrush"),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            stack.Children.Add(new TextBlock
            {
                Text = $"{Math.Round(day.HighF)}°",
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Foreground = ThemeBrush("TextBrush"),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            card.Child = stack;
            ForecastPanel.Children.Add(card);
        }
    }

    private void ShowBanner(string text)
    {
        BannerText.Text = text;
        Banner.Visibility = Visibility.Visible;
    }

    private void Render()
    {
        MonthHost.Visibility = !_choresMode && !_settingsMode && _view == CalendarViewKind.Month ? Visibility.Visible : Visibility.Collapsed;
        WeekHost.Visibility = !_choresMode && !_settingsMode && _view == CalendarViewKind.Week ? Visibility.Visible : Visibility.Collapsed;
        DayHost.Visibility = !_choresMode && !_settingsMode && _view == CalendarViewKind.Day ? Visibility.Visible : Visibility.Collapsed;
        ChoresHost.Visibility = _choresMode && !_settingsMode ? Visibility.Visible : Visibility.Collapsed;
        SettingsHost.Visibility = _settingsMode ? Visibility.Visible : Visibility.Collapsed;
        ViewSwitcher.Visibility = _choresMode || _settingsMode ? Visibility.Collapsed : Visibility.Visible;
        ViewSwitcherTrack.Visibility = Visibility.Visible;
        ChoresSwitcher.Visibility = _choresMode && !_settingsMode ? Visibility.Visible : Visibility.Collapsed;
        TodayButton.Visibility = _settingsMode ? Visibility.Collapsed : Visibility.Visible;
        AddEventButton.Visibility = _choresMode || _settingsMode ? Visibility.Collapsed : Visibility.Visible;

        PaintNav();
        PaintSwitcher();
        AnimateSurfaceIfChanged();
        RenderFilters();
        if (_settingsMode)
        {
            RenderSettings();
        }
        else if (_choresMode)
        {
            RenderChores();
        }
        else if (_view == CalendarViewKind.Month)
        {
            RenderMonth();
        }
        else if (_view == CalendarViewKind.Week)
        {
            RenderWeek();
        }
        else
        {
            RenderDay();
        }
    }

    private void PaintNav()
    {
        StyleNav(NavCalendar, !_choresMode && !_settingsMode);
        StyleNav(NavChores, _choresMode && !_settingsMode);
        StyleNav(NavPhotos, false);
        StyleNav(NavSettings, _settingsMode);
    }

    private void StyleNav(Button button, bool active)
    {
        button.Background = active ? ThemeBrush("SurfaceBrush") : new SolidColorBrush(Colors.Transparent);
        button.Foreground = active ? ThemeBrush("AccentBrush") : ThemeBrush("MutedBrush");
    }

    private void PaintSwitcher()
    {
        bool calendar = !_choresMode && !_settingsMode;
        ViewSwitcher.Visibility = calendar ? Visibility.Visible : Visibility.Collapsed;
        ViewSwitcherTrack.Visibility = calendar || (_choresMode && !_settingsMode) ? Visibility.Visible : Visibility.Collapsed;
        if (calendar)
        {
            StyleSegment(MonthButton, _view == CalendarViewKind.Month);
            StyleSegment(WeekButton, _view == CalendarViewKind.Week);
            StyleSegment(DayButton, _view == CalendarViewKind.Day);
            LayoutViewSwitcher(animate: true);
        }

        StyleSwitch(ChoresTodayButton, !_choresWeek);
        StyleSwitch(ChoresWeekButton, _choresWeek);
    }

    private void StyleSegment(Button button, bool on)
    {
        button.Background = new SolidColorBrush(Colors.Transparent);
        button.BorderThickness = new Thickness(0);
        button.Foreground = on ? ThemeBrush("SegmentActiveTextBrush") : ThemeBrush("SegmentInactiveTextBrush");
        button.FontWeight = on ? FontWeights.Bold : FontWeights.SemiBold;
    }

    private void LayoutViewSwitcher(bool animate)
    {
        if (ViewSwitcher.Visibility != Visibility.Visible || ViewSwitcher.ActualWidth < 8)
        {
            return;
        }

        double segment = ViewSwitcher.ActualWidth / 3.0;
        ViewSwitcherThumb.Width = Math.Max(segment, 1);
        ViewSwitcherThumb.Height = Math.Max(ViewSwitcher.ActualHeight, 1);
        int index = _view switch
        {
            CalendarViewKind.Week => 1,
            CalendarViewKind.Day => 2,
            _ => 0
        };
        double to = index * segment;
        if (!animate || Math.Abs(ViewSwitcherThumbTransform.X - to) < 0.5)
        {
            _thumbStoryboard?.Stop();
            ViewSwitcherThumbTransform.X = to;
            return;
        }

        _thumbStoryboard?.Stop();
        var animation = new DoubleAnimation
        {
            To = to,
            Duration = TimeSpan.FromMilliseconds(220),
            EnableDependentAnimation = true,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(animation, ViewSwitcherThumbTransform);
        Storyboard.SetTargetProperty(animation, "X");
        _thumbStoryboard = new Storyboard();
        _thumbStoryboard.Children.Add(animation);
        _thumbStoryboard.Begin();
    }

    private void StyleSwitch(Button button, bool on)
    {
        button.ClearValue(Button.BackgroundProperty);
        button.ClearValue(Button.ForegroundProperty);
        if (on && FindAccentButtonStyle() is Style accentStyle)
        {
            button.Style = accentStyle;
        }
        else
        {
            button.ClearValue(Button.StyleProperty);
        }
    }

    private void AnimateSurfaceIfChanged()
    {
        string surface = _settingsMode ? "settings" : _choresMode ? "chores" : _view.ToString();
        FrameworkElement host = _settingsMode ? SettingsHost : _choresMode ? ChoresHost : _view switch
        {
            CalendarViewKind.Week => WeekHost,
            CalendarViewKind.Day => DayHost,
            _ => MonthHost
        };

        if (surface == _shownSurface)
        {
            return;
        }

        _shownSurface = surface;
        AnimateEntrance(host);
    }

    private void AnimateEntrance(FrameworkElement host)
    {
        _surfaceStoryboard?.Stop();
        var transform = new TranslateTransform { Y = 12 };
        host.RenderTransform = transform;
        host.Opacity = 0;

        var fade = new DoubleAnimation
        {
            To = 1,
            Duration = TimeSpan.FromMilliseconds(180),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(fade, host);
        Storyboard.SetTargetProperty(fade, "Opacity");

        var slide = new DoubleAnimation
        {
            To = 0,
            Duration = TimeSpan.FromMilliseconds(220),
            EnableDependentAnimation = true,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(slide, transform);
        Storyboard.SetTargetProperty(slide, "Y");

        _surfaceStoryboard = new Storyboard();
        _surfaceStoryboard.Children.Add(fade);
        _surfaceStoryboard.Children.Add(slide);
        _surfaceStoryboard.Begin();
    }

    private IEnumerable<CalendarEvent> VisibleEvents() =>
        _events.Where(e => e.PersonId == "family" || _settings.People.Any(p => p.Id == e.PersonId && p.Visible));

    private FamilyPerson Person(string id) =>
        id == "family"
            ? new FamilyPerson { Id = "family", Name = "Family", ColorHex = "#8A6116" }
            : _settings.People.FirstOrDefault(p => p.Id == id) ?? new FamilyPerson { Id = id, Name = id, ColorHex = "#8A6116" };

    private void RenderFilters()
    {
        FilterPanel.Children.Clear();
        bool allOn = _settings.People.All(p => p.Visible);
        FilterPanel.Children.Add(MakeChip("All", "#0F6CBD", allOn, allChip: true, () =>
        {
            foreach (FamilyPerson person in _settings.People)
            {
                person.Visible = true;
            }

            Render();
        }));

        foreach (FamilyPerson person in _settings.People)
        {
            FamilyPerson captured = person;
            FilterPanel.Children.Add(MakeChip(person.Name, person.ColorHex, person.Visible, allChip: false, () =>
            {
                captured.Visible = !captured.Visible;
                Render();
            }));
        }
    }

    private Border MakeChip(string label, string color, bool on, bool allChip, Action click)
    {
        bool compact = ActualWidth > 0 && ActualWidth < 1280;
        var chip = new Border
        {
            Height = compact ? 40 : 46,
            CornerRadius = new CornerRadius(23),
            Padding = new Thickness(allChip ? (compact ? 12 : 16) : (compact ? 6 : 8), 0, compact ? 10 : 14, 0),
            Margin = new Thickness(0, 0, compact ? 6 : 8, 0),
            Background = allChip && on ? ThemeBrush("AccentBrush") : ThemeBrush("ChipBrush"),
            BorderBrush = allChip && on ? ThemeBrush("AccentBrush") : ThemeBrush("StrokeBrush"),
            BorderThickness = new Thickness(1.5),
            Opacity = on ? 1 : 0.42,
            VerticalAlignment = VerticalAlignment.Center
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (!allChip)
        {
            row.Children.Add(Avatar(label, color, compact ? 26 : 30));
        }

        row.Children.Add(new TextBlock
        {
            Text = label,
            Margin = new Thickness(allChip ? 0 : 8, 0, 0, 0),
            FontSize = compact ? 14 : 16,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = allChip && on ? new SolidColorBrush(Colors.White) : ThemeBrush("TextBrush")
        });
        chip.Child = row;
        chip.Tapped += (_, _) => click();
        return chip;
    }

    private static Border Avatar(string name, string color, double size)
    {
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            Background = BrushFrom(color),
            Child = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(name) ? "?" : name[..1].ToUpperInvariant(),
                Foreground = new SolidColorBrush(Colors.White),
                FontWeight = FontWeights.Bold,
                FontSize = size * 0.4,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
    }

    private void RenderMonth()
    {
        MonthHost.Children.Clear();
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Grid { Margin = new Thickness(6, 4, 6, 8) };
        header.Children.Add(new TextBlock
        {
            Text = _anchor.ToString("MMMM yyyy"),
            FontSize = 26,
            FontWeight = FontWeights.Bold,
            Foreground = ThemeBrush("TextBrush"),
            VerticalAlignment = VerticalAlignment.Center
        });
        var nav = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        nav.Children.Add(NavButton("‹", () => { _anchor = _anchor.AddMonths(-1); _ = RefreshDataAsync(); }));
        nav.Children.Add(NavButton("›", () => { _anchor = _anchor.AddMonths(1); _ = RefreshDataAsync(); }));
        header.Children.Add(nav);
        root.Children.Add(header);

        var weekdays = new Grid { Margin = new Thickness(4, 0, 4, 4) };
        string[] names = ["SUN", "MON", "TUE", "WED", "THU", "FRI", "SAT"];
        for (int i = 0; i < 7; i++)
        {
            weekdays.ColumnDefinitions.Add(new ColumnDefinition());
            var label = new TextBlock
            {
                Text = names[i],
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = ThemeBrush("MutedBrush"),
                Margin = new Thickness(8, 0, 0, 0)
            };
            Grid.SetColumn(label, i);
            weekdays.Children.Add(label);
        }

        Grid.SetRow(weekdays, 1);
        root.Children.Add(weekdays);

        var grid = new Grid();
        for (int i = 0; i < 7; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
        }

        DateTime first = new(_anchor.Year, _anchor.Month, 1);
        DateTime cursor = first.AddDays(-(int)first.DayOfWeek);
        int rowCount = (int)Math.Ceiling(((int)first.DayOfWeek + DateTime.DaysInMonth(_anchor.Year, _anchor.Month)) / 7.0);
        for (int i = 0; i < rowCount; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition());
        }

        for (int i = 0; i < rowCount * 7; i++)
        {
            DateTime day = cursor.AddDays(i);
            bool today = day.Date == DateTime.Today;
            var cell = new Border
            {
                Margin = new Thickness(3),
                Padding = new Thickness(6, 4, 6, 4),
                CornerRadius = new CornerRadius(12),
                Background = ThemeBrush("SurfaceAltBrush"),
                BorderBrush = today ? ThemeBrush("AccentBrush") : ThemeBrush("StrokeBrush"),
                BorderThickness = new Thickness(today ? 2 : 1),
                Opacity = day.Month == _anchor.Month ? 1 : 0.45
            };
            var stack = new StackPanel();
            if (today)
            {
                stack.Children.Add(new Border
                {
                    Width = 28,
                    Height = 28,
                    CornerRadius = new CornerRadius(14),
                    Background = ThemeBrush("AccentBrush"),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Child = new TextBlock
                    {
                        Text = day.Day.ToString(),
                        FontWeight = FontWeights.Bold,
                        Foreground = new SolidColorBrush(Colors.White),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                });
            }
            else
            {
                stack.Children.Add(new TextBlock
                {
                    Text = day.Day.ToString(),
                    FontWeight = FontWeights.Bold,
                    Foreground = ThemeBrush("TextBrush")
                });
            }

            List<CalendarEvent> dayEvents = EventsOn(day);
            double cellBudget = MonthHost.ActualHeight > 0 ? MonthHost.ActualHeight / Math.Max(rowCount, 1) : 120;
            int maxPills = cellBudget < 74 ? 2 : 3;
            int shown = Math.Min(maxPills, dayEvents.Count);
            for (int e = 0; e < shown; e++)
            {
                stack.Children.Add(EventPill(dayEvents[e]));
            }

            if (dayEvents.Count > shown)
            {
                stack.Children.Add(new TextBlock
                {
                    Text = $"+{dayEvents.Count - shown} more",
                    FontSize = 12,
                    Foreground = ThemeBrush("MutedBrush"),
                    Margin = new Thickness(0, 2, 0, 0)
                });
            }

            cell.Child = stack;
            DateTime tapped = day;
            cell.Tapped += (_, _) =>
            {
                _anchor = tapped;
                _view = CalendarViewKind.Day;
                Render();
            };
            Grid.SetColumn(cell, i % 7);
            Grid.SetRow(cell, i / 7);
            grid.Children.Add(cell);
        }

        Grid.SetRow(grid, 2);
        root.Children.Add(grid);
        MonthHost.Children.Add(root);
    }

    private List<CalendarEvent> EventsOn(DateTime day) =>
        VisibleEvents()
            .Where(ev => OccursOn(ev, day))
            .OrderBy(ev => ev.AllDay ? 0 : 1)
            .ThenBy(ev => ev.Start)
            .ToList();

    private Button NavButton(string label, Action click)
    {
        var button = new Button { Content = label, Width = 44, Height = 44, Margin = new Thickness(4, 0, 0, 0) };
        button.Click += (_, _) => click();
        return button;
    }

    private Border EventPill(CalendarEvent ev)
    {
        FamilyPerson person = Person(ev.PersonId);
        var border = new Border
        {
            Background = PillFill(person.ColorHex),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(5, 1, 5, 1),
            Margin = new Thickness(0, 2, 0, 0)
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new Ellipse
        {
            Width = 7,
            Height = 7,
            Fill = BrushFrom(person.ColorHex),
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        string time = ev.AllDay ? "" : ev.Start.LocalDateTime.ToString("h:mm") + " ";
        row.Children.Add(new TextBlock
        {
            Text = time + ShortTitle(ev.Title),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeBrush("TextBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        border.Child = row;
        border.Tapped += (_, e) =>
        {
            e.Handled = true;
            OpenEditor(ev);
        };
        return border;
    }

    private static string ShortTitle(string title) => title switch
    {
        "Family brunch" => "Brunch",
        "Library volunteer" => "Library",
        "Christmas Eve dinner" => "Eve dinner",
        "Soccer practice" => "Soccer",
        "Swim lessons" => "Swim",
        "Piano lesson" => "Piano",
        _ => title
    };

    private void RenderWeek()
    {
        WeekHost.Children.Clear();
        DateTime start = _anchor.AddDays(-(int)_anchor.DayOfWeek);
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Grid { Margin = new Thickness(6, 2, 6, 6) };
        header.Children.Add(new TextBlock
        {
            Text = start.Month == start.AddDays(6).Month
                ? $"{start:MMMM d} – {start.AddDays(6).Day}"
                : $"{start:MMMM d} – {start.AddDays(6):MMMM d}",
            FontSize = 24,
            FontWeight = FontWeights.Bold,
            Foreground = ThemeBrush("TextBrush"),
            VerticalAlignment = VerticalAlignment.Center
        });
        var nav = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        nav.Children.Add(NavButton("‹", () => { _anchor = _anchor.AddDays(-7); Render(); }));
        nav.Children.Add(NavButton("›", () => { _anchor = _anchor.AddDays(7); Render(); }));
        header.Children.Add(nav);
        root.Children.Add(header);

        var days = new Grid { Margin = new Thickness(52, 0, 0, 4) };
        for (int i = 0; i < 7; i++)
        {
            days.ColumnDefinitions.Add(new ColumnDefinition());
            DateTime day = start.AddDays(i);
            bool today = day.Date == DateTime.Today;
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(new TextBlock
            {
                Text = day.ToString("ddd").ToUpperInvariant(),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = ThemeBrush("MutedBrush"),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            stack.Children.Add(new Border
            {
                Width = 32,
                Height = 32,
                CornerRadius = new CornerRadius(16),
                Background = today ? ThemeBrush("AccentBrush") : new SolidColorBrush(Colors.Transparent),
                Child = new TextBlock
                {
                    Text = day.Day.ToString(),
                    FontWeight = FontWeights.Bold,
                    FontSize = 16,
                    Foreground = today ? new SolidColorBrush(Colors.White) : ThemeBrush("TextBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            });
            DateTime tapped = day;
            stack.Tapped += (_, _) =>
            {
                _anchor = tapped;
                _view = CalendarViewKind.Day;
                Render();
            };
            Grid.SetColumn(stack, i);
            days.Children.Add(stack);
        }

        Grid.SetRow(days, 1);
        root.Children.Add(days);

        var allDay = new Grid { Margin = new Thickness(0, 0, 0, 4), MinHeight = 28 };
        allDay.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
        for (int i = 0; i < 7; i++)
        {
            allDay.ColumnDefinitions.Add(new ColumnDefinition());
        }

        allDay.Children.Add(new TextBlock
        {
            Text = "ALL DAY",
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeBrush("MutedBrush"),
            VerticalAlignment = VerticalAlignment.Center
        });
        for (int i = 0; i < 7; i++)
        {
            DateTime day = start.AddDays(i);
            var stack = new StackPanel { Margin = new Thickness(2, 0, 2, 0) };
            foreach (CalendarEvent ev in EventsOn(day).Where(e => e.AllDay))
            {
                stack.Children.Add(EventPill(ev));
            }

            Grid.SetColumn(stack, i + 1);
            allDay.Children.Add(stack);
        }

        Grid.SetRow(allDay, 2);
        root.Children.Add(allDay);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        BindTimeGrid(scroll, start, 7, showNow: true);
        Grid.SetRow(scroll, 3);
        root.Children.Add(scroll);
        WeekHost.Children.Add(root);
    }

    private void RenderDay()
    {
        DayHost.Children.Clear();
        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.35, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.9, GridUnitType.Star) });

        var left = new Grid { Margin = new Thickness(4, 0, 8, 0) };
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        left.Children.Add(new TextBlock
        {
            Text = _anchor.ToString("dddd, MMMM d"),
            FontSize = 24,
            FontWeight = FontWeights.Bold,
            Foreground = ThemeBrush("TextBrush"),
            Margin = new Thickness(4, 2, 0, 8)
        });

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        BindTimeGrid(scroll, _anchor.Date, 1, showNow: _anchor.Date == DateTime.Today);
        Grid.SetRow(scroll, 1);
        left.Children.Add(scroll);
        root.Children.Add(left);

        var right = new ScrollViewer { Margin = new Thickness(8, 0, 4, 0) };
        var side = new StackPanel();
        List<CalendarEvent> todayEvents = EventsOn(_anchor);
        side.Children.Add(new TextBlock
        {
            Text = $"Today · {todayEvents.Count} events",
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Foreground = ThemeBrush("TextBrush"),
            Margin = new Thickness(0, 4, 0, 8)
        });
        foreach (CalendarEvent ev in todayEvents)
        {
            side.Children.Add(AgendaCard(ev));
        }

        var choreCard = new Border
        {
            Margin = new Thickness(0, 8, 0, 0),
            Padding = new Thickness(12),
            CornerRadius = new CornerRadius(14),
            Background = ThemeBrush("SurfaceAltBrush"),
            BorderBrush = ThemeBrush("StrokeBrush"),
            BorderThickness = new Thickness(1)
        };
        var choreStack = new StackPanel();
        choreStack.Children.Add(new TextBlock
        {
            Text = "Chores still open",
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            Foreground = ThemeBrush("TextBrush"),
            Margin = new Thickness(0, 0, 0, 8)
        });
        foreach (ChoreItem chore in _chores.Where(c => !c.Done && (_settings.People.FirstOrDefault(p => p.Id == c.PersonId)?.Visible ?? true)).Take(6))
        {
            FamilyPerson person = Person(chore.PersonId);
            var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new Border
            {
                Width = 18,
                Height = 18,
                CornerRadius = new CornerRadius(4),
                BorderBrush = ThemeBrush("StrokeBrush"),
                BorderThickness = new Thickness(1.5),
                Margin = new Thickness(0, 0, 8, 0)
            });
            var text = new TextBlock
            {
                Text = $"{chore.Title} — {person.Name}",
                FontSize = 14,
                Foreground = ThemeBrush("TextBrush"),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            choreStack.Children.Add(row);
        }

        choreCard.Child = choreStack;
        side.Children.Add(choreCard);
        right.Content = side;
        Grid.SetColumn(right, 1);
        root.Children.Add(right);
        DayHost.Children.Add(root);
    }

    private Border AgendaCard(CalendarEvent ev)
    {
        FamilyPerson person = Person(ev.PersonId);
        var card = new Border
        {
            Margin = new Thickness(0, 0, 0, 8),
            Padding = new Thickness(10),
            CornerRadius = new CornerRadius(12),
            Background = ThemeBrush("SurfaceAltBrush"),
            BorderBrush = ThemeBrush("StrokeBrush"),
            BorderThickness = new Thickness(1)
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new Border
        {
            Background = BrushFrom(person.ColorHex),
            CornerRadius = new CornerRadius(3),
            Margin = new Thickness(0, 0, 8, 0)
        });
        var text = new StackPanel { Margin = new Thickness(8, 0, 8, 0) };
        text.Children.Add(new TextBlock
        {
            Text = ev.Title,
            FontWeight = FontWeights.SemiBold,
            FontSize = 15,
            Foreground = ThemeBrush("TextBrush")
        });
        text.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(ev.Location) ? person.Name : $"{person.Name} · {ev.Location}",
            FontSize = 12,
            Foreground = ThemeBrush("MutedBrush")
        });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        var time = new TextBlock
        {
            Text = ev.AllDay ? "All day" : ev.Start.LocalDateTime.ToString("h:mm"),
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeBrush("MutedBrush"),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(time, 2);
        grid.Children.Add(time);
        card.Child = grid;
        card.Tapped += (_, _) => OpenEditor(ev);
        return card;
    }

    private void BindTimeGrid(ScrollViewer scroll, DateTime startDay, int dayCount, bool showNow)
    {
        double lastWidth = 0;
        double lastHeight = 0;

        void Apply()
        {
            double width = scroll.ActualWidth;
            double height = scroll.ActualHeight;
            if (width < 8 || height < 8)
            {
                return;
            }

            if (Math.Abs(width - lastWidth) < 0.5 && Math.Abs(height - lastHeight) < 0.5)
            {
                return;
            }

            lastWidth = width;
            lastHeight = height;
            scroll.Content = BuildTimeGrid(startDay, dayCount, width, height, showNow);
        }

        scroll.SizeChanged += (_, _) => Apply();
        scroll.Loaded += (_, _) => Apply();
    }

    private Canvas BuildTimeGrid(DateTime startDay, int dayCount, double width, double height, bool showNow)
    {
        int hours = DayEndHour - DayStartHour;
        double hourHeight = Math.Max(28, height / hours);
        double labelWidth = 52;
        double gridWidth = Math.Max(width - labelWidth, 120);
        double colWidth = gridWidth / dayCount;
        var canvas = new Canvas
        {
            Width = labelWidth + gridWidth,
            Height = hours * hourHeight
        };

        for (int h = 0; h <= hours; h++)
        {
            double y = h * hourHeight;
            canvas.Children.Add(new Line
            {
                X1 = labelWidth,
                X2 = labelWidth + gridWidth,
                Y1 = y,
                Y2 = y,
                Stroke = ThemeBrush("StrokeBrush"),
                StrokeThickness = 1
            });
            if (h < hours)
            {
                var label = new TextBlock
                {
                    Text = DateTime.Today.AddHours(DayStartHour + h).ToString("h tt"),
                    FontSize = 11,
                    Foreground = ThemeBrush("MutedBrush"),
                    Width = labelWidth - 6
                };
                Canvas.SetLeft(label, 0);
                Canvas.SetTop(label, y + 2);
                canvas.Children.Add(label);
            }
        }

        for (int d = 0; d <= dayCount; d++)
        {
            double x = labelWidth + d * colWidth;
            canvas.Children.Add(new Line
            {
                X1 = x,
                X2 = x,
                Y1 = 0,
                Y2 = hours * hourHeight,
                Stroke = ThemeBrush("StrokeBrush"),
                StrokeThickness = 1
            });
        }

        for (int d = 0; d < dayCount; d++)
        {
            DateTime day = startDay.AddDays(d);
            if (day.Date == DateTime.Today)
            {
                var wash = new Rectangle
                {
                    Width = colWidth,
                    Height = hours * hourHeight,
                    Fill = PillFill("#0F6CBD")
                };
                Canvas.SetLeft(wash, labelWidth + d * colWidth);
                Canvas.SetTop(wash, 0);
                canvas.Children.Add(wash);
            }

            List<CalendarEvent> timed = EventsOn(day).Where(e => !e.AllDay).ToList();
            foreach ((CalendarEvent ev, int col, int cols) in LayoutOverlaps(timed))
            {
                canvas.Children.Add(TimeBlock(ev, labelWidth + d * colWidth, colWidth, hourHeight, col, cols));
            }
        }

        if (showNow)
        {
            DateTime now = DateTime.Now;
            int dayIndex = (int)(now.Date - startDay.Date).TotalDays;
            double minutes = (now.Hour + now.Minute / 60.0 - DayStartHour) * 60;
            if (dayIndex >= 0 && dayIndex < dayCount && minutes >= 0 && minutes <= hours * 60)
            {
                double y = minutes / 60.0 * hourHeight;
                canvas.Children.Add(new Line
                {
                    X1 = labelWidth,
                    X2 = labelWidth + gridWidth,
                    Y1 = y,
                    Y2 = y,
                    Stroke = ThemeBrush("TodayBrush"),
                    StrokeThickness = 2
                });
            }
        }

        return canvas;
    }

    private Border TimeBlock(CalendarEvent ev, double dayLeft, double colWidth, double hourHeight, int col, int cols)
    {
        FamilyPerson person = Person(ev.PersonId);
        DateTime start = ev.Start.LocalDateTime;
        DateTime end = ev.End.LocalDateTime;
        double startMin = Math.Max(0, (start.Hour + start.Minute / 60.0 - DayStartHour) * 60);
        double endMin = Math.Min((DayEndHour - DayStartHour) * 60, (end.Hour + end.Minute / 60.0 - DayStartHour) * 60);
        if (endMin <= startMin)
        {
            endMin = startMin + 30;
        }

        double slot = (colWidth - 6) / Math.Max(cols, 1);
        double blockWidth = Math.Max(slot - 3, 18);
        double blockHeight = Math.Max((endMin - startMin) / 60.0 * hourHeight - 2, 18);
        bool tight = blockWidth < 64 || blockHeight < 28;
        bool showSecondary = blockWidth >= 78 && blockHeight >= 36;
        var block = new Border
        {
            Width = blockWidth,
            Height = blockHeight,
            Background = PillFill(person.ColorHex),
            BorderBrush = BrushFrom(person.ColorHex),
            BorderThickness = new Thickness(tight ? 2 : 3, 0, 0, 0),
            CornerRadius = new CornerRadius(6),
            Padding = tight ? new Thickness(3, 1, 2, 1) : new Thickness(6, 3, 4, 3)
        };
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = ev.Title,
            FontSize = tight ? 11 : 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeBrush("TextBrush"),
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1
        });
        if (showSecondary)
        {
            stack.Children.Add(new TextBlock
            {
                Text = $"{start:h:mm} – {end:h:mm}",
                FontSize = 11,
                Foreground = ThemeBrush("MutedBrush"),
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = 1
            });
        }

        block.Child = stack;
        block.Tapped += (_, e) =>
        {
            e.Handled = true;
            OpenEditor(ev);
        };
        Canvas.SetLeft(block, dayLeft + 3 + col * slot);
        Canvas.SetTop(block, startMin / 60.0 * hourHeight + 1);
        return block;
    }

    private static List<(CalendarEvent Ev, int Col, int Cols)> LayoutOverlaps(List<CalendarEvent> events)
    {
        var timed = events.OrderBy(e => e.Start).ThenBy(e => e.End).ToList();
        var result = new List<(CalendarEvent, int, int)>();
        int i = 0;
        while (i < timed.Count)
        {
            int j = i + 1;
            DateTimeOffset clusterEnd = timed[i].End;
            while (j < timed.Count && timed[j].Start < clusterEnd)
            {
                if (timed[j].End > clusterEnd)
                {
                    clusterEnd = timed[j].End;
                }

                j++;
            }

            List<CalendarEvent> cluster = timed.GetRange(i, j - i);
            var colEnds = new List<DateTimeOffset>();
            var cols = new int[cluster.Count];
            for (int k = 0; k < cluster.Count; k++)
            {
                int col = colEnds.FindIndex(end => end <= cluster[k].Start);
                if (col < 0)
                {
                    col = colEnds.Count;
                    colEnds.Add(cluster[k].End);
                }
                else
                {
                    colEnds[col] = cluster[k].End;
                }

                cols[k] = col;
            }

            for (int k = 0; k < cluster.Count; k++)
            {
                result.Add((cluster[k], cols[k], Math.Max(colEnds.Count, 1)));
            }

            i = j;
        }

        return result;
    }

    private void RenderChores()
    {
        ChoresHost.Children.Clear();
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        int done = _chores.Count(c => c.Done);
        var header = new Grid { Margin = new Thickness(6, 4, 6, 10) };
        header.Children.Add(new TextBlock
        {
            Text = _choresWeek ? "Chores this week" : $"Chores for {DateTime.Today:dddd}",
            FontSize = 26,
            FontWeight = FontWeights.Bold,
            Foreground = ThemeBrush("TextBrush")
        });
        header.Children.Add(new TextBlock
        {
            Text = $"{done} of {_chores.Count} done",
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeBrush("MutedBrush"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        });
        root.Children.Add(header);

        var grid = new Grid();
        List<FamilyPerson> people = _settings.People.Where(p => p.Visible).ToList();
        for (int i = 0; i < Math.Max(people.Count, 1); i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
        }

        for (int i = 0; i < people.Count; i++)
        {
            FamilyPerson person = people[i];
            int personDone = _chores.Count(c => c.PersonId == person.Id && c.Done);
            int personTotal = Math.Max(_chores.Count(c => c.PersonId == person.Id), 1);
            var col = new Border
            {
                Margin = new Thickness(4),
                Padding = new Thickness(10),
                CornerRadius = new CornerRadius(16),
                Background = ThemeBrush("SurfaceAltBrush"),
                BorderBrush = ThemeBrush("StrokeBrush"),
                BorderThickness = new Thickness(1)
            };
            var layout = new Grid();
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var head = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            var who = new StackPanel { Orientation = Orientation.Horizontal };
            who.Children.Add(Avatar(person.Name, person.ColorHex, 34));
            var names = new StackPanel { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            names.Children.Add(new TextBlock
            {
                Text = person.Name,
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Foreground = ThemeBrush("TextBrush")
            });
            names.Children.Add(new TextBlock
            {
                Text = $"{personDone} of {personTotal}",
                FontSize = 12,
                Foreground = ThemeBrush("MutedBrush")
            });
            who.Children.Add(names);
            head.Children.Add(who);
            head.Children.Add(new ProgressBar
            {
                Minimum = 0,
                Maximum = personTotal,
                Value = personDone,
                Height = 6,
                Margin = new Thickness(0, 8, 0, 0),
                Foreground = BrushFrom(person.ColorHex)
            });
            layout.Children.Add(head);

            var list = new StackPanel();
            foreach (ChoreItem chore in _chores.Where(c => c.PersonId == person.Id))
            {
                var box = new CheckBox
                {
                    Content = chore.Title,
                    IsChecked = chore.Done,
                    FontSize = 15,
                    Margin = new Thickness(0, 0, 0, 4)
                };
                ChoreItem captured = chore;
                box.Checked += async (_, _) => await ToggleChoreAsync(captured, true);
                box.Unchecked += async (_, _) => await ToggleChoreAsync(captured, false);
                list.Children.Add(box);
            }

            var scroller = new ScrollViewer { Content = list };
            Grid.SetRow(scroller, 1);
            layout.Children.Add(scroller);

            var add = new Button
            {
                Content = "+ Add chore",
                Height = 42,
                Margin = new Thickness(0, 8, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            add.Click += async (_, _) => await AddChoreAsync(person);
            Grid.SetRow(add, 2);
            layout.Children.Add(add);
            col.Child = layout;
            Grid.SetColumn(col, i);
            grid.Children.Add(col);
        }

        Grid.SetRow(grid, 1);
        root.Children.Add(grid);
        ChoresHost.Children.Add(root);
    }

    private async Task ToggleChoreAsync(ChoreItem chore, bool done)
    {
        chore.Done = done;
        if (_settings.DemoMode || string.IsNullOrWhiteSpace(_settings.ClientId))
        {
            _demo.SetChoreDone(chore.Id, done);
        }
        else
        {
            FamilyPerson person = Person(chore.PersonId);
            await _graph.SetChoreDoneAsync(person.TodoListId, chore.Id, done);
        }

        Render();
    }

    private async Task AddChoreAsync(FamilyPerson person)
    {
        var input = new TextBox { PlaceholderText = "New chore", FontSize = 18 };
        var dialog = new ContentDialog
        {
            Title = $"Add chore for {person.Name}",
            Content = input,
            PrimaryButtonText = "Add",
            CloseButtonText = "Cancel"
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || string.IsNullOrWhiteSpace(input.Text))
        {
            return;
        }

        if (_settings.DemoMode || string.IsNullOrWhiteSpace(_settings.ClientId))
        {
            _demo.AddChore(person.Id, input.Text.Trim());
            _chores = _demo.Chores.ToList();
        }
        else
        {
            await _graph.AddChoreAsync(person.TodoListId, input.Text.Trim());
            _chores = await _graph.GetChoresAsync(_settings.People);
        }

        Render();
    }

    private void RenderSettings()
    {
        _renderingSettings = true;
        var panel = new StackPanel { Margin = new Thickness(8), MaxWidth = 920 };
        panel.Children.Add(Title("Settings"));
        panel.Children.Add(Label("Theme"));
        var theme = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 6) };
        theme.Items.Add("Light");
        theme.Items.Add("Dark");
        theme.Items.Add("Automatic");
        theme.SelectedIndex = (int)_settings.Theme;
        theme.SelectionChanged += (_, _) =>
        {
            if (_renderingSettings || theme.SelectedIndex < 0)
            {
                return;
            }

            _settings.Theme = (ThemePreference)theme.SelectedIndex;
            ThemeService.SavePreference(_settings.Theme);
            ApplyTheme(force: true);
            _ = _settingsStore.SaveAsync(_settings);
            Render();
        };
        panel.Children.Add(theme);
        panel.Children.Add(new TextBlock
        {
            Text = "Automatic follows the Windows app mode and updates when Windows changes between light and dark.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12),
            Foreground = ThemeBrush("MutedBrush")
        });

        panel.Children.Add(Label("Family photo"));
        var photoRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        var photoPreview = new Grid { Width = 56, Height = 56, Margin = new Thickness(0, 0, 12, 0) };
        var photoInitials = new Border
        {
            Width = 56,
            Height = 56,
            CornerRadius = new CornerRadius(28),
            Background = ThemeBrush("AccentBrush"),
            Child = new TextBlock
            {
                Text = "WF",
                Foreground = new SolidColorBrush(Colors.White),
                FontWeight = FontWeights.Bold,
                FontSize = 18,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        var photoCircle = new Ellipse { Width = 56, Height = 56, Visibility = Visibility.Collapsed };
        photoPreview.Children.Add(photoInitials);
        photoPreview.Children.Add(photoCircle);
        photoRow.Children.Add(photoPreview);
        panel.Children.Add(photoRow);

        var photoButtons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 16) };
        var choosePhoto = new Button { Content = "Choose photo", Height = 46, Margin = new Thickness(0, 0, 8, 0) };
        var removePhoto = new Button { Content = "Remove photo", Height = 46 };
        photoButtons.Children.Add(choosePhoto);
        photoButtons.Children.Add(removePhoto);
        panel.Children.Add(photoButtons);
        panel.Children.Add(new TextBlock
        {
            Text = "Choose a JPG, PNG, or HEIC picture. It is saved on this PC and shown as a circle in the top-left corner.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12),
            Foreground = ThemeBrush("MutedBrush")
        });

        _ = RefreshSettingsPhotoPreviewAsync(photoInitials, photoCircle);
        choosePhoto.Click += async (_, _) =>
        {
            try
            {
                if (await FamilyPhotoService.PickAndSaveAsync())
                {
                    await ApplyFamilyPhotoAsync();
                    await RefreshSettingsPhotoPreviewAsync(photoInitials, photoCircle);
                }
            }
            catch (Exception ex)
            {
                ShowBanner(ex.Message);
            }
        };
        removePhoto.Click += async (_, _) =>
        {
            await FamilyPhotoService.RemoveAsync();
            await ApplyFamilyPhotoAsync();
            await RefreshSettingsPhotoPreviewAsync(photoInitials, photoCircle);
        };

        panel.Children.Add(Label("Entra client ID"));
        var client = new TextBox { Text = _settings.ClientId, Margin = new Thickness(0, 0, 0, 12) };
        panel.Children.Add(client);
        panel.Children.Add(Label("Tenant ID"));
        var tenant = new TextBox { Text = _settings.TenantId, Margin = new Thickness(0, 0, 0, 12) };
        panel.Children.Add(tenant);
        panel.Children.Add(new TextBlock
        {
            Text = "Redirect URI to register: " + _auth.RedirectUri,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12),
            Foreground = ThemeBrush("MutedBrush")
        });

        var demo = new ToggleSwitch { Header = "Demo / sample data", IsOn = _settings.DemoMode || string.IsNullOrWhiteSpace(_settings.ClientId), Margin = new Thickness(0, 0, 0, 12) };
        panel.Children.Add(demo);

        panel.Children.Add(Label("Location name"));
        var location = new TextBox { Text = _settings.LocationName, Margin = new Thickness(0, 0, 0, 12) };
        panel.Children.Add(location);
        panel.Children.Add(Label("Latitude"));
        var lat = new TextBox { Text = _settings.Latitude.ToString(CultureInfo.InvariantCulture), Margin = new Thickness(0, 0, 0, 12) };
        panel.Children.Add(lat);
        panel.Children.Add(Label("Longitude"));
        var lon = new TextBox { Text = _settings.Longitude.ToString(CultureInfo.InvariantCulture), Margin = new Thickness(0, 0, 0, 12) };
        panel.Children.Add(lon);
        panel.Children.Add(Label("OneDrive photo folder"));
        var folder = new TextBox { Text = _settings.OneDriveFolder, Margin = new Thickness(0, 0, 0, 12) };
        panel.Children.Add(folder);
        panel.Children.Add(Label("Idle slideshow seconds"));
        var idle = new TextBox { Text = _settings.IdleSeconds.ToString(), Margin = new Thickness(0, 0, 0, 12) };
        panel.Children.Add(idle);
        var night = new ToggleSwitch { Header = "Night dimming", IsOn = _settings.NightDimEnabled, Margin = new Thickness(0, 0, 0, 12) };
        panel.Children.Add(night);
        panel.Children.Add(Label("Night dimming starts (hour 0-23)"));
        var nightStart = new TextBox { Text = _settings.NightDimStartHour.ToString(), Margin = new Thickness(0, 0, 0, 12) };
        panel.Children.Add(nightStart);
        panel.Children.Add(Label("Night dimming ends (hour 0-23)"));
        var nightEnd = new TextBox { Text = _settings.NightDimEndHour.ToString(), Margin = new Thickness(0, 0, 0, 12) };
        panel.Children.Add(nightEnd);

        panel.Children.Add(Title("People and calendars"));
        var calendarBoxes = new List<TextBox>();
        var todoBoxes = new List<TextBox>();
        var colorBoxes = new List<TextBox>();
        foreach (FamilyPerson person in _settings.People)
        {
            panel.Children.Add(Label(person.Name + " color"));
            var color = new TextBox { Text = person.ColorHex, Margin = new Thickness(0, 0, 0, 8) };
            colorBoxes.Add(color);
            panel.Children.Add(color);
            panel.Children.Add(Label(person.Name + " Outlook calendar ID"));
            var cal = new TextBox { Text = person.CalendarId, PlaceholderText = "Calendar ID from Graph", Margin = new Thickness(0, 0, 0, 8) };
            calendarBoxes.Add(cal);
            panel.Children.Add(cal);
            panel.Children.Add(Label(person.Name + " To Do list ID"));
            var todo = new TextBox { Text = person.TodoListId, PlaceholderText = "To Do list ID from Graph", Margin = new Thickness(0, 0, 0, 12) };
            todoBoxes.Add(todo);
            panel.Children.Add(todo);
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 24) };
        var save = new Button { Content = "Save settings", Height = 46, Margin = new Thickness(0, 0, 8, 0) };
        if (FindAccentButtonStyle() is Style accent)
        {
            save.Style = accent;
        }

        var signIn = new Button { Content = "Sign in with Microsoft", Height = 46, Margin = new Thickness(0, 0, 8, 0) };
        var loadLists = new Button { Content = "Load calendars and lists", Height = 46 };
        buttons.Children.Add(save);
        buttons.Children.Add(signIn);
        buttons.Children.Add(loadLists);
        panel.Children.Add(buttons);

        var windowButtons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 24) };
        var exitFullScreen = new Button { Content = "Exit full screen", Height = 46, Margin = new Thickness(0, 0, 8, 0) };
        var closeApp = new Button { Content = "Close app", Height = 46 };
        windowButtons.Children.Add(exitFullScreen);
        windowButtons.Children.Add(closeApp);
        panel.Children.Add(windowButtons);
        exitFullScreen.Click += (_, _) =>
        {
            ApplicationView view = ApplicationView.GetForCurrentView();
            if (view.IsFullScreenMode)
            {
                view.ExitFullScreenMode();
            }
        };
        closeApp.Click += (_, _) => Application.Current.Exit();

        save.Click += async (_, _) =>
        {
            _settings.Theme = (ThemePreference)Math.Max(theme.SelectedIndex, 0);
            _settings.ClientId = client.Text.Trim();
            _settings.TenantId = string.IsNullOrWhiteSpace(tenant.Text) ? "common" : tenant.Text.Trim();
            _settings.DemoMode = demo.IsOn || string.IsNullOrWhiteSpace(_settings.ClientId);
            _settings.LocationName = location.Text.Trim();
            if (double.TryParse(lat.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double latitude))
            {
                _settings.Latitude = latitude;
            }

            if (double.TryParse(lon.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double longitude))
            {
                _settings.Longitude = longitude;
            }

            _settings.OneDriveFolder = folder.Text.Trim();
            if (int.TryParse(idle.Text, out int seconds))
            {
                _settings.IdleSeconds = Math.Max(15, seconds);
            }

            _settings.NightDimEnabled = night.IsOn;
            if (int.TryParse(nightStart.Text, out int startHour))
            {
                _settings.NightDimStartHour = Math.Clamp(startHour, 0, 23);
            }

            if (int.TryParse(nightEnd.Text, out int endHour))
            {
                _settings.NightDimEndHour = Math.Clamp(endHour, 0, 23);
            }

            for (int i = 0; i < _settings.People.Count; i++)
            {
                _settings.People[i].ColorHex = colorBoxes[i].Text.Trim();
                _settings.People[i].CalendarId = calendarBoxes[i].Text.Trim();
                _settings.People[i].TodoListId = todoBoxes[i].Text.Trim();
            }

            ThemeService.SavePreference(_settings.Theme);
            await _settingsStore.SaveAsync(_settings);
            ApplyTheme(force: true);
            Render();
            await RefreshDataAsync();
        };

        signIn.Click += async (_, _) =>
        {
            _settings.ClientId = client.Text.Trim();
            _settings.TenantId = tenant.Text.Trim();
            _settings.DemoMode = false;
            await _settingsStore.SaveAsync(_settings);
            await _auth.ConfigureAsync(_settings.ClientId, _settings.TenantId);
            string? token = await _auth.GetTokenAsync(true);
            if (token == null)
            {
                ShowBanner(_auth.LastError);
            }
            else
            {
                await RefreshDataAsync();
            }
        };

        loadLists.Click += async (_, _) =>
        {
            await _auth.ConfigureAsync(client.Text.Trim(), tenant.Text.Trim());
            if (await _auth.GetTokenAsync(true) == null)
            {
                ShowBanner(_auth.LastError);
                return;
            }

            List<(string Id, string Name)> calendars = await _graph.GetCalendarsAsync();
            List<(string Id, string Name)> lists = await _graph.GetTodoListsAsync();
            ShowBanner("Calendars: " + string.Join(", ", calendars.Select(c => c.Name + "=" + c.Id)) +
                       " | Lists: " + string.Join(", ", lists.Select(c => c.Name + "=" + c.Id)));
        };

        SettingsHost.Content = panel;
        _renderingSettings = false;
    }

    private async Task RefreshSettingsPhotoPreviewAsync(Border initials, Ellipse circle)
    {
        BitmapImage? photo = await FamilyPhotoService.LoadBitmapAsync();
        if (photo == null)
        {
            circle.Fill = null;
            circle.Visibility = Visibility.Collapsed;
            initials.Visibility = Visibility.Visible;
            return;
        }

        circle.Fill = new ImageBrush
        {
            ImageSource = photo,
            Stretch = Stretch.UniformToFill
        };
        circle.Visibility = Visibility.Visible;
        initials.Visibility = Visibility.Collapsed;
    }

    private TextBlock Title(string text) => new()
    {
        Text = text,
        FontSize = 26,
        FontWeight = FontWeights.Bold,
        Foreground = ThemeBrush("TextBrush"),
        Margin = new Thickness(0, 0, 0, 12)
    };

    private TextBlock Label(string text) => new()
    {
        Text = text,
        FontWeight = FontWeights.SemiBold,
        Foreground = ThemeBrush("TextBrush"),
        Margin = new Thickness(0, 0, 0, 4)
    };

    private void OpenEditor(CalendarEvent? existing)
    {
        _editing = existing;
        EditorTitle.Text = existing == null ? "Add event" : "Edit event";
        EditorSave.Content = string.IsNullOrWhiteSpace(_settings.ClientId) || _settings.DemoMode ? "Save" : "Save to Outlook";
        EditorName.Text = existing?.Title ?? "";
        _editorPersonId = existing?.PersonId ?? _settings.People.First().Id;
        RenderEditorPeople();
        DateTime start = existing?.Start.LocalDateTime ?? _anchor.Date.AddHours(17);
        DateTime end = existing?.End.LocalDateTime ?? start.AddHours(1);
        EditorDate.Date = start;
        EditorStart.Time = start.TimeOfDay;
        EditorEnd.Time = end.TimeOfDay;
        EditorAllDay.IsOn = existing?.AllDay ?? false;
        EditorTimes.Visibility = EditorAllDay.IsOn ? Visibility.Collapsed : Visibility.Visible;
        EditorLocation.Text = existing?.Location ?? "";
        EditorRepeat.SelectedIndex = existing?.Repeat == "weekly" ? 1 : 0;
        EditorDelete.Visibility = existing == null ? Visibility.Collapsed : Visibility.Visible;
        EditorOverlay.Visibility = Visibility.Visible;
        EditorName.Focus(FocusState.Programmatic);
    }

    private void RenderEditorPeople()
    {
        EditorPeople.Children.Clear();
        foreach (FamilyPerson person in _settings.People)
        {
            FamilyPerson captured = person;
            bool on = _editorPersonId == person.Id;
            var chip = MakeChip(person.Name, person.ColorHex, true, allChip: false, () =>
            {
                _editorPersonId = captured.Id;
                RenderEditorPeople();
            });
            chip.BorderBrush = on ? BrushFrom(person.ColorHex) : ThemeBrush("StrokeBrush");
            chip.BorderThickness = new Thickness(on ? 2 : 1.5);
            chip.Opacity = on ? 1 : 0.7;
            EditorPeople.Children.Add(chip);
        }

        bool familyOn = _editorPersonId == "family";
        var family = MakeChip("Family", "#8A6116", true, allChip: false, () =>
        {
            _editorPersonId = "family";
            RenderEditorPeople();
        });
        family.BorderBrush = familyOn ? BrushFrom("#8A6116") : ThemeBrush("StrokeBrush");
        family.BorderThickness = new Thickness(familyOn ? 2 : 1.5);
        family.Opacity = familyOn ? 1 : 0.7;
        EditorPeople.Children.Add(family);
    }

    private void EditorAllDay_Toggled(object sender, RoutedEventArgs e)
    {
        EditorTimes.Visibility = EditorAllDay.IsOn ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void EditorSave_Click(object sender, RoutedEventArgs e)
    {
        DateTime date = EditorDate.Date?.DateTime.Date ?? DateTime.Today;
        DateTime start = EditorAllDay.IsOn ? date : date + EditorStart.Time;
        DateTime end = EditorAllDay.IsOn ? date.AddDays(1) : date + EditorEnd.Time;
        if (end <= start)
        {
            end = start.AddHours(1);
        }

        var item = new CalendarEvent
        {
            Id = _editing?.Id ?? "",
            Title = string.IsNullOrWhiteSpace(EditorName.Text) ? "Untitled" : EditorName.Text.Trim(),
            PersonId = _editorPersonId,
            Start = new DateTimeOffset(start),
            End = new DateTimeOffset(end),
            AllDay = EditorAllDay.IsOn,
            Location = EditorLocation.Text.Trim(),
            Repeat = EditorRepeat.SelectedIndex == 1 ? "weekly" : "none"
        };

        if (_settings.DemoMode || string.IsNullOrWhiteSpace(_settings.ClientId))
        {
            if (item.Id.Contains('-') && item.Repeat == "weekly")
            {
                item.Id = string.Join("-", item.Id.Split('-').Take(2));
            }

            _demo.AddOrUpdate(item);
        }
        else
        {
            FamilyPerson person = Person(_editorPersonId);
            await _graph.SaveEventAsync(item, person.CalendarId);
        }

        EditorOverlay.Visibility = Visibility.Collapsed;
        await RefreshDataAsync();
    }

    private async void EditorDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_editing == null)
        {
            return;
        }

        if (_settings.DemoMode || string.IsNullOrWhiteSpace(_settings.ClientId))
        {
            string id = _editing.Id.Contains('-') && _editing.Repeat == "weekly" ? string.Join("-", _editing.Id.Split('-').Take(2)) : _editing.Id;
            _demo.Delete(_editing.Id);
            _demo.Delete(id);
        }
        else
        {
            await _graph.DeleteEventAsync(_editing.Id);
        }

        EditorOverlay.Visibility = Visibility.Collapsed;
        await RefreshDataAsync();
    }

    private void EditorCancel_Click(object sender, RoutedEventArgs e) => EditorOverlay.Visibility = Visibility.Collapsed;

    private void ShowSlideshow()
    {
        if (_photos.Count == 0)
        {
            return;
        }

        SlideshowOverlay.Visibility = Visibility.Visible;
        _slideTimer.Start();
        ShowPhoto();
        AnimateEntrance(SlideshowOverlay);
    }

    private void HideSlideshow()
    {
        SlideshowOverlay.Visibility = Visibility.Collapsed;
        _slideTimer.Stop();
        _lastInput = DateTime.Now;
    }

    private void AdvanceSlide()
    {
        if (_photos.Count == 0)
        {
            return;
        }

        _photoIndex = (_photoIndex + 1) % _photos.Count;
        ShowPhoto();
    }

    private void ShowPhoto()
    {
        string path = _photos[_photoIndex].LocalPath;
        SlideshowImage.Source = new BitmapImage(new Uri(path.StartsWith("ms-appx:", StringComparison.OrdinalIgnoreCase) ? path : "file:///" + path.Replace("\\", "/")));
    }

    private void Slideshow_Tapped(object sender, TappedRoutedEventArgs e) => HideSlideshow();

    private static bool OccursOn(CalendarEvent ev, DateTime day)
    {
        if (ev.AllDay)
        {
            return ev.Start.LocalDateTime.Date <= day.Date && ev.End.LocalDateTime.Date > day.Date;
        }

        return ev.Start.LocalDateTime.Date == day.Date;
    }

    private static Style? FindAccentButtonStyle()
    {
        try
        {
            return Application.Current.Resources["AccentButtonStyle"] as Style;
        }
        catch
        {
            return null;
        }
    }

    private void ApplyIconFont()
    {
        var fluent = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        NavCalendarIcon.FontFamily = fluent;
        NavChoresIcon.FontFamily = fluent;
        NavPhotosIcon.FontFamily = fluent;
        NavSettingsIcon.FontFamily = fluent;
    }

    private Brush ThemeBrush(string key) => ThemeService.GetBrush(key);

    private SolidColorBrush PillFill(string hex)
    {
        bool dark = _appliedDark == true;
        return BrushFrom(hex, dark ? (byte)78 : (byte)42);
    }

    private static SolidColorBrush BrushFrom(string hex, byte alpha = 255)
    {
        hex = hex.Trim().TrimStart('#');
        if (hex.Length < 6)
        {
            hex = "8A6116";
        }

        byte r = Convert.ToByte(hex[..2], 16);
        byte g = Convert.ToByte(hex.Substring(2, 2), 16);
        byte b = Convert.ToByte(hex.Substring(4, 2), 16);
        return new SolidColorBrush(Color.FromArgb(alpha, r, g, b));
    }

    private void NavCalendar_Click(object sender, RoutedEventArgs e)
    {
        _choresMode = false;
        _settingsMode = false;
        Render();
    }

    private void NavChores_Click(object sender, RoutedEventArgs e)
    {
        _choresMode = true;
        _settingsMode = false;
        Render();
    }

    private void NavPhotos_Click(object sender, RoutedEventArgs e) => ShowSlideshow();

    private void NavSettings_Click(object sender, RoutedEventArgs e)
    {
        _settingsMode = true;
        _choresMode = false;
        Render();
    }

    private void Month_Click(object sender, RoutedEventArgs e) { _view = CalendarViewKind.Month; Render(); }
    private void Week_Click(object sender, RoutedEventArgs e)
    {
        _view = CalendarViewKind.Week;
        Render();
        _ = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Low, () => Render());
    }

    private void Day_Click(object sender, RoutedEventArgs e)
    {
        _view = CalendarViewKind.Day;
        Render();
        _ = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Low, () => Render());
    }
    private void Today_Click(object sender, RoutedEventArgs e) { _anchor = DateTime.Today; Render(); }
    private void AddEvent_Click(object sender, RoutedEventArgs e) => OpenEditor(null);
    private void ChoresToday_Click(object sender, RoutedEventArgs e) { _choresWeek = false; Render(); }
    private void ChoresWeek_Click(object sender, RoutedEventArgs e) { _choresWeek = true; Render(); }
}
