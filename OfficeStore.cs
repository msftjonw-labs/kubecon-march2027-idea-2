using System.IO;
using System.Text.Json;

namespace RestaurantOffice;

public sealed class OfficeStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    public string FilePath { get; }
    public OfficeData Data { get; private set; }

    public OfficeStore(string path)
    {
        FilePath = path;
        if (File.Exists(path))
        {
            Data = JsonSerializer.Deserialize<OfficeData>(File.ReadAllText(path), JsonOptions)
                ?? throw new InvalidOperationException("The saved data is empty.");
            ValidateData(Data);
            if (Data.SampleCalendarVersion < 1)
                Update(data => SampleData.AddCalendar(data, DateTime.Today));
        }
        else
        {
            Data = SampleData.Create();
            ValidateData(Data);
            Persist(Data);
        }
    }

    private static void ValidateData(OfficeData data)
    {
        if (data.Version != 1 || data.Employees is null || data.Shifts is null || data.Leaves is null ||
            data.Complaints is null || data.Rewards is null || data.Inventory is null || data.Reservations is null)
            throw new InvalidOperationException("Unsupported or incomplete data file.");
        var records = data.Employees.Cast<Record>().Concat(data.Shifts).Concat(data.Leaves)
            .Concat(data.Complaints).Concat(data.Rewards).Concat(data.Inventory).Concat(data.Reservations).ToArray();
        var ids = new HashSet<Guid>();
        foreach (var record in records)
        {
            if (record is null || record.Id == Guid.Empty || !ids.Add(record.Id))
                throw new InvalidOperationException("The data contains missing or duplicate record identifiers.");
        }
        foreach (var record in records) Rules.Validate(record, data);
    }

    public void Save<T>(T record) where T : Record => Update(data =>
    {
        var records = data.Records<T>();
        records.RemoveAll(x => x.Id == record.Id);
        records.Add(record);
    });

    public void Delete<T>(Guid id) where T : Record => Update(data =>
    {
        if (typeof(T) == typeof(Employee) && (data.Shifts.Any(x => x.EmployeeId == id) ||
            data.Leaves.Any(x => x.EmployeeId == id) || data.Complaints.Any(x => x.EmployeeId == id) ||
            data.Rewards.Any(x => x.EmployeeId == id)))
            throw new InvalidOperationException("This staff member has saved records and cannot be deleted.");
        data.Records<T>().RemoveAll(x => x.Id == id);
    });

    private void Update(Action<OfficeData> change)
    {
        var candidate = Clone(Data);
        change(candidate);
        ValidateData(candidate);
        Persist(candidate);
        Data = Clone(candidate);
    }

    public static T Clone<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, JsonOptions), JsonOptions)
        ?? throw new InvalidOperationException("Could not copy the record.");

    private void Persist(OfficeData data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(FilePath))!);
        var temporary = FilePath + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, data, JsonOptions);
                stream.Flush(true);
            }
            if (File.Exists(FilePath))
                File.Replace(temporary, FilePath, FilePath + ".bak");
            else
                File.Move(temporary, FilePath);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}

public static class SampleData
{
    public static OfficeData Create()
    {
        var today = DateTime.Today;
        var maya = new Employee { Name = "Maya Chen", Role = "Head chef" };
        var alex = new Employee { Name = "Alex Morgan", Role = "Floor manager" };
        var sam = new Employee { Name = "Sam Rivera", Role = "Server" };
        var jo = new Employee { Name = "Jo Patel", Role = "Bartender" };
        var data = new OfficeData
        {
            Employees = [maya, alex, sam, jo],
            Shifts =
            [
                new() { EmployeeId = maya.Id, Start = today.AddHours(9), End = today.AddHours(17), Station = "Kitchen" },
                new() { EmployeeId = alex.Id, Start = today.AddHours(14), End = today.AddHours(22), Station = "Dining room" },
                new() { EmployeeId = sam.Id, Start = today.AddHours(16), End = today.AddHours(23), Station = "Terrace" },
                new() { EmployeeId = jo.Id, Start = today.AddHours(15), End = today.AddHours(23), Station = "Bar" }
            ],
            Inventory =
            [
                new() { Name = "Atlantic salmon", Category = "Food", Quantity = 8, Unit = "kg", ReorderAt = 10, Expiry = today.AddDays(1), Supplier = "Harbor Seafood" },
                new() { Name = "Heirloom tomatoes", Category = "Food", Quantity = 16, Unit = "kg", ReorderAt = 5, Expiry = today.AddDays(3), Supplier = "Green Valley Farm" },
                new() { Name = "Fresh cream", Category = "Food", Quantity = 4, Unit = "L", ReorderAt = 6, Expiry = today.AddDays(-1), Supplier = "Meadow Dairy" },
                new() { Name = "Arborio rice", Category = "Food", Quantity = 25, Unit = "kg", ReorderAt = 8, Expiry = today.AddMonths(6), Supplier = "Pantry & Co." },
                new() { Name = "Sparkling water", Category = "Beverages", Quantity = 72, Unit = "bottles", ReorderAt = 24, Expiry = today.AddMonths(8), Supplier = "Spring House" },
                new() { Name = "Dinner plates", Category = "Utensils", Quantity = 86, Unit = "pieces", ReorderAt = 40, Supplier = "Table & Stone" },
                new() { Name = "Linen napkins", Category = "Supplies", Quantity = 18, Unit = "pieces", ReorderAt = 30, Supplier = "Table & Stone" }
            ],
            Reservations =
            [
                new() { Guest = "Olivia Bennett", Phone = "555-0120", PartySize = 4, Table = 5, Start = today.AddHours(18), Minutes = 90, Notes = "Window seat preferred" },
                new() { Guest = "Liam Williams", Phone = "555-0121", PartySize = 2, Table = 2, Start = today.AddHours(18.5), Minutes = 90 },
                new() { Guest = "Sophia Garcia", Phone = "555-0122", PartySize = 6, Table = 9, Start = today.AddHours(19), Minutes = 120, Notes = "Birthday dinner" },
                new() { Guest = "Noah Wilson", Phone = "555-0123", PartySize = 3, Table = 6, Start = today.AddHours(19.5), Minutes = 90 }
            ]
        };
        AddCalendar(data, today);
        return data;
    }

    public static void AddCalendar(OfficeData data, DateTime firstDay)
    {
        if (data.SampleCalendarVersion >= 1) return;
        var roster = new (string Name, string Role, string Station, int From, int Through)[]
        {
            ("Maya Chen", "Head chef", "Kitchen", 9, 17),
            ("Alex Morgan", "Floor manager", "Dining room", 14, 22),
            ("Sam Rivera", "Server", "Lunch service", 11, 15),
            ("Sam Rivera", "Server", "Terrace", 17, 23),
            ("Jo Patel", "Bartender", "Bar", 15, 23),
            ("Isabel Torres", "Sous chef", "Kitchen prep", 10, 18),
            ("Ethan Brooks", "Server", "Lunch service", 12, 16),
            ("Ethan Brooks", "Server", "Dining room", 18, 23),
            ("Nina Park", "Host", "Front desk", 10, 18),
            ("Leo Martin", "Kitchen porter", "Closing & cleanup", 17, 25)
        };
        foreach (var member in roster)
        {
            if (!data.Employees.Any(x => x.Name.Equals(member.Name, StringComparison.OrdinalIgnoreCase)))
                data.Employees.Add(new Employee { Name = member.Name, Role = member.Role });
        }
        var guests = new[]
        {
            "Amelia Ross", "Benjamin Lee", "Charlotte Reed", "Daniel Kim", "Ella Thompson", "Felix Chen",
            "Grace Miller", "Henry Davis", "Isla Evans", "Jack Cooper", "Kai Anderson", "Lily Turner",
            "Mason Clark", "Nora Scott", "Oscar Lewis", "Penelope Hall", "Quinn Adams", "Ruby Walker",
            "Sebastian King", "Tessa Wright", "Uma Bell", "Victor Young", "Willow Green", "Zachary Hill"
        };
        for (var offset = 0; offset < 7; offset++)
        {
            var day = firstDay.Date.AddDays(offset);
            foreach (var member in roster)
            {
                var employee = data.Employees.First(x => x.Name.Equals(member.Name, StringComparison.OrdinalIgnoreCase));
                var from = day.AddHours(member.From);
                var through = day.AddHours(member.Through);
                if (employee.Status == "Active" && !data.Shifts.Any(x => x.EmployeeId == employee.Id &&
                    Rules.Overlaps(from, through, x.Start, x.End)))
                    data.Shifts.Add(new Shift { EmployeeId = employee.Id, Start = from, End = through, Station = member.Station });
            }
            for (var table = 1; table <= Rules.TableCapacities.Length; table++)
            {
                for (var slot = 0; slot < 3; slot++)
                {
                    var from = day.AddHours(slot switch
                    {
                        0 => 11.5 + table % 3 * .5,
                        1 => 17 + table % 4 * .5,
                        _ => 20 + table % 3 * .5
                    });
                    var minutes = slot == 0 ? 60 : (table % 2 == 0 ? 90 : 120);
                    var through = from.AddMinutes(minutes);
                    if (data.Reservations.Any(x => x.Table == table && x.BlocksTable &&
                        Rules.Overlaps(from, through, x.Start, x.End))) continue;
                    var capacity = Rules.TableCapacities[table - 1];
                    var status = (table + slot + offset) % 13 == 0 ? "Cancelled" :
                        through <= DateTime.Now ? "Completed" :
                        from <= DateTime.Now ? "Seated" : "Confirmed";
                    data.Reservations.Add(new Reservation
                    {
                        Guest = guests[(offset * 7 + table * 3 + slot) % guests.Length],
                        Phone = $"555-{100 + offset * 36 + (table - 1) * 3 + slot:0000}",
                        Table = table, PartySize = Math.Max(2, capacity - (table + slot) % 2),
                        Start = from, Minutes = minutes, Status = status,
                        Notes = slot switch
                        {
                            0 => "Sample reservation - lunch",
                            1 => "Sample reservation - dinner; window seat preferred",
                            _ => "Sample reservation - evening service"
                        }
                    });
                }
            }
        }
        data.SampleCalendarVersion = 1;
    }
}
