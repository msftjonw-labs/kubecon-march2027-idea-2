using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace RestaurantOffice;

public partial class MainWindow : Window
{
    private readonly OfficeStore store;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly Dictionary<string, Button> navigation = [];
    private string page = "Calendar";
    private string inventoryFilter = "All items";
    private string search = "";
    private DateTime calendarDate = DateTime.Today;
    private bool calendarView = true;
    private bool fullDay;
    private string calendarList = "Reservations";
    private DateTime lastDate = DateTime.Today;
    private OfficeData Data => store.Data;
    private static readonly Brush Green = Brush("#20533E");
    private static readonly Brush Muted = Brush("#75817A");

    public MainWindow(OfficeStore store)
    {
        this.store = store;
        InitializeComponent();
        foreach (var (title, icon) in new[] { ("Inventory", "▤"), ("Calendar", "▦") })
        {
            var label = new StackPanel { Orientation = Orientation.Horizontal };
            label.Children.Add(new TextBlock { Text = icon, Width = 27 });
            label.Children.Add(new TextBlock { Text = title });
            var button = new Button
            {
                Content = label, HorizontalContentAlignment = HorizontalAlignment.Left,
                HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 8),
                Padding = new Thickness(14, 14, 14, 14), Foreground = Brushes.White
            };
            System.Windows.Automation.AutomationProperties.SetName(button, title);
            button.Click += (_, _) => Navigate(title);
            navigation[title] = button; Navigation.Children.Add(button);
        }
        SaveStatus.ToolTip = store.FilePath;
        timer.Tick += (_, _) =>
        {
            RefreshAlerts();
            if (lastDate != DateTime.Today) Render();
            lastDate = DateTime.Today;
        };
        Closed += (_, _) => timer.Stop();
        timer.Start();
        Render();
    }

    private static SolidColorBrush Brush(string color) => new((Color)ColorConverter.ConvertFromString(color));
    private static TextBlock Text(string text, double size = 14, Brush? color = null) =>
        new() { Text = text, FontSize = size, Foreground = color ?? Brush("#203C35"), TextWrapping = TextWrapping.Wrap };
    private static Button Button(string label, Action click, bool primary = false)
    {
        var button = new Button { Content = label };
        if (primary) { button.Background = Green; button.Foreground = Brushes.White; }
        button.Click += (_, _) => click();
        return button;
    }
    private static StackPanel Stack(params UIElement[] children)
    {
        var panel = new StackPanel();
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }
    private void Navigate(string destination)
    {
        page = destination; search = ""; Render();
    }
    private void ReviewInventory(object sender, RoutedEventArgs e)
    {
        inventoryFilter = "Needs attention"; Navigate("Inventory");
    }
    private void RefreshAlerts()
    {
        TodayLabel.Text = DateTime.Today.ToString("dddd, MMMM d, yyyy");
        var expired = Data.Inventory.Count(x => x.Expiry?.Date < DateTime.Today && x.Quantity > 0);
        var soon = Data.Inventory.Count(x => x.Expiry?.Date >= DateTime.Today && x.Expiry?.Date <= DateTime.Today.AddDays(3) && x.Quantity > 0);
        var low = Data.Inventory.Count(x => x.Quantity <= x.ReorderAt);
        AlertBanner.Visibility = page == "Inventory" && expired + soon + low > 0 ? Visibility.Visible : Visibility.Collapsed;
        AlertText.Text = $"Stock watch  /  {expired} expired · {soon} expiring within 3 days · {low} below reorder level";
    }
    private void Render()
    {
        PageTitle.Text = page;
        foreach (var (name, button) in navigation) button.Background = Brush(name == page ? "#365F4C" : "#193D33");
        RefreshAlerts(); PageContent.Children.Clear();
        switch (page)
        {
            case "Inventory": Inventory(); break;
            case "Calendar": Schedule(); break;
        }
    }
    private void Saved()
    {
        SaveStatus.Text = $"Saved on this computer at {DateTime.Now:t}";
        Render();
    }
    private static Border Empty(string title, string detail) => new()
    {
        Padding = new Thickness(10, 25, 10, 25), Child = Stack(Text(title, 18), Text(detail, 13, Muted))
    };
    private static bool NeedsAttention(InventoryItem x) => x.Quantity <= x.ReorderAt ||
        (x.Quantity > 0 && x.Expiry?.Date <= DateTime.Today.AddDays(3));

    private void Inventory()
    {
        var filter = new ComboBox { ItemsSource = new[] { "All items", "Needs attention", "Food", "Beverages", "Utensils", "Supplies" }, SelectedItem = inventoryFilter, Width = 190, Margin = new Thickness(0, 0, 0, 16) };
        filter.SelectionChanged += (_, _) => { inventoryFilter = (string)filter.SelectedItem; Render(); };
        var items = Data.Inventory.Where(x => inventoryFilter == "All items" ||
            (inventoryFilter == "Needs attention" ? NeedsAttention(x) : x.Category == inventoryFilter)).OrderBy(x => x.Name);
        Table(items, x => $"{x.Name} {x.Category} {x.Supplier} {x.ExpiryStatus} {x.StockStatus}", () => new InventoryItem { Expiry = DateTime.Today.AddDays(7) }, EditInventory,
            [("Item / batch", "Name", null), ("Category", "Category", null), ("In stock", "Quantity", "0.##"), ("Unit", "Unit", null),
             ("Reorder at", "ReorderAt", "0.##"), ("Expiry", "Expiry", "MMM d, yyyy"), ("Freshness", "ExpiryStatus", null),
             ("Stock", "StockStatus", null), ("Supplier", "Supplier", null)],
            "Track each food batch separately. Alerts include expired stock, the next 3 days, and reorder levels.", filter);
    }
    private void Schedule()
    {
        var panel = Stack(CalendarToolbar(calendarDate, value => { calendarDate = value; Render(); },
            calendarView, value => { calendarView = value; search = ""; Render(); }));
        if (calendarView)
        {
            var lanes = StaffLanes(calendarDate).Concat(ReservationLanes(calendarDate)).ToList();
            CalendarPage(panel, lanes, calendarDate);
            return;
        }
        var records = new ComboBox
        {
            ItemsSource = new[] { "Reservations", "Shifts" }, SelectedItem = calendarList,
            Width = 180, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 14),
            ToolTip = "Calendar records"
        };
        System.Windows.Automation.AutomationProperties.SetName(records, "Calendar records");
        records.SelectionChanged += (_, _) => { calendarList = (string)records.SelectedItem; search = ""; Render(); };
        panel.Children.Add(records);
        if (calendarList == "Shifts")
        {
            Table(Data.Shifts.OrderBy(x => x.Start), e => $"{Data.EmployeeName(e.EmployeeId)} {e.Station}",
                () => new Shift { Start = calendarDate.AddHours(10), End = calendarDate.AddHours(18) }, EditShift,
                [("Employee", "@EmployeeId", null), ("Start", "Start", "ddd, MMM d HH:mm"), ("End", "End", "MMM d HH:mm"), ("Station", "Station", null)],
                "All scheduled shifts. Use Calendar to see shifts and reservations together for the selected day.", panel);
            return;
        }
        var rows = Data.Reservations.Where(x => x.Start.Date == calendarDate).OrderBy(x => x.Start);
        Table(rows, x => $"{x.Guest} {x.Phone} {x.Status} {x.Notes} {x.Table}", () => NewReservation(1), EditReservation,
            [("Guest", "Guest", null), ("Phone", "Phone", null), ("Time", "Start", "HH:mm"), ("Until", "End", "HH:mm"),
             ("Party", "PartySize", null), ("Table", "Table", null), ("Status", "Status", null), ("Notes", "Notes", null)],
            "All bookings for the selected date, including cancelled. Use Calendar to see bookings alongside staff shifts.", panel);
    }
    private Reservation NewReservation(int table, DateTime? start = null) =>
        new() { Start = start ?? calendarDate.AddHours(18), Table = table };

    private void ReserveSlot(int table, DateTime time)
    {
        if (time.TimeOfDay < TimeSpan.FromHours(10) || time.TimeOfDay >= TimeSpan.FromHours(23))
        {
            MessageBox.Show(this, "Table reservations are available between 10:00 and 23:00. Choose a slot within service hours.",
                "Outside service hours", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var reservation = NewReservation(table, time);
        reservation.Minutes = Math.Min(90, (int)(TimeSpan.FromHours(23) - time.TimeOfDay).TotalMinutes);
        EditReservation(reservation);
    }

    private List<CalendarLane> StaffLanes(DateTime day)
    {
        var from = day.Date;
        var through = day.Date.AddDays(1);
        var shifts = Data.Shifts.Where(x => Rules.Overlaps(x.Start, x.End, from, through)).ToArray();
        return Data.Employees.Where(e => e.Status == "Active" || shifts.Any(x => x.EmployeeId == e.Id))
            .OrderBy(e => e.Name)
            .Select(e => new CalendarLane(CalendarEntryType.Shift, e.Name, $"Staff · {e.Role}",
                shifts.Where(x => x.EmployeeId == e.Id).OrderBy(x => x.Start).Select(s => new CalendarEntry(
                    CalendarEntryType.Shift, s.Start, s.End, $"{e.Name} · {s.Station}", $"{s.Start:HH:mm}–{s.End:HH:mm}",
                    $"{e.Name} · {s.Station}\n{s.Start:MMM d, HH:mm} – {s.End:MMM d, HH:mm}", false,
                    () => EditShift(OfficeStore.Clone(s)))).ToArray(),
                time => EditShift(new Shift { EmployeeId = e.Id, Start = time, End = time.AddHours(8) }), day.Date.AddHours(10))).ToList();
    }

    private List<CalendarLane> ReservationLanes(DateTime day)
    {
        var bookings = Data.Reservations.Where(x => x.Start.Date == day.Date && x.Status != "Cancelled").ToArray();
        return Enumerable.Range(1, Rules.TableCapacities.Length)
            .Select(id => new CalendarLane(CalendarEntryType.Reservation, $"Table {id:00}", $"{Rules.TableCapacities[id - 1]} seats",
                bookings.Where(x => x.Table == id).OrderBy(x => x.Start).Select(r => new CalendarEntry(
                    CalendarEntryType.Reservation, r.Start, r.End, $"T{r.Table:00} · {r.Guest}", $"{r.Start:HH:mm}–{r.End:HH:mm}",
                    $"Table {r.Table:00} · {r.Guest} · {r.PartySize} guests\n{r.Start:HH:mm}–{r.End:HH:mm} · {r.Status}\n{r.Notes}",
                    !r.BlocksTable, () => EditReservation(OfficeStore.Clone(r)))).ToArray(),
                time => ReserveSlot(id, time), day.Date.AddHours(10))).ToList();
    }

    private StackPanel CalendarToolbar(DateTime selectedDate, Action<DateTime> changeDate,
        bool calendar, Action<bool> changeView)
    {
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal };
        var firstDate = DateTime.MinValue.Date.AddDays(1);
        var lastDate = DateTime.MaxValue.Date.AddDays(-1);
        var date = new DatePicker
        {
            SelectedDate = selectedDate, Width = 160, Margin = new Thickness(0, 0, 10, 0),
            DisplayDateStart = firstDate, DisplayDateEnd = lastDate
        };
        date.SelectedDateChanged += (_, _) => { if (date.SelectedDate is { } value) changeDate(value.Date); };
        var previous = Button("‹", () => changeDate(selectedDate.AddDays(-1)));
        previous.IsEnabled = selectedDate > firstDate;
        toolbar.Children.Add(previous);
        toolbar.Children.Add(date);
        var next = Button("›", () => changeDate(selectedDate.AddDays(1)));
        next.IsEnabled = selectedDate < lastDate;
        toolbar.Children.Add(next);
        toolbar.Children.Add(Button("Today", () => changeDate(DateTime.Today)));
        toolbar.Children.Add(Button("Calendar", () => changeView(true), calendar));
        toolbar.Children.Add(Button("List", () => changeView(false), !calendar));
        foreach (var button in toolbar.Children.OfType<Button>()) button.Padding = new Thickness(10, 7, 10, 7);
        return toolbar;
    }

    private void CalendarPage(UIElement toolbar, IReadOnlyList<CalendarLane> lanes, DateTime day)
    {
        var situation = DaySituation.Analyze(Data, day);
        var root = new DockPanel();
        var top = new StackPanel();
        DockPanel.SetDock(top, Dock.Top);
        var heading = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        actions.Children.Add(Button("+  Add shift", () => EditShift(new Shift
        {
            Start = calendarDate.AddHours(10), End = calendarDate.AddHours(18)
        }), true));
        actions.Children.Add(Button("+  Add reservation", () => EditReservation(NewReservation(1)), true));
        DockPanel.SetDock(actions, Dock.Right); heading.Children.Add(actions);
        heading.Children.Add(toolbar);
        top.Children.Add(heading);
        var summary = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4, Margin = new Thickness(0, 0, -8, 10) };
        summary.Children.Add(SituationCard("SERVER COVERAGE", situation.ServerGaps.Count == 0 ? "Covered all service" : $"Gaps · {situation.ShortageHours:0.#}h",
            $"{situation.RequiredServers} needed for {Rules.TableCapacities.Length} tables", situation.ServerGaps.Count > 0,
            "One Server per four physical tables, whether booked or not. Only the Server role counts.\n" +
            (situation.ServerGaps.Count == 0 ? "Coverage meets the target from 10:00 to 23:00." :
                string.Join("\n", situation.ServerGaps.Select(x => $"{x.Start:HH:mm}–{x.End:HH:mm}: as few as {x.FewestServers}/{situation.RequiredServers} servers")))));
        summary.Children.Add(SituationCard("BARTENDERS", $"{situation.Bartenders} scheduled", "1–2 acceptable each day",
            !situation.BartendersInRange, "Distinct staff with the Bartender role who have a shift overlapping the selected day's service hours. One is acceptable; more than two exceeds the target."));
        summary.Children.Add(SituationCard("TABLE BOOKINGS", situation.Conflicts.Count == 0 ? "No double bookings" :
            $"{situation.Conflicts.Select(x => x.Table).Distinct().Count()} overbooked",
            $"Peak: {situation.Hours.Max(x => x.PeakTables)}/{Rules.TableCapacities.Length} tables", situation.Conflicts.Count > 0,
            situation.Conflicts.Count == 0 ? "No overlapping confirmed or seated bookings on the same table. New conflicting bookings are blocked on save." :
                string.Join("\n", situation.Conflicts.Select(x => $"Table {x.Table:00}: {x.Start:HH:mm}–{x.End:HH:mm}"))));
        summary.Children.Add(SituationCard("DAY TOTAL", $"{situation.Reservations} reservations", $"{situation.Guests} guests planned", false,
            "Daily totals include completed bookings and exclude cancellations. Hourly table/guest counts include only confirmed and seated bookings."));
        top.Children.Add(summary); root.Children.Add(top);
        var footer = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        var hours = new CheckBox { Content = "Full day", IsChecked = fullDay, VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Default: service 10:00–23:00. Show 00:00–24:00 to see prep, closing and overnight work." };
        hours.Click += (_, _) => { fullDay = hours.IsChecked == true; Render(); };
        DockPanel.SetDock(hours, Dock.Right); footer.Children.Add(hours);
        footer.Children.Add(Text("Green: staff · Blue: bookings · Amber: server gaps. Hover or click for details.", 11, Muted));
        root.Children.Add(footer);
        root.Children.Add(new HourlyCalendar(day, fullDay ? 0 : DaySituation.OpeningHour,
            fullDay ? 24 : DaySituation.ClosingHour, lanes, situation));
        PageContent.Children.Add(root);
    }

    private static Border SituationCard(string label, string value, string detail, bool warning, string tip)
    {
        var number = Text(value, 16, Brush(warning ? "#8A4C1E" : "#20533E")); number.FontWeight = FontWeights.SemiBold;
        number.TextWrapping = TextWrapping.NoWrap; number.TextTrimming = TextTrimming.CharacterEllipsis;
        var description = Text(detail, 10, Muted); description.TextWrapping = TextWrapping.NoWrap;
        description.TextTrimming = TextTrimming.CharacterEllipsis;
        return new Border
        {
            Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 8, 0), CornerRadius = new CornerRadius(7),
            Background = Brush(warning ? "#FFF0DD" : "#EDF3E9"), ToolTip = tip,
            Child = Stack(Text(label, 9, Muted), number, description)
        };
    }

    private void Table<T>(IEnumerable<T> rows, Func<T, string> searchable, Func<T> create, Action<T> edit,
        (string Title, string Path, string? Format)[] columns, string subtitle, UIElement? above = null) where T : Record
    {
        var root = new DockPanel();
        var top = new StackPanel();
        DockPanel.SetDock(top, Dock.Top);
        var description = Text(subtitle, 13, Muted); description.Margin = new Thickness(0, 0, 0, 18); top.Children.Add(description);
        if (above is not null) top.Children.Add(above);
        var tools = new DockPanel { Margin = new Thickness(0, 0, 0, 15) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(actions, Dock.Right);
        var grid = new DataGrid { SelectionUnit = DataGridSelectionUnit.FullRow };
        void EditSelected()
        {
            if (grid.SelectedItem is T item) edit(OfficeStore.Clone(item));
        }
        var editButton = Button("Edit", EditSelected); editButton.IsEnabled = false;
        var deleteButton = Button("Delete", () =>
        {
            if (grid.SelectedItem is not T selected) return;
            if (MessageBox.Show(this, "Delete this record? This cannot be undone.", "Confirm deletion", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            try { store.Delete<T>(selected.Id); Saved(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            { MessageBox.Show(this, ex.Message, "Could not delete record", MessageBoxButton.OK, MessageBoxImage.Error); }
        });
        deleteButton.IsEnabled = false;
        grid.SelectionChanged += (_, _) => { editButton.IsEnabled = grid.SelectedItem is T; deleteButton.IsEnabled = grid.SelectedItem is T; };
        grid.MouseDoubleClick += (_, e) => { if (e.OriginalSource is DependencyObject source && FindRow(source) is not null) EditSelected(); };
        actions.Children.Add(editButton); actions.Children.Add(deleteButton);
        actions.Children.Add(Button("+  Add record", () => edit(create()), true)); tools.Children.Add(actions);
        var searchBox = new TextBox { Text = search, Width = 240, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 16, 0), ToolTip = "Search records", VerticalContentAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(searchBox, "Search records");
        tools.Children.Add(searchBox); top.Children.Add(tools); root.Children.Add(top);
        foreach (var (title, path, format) in columns)
        {
            var binding = new Binding(path.TrimStart('@'));
            if (path.StartsWith('@')) binding.Converter = new EmployeeConverter(Data);
            if (format is not null) binding.StringFormat = "{0:" + format + "}";
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = title, Binding = binding, MinWidth = 100,
                Width = new DataGridLength(1, DataGridLengthUnitType.Star)
            });
        }
        var count = Text("", 11, Muted); count.Margin = new Thickness(0, 8, 0, 0);
        DockPanel.SetDock(count, Dock.Bottom); root.Children.Add(count);
        var body = new Grid();
        body.Children.Add(grid);
        var empty = Empty("No records to show", "Add a record, change the filter or clear your search.");
        empty.HorizontalAlignment = HorizontalAlignment.Center; empty.VerticalAlignment = VerticalAlignment.Center; empty.IsHitTestVisible = false;
        body.Children.Add(empty); root.Children.Add(body);
        void Filter()
        {
            var filtered = rows.Where(x => searchable(x).Contains(search, StringComparison.CurrentCultureIgnoreCase)).ToList();
            grid.ItemsSource = filtered;
            empty.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            count.Text = $"{filtered.Count} record(s)  ·  Select a row to edit or delete. Double-click to open.";
        }
        searchBox.TextChanged += (_, _) => { search = searchBox.Text; Filter(); };
        Filter();
        PageContent.Children.Add(root);
    }
    private static DataGridRow? FindRow(DependencyObject source)
    {
        while (source is not DataGridRow)
        {
            source = VisualTreeHelper.GetParent(source);
            if (source is null) return null;
        }
        return (DataGridRow)source;
    }
    private void Open<T>(T record, string title, Action<RecordDialog> populate, Action<RecordDialog> apply) where T : Record
    {
        var dialog = new RecordDialog(this, title, form => { apply(form); store.Save(record); });
        populate(dialog);
        if (dialog.ShowDialog() == true) Saved();
    }
    private void EmployeeField(RecordDialog f, Guid selected)
    {
        var employees = Data.Employees.OrderBy(x => x.Name).ToArray();
        f.Select("employee", "Employee", employees.Select(x => new Choice(x.Id, x.Name + (x.Status == "Inactive" ? " (inactive)" : ""))),
            selected == Guid.Empty && employees.Length > 0 ? employees[0].Id : selected);
    }
    private bool RequireEmployees()
    {
        if (Data.Employees.Count > 0) return true;
        MessageBox.Show(this, "No staff are available in the scheduling roster.", "Staff required", MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }
    private void EditShift(Shift s)
    {
        if (!RequireEmployees()) return;
        Open(s, "Shift", f =>
        {
            EmployeeField(f, s.EmployeeId); f.Date("start date", "Start date", s.Start);
            f.Text("start time", "Start time (24-hour HH:mm)", s.Start.ToString("HH:mm"));
            f.Date("end date", "End date (next day for overnight shifts)", s.End);
            f.Text("end time", "End time (24-hour HH:mm)", s.End.ToString("HH:mm")); f.Text("station", "Station", s.Station);
        }, f =>
        {
            s.EmployeeId = f.Selected<Guid>("employee"); s.Start = f.DateAndTime("start date", "start time");
            s.End = f.DateAndTime("end date", "end time"); s.Station = f.String("station");
        });
    }
    private void EditInventory(InventoryItem i) => Open(i, "Inventory item / batch", f =>
    {
        f.Text("name", "Item name / batch", i.Name);
        f.Select("category", "Category", ["Food", "Beverages", "Utensils", "Supplies"], i.Category);
        f.Number("quantity", "Quantity on hand", i.Quantity); f.Text("unit", "Unit (kg, L, bottles, pieces...)", i.Unit);
        f.Number("reorder", "Reorder alert at or below", i.ReorderAt);
        f.Date("expiry", "Expiry date (required for food; clear for non-perishables)", i.Expiry);
        f.Text("supplier", "Supplier (optional)", i.Supplier);
    }, f =>
    {
        i.Name = f.String("name"); i.Category = f.Selected<string>("category"); i.Quantity = f.Decimal("quantity");
        i.Unit = f.String("unit"); i.ReorderAt = f.Decimal("reorder"); i.Expiry = f.OptionalDate("expiry"); i.Supplier = f.String("supplier");
    });
    private void EditReservation(Reservation r) => Open(r, "Reservation", f =>
    {
        f.Text("guest", "Guest name", r.Guest); f.Text("phone", "Phone (optional)", r.Phone);
        f.Number("party size", "Party size", r.PartySize); f.Date("date", "Reservation date", r.Start);
        f.Text("time", "Time (HH:mm, half-hour slots)", r.Start.ToString("HH:mm"));
        f.Select("duration", "Duration", new[] { 30, 60, 90, 120, 150, 180, 210, 240 }.Select(x => new Choice(x, $"{x} minutes")), r.Minutes);
        f.Select("table", "Table (conflicts checked on save)", Rules.TableCapacities.Select((capacity, index) => new Choice(index + 1, $"Table {index + 1:00} — {capacity} seats")), r.Table);
        f.Select("status", "Status", ["Confirmed", "Seated", "Completed", "Cancelled"], r.Status);
        f.Text("notes", "Notes / dietary requirements (optional)", r.Notes, true);
    }, f =>
    {
        r.Guest = f.String("guest"); r.Phone = f.String("phone"); r.PartySize = f.Integer("party size");
        r.Start = f.DateAndTime("date", "time"); r.Minutes = f.Selected<int>("duration");
        r.Table = f.Selected<int>("table"); r.Status = f.Selected<string>("status"); r.Notes = f.String("notes");
    });
}

public sealed class EmployeeConverter(OfficeData data) : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is Guid id ? data.EmployeeName(id) : "";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
