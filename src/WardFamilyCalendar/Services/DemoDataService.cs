using WardFamilyCalendar.Models;

namespace WardFamilyCalendar.Services;

public sealed class DemoDataService
{
    private readonly List<CalendarEvent> _events = [];
    private readonly List<ChoreItem> _chores = [];

    public DemoDataService()
    {
        Seed();
    }

    public IReadOnlyList<CalendarEvent> Events => _events;
    public IReadOnlyList<ChoreItem> Chores => _chores;

    public void AddOrUpdate(CalendarEvent item)
    {
        int index = _events.FindIndex(e => e.Id == item.Id);
        if (index >= 0)
        {
            _events[index] = item;
        }
        else
        {
            if (string.IsNullOrWhiteSpace(item.Id))
            {
                item.Id = Guid.NewGuid().ToString("N");
            }

            _events.Add(item);
        }
    }

    public void Delete(string id) => _events.RemoveAll(e => e.Id == id);

    public void SetChoreDone(string id, bool done)
    {
        ChoreItem? item = _chores.FirstOrDefault(c => c.Id == id);
        if (item != null)
        {
            item.Done = done;
        }
    }

    public void AddChore(string personId, string title)
    {
        _chores.Add(new ChoreItem
        {
            Id = Guid.NewGuid().ToString("N"),
            PersonId = personId,
            Title = title,
            Done = false
        });
    }

    public IEnumerable<CalendarEvent> Expand(DateTime rangeStart, DateTime rangeEnd)
    {
        foreach (CalendarEvent item in _events)
        {
            if (item.Repeat == "weekly")
            {
                DateTime cursor = rangeStart.Date;
                DayOfWeek weekday = item.Start.LocalDateTime.DayOfWeek;
                while (cursor.DayOfWeek != weekday)
                {
                    cursor = cursor.AddDays(1);
                }

                while (cursor < rangeEnd.Date)
                {
                    TimeSpan startTod = item.Start.LocalDateTime.TimeOfDay;
                    TimeSpan duration = item.End - item.Start;
                    DateTime start = cursor + startTod;
                    yield return new CalendarEvent
                    {
                        Id = item.Id + "-" + cursor.ToString("yyyyMMdd"),
                        Title = item.Title,
                        PersonId = item.PersonId,
                        Start = new DateTimeOffset(start),
                        End = new DateTimeOffset(start + duration),
                        AllDay = item.AllDay,
                        Location = item.Location,
                        Repeat = item.Repeat
                    };
                    cursor = cursor.AddDays(7);
                }
            }
            else if (item.Start.LocalDateTime < rangeEnd && item.End.LocalDateTime > rangeStart)
            {
                yield return item;
            }
        }
    }

    private void Seed()
    {
        DateTime today = DateTime.Today;
        DateTime monday = today.AddDays(-(int)today.DayOfWeek + (int)DayOfWeek.Monday);
        if (today.DayOfWeek == DayOfWeek.Sunday)
        {
            monday = today.AddDays(-6);
        }

        AddWeekly("gus-soccer", "Soccer practice", "gus", DayOfWeek.Tuesday, 16, 0, 75, "Waverly Field");
        AddWeekly("gus-soccer-wed", "Soccer practice", "gus", DayOfWeek.Wednesday, 16, 0, 75, "Waverly Field");
        AddWeekly("gus-soccer-thu", "Soccer practice", "gus", DayOfWeek.Thursday, 16, 0, 75, "Waverly Field");
        AddWeekly("chloe-piano", "Piano lesson", "chloe", DayOfWeek.Wednesday, 17, 30, 45, "412 Market St");
        AddWeekly("ivy-swim-mon", "Swim lessons", "ivy", DayOfWeek.Monday, 16, 30, 60, "Williamstown Y");
        AddWeekly("ivy-swim-wed", "Swim lessons", "ivy", DayOfWeek.Wednesday, 16, 30, 60, "Williamstown Y");
        AddWeekly("charlotte-ballet", "Ballet", "charlotte", DayOfWeek.Saturday, 10, 0, 75, "Studio");
        AddWeekly("ezra-standup", "Standup", "ezra", DayOfWeek.Friday, 9, 0, 30, "Teams");
        AddWeekly("caroline-club", "Book club", "caroline", DayOfWeek.Thursday, 19, 0, 90, "Library");

        _events.Add(Timed("vendor", "Vendor review", "ezra", today.AddHours(14), today.AddHours(15), "Teams"));
        _events.Add(Timed("dinner", "Family dinner", "family", today.AddHours(18.5), today.AddHours(19.5), "Home"));
        _events.Add(AllDay("xmas-eve", "Christmas Eve", "family", new DateTime(today.Year, 12, 24), new DateTime(today.Year, 12, 25)));
        _events.Add(Timed("xmas-eve-dinner", "Christmas Eve dinner", "family", new DateTime(today.Year, 12, 24, 18, 0, 0), new DateTime(today.Year, 12, 24, 20, 0, 0), "Home"));
        _events.Add(AllDay("xmas", "Christmas", "family", new DateTime(today.Year, 12, 25), new DateTime(today.Year, 12, 26)));
        _events.Add(AllDay("playdate", "Playdate", "ivy", new DateTime(today.Year, 12, 27), new DateTime(today.Year, 12, 28)));
        _events.Add(Timed("doctor", "Doctor", "caroline", new DateTime(today.Year, 12, 24, 9, 30, 0), new DateTime(today.Year, 12, 24, 10, 15, 0), "Clinic"));
        _events.Add(AllDay("sleepover", "Sleepover", "chloe", new DateTime(today.Year, 12, 26), new DateTime(today.Year, 12, 27)));
        _events.Add(Timed("library", "Library volunteer", "charlotte", monday.AddDays(1).AddHours(15), monday.AddDays(1).AddHours(16), "Library"));
        _events.Add(AllDay("brunch", "Family brunch", "family", monday.AddDays(-1), monday));
        _events.Add(Timed("dentist", "Dentist", "gus", monday.AddDays(7).AddHours(10), monday.AddDays(7).AddHours(11), "Dental"));
        _events.Add(AllDay("offsite", "Team offsite", "ezra", new DateTime(today.Year, 12, 30), new DateTime(today.Year, 12, 31)));
        _events.Add(AllDay("nye", "New Year's Eve", "family", new DateTime(today.Year, 12, 31), new DateTime(today.Year + 1, 1, 1)));

        AddChores("gus", ["Make bed", "Feed the dog", "Take out trash", "Homework"], [true, true, false, false]);
        AddChores("chloe", ["Make bed", "Dishes", "Practice piano", "Pack backpack"], [true, true, true, false]);
        AddChores("ezra", ["Grocery run", "Pay bills", "Oil change reminder", "Call the dentist"], [true, true, false, false]);
        AddChores("charlotte", ["Water plants", "Make bed", "Fold laundry", "Reading log"], [true, true, false, false]);
        AddChores("caroline", ["Vacuum living room", "Start laundry", "School forms", "Pack lunches"], [true, true, true, false]);
        AddChores("ivy", ["Put toys away", "Make bed", "Set the table", "Brush teeth"], [true, true, false, false]);
    }

    private void AddWeekly(string id, string title, string person, DayOfWeek day, int hour, int minute, int minutes, string location)
    {
        DateTime start = DateTime.Today;
        while (start.DayOfWeek != day)
        {
            start = start.AddDays(-1);
        }

        start = start.Date.AddHours(hour).AddMinutes(minute);
        _events.Add(new CalendarEvent
        {
            Id = id,
            Title = title,
            PersonId = person,
            Start = new DateTimeOffset(start),
            End = new DateTimeOffset(start.AddMinutes(minutes)),
            Location = location,
            Repeat = "weekly"
        });
    }

    private void AddChores(string person, string[] titles, bool[] done)
    {
        for (int i = 0; i < titles.Length; i++)
        {
            _chores.Add(new ChoreItem
            {
                Id = person + "-" + i,
                PersonId = person,
                Title = titles[i],
                Done = done[i]
            });
        }
    }

    private static CalendarEvent Timed(string id, string title, string person, DateTime start, DateTime end, string location) => new()
    {
        Id = id,
        Title = title,
        PersonId = person,
        Start = new DateTimeOffset(start),
        End = new DateTimeOffset(end),
        Location = location
    };

    private static CalendarEvent AllDay(string id, string title, string person, DateTime start, DateTime end) => new()
    {
        Id = id,
        Title = title,
        PersonId = person,
        Start = new DateTimeOffset(start),
        End = new DateTimeOffset(end),
        AllDay = true
    };
}
