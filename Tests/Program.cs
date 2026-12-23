using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RestaurantOffice;

internal static class Program
{
    private static int passed;

    [STAThread]
    private static int Main(string[] args)
    {
        var folder = Path.Combine(Path.GetTempPath(), "RestaurantOffice-tests-" + Guid.NewGuid());
        Directory.CreateDirectory(folder);
        try
        {
            var path = Path.Combine(folder, "restaurant.json");
            var store = new OfficeStore(path);
            Check("Sample data is persisted at first launch", File.Exists(path) && store.Data.Employees.Count >= 8);
            Check("Mock calendar contains a full week of busy service",
                store.Data.Shifts.Count >= 60 && store.Data.Reservations.Count >= 200 &&
                Enumerable.Range(0, 7).All(offset =>
                    store.Data.Shifts.Count(x => x.Start.Date == DateTime.Today.AddDays(offset)) >= 8 &&
                    store.Data.Reservations.Count(x => x.Start.Date == DateTime.Today.AddDays(offset)) >= 30));
            Check("Mock reservations use all twelve tables", Enumerable.Range(1, 12).All(table =>
                store.Data.Reservations.Any(x => x.Table == table && x.BlocksTable)));
            Check("Fresh installations do not seed HR records",
                store.Data.Leaves.Count == 0 && store.Data.Complaints.Count == 0 && store.Data.Rewards.Count == 0);
            var original = new OfficeStore(path);
            Check("Stable sample data on reopen", original.Data.Employees[0].Id == store.Data.Employees[0].Id);
            VerifySampleUpgrade(folder);
            VerifyDaySituation();
            var day = DateTime.Today.AddDays(40);

            var booking = new Reservation { Guest = "Test guest", Table = 1, PartySize = 2, Start = day.AddHours(18) };
            store.Save(booking);
            var overlap = new Reservation { Guest = "Conflict", Table = 1, PartySize = 2, Start = day.AddHours(18.5), Minutes = 60 };
            Reject("Overlapping table reservation rejected", () => store.Save(overlap));
            Check("Failed validation changes neither memory nor disk",
                !store.Data.Reservations.Any(x => x.Id == overlap.Id) &&
                !new OfficeStore(path).Data.Reservations.Any(x => x.Id == overlap.Id));
            var adjacent = new Reservation { Guest = "Adjacent", Table = 1, PartySize = 2, Start = booking.End };
            store.Save(adjacent);
            Check("Adjacent time slots are allowed", store.Data.Reservations.Any(x => x.Id == adjacent.Id));
            booking.Notes = "Edited";
            store.Save(booking);
            Check("Editing a reservation does not conflict with itself", store.Data.Reservations.Single(x => x.Id == booking.Id).Notes == "Edited");
            var tooLarge = OfficeStore.Clone(booking); tooLarge.PartySize = 3;
            Reject("Table capacity enforced", () => store.Save(tooLarge));
            var badSlot = OfficeStore.Clone(booking); badSlot.Start = day.AddHours(17).AddMinutes(15);
            Reject("Half-hour slot enforced", () => store.Save(badSlot));
            var late = OfficeStore.Clone(booking); late.Start = day.AddHours(22);
            Reject("Reservation must end before closing", () => store.Save(late));
            var duration = OfficeStore.Clone(booking); duration.Minutes = 45;
            Reject("Half-hour duration enforced", () => store.Save(duration));
            booking.Status = "Cancelled"; store.Save(booking); store.Save(overlap);
            Check("Cancellation releases a table", store.Data.Reservations.Any(x => x.Id == overlap.Id));
            var otherTable = new Reservation { Guest = "Other table", Table = 2, PartySize = 2, Start = overlap.Start };
            store.Save(otherTable);
            Check("Same time at another table allowed", store.Data.Reservations.Any(x => x.Id == otherTable.Id));

            var employee = store.Data.Employees[0];
            var shift = new Shift { EmployeeId = employee.Id, Start = day.AddHours(20), End = day.AddDays(1).AddHours(2), Station = "Kitchen" };
            store.Save(shift);
            var doubleShift = new Shift { EmployeeId = employee.Id, Start = day.AddHours(22), End = day.AddDays(1).AddHours(4), Station = "Bar" };
            Reject("Overnight shift overlap rejected", () => store.Save(doubleShift));
            store.Delete<Shift>(shift.Id);
            Reject("Employee with history cannot be deleted", () => store.Delete<Employee>(employee.Id));

            var food = new InventoryItem { Name = "Milk", Category = "Food", Unit = "L", Quantity = 3, ReorderAt = 3 };
            Reject("Food requires an expiry", () => store.Save(food));
            food.Expiry = DateTime.Today.AddDays(-1); store.Save(food);
            Check("Expired food and inclusive reorder threshold flagged", food.ExpiryStatus == "Expired" && food.StockStatus == "Low stock");
            food.Expiry = DateTime.Today.AddDays(3);
            Check("Three-day expiry reminder is inclusive", food.ExpiryStatus == "Use soon");
            food.Expiry = DateTime.Today.AddDays(4);
            Check("Later expiry is not a reminder", food.ExpiryStatus == "Fresh");
            food.Quantity = -1; Reject("Negative inventory rejected", () => store.Save(food));
            var utensil = new InventoryItem { Name = "Spoons", Category = "Utensils", Quantity = 10, Unit = "pieces" };
            store.Save(utensil);
            Check("Non-perishables do not need expiry", new OfficeStore(path).Data.Inventory.Single(x => x.Id == utensil.Id).Expiry is null);
            store.Delete<InventoryItem>(utensil.Id);
            Check("Deletion persists", !new OfficeStore(path).Data.Inventory.Any(x => x.Id == utensil.Id));
            Check("Backup created on save", File.Exists(path + ".bak"));
            var corruptPath = Path.Combine(folder, "corrupt.json");
            File.WriteAllText(corruptPath, "{broken");
            try { _ = new OfficeStore(corruptPath); throw new Exception("Corrupt file was accepted."); }
            catch (System.Text.Json.JsonException) { Check("Corrupt data is not overwritten", File.ReadAllText(corruptPath) == "{broken"); }
            var incompletePath = Path.Combine(folder, "incomplete.json");
            File.WriteAllText(incompletePath, "{\"Employees\":[null]}");
            Reject("Null records produce an explicit validation error", () => _ = new OfficeStore(incompletePath));
            var wrongVersionPath = Path.Combine(folder, "future.json");
            File.WriteAllText(wrongVersionPath, "{\"Version\":2}");
            Reject("Unknown data versions are rejected", () => _ = new OfficeStore(wrongVersionPath));
            var failedPath = Path.Combine(folder, "unwritable", "restaurant.json");
            var failedStore = new OfficeStore(failedPath);
            File.Delete(failedPath); Directory.Delete(Path.GetDirectoryName(failedPath)!);
            File.WriteAllText(Path.GetDirectoryName(failedPath)!, "blocks directory creation");
            var newEmployee = new Employee { Name = "Unsaved", Role = "Server", MonthlySalary = 1000 };
            try { failedStore.Save(newEmployee); throw new Exception("Expected save error."); }
            catch (IOException) { Check("Disk failure leaves in-memory state unchanged", failedStore.Data.Employees.All(x => x.Id != newEmployee.Id)); }

            var uiData = SampleData.Create();
            uiData.Shifts.Clear(); uiData.Reservations.Clear();
            var uiPath = Path.Combine(folder, "ui.json");
            File.WriteAllText(uiPath, JsonSerializer.Serialize(uiData));
            UiSmoke(new OfficeStore(uiPath), args.FirstOrDefault());
            Console.WriteLine($"\nPASS: {passed} checks");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { Directory.Delete(folder, true); }
    }

    private static void VerifySampleUpgrade(string folder)
    {
        var staff = new Employee { Name = "Maya Chen", Role = "Custom chef", MonthlySalary = 5100 };
        var inactive = new Employee { Name = "Jo Patel", Role = "Bartender", Status = "Inactive" };
        var shift = new Shift { EmployeeId = staff.Id, Start = DateTime.Today.AddHours(9), End = DateTime.Today.AddHours(17), Station = "Custom kitchen" };
        var booking = new Reservation { Guest = "Existing guest", Table = 1, Start = DateTime.Today.AddHours(12), Minutes = 90, Notes = "Keep this note" };
        var inventory = new InventoryItem { Name = "Existing stock", Category = "Utensils", Quantity = 99, Unit = "pieces" };
        var leave = new Leave { EmployeeId = staff.Id, From = DateTime.Today, Through = DateTime.Today, Reason = "Archived leave", Status = "Approved" };
        var complaint = new Complaint { EmployeeId = staff.Id, Subject = "Archived subject", Details = "Archived notes" };
        var reward = new Reward { EmployeeId = staff.Id, Reason = "Archived reward", Amount = 75 };
        var legacy = new OfficeData
        {
            Employees = [staff, inactive], Shifts = [shift], Reservations = [booking], Inventory = [inventory],
            Leaves = [leave], Complaints = [complaint], Rewards = [reward]
        };
        var path = Path.Combine(folder, "legacy.json");
        var before = JsonSerializer.Serialize(legacy);
        File.WriteAllText(path, before);
        var upgraded = new OfficeStore(path);
        Check("Existing installations receive more mock shifts and reservations",
            upgraded.Data.Shifts.Count > legacy.Shifts.Count + 40 && upgraded.Data.Reservations.Count > legacy.Reservations.Count + 200);
        Check("Sample upgrade preserves existing shifts, reservations and inventory",
            JsonSerializer.Serialize(upgraded.Data.Shifts.Single(x => x.Id == shift.Id)) == JsonSerializer.Serialize(shift) &&
            JsonSerializer.Serialize(upgraded.Data.Reservations.Single(x => x.Id == booking.Id)) == JsonSerializer.Serialize(booking) &&
            JsonSerializer.Serialize(upgraded.Data.Inventory.Single()) == JsonSerializer.Serialize(inventory));
        Check("Sample upgrade reuses existing staff without altering them",
            upgraded.Data.Employees.Count(x => x.Name == staff.Name) == 1 &&
            JsonSerializer.Serialize(upgraded.Data.Employees.Single(x => x.Id == staff.Id)) == JsonSerializer.Serialize(staff));
        Check("Inactive staff are not reactivated or assigned mock shifts",
            upgraded.Data.Employees.Single(x => x.Id == inactive.Id).Status == "Inactive" &&
            upgraded.Data.Shifts.All(x => x.EmployeeId != inactive.Id));
        Check("Removed HR data is retained as an archive",
            JsonSerializer.Serialize(upgraded.Data.Leaves.Single()) == JsonSerializer.Serialize(leave) &&
            JsonSerializer.Serialize(upgraded.Data.Complaints.Single()) == JsonSerializer.Serialize(complaint) &&
            JsonSerializer.Serialize(upgraded.Data.Rewards.Single()) == JsonSerializer.Serialize(reward));
        Check("Sample upgrade backs up the original data file", File.ReadAllText(path + ".bak") == before);
        var saved = File.ReadAllText(path);
        _ = new OfficeStore(path);
        Check("Reopening does not duplicate or resave mock data", File.ReadAllText(path) == saved);
        var sampleId = upgraded.Data.Reservations.First(x => x.Id != booking.Id).Id;
        upgraded.Delete<Reservation>(sampleId);
        var reopened = new OfficeStore(path);
        Check("Deleted mock records do not reappear after restart", reopened.Data.Reservations.All(x => x.Id != sampleId));
        var eveningShift = new Shift { EmployeeId = staff.Id, Start = DateTime.Today.AddHours(18), End = DateTime.Today.AddHours(22), Station = "Dining room" };
        reopened.Save(eveningShift);
        Check("Archived HR leave no longer restricts calendar scheduling", reopened.Data.Shifts.Any(x => x.Id == eveningShift.Id));
    }

    private static void VerifyDaySituation()
    {
        var day = DateTime.Today;
        var data = new OfficeData();
        for (var index = 0; index < 3; index++)
        {
            var server = new Employee { Name = $"Server {index}", Role = index == 0 ? "server" : "Server" };
            data.Employees.Add(server);
            data.Shifts.Add(new Shift { EmployeeId = server.Id, Start = day.AddHours(10), End = day.AddHours(23) });
        }
        var situation = DaySituation.Analyze(data, day);
        Check("Three servers cover twelve physical tables even without any bookings",
            situation.RequiredServers == 3 && situation.ServerGaps.Count == 0);
        var third = data.Shifts[2];
        third.Start = day.AddHours(10.25);
        situation = DaySituation.Analyze(data, day);
        Check("Coverage detects exact quarter-hour gaps and worst hourly coverage",
            situation.ServerGaps is [{ Start: var gapStart, End: var gapEnd, FewestServers: 2 }] &&
            gapStart == day.AddHours(10) && gapEnd == day.AddHours(10.25) &&
            situation.ShortageHours == .25 && situation.Hours[10].FewestServers == 2 && situation.Hours[11].FewestServers == 3);
        data.Shifts.Add(new Shift { EmployeeId = third.EmployeeId, Start = day.AddDays(-1).AddHours(23), End = third.Start });
        Check("Overnight carry-in and adjacent handoffs leave no false coverage gap",
            DaySituation.Analyze(data, day).ServerGaps.Count == 0);
        data.Shifts.Add(OfficeStore.Clone(third));
        Check("Duplicate shifts never inflate staff or server counts",
            DaySituation.Analyze(data, day).Hours[11] is { FewestServers: 3, MostStaff: 3 });
        data.Employees[0].Role = "Floor manager";
        situation = DaySituation.Analyze(data, day);
        Check("Managers do not count as servers and shortages merge across event boundaries",
            situation.ServerGaps.Count == 1 && situation.ShortageHours == 13 && situation.ServerGaps[0].FewestServers == 2);
        Check("Zero bartenders needs attention", !situation.BartendersInRange);
        var bartender = new Employee { Name = "Bartender one", Role = "Bartender" };
        data.Employees.Add(bartender);
        data.Shifts.Add(new Shift { EmployeeId = bartender.Id, Start = day.AddHours(15), End = day.AddHours(19) });
        data.Shifts.Add(new Shift { EmployeeId = bartender.Id, Start = day.AddHours(19), End = day.AddHours(23) });
        situation = DaySituation.Analyze(data, day);
        Check("One daily bartender with split shifts is acceptable without continuous coverage",
            situation.Bartenders == 1 && situation.BartendersInRange);
        for (var index = 2; index <= 3; index++)
        {
            var extra = new Employee { Name = $"Bartender {index}", Role = "Bartender" };
            data.Employees.Add(extra);
            data.Shifts.Add(new Shift { EmployeeId = extra.Id, Start = day.AddHours(10), End = day.AddHours(11) });
            situation = DaySituation.Analyze(data, day);
            Check($"{index} distinct daily bartenders has the correct acceptable-range result",
                situation.Bartenders == index && situation.BartendersInRange == (index == 2));
        }
        var outside = new Employee { Name = "Prep only", Role = "Bartender" };
        data.Employees.Add(outside);
        data.Shifts.Add(new Shift { EmployeeId = outside.Id, Start = day, End = day.AddHours(10) });
        Check("Outside-service-only bartenders do not count", DaySituation.Analyze(data, day).Bartenders == 3);

        data.Reservations =
        [
            new Reservation { Table = 1, Start = day.AddHours(11), Minutes = 60 },
            new Reservation { Table = 1, Start = day.AddHours(12), Minutes = 60 }
        ];
        situation = DaySituation.Analyze(data, day);
        Check("Adjacent same-table bookings are not overbooking", situation.Conflicts.Count == 0);
        data.Reservations.Add(new Reservation { Table = 2, Start = day.AddHours(11.5), Minutes = 60 });
        data.Reservations.Add(new Reservation { Table = 3, Start = day.AddHours(12.5), Minutes = 30 });
        situation = DaySituation.Analyze(data, day);
        Check("Hourly demand uses true concurrency rather than summing disjoint bookings",
            situation.Hours[12].PeakTables == 2 && situation.Hours[12].PeakGuests == 4);
        var conflicting = new Reservation { Table = 1, Start = day.AddHours(11.5), Minutes = 60 };
        data.Reservations.Add(conflicting);
        situation = DaySituation.Analyze(data, day);
        Check("Same-table overbooking is flagged even far below total table capacity",
            situation.Conflicts.Count == 2 && situation.Conflicts.All(x => x.Table == 1) &&
            situation.Hours[11].HasConflict && situation.Hours[11].PeakTables == 2);
        conflicting.Status = "Cancelled";
        situation = DaySituation.Analyze(data, day);
        Check("Cancelled bookings affect neither conflicts nor daily totals",
            situation.Conflicts.Count == 0 && situation.Reservations == 4 && situation.Guests == 8);
        conflicting.Status = "Completed";
        situation = DaySituation.Analyze(data, day);
        Check("Completed history remains in daily totals but releases hourly capacity",
            situation.Conflicts.Count == 0 && situation.Reservations == 5 && situation.Guests == 10 &&
            situation.Hours[12].PeakGuests == 4);
        data.Reservations = Enumerable.Range(1, 12).Select(table =>
            new Reservation { Table = table, Start = day.AddHours(18), Minutes = 60 }).ToList();
        situation = DaySituation.Analyze(data, day);
        Check("Twelve simultaneously booked distinct tables are full, not overbooked",
            situation.Conflicts.Count == 0 && situation.Hours[18].PeakTables == 12);
    }

    private static void UiSmoke(OfficeStore store, string? screenshotFolder)
    {
        var today = DateTime.Today;
        var overnightEmployee = new Employee { Name = "Overnight Cook", Role = "Kitchen" };
        store.Save(overnightEmployee);
        store.Save(new Shift
        {
            EmployeeId = overnightEmployee.Id, Start = today.AddDays(-1).AddHours(22),
            End = today.AddHours(12.5), Station = "Breakfast prep"
        });
        store.Save(new Shift
        {
            EmployeeId = overnightEmployee.Id, Start = today.AddHours(23), End = today.AddDays(1).AddHours(3), Station = "Cleanup"
        });
        var halfHourBooking = new Reservation { Guest = "Half-hour test", Table = 12, Start = today.AddHours(10.5), Minutes = 60 };
        store.Save(halfHourBooking);
        store.Save(new Reservation { Guest = "Cancelled test", Table = 12, Start = today.AddHours(11.5), Minutes = 30, Status = "Cancelled" });
        store.Save(new Reservation { Guest = "Completed test", Table = 12, Start = today.AddHours(12.5), Minutes = 30, Status = "Completed" });
        store.Save(new Reservation { Guest = "Rebooked table", Table = 12, Start = today.AddHours(12.5), Minutes = 30 });
        store.Save(new Employee { Name = "UI Test Employee", Role = "Server" });
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/RestaurantOffice;component/Theme.xaml")
        });
        var window = new MainWindow(store);
        window.Show();
        window.UpdateLayout();
        Check("App opens directly to Calendar", window.IsVisible &&
            ((TextBlock)window.FindName("PageTitle")).Text == "Calendar" && Descendants<HourlyCalendar>(window).Count() == 1);
        void Capture(string name, Window? target = null)
        {
            if (screenshotFolder is null) return;
            target ??= window;
            target.Dispatcher.Invoke(target.UpdateLayout, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Directory.CreateDirectory(screenshotFolder);
            var bitmap = new RenderTargetBitmap((int)target.ActualWidth, (int)target.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(target);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(screenshotFolder, name + ".png"));
            encoder.Save(file);
        }
        void Click(string content)
        {
            var button = Descendants<Button>(window).Single(x => x.Content is string s && s == content);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
        }
        void Navigate(string name)
        {
            var button = Descendants<Button>(window).Single(x => AutomationProperties.GetName(x) == name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
        }
        var navNames = new[] { "Inventory", "Calendar" };
        Check("Only Inventory and Calendar sections remain", ((StackPanel)window.FindName("Navigation")).Children.Count == 2 &&
            !Descendants<Button>(window).Any(x => AutomationProperties.GetName(x) is "Human resources" or "Overview"));
        Check("HR actions are removed from the app", !Descendants<Button>(window).Any(x =>
            x.Content is string title && title is "Employees" or "Leave" or "Complaints" or "Rewards"));
        var navButtons = navNames.Select(name => Descendants<Button>(window).Single(x => AutomationProperties.GetName(x) == name)).ToArray();
        Check("Sidebar template left-aligns all navigation content", navButtons.All(button =>
            Descendants<ContentPresenter>(button).Single().HorizontalAlignment == HorizontalAlignment.Left));
        var labelPositions = navNames.Select((name, index) => Descendants<TextBlock>(navButtons[index])
            .Single(x => x.Text == name).TranslatePoint(new Point(), window).X).ToArray();
        Check("Sidebar labels share the same left edge", labelPositions.Max() - labelPositions.Min() < .1);
        Navigate("Inventory");
        var inventoryGrid = Descendants<DataGrid>(window).Single();
        var search = Descendants<TextBox>(window).Single(x => Equals(x.ToolTip, "Search records"));
        search.Text = "not-a-real-item";
        Check("Inventory search filters rows", inventoryGrid.Items.Count == 0);
        search.Text = "salmon";
        Check("Inventory search finds matching item", inventoryGrid.Items.Count == 1);
        inventoryGrid.SelectedIndex = 0;
        Check("Inventory selection enables edit", Descendants<Button>(window).Single(x => Equals(x.Content, "Edit")).IsEnabled);
        Capture("inventory");
        Navigate("Calendar");
        var reservationCalendar = Descendants<HourlyCalendar>(window).Single();
        Check("Calendar shows shifts and reservations simultaneously",
            CalendarBlocks(reservationCalendar, CalendarEntryType.Shift).Length > 0 &&
            CalendarBlocks(reservationCalendar, CalendarEntryType.Reservation).Length > 0);
        Check("Calendar offers both shift and reservation creation",
            Descendants<Button>(window).Any(x => Equals(x.Content, "+  Add shift")) &&
            Descendants<Button>(window).Any(x => Equals(x.Content, "+  Add reservation")));
        Check("Default calendar focuses on service without inventory distractions",
            Descendants<TextBlock>(reservationCalendar).Any(x => x.Text == "10:00") &&
            Descendants<TextBlock>(reservationCalendar).Any(x => x.Text == "23:00") &&
            !Descendants<TextBlock>(reservationCalendar).Any(x => x.Text == "00:00") &&
            ((Border)window.FindName("AlertBanner")).Visibility == Visibility.Collapsed);
        Check("Daily summary explains the physical-table staffing target",
            Descendants<TextBlock>(window).Any(x => x.Text == "3 needed for 12 tables") &&
            Descendants<TextBlock>(window).Any(x => x.Text == "1–2 acceptable each day") &&
            Descendants<TextBlock>(window).Any(x => x.Text == "No double bookings"));
        var serviceCarry = CalendarBlocks(reservationCalendar, CalendarEntryType.Shift).Single();
        var serviceWidth = ((Canvas)VisualTreeHelper.GetParent(serviceCarry)).Width;
        Check("Service view clips prep work accurately and marks hidden hours",
            Math.Abs(Canvas.GetLeft(serviceCarry) - 1) < .1 &&
            Math.Abs(serviceCarry.Width - (150d / 780 * serviceWidth - 2)) < .1 &&
            Descendants<TextBlock>(serviceCarry).Single().Text.StartsWith("< "));
        Capture("calendar-service");
        var fullDay = Descendants<CheckBox>(window).Single(x => Equals(x.Content, "Full day"));
        fullDay.IsChecked = true; fullDay.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent)); window.UpdateLayout();
        reservationCalendar = Descendants<HourlyCalendar>(window).Single();
        var staffBlocks = CalendarBlocks(reservationCalendar, CalendarEntryType.Shift);
        Check("Combined calendar shows both carry-in and overnight shifts",
            staffBlocks.Any(x => ((CalendarEntry)x.DataContext).Title.Contains("Breakfast prep")) &&
            staffBlocks.Any(x => ((CalendarEntry)x.DataContext).Title.Contains("Cleanup")));
        Check("Optional full-day view includes hours outside service",
            Descendants<TextBlock>(reservationCalendar).Any(x => x.Text == "00:00") &&
            Descendants<TextBlock>(reservationCalendar).Any(x => x.Text == "24:00"));
        Check("Combined calendar includes all twelve table rows", Descendants<Button>(reservationCalendar).Count(x =>
            x.Content is StackPanel panel && panel.Children.OfType<TextBlock>().FirstOrDefault()?.Text.StartsWith("Table ") == true) == 12);
        var reservationBlocks = CalendarBlocks(reservationCalendar, CalendarEntryType.Reservation);
        Check("Reservation calendar includes bookings for the selected date",
            reservationBlocks.Length == store.Data.Reservations.Count(x => x.Start.Date == today && x.Status != "Cancelled"));
        Check("Cancelled bookings do not occupy calendar slots", !reservationBlocks.Any(x => ((CalendarEntry)x.DataContext).Title.Contains("Cancelled test")));
        var halfHourBlock = reservationBlocks.Single(x => ((CalendarEntry)x.DataContext).Title.Contains("Half-hour test"));
        var tableWidth = ((Canvas)VisualTreeHelper.GetParent(halfHourBlock)).ActualWidth;
        Check("Half-hour reservation starts and durations are proportionally positioned",
            Math.Abs(Canvas.GetLeft(halfHourBlock) - (630d / 1440 * tableWidth + 1)) < .1 &&
            Math.Abs(halfHourBlock.Width - (60d / 1440 * tableWidth - 2)) < .1);
        var completed = reservationBlocks.Single(x => ((CalendarEntry)x.DataContext).Title.Contains("Completed test"));
        var rebooked = reservationBlocks.Single(x => ((CalendarEntry)x.DataContext).Title.Contains("Rebooked table"));
        Check("Completed history and rebooked slots stay separately visible", Math.Abs(Canvas.GetTop(completed) - Canvas.GetTop(rebooked)) >= completed.Height);
        var calendarCarryIn = staffBlocks.Single(x => ((CalendarEntry)x.DataContext).Title.Contains("Breakfast prep"));
        Check("Staff and table blocks use exactly the same hourly axis",
            Math.Abs(((Canvas)VisualTreeHelper.GetParent(calendarCarryIn)).Width - ((Canvas)VisualTreeHelper.GetParent(completed)).Width) < .1 &&
            Math.Abs(calendarCarryIn.TranslatePoint(new Point(), reservationCalendar).X - Canvas.GetLeft(calendarCarryIn) -
                (completed.TranslatePoint(new Point(), reservationCalendar).X - Canvas.GetLeft(completed))) < .1 &&
            Math.Abs(Canvas.GetLeft(completed) - (Canvas.GetLeft(calendarCarryIn) + calendarCarryIn.Width) - 2) < .1);
        Check("Staff and table bookings have distinguishable colors", !Equals(
            ((SolidColorBrush)calendarCarryIn.Background).Color, ((SolidColorBrush)halfHourBlock.Background).Color));
        Capture("calendar");
        window.Width = 1050; window.Height = 700; window.UpdateLayout();
        var schedule = Descendants<ScrollViewer>(reservationCalendar).Single(x => AutomationProperties.GetName(x) == "Tables schedule");
        var staffSchedule = Descendants<ScrollViewer>(reservationCalendar).Single(x => AutomationProperties.GetName(x) == "Staff schedule");
        Check("Both staff and tables remain visible at minimum window size",
            staffSchedule.ActualHeight >= 50 && schedule.ActualHeight >= 50 &&
            staffSchedule.TranslatePoint(new Point(), window).Y > 0 &&
            schedule.TranslatePoint(new Point(0, schedule.ActualHeight), window).Y <= window.ActualHeight);
        Check("Full day's hours fit without horizontal scrolling even at minimum size",
            staffSchedule.ExtentWidth <= staffSchedule.ViewportWidth + 1 &&
            schedule.ExtentWidth <= schedule.ViewportWidth + 1);
        var staffTop = staffSchedule.TranslatePoint(new Point(), window).Y;
        schedule.ScrollToBottom(); window.UpdateLayout(); window.UpdateLayout();
        var labelScroll = Descendants<ScrollViewer>(reservationCalendar).Single(x => x.Content is StackPanel labels &&
            labels.Children.OfType<Button>().Any(b => b.Content is StackPanel caption &&
                caption.Children.OfType<TextBlock>().FirstOrDefault()?.Text == "Table 01"));
        Check("Table labels stay aligned while staff remain pinned in view",
            Math.Abs(labelScroll.VerticalOffset - schedule.VerticalOffset) < .1 &&
            Math.Abs(staffTop - staffSchedule.TranslatePoint(new Point(), window).Y) < .1);
        Capture("calendar-small");
        window.Width = 1400; window.Height = 900;
        Descendants<DatePicker>(window).Single().SelectedDate = today.AddDays(1); window.UpdateLayout();
        Check("One date selection filters reservations and carries overnight staff forward",
            CalendarBlocks(window, CalendarEntryType.Reservation).Length == 0 &&
            CalendarBlocks(window, CalendarEntryType.Shift).Count(x => ((CalendarEntry)x.DataContext).Title.Contains("Cleanup")) == 1 &&
            !CalendarBlocks(window, CalendarEntryType.Shift).Any(x => ((CalendarEntry)x.DataContext).Title.Contains("Breakfast prep")));
        var reservationDialogOpened = false;
        window.Dispatcher.BeginInvoke(new Action(() =>
        {
            var dialog = app.Windows.OfType<RecordDialog>().Single();
            reservationDialogOpened = true;
            Descendants<TextBox>(dialog).First().Text = "Calendar guest";
            Descendants<Button>(dialog).Single(x => Equals(x.Content, "Save record")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        var table12 = Descendants<Button>(Descendants<HourlyCalendar>(window).Single()).Single(x =>
            x.Content is StackPanel panel && panel.Children.OfType<TextBlock>().FirstOrDefault()?.Text == "Table 12");
        table12.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); window.UpdateLayout();
        Check("Table label opens a reservation dialog", reservationDialogOpened);
        var createdBooking = store.Data.Reservations.SingleOrDefault(x => x.Guest == "Calendar guest")
            ?? throw new Exception("Calendar booking was not saved; guests: " + string.Join(", ", store.Data.Reservations.Select(x => x.Guest)));
        Check("Clicking a table creates a booking for the selected table and date",
            createdBooking.Table == 12 && createdBooking.Start == today.AddDays(1).AddHours(10));
        window.Dispatcher.BeginInvoke(new Action(() =>
        {
            var dialog = app.Windows.OfType<RecordDialog>().Single();
            Descendants<TextBox>(dialog).First().Text = "Updated calendar guest";
            Descendants<Button>(dialog).Single(x => Equals(x.Content, "Save record")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        CalendarBlocks(window, CalendarEntryType.Reservation).Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); window.UpdateLayout();
        Check("Clicking a calendar block edits the existing booking",
            store.Data.Reservations.Single(x => x.Id == createdBooking.Id).Guest == "Updated calendar guest");
        window.Dispatcher.BeginInvoke(new Action(() =>
        {
            var dialog = app.Windows.OfType<RecordDialog>().Single();
            Descendants<TextBox>(dialog).Last().Text = "Dining room";
            Descendants<Button>(dialog).Single(x => Equals(x.Content, "Save record")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        var staffRow = Descendants<Button>(Descendants<HourlyCalendar>(window).Single()).Single(x =>
            x.Content is StackPanel panel && panel.Children.OfType<TextBlock>().FirstOrDefault()?.Text == "UI Test Employee");
        staffRow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); window.UpdateLayout();
        var createdShift = store.Data.Shifts.Single(x => x.EmployeeId == store.Data.Employees.Single(e => e.Name == "UI Test Employee").Id);
        Check("Staff row creates a shift on the shared selected date", createdShift.Start == today.AddDays(1).AddHours(10) &&
            createdShift.Station == "Dining room");
        window.Dispatcher.BeginInvoke(new Action(() =>
        {
            var dialog = app.Windows.OfType<RecordDialog>().Single();
            Descendants<TextBox>(dialog).Last().Text = "Terrace";
            Descendants<Button>(dialog).Single(x => Equals(x.Content, "Save record")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        CalendarBlocks(window, CalendarEntryType.Shift).Single(x => ((CalendarEntry)x.DataContext).Title.Contains("UI Test Employee"))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); window.UpdateLayout();
        Check("Shift block opens the shift editor without changing reservations",
            store.Data.Shifts.Single(x => x.Id == createdShift.Id).Station == "Terrace" &&
            store.Data.Reservations.Single(x => x.Id == createdBooking.Id).Guest == "Updated calendar guest");
        Click("List");
        Check("Reservation list remains available with selected date", Descendants<DataGrid>(window).Single().Items.Count ==
            store.Data.Reservations.Count(x => x.Start.Date == today.AddDays(1)));
        Descendants<DatePicker>(window).Single().SelectedDate = today; window.UpdateLayout();
        Check("Reservation list retains cancelled bookings", Descendants<DataGrid>(window).Single().Items.Count ==
            store.Data.Reservations.Count(x => x.Start.Date == DateTime.Today));
        Descendants<ComboBox>(window).Single(x => Equals(x.ToolTip, "Calendar records")).SelectedItem = "Shifts"; window.UpdateLayout();
        Check("Shift list is available from the shared Calendar section", Descendants<DataGrid>(window).Single().Items.Count == store.Data.Shifts.Count);
        var shiftSearch = Descendants<TextBox>(window).Single(x => Equals(x.ToolTip, "Search records"));
        shiftSearch.Text = "Terrace";
        Check("Moved shift list retains search", Descendants<DataGrid>(window).Single().Items.Count ==
            store.Data.Shifts.Count(x => x.Station.Contains("Terrace")));
        Click("Calendar");
        Check("Returning from lists restores the combined calendar and shared date",
            Descendants<DatePicker>(window).Single().SelectedDate == today && Descendants<HourlyCalendar>(window).Count() == 1 &&
            CalendarBlocks(window, CalendarEntryType.Reservation).Length > 0 && CalendarBlocks(window, CalendarEntryType.Shift).Length > 0);
        var demoStore = new OfficeStore(Path.Combine(Path.GetDirectoryName(store.FilePath)!, "demo-ui.json"));
        var demoWindow = new MainWindow(demoStore);
        demoWindow.Show(); demoWindow.UpdateLayout();
        Check("Expanded mock data appears in the live calendar",
            CalendarBlocks(demoWindow, CalendarEntryType.Shift).Length >= 8 &&
            CalendarBlocks(demoWindow, CalendarEntryType.Reservation).Length >= 28);
        var demoPanes = Descendants<ScrollViewer>(demoWindow).Where(x => AutomationProperties.GetName(x) is "Staff schedule" or "Tables schedule").ToArray();
        Check("Entire mock staffing roster and all twelve tables fit at normal window size without scrolling",
            demoPanes.Length == 2 && demoPanes.All(x => x.ScrollableHeight <= 1 && x.ExtentWidth <= x.ViewportWidth + 1));
        Check("Every mock shift and reservation block is visible simultaneously",
            CalendarBlocks(demoWindow).All(block =>
            {
                var pane = demoPanes.Single(x => AutomationProperties.GetName(x) ==
                    (((CalendarEntry)block.DataContext).Type == CalendarEntryType.Shift ? "Staff schedule" : "Tables schedule"));
                var point = block.TranslatePoint(new Point(), pane);
                return point.Y >= -1 && point.Y + block.ActualHeight <= pane.ViewportHeight + 1 && block.ActualHeight >= 18;
            }));
        Capture("sample-calendar", demoWindow);
        demoWindow.Width = 1050; demoWindow.Height = 700;
        demoWindow.UpdateLayout(); demoWindow.UpdateLayout();
        var clockLabels = Descendants<TextBlock>(Descendants<HourlyCalendar>(demoWindow).Single())
            .Where(x => x.Parent is Canvas && x.Text.EndsWith(":00") && x.Visibility == Visibility.Visible).ToArray();
        Check("Hour labels do not collide at minimum window size",
            clockLabels.Zip(clockLabels.Skip(1), (left, right) =>
            {
                var leftWidth = new FormattedText(left.Text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface(left.FontFamily, left.FontStyle, left.FontWeight, left.FontStretch), left.FontSize, left.Foreground,
                    VisualTreeHelper.GetDpi(left).PixelsPerDip).Width;
                var rightWidth = new FormattedText(right.Text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface(right.FontFamily, right.FontStyle, right.FontWeight, right.FontStretch), right.FontSize, right.Foreground,
                    VisualTreeHelper.GetDpi(right).PixelsPerDip).Width;
                var leftEdge = Canvas.GetLeft(left) + (left.TextAlignment == TextAlignment.Center ? (left.Width - leftWidth) / 2 : 0);
                var rightEdge = Canvas.GetLeft(right) + (right.TextAlignment == TextAlignment.Right ? right.Width - rightWidth : (right.Width - rightWidth) / 2);
                return leftEdge + leftWidth + 1 <= rightEdge;
            }).All(x => x));
        Capture("sample-calendar-small", demoWindow);
        demoWindow.Close();
        window.Close();
        app.Shutdown();
    }

    private static Button[] CalendarBlocks(DependencyObject root, CalendarEntryType? type = null) =>
        Descendants<Button>(root).Where(x => x.DataContext is CalendarEntry entry && (type is null || entry.Type == type)).ToArray();

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T result) yield return result;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }
    private static void Check(string name, bool condition)
    {
        if (!condition) throw new Exception("FAIL: " + name);
        passed++; Console.WriteLine("PASS: " + name);
    }
    private static void Reject(string name, Action action)
    {
        try { action(); }
        catch (InvalidOperationException) { Check(name, true); return; }
        throw new Exception("FAIL: " + name);
    }
}
