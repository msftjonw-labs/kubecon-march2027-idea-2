using System.Text.Json.Serialization;

namespace RestaurantOffice;

public abstract class Record
{
    public Guid Id { get; set; } = Guid.NewGuid();
}

public sealed class Employee : Record
{
    public string Name { get; set; } = "";
    public string Role { get; set; } = "";
    public string Phone { get; set; } = "";
    public decimal MonthlySalary { get; set; }
    public string Status { get; set; } = "Active";
}

public sealed class Shift : Record
{
    public Guid EmployeeId { get; set; }
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public string Station { get; set; } = "";
}

public sealed class Leave : Record
{
    public Guid EmployeeId { get; set; }
    public DateTime From { get; set; }
    public DateTime Through { get; set; }
    public string Reason { get; set; } = "";
    public string Status { get; set; } = "Pending";
}

public sealed class Complaint : Record
{
    public Guid EmployeeId { get; set; }
    public DateTime Date { get; set; } = DateTime.Today;
    public string Subject { get; set; } = "";
    public string Details { get; set; } = "";
    public string Status { get; set; } = "Open";
}

public sealed class Reward : Record
{
    public Guid EmployeeId { get; set; }
    public DateTime Date { get; set; } = DateTime.Today;
    public string Reason { get; set; } = "";
    public decimal Amount { get; set; }
}

public sealed class InventoryItem : Record
{
    public string Name { get; set; } = "";
    public string Category { get; set; } = "Food";
    public decimal Quantity { get; set; }
    public string Unit { get; set; } = "kg";
    public decimal ReorderAt { get; set; }
    public DateTime? Expiry { get; set; }
    public string Supplier { get; set; } = "";
    [JsonIgnore] public string StockStatus => Quantity <= ReorderAt ? "Low stock" : "In stock";
    [JsonIgnore] public string ExpiryStatus => Expiry is null ? "No expiry" :
        Expiry.Value.Date < DateTime.Today ? "Expired" :
        Expiry.Value.Date <= DateTime.Today.AddDays(3) ? "Use soon" : "Fresh";
}

public sealed class Reservation : Record
{
    public string Guest { get; set; } = "";
    public string Phone { get; set; } = "";
    public int PartySize { get; set; } = 2;
    public int Table { get; set; } = 1;
    public DateTime Start { get; set; }
    public int Minutes { get; set; } = 90;
    public string Status { get; set; } = "Confirmed";
    public string Notes { get; set; } = "";
    [JsonIgnore] public DateTime End => Start.AddMinutes(Minutes);
    [JsonIgnore] public bool BlocksTable => Status is "Confirmed" or "Seated";
}

public sealed class OfficeData
{
    public int Version { get; set; } = 1;
    public int SampleCalendarVersion { get; set; }
    public List<Employee> Employees { get; set; } = [];
    public List<Shift> Shifts { get; set; } = [];
    public List<Leave> Leaves { get; set; } = [];
    public List<Complaint> Complaints { get; set; } = [];
    public List<Reward> Rewards { get; set; } = [];
    public List<InventoryItem> Inventory { get; set; } = [];
    public List<Reservation> Reservations { get; set; } = [];

    public List<T> Records<T>() where T : Record => (List<T>)(object)(typeof(T).Name switch
    {
        nameof(Employee) => Employees,
        nameof(Shift) => (object)Shifts,
        nameof(Leave) => Leaves,
        nameof(Complaint) => Complaints,
        nameof(Reward) => Rewards,
        nameof(InventoryItem) => Inventory,
        nameof(Reservation) => Reservations,
        _ => throw new InvalidOperationException("Unsupported record type.")
    });

    public string EmployeeName(Guid id) => Employees.FirstOrDefault(e => e.Id == id)?.Name ?? "(removed employee)";
}

public static class Rules
{
    public static readonly int[] TableCapacities = [2, 2, 2, 2, 4, 4, 4, 4, 6, 6, 8, 8];
    public static bool Overlaps(DateTime start, DateTime end, DateTime otherStart, DateTime otherEnd) =>
        start < otherEnd && otherStart < end;

    public static void Validate(Record record, OfficeData data)
    {
        void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
        void EmployeeExists(Guid id) => Require(data.Employees.Any(e => e.Id == id), "Select an existing employee.");
        void Text(string value, string label) => Require(!string.IsNullOrWhiteSpace(value), $"{label} is required.");
        switch (record)
        {
            case Employee e:
                Text(e.Name, "Name"); Text(e.Role, "Role");
                Require(e.Status is "Active" or "Inactive", "Invalid employee status.");
                break;
            case Shift s:
                EmployeeExists(s.EmployeeId);
                Text(s.Station, "Station");
                Require(s.End > s.Start && s.End - s.Start <= TimeSpan.FromHours(24), "Shifts must last between 1 minute and 24 hours.");
                Require(!data.Shifts.Any(x => x.Id != s.Id && x.EmployeeId == s.EmployeeId &&
                    Overlaps(s.Start, s.End, x.Start, x.End)), "This employee already has an overlapping shift.");
                break;
            case InventoryItem i:
                Text(i.Name, "Item name"); Text(i.Unit, "Unit");
                Require(i.Category is "Food" or "Beverages" or "Utensils" or "Supplies", "Invalid inventory category.");
                Require(i.Quantity >= 0 && i.ReorderAt >= 0, "Stock and reorder levels cannot be negative.");
                Require(i.Category != "Food" || i.Expiry is not null, "Food needs an expiry date. Use a separate record for each batch.");
                break;
            case Reservation r:
                Text(r.Guest, "Guest name");
                Require(r.Table >= 1 && r.Table <= TableCapacities.Length, "Select a valid table.");
                Require(r.PartySize > 0 && r.PartySize <= TableCapacities[r.Table - 1], "Party size exceeds the selected table's capacity.");
                Require(r.Minutes >= 30 && r.Minutes <= 240 && r.Minutes % 30 == 0, "Duration must be 30 to 240 minutes, in 30-minute increments.");
                Require(r.Start.Minute % 30 == 0 && r.Start.Second == 0, "Choose a half-hour time slot.");
                Require(r.Start.TimeOfDay >= TimeSpan.FromHours(10) &&
                    r.Start.TimeOfDay + TimeSpan.FromMinutes(r.Minutes) <= TimeSpan.FromHours(23),
                    "Reservations must fit within opening hours, 10:00 to 23:00.");
                Require(r.Status is "Confirmed" or "Seated" or "Completed" or "Cancelled", "Invalid reservation status.");
                Require(!r.BlocksTable || !data.Reservations.Any(x => x.Id != r.Id && x.Table == r.Table &&
                    x.BlocksTable && Overlaps(r.Start, r.End, x.Start, x.End)), "That table is already booked during this slot. Choose another table or time.");
                break;
        }
    }
}
