namespace RestaurantOffice;

public sealed record CoverageGap(DateTime Start, DateTime End, int FewestServers);
public sealed record BookingConflict(int Table, DateTime Start, DateTime End);
public sealed record HourSituation(int Hour, int FewestServers, int MostStaff, int PeakTables, int PeakGuests, bool HasConflict);

public sealed class DaySituation
{
    public const int OpeningHour = 10;
    public const int ClosingHour = 23;
    public const int TablesPerServer = 4;
    public int RequiredServers => (Rules.TableCapacities.Length + TablesPerServer - 1) / TablesPerServer;
    public required IReadOnlyList<CoverageGap> ServerGaps { get; init; }
    public required IReadOnlyList<BookingConflict> Conflicts { get; init; }
    public required IReadOnlyList<HourSituation> Hours { get; init; }
    public int Bartenders { get; init; }
    public int Reservations { get; init; }
    public int Guests { get; init; }
    public bool BartendersInRange => Bartenders is >= 1 and <= 2;
    public double ShortageHours => ServerGaps.Sum(x => (x.End - x.Start).TotalHours);

    public static DaySituation Analyze(OfficeData data, DateTime date)
    {
        var day = date.Date;
        var end = day.AddDays(1);
        var serviceStart = day.AddHours(OpeningHour);
        var serviceEnd = day.AddHours(ClosingHour);
        var shifts = data.Shifts.Where(x => Rules.Overlaps(x.Start, x.End, day, end)).ToArray();
        var reservations = data.Reservations.Where(x => x.Start.Date == day && x.Status != "Cancelled").ToArray();
        var active = reservations.Where(x => x.BlocksTable).ToArray();
        var servers = data.Employees.Where(x => x.Role.Equals("Server", StringComparison.OrdinalIgnoreCase)).Select(x => x.Id).ToHashSet();
        var bartenders = data.Employees.Where(x => x.Role.Equals("Bartender", StringComparison.OrdinalIgnoreCase)).Select(x => x.Id).ToHashSet();
        var points = Enumerable.Range(0, 25).Select(hour => day.AddHours(hour))
            .Concat(shifts.SelectMany(x => new[] { x.Start < day ? day : x.Start, x.End > end ? end : x.End }))
            .Concat(active.SelectMany(x => new[] { x.Start, x.End }))
            .Distinct().Order().ToArray();
        var intervals = points.Zip(points.Skip(1), (from, through) =>
        {
            var staff = shifts.Where(x => x.Start <= from && from < x.End).Select(x => x.EmployeeId).Distinct().ToArray();
            var booked = active.Where(x => x.Start <= from && from < x.End).ToArray();
            return (Start: from, End: through, Servers: staff.Count(servers.Contains), Staff: staff.Length,
                Tables: booked.Select(x => x.Table).Distinct().Count(), Guests: booked.Sum(x => x.PartySize));
        }).ToArray();
        var conflicts = new List<BookingConflict>();
        for (var first = 0; first < active.Length; first++)
            for (var second = first + 1; second < active.Length; second++)
            {
                var a = active[first]; var b = active[second];
                if (a.Table == b.Table && Rules.Overlaps(a.Start, a.End, b.Start, b.End))
                    conflicts.Add(new BookingConflict(a.Table, a.Start > b.Start ? a.Start : b.Start, a.End < b.End ? a.End : b.End));
            }
        var required = (Rules.TableCapacities.Length + TablesPerServer - 1) / TablesPerServer;
        var gaps = new List<CoverageGap>();
        foreach (var interval in intervals.Where(x => x.Start >= serviceStart && x.End <= serviceEnd && x.Servers < required))
        {
            if (gaps.Count > 0 && gaps[^1].End == interval.Start)
                gaps[^1] = gaps[^1] with { End = interval.End, FewestServers = Math.Min(gaps[^1].FewestServers, interval.Servers) };
            else
                gaps.Add(new CoverageGap(interval.Start, interval.End, interval.Servers));
        }
        var hours = Enumerable.Range(0, 24).Select(hour =>
        {
            var from = day.AddHours(hour);
            var through = from.AddHours(1);
            var slices = intervals.Where(x => Rules.Overlaps(x.Start, x.End, from, through)).ToArray();
            return new HourSituation(hour, slices.Min(x => x.Servers), slices.Max(x => x.Staff),
                slices.Max(x => x.Tables), slices.Max(x => x.Guests),
                conflicts.Any(x => Rules.Overlaps(x.Start, x.End, from, through)));
        }).ToArray();
        return new DaySituation
        {
            ServerGaps = gaps, Conflicts = conflicts, Hours = hours,
            Bartenders = shifts.Where(x => bartenders.Contains(x.EmployeeId) &&
                Rules.Overlaps(x.Start, x.End, serviceStart, serviceEnd)).Select(x => x.EmployeeId).Distinct().Count(),
            Reservations = reservations.Length, Guests = reservations.Sum(x => x.PartySize)
        };
    }
}
