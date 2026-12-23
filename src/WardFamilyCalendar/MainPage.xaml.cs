using System.Globalization;
using WardFamilyCalendar.Models;
using WardFamilyCalendar.Services;
using Windows.Storage;
using Windows.System.Display;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;

namespace WardFamilyCalendar;

public sealed partial class MainPage : Page
{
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

    private AppSettings _settings = SettingsStore.CreateDefault();
    private List<CalendarEvent> _events = [];
    private List<ChoreItem> _chores = [];
    private WeatherSnapshot _weather = WeatherService.Fallback();
    private List<PhotoItem> _photos = [];
    private CalendarViewKind _view = CalendarViewKind.Month;
    private DateTime _anchor = DateTime.Today;
    private bool _choresMode;
    private bool _settingsMode;
    private DateTime _lastInput = DateTime.Now;
    private int _photoIndex;
    private CalendarEvent? _editing;
    private bool _displayRequested;

    public MainPage()
    {
        InitializeComponent();
        _graph = new GraphService(_auth);
        Loaded += MainPage_Loaded;
        PointerPressed += (_, _) => NoteInput();
        KeyDown += (_, _) => NoteInput();
    }

    private async void MainPage_Loaded(object sender, RoutedEventArgs e)
    {
        _settings = await _settingsStore.LoadAsync();
        ApplyTheme();
        KeepAwake();
        EditorRepeat.Items.Add("Does not repeat");
        EditorRepeat.Items.Add("Weekly");
        EditorRepeat.SelectedIndex = 0;

        _clockTimer.Tick += (_, _) => TickClock();
        _refreshTimer.Tick += async (_, _) => await RefreshDataAsync();
        _idleTimer.Tick += (_, _) => CheckIdle();
        _slideTimer.Tick += (_, _) => AdvanceSlide();
        _clockTimer.Start();
        _refreshTimer.Start();
        _idleTimer.Start();

        TickClock();
        await RefreshDataAsync();
        Render();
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
        ApplyTheme();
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
        if (!_settings.NightDimEnabled)
        {
            DimOverlay.Opacity = 0;
            return;
        }

        int hour = DateTime.Now.Hour;
        bool night = _settings.NightDimStartHour > _settings.NightDimEndHour
            ? hour >= _settings.NightDimStartHour || hour < _settings.NightDimEndHour
            : hour >= _settings.NightDimStartHour && hour < _settings.NightDimEndHour;
        DimOverlay.Opacity = night ? 0.38 : 0;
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

    private void ApplyTheme()
    {
        bool dark = _settings.Theme switch
        {
            ThemePreference.Dark => true,
            ThemePreference.Light => false,
            _ => IsNightNow() || Application.Current.RequestedTheme == ApplicationTheme.Dark
        };

        var dictionaries = Application.Current.Resources.MergedDictionaries;
        dictionaries.Clear();
        dictionaries.Add(new ResourceDictionary
        {
            Source = new Uri(dark ? "ms-appx:///Themes/Dark.xaml" : "ms-appx:///Themes/Light.xaml")
        });
        RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
    }

    private void TickClock()
    {
        DateTime now = DateTime.Now;
        ClockText.Text = now.ToString("h:mm tt", CultureInfo.InvariantCulture);
        DateText.Text = $"{now:dddd, MMMM d} · {_settings.LocationName.Replace(", WV", "")}";
        SlideClock.Text = now.ToString("h:mm tt", CultureInfo.InvariantCulture);
        SlideDate.Text = $"{now:dddd, MMMM d}\nWard Family · {_settings.LocationName}";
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
            ShowBanner("Weather is offline. Showing the last available forecast.");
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
        WeatherMeta.Text = $"{_weather.Summary}  H {Math.Round(_weather.HighF)}° · L {Math.Round(_weather.LowF)}°";
        ForecastText.Text = string.Join("   ", _weather.Days.Select(d => $"{d.DayLabel} {Math.Round(d.HighF)}°"));
        SlideWeather.Text = $"{Math.Round(_weather.TemperatureF)}°";
        Render();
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

    private IEnumerable<CalendarEvent> VisibleEvents() =>
        _events.Where(e => e.PersonId == "family" || _settings.People.Any(p => p.Id == e.PersonId && p.Visible));

    private FamilyPerson? Person(string id) =>
        id == "family"
            ? new FamilyPerson { Id = "family", Name = "Family", ColorHex = "#8A6116" }
            : _settings.People.FirstOrDefault(p => p.Id == id);

    private void RenderFilters()
    {
        FilterPanel.Children.Clear();
        FilterPanel.Children.Add(MakeChip("All", "#0F6CBD", true, () =>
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
            FilterPanel.Children.Add(MakeChip(person.Name, person.ColorHex, person.Visible, () =>
            {
                captured.Visible = !captured.Visible;
                Render();
            }));
        }
    }

    private Button MakeChip(string label, string color, bool on, Action click)
    {
        var button = new Button
        {
            Content = label,
            Margin = new Thickness(0, 0, 8, 0),
            Height = 46,
            Opacity = on ? 1 : 0.45,
            Background = BrushFrom(color),
            Foreground = new SolidColorBrush(Colors.White)
        };
        button.Click += (_, _) => click();
        return button;
    }

    private void RenderMonth()
    {
        MonthHost.Children.Clear();
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Grid { Margin = new Thickness(6, 4, 6, 8) };
        header.Children.Add(new TextBlock
        {
            Text = _anchor.ToString("MMMM yyyy"),
            FontSize = 26,
            FontWeight = Windows.UI.Text.FontWeights.Bold,
            Foreground = (Brush)Application.Current.Resources["TextBrush"]
        });
        var nav = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        nav.Children.Add(NavButton("‹", () => { _anchor = _anchor.AddMonths(-1); Render(); }));
        nav.Children.Add(NavButton("›", () => { _anchor = _anchor.AddMonths(1); Render(); }));
        header.Children.Add(nav);
        root.Children.Add(header);

        var grid = new Grid();
        for (int i = 0; i < 7; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
        }

        for (int i = 0; i < 6; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition());
        }

        DateTime first = new(_anchor.Year, _anchor.Month, 1);
        DateTime cursor = first.AddDays(-(int)first.DayOfWeek);
        for (int i = 0; i < 42; i++)
        {
            DateTime day = cursor.AddDays(i);
            var cell = new Border
            {
                Margin = new Thickness(3),
                Padding = new Thickness(8, 6, 8, 6),
                CornerRadius = new CornerRadius(12),
                Background = (Brush)Application.Current.Resources["SurfaceAltBrush"],
                BorderBrush = day.Date == DateTime.Today ? (Brush)Application.Current.Resources["AccentBrush"] : (Brush)Application.Current.Resources["StrokeBrush"],
                BorderThickness = new Thickness(day.Date == DateTime.Today ? 2 : 1),
                Opacity = day.Month == _anchor.Month ? 1 : 0.45
            };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = day.Day.ToString(),
                FontWeight = Windows.UI.Text.FontWeights.Bold,
                Foreground = (Brush)Application.Current.Resources["TextBrush"]
            });

            List<CalendarEvent> dayEvents = VisibleEvents()
                .Where(ev => ev.Start.LocalDateTime.Date <= day.Date && ev.End.LocalDateTime.Date >= day.Date && (ev.AllDay || ev.Start.LocalDateTime.Date == day.Date || ev.End.LocalDateTime.Date == day.Date))
                .Where(ev => ev.AllDay ? ev.Start.LocalDateTime.Date <= day.Date && ev.End.LocalDateTime.Date > day.Date : ev.Start.LocalDateTime.Date == day.Date)
                .OrderBy(ev => ev.AllDay ? 0 : 1)
                .ThenBy(ev => ev.Start)
                .ToList();

            foreach (CalendarEvent ev in dayEvents.Take(3))
            {
                stack.Children.Add(EventPill(ev));
            }

            if (dayEvents.Count > 3)
            {
                stack.Children.Add(new TextBlock
                {
                    Text = $"+{dayEvents.Count - 3} more",
                    FontSize = 12,
                    Foreground = (Brush)Application.Current.Resources["MutedBrush"]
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

        Grid.SetRow(grid, 1);
        root.Children.Add(grid);
        MonthHost.Children.Add(root);
    }

    private Button NavButton(string label, Action click)
    {
        var button = new Button { Content = label, Width = 44, Height = 44, Margin = new Thickness(4, 0, 0, 0) };
        button.Click += (_, _) => click();
        return button;
    }

    private Border EventPill(CalendarEvent ev)
    {
        FamilyPerson person = Person(ev.PersonId) ?? new FamilyPerson { ColorHex = "#8A6116", Name = "Family" };
        var border = new Border
        {
            Background = BrushFrom(person.ColorHex, 40),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(0, 2, 0, 0)
        };
        string time = ev.AllDay ? "" : ev.Start.LocalDateTime.ToString("h:mm") + " ";
        border.Child = new TextBlock
        {
            Text = time + ev.Title,
            FontSize = 12,
            FontWeight = Windows.UI.Text.FontWeights.SemiBold,
            Foreground = (Brush)Application.Current.Resources["TextBrush"],
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        border.Tapped += (_, e) =>
        {
            e.Handled = true;
            OpenEditor(ev);
        };
        return border;
    }

    private void RenderWeek()
    {
        DateTime start = _anchor.AddDays(-(int)_anchor.DayOfWeek);
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock
        {
            Text = $"{start:MMMM d} – {start.AddDays(6):d}",
            FontSize = 26,
            FontWeight = Windows.UI.Text.FontWeights.Bold,
            Margin = new Thickness(6, 4, 6, 10),
            Foreground = (Brush)Application.Current.Resources["TextBrush"]
        });

        var grid = new Grid();
        for (int i = 0; i < 7; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
        }

        for (int i = 0; i < 7; i++)
        {
            DateTime day = start.AddDays(i);
            var col = new StackPanel { Margin = new Thickness(4) };
            col.Children.Add(new TextBlock
            {
                Text = day.ToString("ddd d"),
                FontWeight = Windows.UI.Text.FontWeights.Bold,
                FontSize = 18,
                Foreground = day.Date == DateTime.Today ? (Brush)Application.Current.Resources["AccentBrush"] : (Brush)Application.Current.Resources["TextBrush"]
            });

            foreach (CalendarEvent ev in VisibleEvents().Where(e => OccursOn(e, day)).OrderBy(e => e.AllDay ? 0 : 1).ThenBy(e => e.Start))
            {
                col.Children.Add(EventPill(ev));
            }

            Grid.SetColumn(col, i);
            grid.Children.Add(col);
        }

        panel.Children.Add(grid);
        WeekHost.Content = panel;
    }

    private void RenderDay()
    {
        DayHost.Children.Clear();
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.9, GridUnitType.Star) });

        var left = new StackPanel { Margin = new Thickness(8) };
        left.Children.Add(new TextBlock
        {
            Text = _anchor.ToString("dddd, MMMM d"),
            FontSize = 26,
            FontWeight = Windows.UI.Text.FontWeights.Bold,
            Foreground = (Brush)Application.Current.Resources["TextBrush"],
            Margin = new Thickness(0, 0, 0, 10)
        });

        foreach (CalendarEvent ev in VisibleEvents().Where(e => OccursOn(e, _anchor)).OrderBy(e => e.AllDay ? 0 : 1).ThenBy(e => e.Start))
        {
            FamilyPerson person = Person(ev.PersonId) ?? new FamilyPerson { Name = "Family", ColorHex = "#8A6116" };
            var row = new Border
            {
                Background = BrushFrom(person.ColorHex, 36),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12),
                Margin = new Thickness(0, 0, 0, 8)
            };
            string when = ev.AllDay ? "All day" : $"{ev.Start.LocalDateTime:h:mm tt} – {ev.End.LocalDateTime:h:mm tt}";
            row.Child = new TextBlock
            {
                Text = $"{when}   {ev.Title}\n{person.Name} · {ev.Location}",
                FontSize = 18,
                Foreground = (Brush)Application.Current.Resources["TextBrush"]
            };
            row.Tapped += (_, _) => OpenEditor(ev);
            left.Children.Add(row);
        }

        var right = new StackPanel { Margin = new Thickness(12) };
        right.Children.Add(new TextBlock
        {
            Text = "Chores still open",
            FontSize = 18,
            FontWeight = Windows.UI.Text.FontWeights.Bold,
            Foreground = (Brush)Application.Current.Resources["TextBrush"],
            Margin = new Thickness(0, 0, 0, 8)
        });
        foreach (ChoreItem chore in _chores.Where(c => !c.Done && (_settings.People.FirstOrDefault(p => p.Id == c.PersonId)?.Visible ?? true)).Take(8))
        {
            right.Children.Add(new TextBlock
            {
                Text = $"{chore.Title} — {Person(chore.PersonId)?.Name}",
                FontSize = 16,
                Margin = new Thickness(0, 0, 0, 6),
                Foreground = (Brush)Application.Current.Resources["TextBrush"]
            });
        }

        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        DayHost.Children.Add(grid);
    }

    private void RenderChores()
    {
        ChoresHost.Children.Clear();
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        int done = _chores.Count(c => c.Done);
        root.Children.Add(new TextBlock
        {
            Text = $"Chores for {DateTime.Today:dddd}    {done} of {_chores.Count} done",
            FontSize = 26,
            FontWeight = Windows.UI.Text.FontWeights.Bold,
            Margin = new Thickness(6, 4, 6, 10),
            Foreground = (Brush)Application.Current.Resources["TextBrush"]
        });

        var grid = new Grid();
        List<FamilyPerson> people = _settings.People.Where(p => p.Visible).ToList();
        for (int i = 0; i < Math.Max(people.Count, 1); i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
        }

        for (int i = 0; i < people.Count; i++)
        {
            FamilyPerson person = people[i];
            var col = new Border
            {
                Margin = new Thickness(4),
                Padding = new Thickness(10),
                CornerRadius = new CornerRadius(16),
                Background = (Brush)Application.Current.Resources["SurfaceAltBrush"],
                BorderBrush = (Brush)Application.Current.Resources["StrokeBrush"],
                BorderThickness = new Thickness(1)
            };
            var stack = new StackPanel();
            int personDone = _chores.Count(c => c.PersonId == person.Id && c.Done);
            int personTotal = _chores.Count(c => c.PersonId == person.Id);
            stack.Children.Add(new TextBlock
            {
                Text = $"{person.Name}  {personDone} of {personTotal}",
                FontSize = 18,
                FontWeight = Windows.UI.Text.FontWeights.Bold,
                Foreground = BrushFrom(person.ColorHex),
                Margin = new Thickness(0, 0, 0, 8)
            });

            foreach (ChoreItem chore in _chores.Where(c => c.PersonId == person.Id))
            {
                var box = new CheckBox
                {
                    Content = chore.Title,
                    IsChecked = chore.Done,
                    FontSize = 16,
                    Margin = new Thickness(0, 0, 0, 6)
                };
                ChoreItem captured = chore;
                box.Checked += async (_, _) => await ToggleChoreAsync(captured, true);
                box.Unchecked += async (_, _) => await ToggleChoreAsync(captured, false);
                stack.Children.Add(box);
            }

            var add = new Button { Content = "+ Add chore", Height = 42, Margin = new Thickness(0, 8, 0, 0) };
            add.Click += async (_, _) => await AddChoreAsync(person);
            stack.Children.Add(add);
            col.Child = stack;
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
            FamilyPerson? person = Person(chore.PersonId);
            if (person != null)
            {
                await _graph.SetChoreDoneAsync(person.TodoListId, chore.Id, done);
            }
        }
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
        var panel = new StackPanel { Margin = new Thickness(8), MaxWidth = 920 };
        panel.Children.Add(Title("Settings"));
        panel.Children.Add(Label("Theme"));
        var theme = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 12) };
        theme.Items.Add("Light");
        theme.Items.Add("Dark");
        theme.Items.Add("Automatic");
        theme.SelectedIndex = (int)_settings.Theme;
        panel.Children.Add(theme);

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
            Foreground = (Brush)Application.Current.Resources["MutedBrush"]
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
        var save = new Button { Content = "Save settings", Height = 46, Margin = new Thickness(0, 0, 8, 0), Background = (Brush)Application.Current.Resources["AccentBrush"], Foreground = new SolidColorBrush(Colors.White) };
        var signIn = new Button { Content = "Sign in with Microsoft", Height = 46, Margin = new Thickness(0, 0, 8, 0) };
        var loadLists = new Button { Content = "Load calendars and lists", Height = 46 };
        buttons.Children.Add(save);
        buttons.Children.Add(signIn);
        buttons.Children.Add(loadLists);
        panel.Children.Add(buttons);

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
            for (int i = 0; i < _settings.People.Count; i++)
            {
                _settings.People[i].ColorHex = colorBoxes[i].Text.Trim();
                _settings.People[i].CalendarId = calendarBoxes[i].Text.Trim();
                _settings.People[i].TodoListId = todoBoxes[i].Text.Trim();
            }

            await _settingsStore.SaveAsync(_settings);
            ApplyTheme();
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
    }

    private static TextBlock Title(string text) => new()
    {
        Text = text,
        FontSize = 26,
        FontWeight = Windows.UI.Text.FontWeights.Bold,
        Margin = new Thickness(0, 0, 0, 12)
    };

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        FontWeight = Windows.UI.Text.FontWeights.SemiBold,
        Margin = new Thickness(0, 0, 0, 4)
    };

    private void OpenEditor(CalendarEvent? existing)
    {
        _editing = existing;
        EditorTitle.Text = existing == null ? "Add event" : "Edit event";
        EditorName.Text = existing?.Title ?? "";
        EditorPerson.Items.Clear();
        foreach (FamilyPerson person in _settings.People)
        {
            EditorPerson.Items.Add(person.Name);
        }

        EditorPerson.Items.Add("Family");
        string selected = existing == null ? _settings.People.First().Name : Person(existing.PersonId)?.Name ?? "Family";
        EditorPerson.SelectedItem = selected;
        DateTime start = existing?.Start.LocalDateTime ?? _anchor.Date.AddHours(17);
        DateTime end = existing?.End.LocalDateTime ?? start.AddHours(1);
        EditorDate.Date = start;
        EditorStart.Time = start.TimeOfDay;
        EditorEnd.Time = end.TimeOfDay;
        EditorAllDay.IsOn = existing?.AllDay ?? false;
        EditorLocation.Text = existing?.Location ?? "";
        EditorRepeat.SelectedIndex = existing?.Repeat == "weekly" ? 1 : 0;
        EditorDelete.Visibility = existing == null ? Visibility.Collapsed : Visibility.Visible;
        EditorOverlay.Visibility = Visibility.Visible;
        EditorName.Focus(FocusState.Programmatic);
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

        string personName = EditorPerson.SelectedItem?.ToString() ?? "Family";
        string personId = personName == "Family" ? "family" : _settings.People.First(p => p.Name == personName).Id;
        var item = new CalendarEvent
        {
            Id = _editing?.Id ?? "",
            Title = string.IsNullOrWhiteSpace(EditorName.Text) ? "Untitled" : EditorName.Text.Trim(),
            PersonId = personId,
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
                item.Id = item.Id.Split('-')[0] + "-" + item.Id.Split('-')[1];
            }

            _demo.AddOrUpdate(item);
        }
        else
        {
            FamilyPerson? person = Person(personId);
            string calendarId = person?.CalendarId ?? "";
            await _graph.SaveEventAsync(item, calendarId);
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

    private static SolidColorBrush BrushFrom(string hex, byte alpha = 255)
    {
        hex = hex.TrimStart('#');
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
    private void Week_Click(object sender, RoutedEventArgs e) { _view = CalendarViewKind.Week; Render(); }
    private void Day_Click(object sender, RoutedEventArgs e) { _view = CalendarViewKind.Day; Render(); }
    private void Today_Click(object sender, RoutedEventArgs e) { _anchor = DateTime.Today; Render(); }
    private void AddEvent_Click(object sender, RoutedEventArgs e) => OpenEditor(null);
}
