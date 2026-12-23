using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RestaurantOffice;

public enum CalendarEntryType { Shift, Reservation }

public sealed record CalendarEntry(CalendarEntryType Type, DateTime Start, DateTime End, string Title, string Detail,
    string ToolTip, bool Completed, Action Open);

public sealed record CalendarLane(CalendarEntryType Type, string Name, string Detail, IReadOnlyList<CalendarEntry> Entries,
    Action<DateTime> Add, DateTime? AddStart = null);

public sealed class HourlyCalendar : Grid
{
    private const double LabelWidth = 150;
    private const double ClockHeight = 28;
    private const double BandHeight = 30;
    private readonly List<Action<double, double>> position = [];

    public HourlyCalendar(DateTime date, int startHour, int endHour, IReadOnlyList<CalendarLane> lanes, DaySituation situation)
    {
        if (startHour < 0 || endHour > 24 || endHour <= startHour)
            throw new ArgumentOutOfRangeException(nameof(endHour), "Calendar hours must be within a single day.");
        var start = date.Date.AddHours(startHour);
        var end = date.Date.AddHours(endHour);
        var minutes = (end - start).TotalMinutes;
        var hourCount = endHour - startHour;
        ClipToBounds = true;
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LabelWidth) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SystemParameters.VerticalScrollBarWidth) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(ClockHeight) });
        var corner = new Border { Background = ColorBrush("#F0F3EC"), Padding = new Thickness(10, 6, 0, 0), Child = Label("DAY AT A GLANCE", 10) };
        Children.Add(corner);
        var clock = new Canvas { Height = ClockHeight, Background = ColorBrush("#F0F3EC"), ClipToBounds = true };
        SetColumn(clock, 1); Children.Add(clock);
        AutomationProperties.SetName(this, "Staff / tables hourly calendar");

        void FillRow(UIElement element, int row)
        {
            SetRow(element, row); SetColumnSpan(element, 3); Children.Add(element);
        }
        var totalTracks = 0;
        foreach (var type in new[] { CalendarEntryType.Shift, CalendarEntryType.Reservation })
        {
            var group = lanes.Where(x => x.Type == type).ToArray();
            var placements = group.Select(lane =>
            {
                var ends = new List<DateTime>();
                var entries = lane.Entries.Where(x => Rules.Overlaps(x.Start, x.End, start, end)).OrderBy(x => x.Start).Select(entry =>
                {
                    var track = ends.FindIndex(x => x <= entry.Start);
                    if (track < 0) { track = ends.Count; ends.Add(entry.End); }
                    else ends[track] = entry.End;
                    return (Entry: entry, Track: track);
                }).ToArray();
                return (Entries: entries, Tracks: Math.Max(1, ends.Count));
            }).ToArray();
            var tracks = Math.Max(1, placements.Sum(x => x.Tracks));
            totalTracks += tracks;
            var bandRow = RowDefinitions.Count;
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(BandHeight) });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(tracks, GridUnitType.Star), MinHeight = 50 });
            var resource = type == CalendarEntryType.Shift ? "Staff" : "Tables";
            FillRow(new Border { Background = ColorBrush(type == CalendarEntryType.Shift ? "#EDF3E6" : "#EAF2F8") }, bandRow);
            var heading = new StackPanel { Margin = new Thickness(10, 2, 0, 0) };
            var name = Label(resource.ToUpperInvariant(), 10); name.FontWeight = FontWeights.SemiBold;
            heading.Children.Add(name);
            heading.Children.Add(Label(type == CalendarEntryType.Shift ? "On duty / servers needed" : "Active tables / peak guests", 9));
            SetRow(heading, bandRow); Children.Add(heading);
            var band = new Canvas { ClipToBounds = true };
            SetColumn(band, 1); SetRow(band, bandRow); Children.Add(band);
            for (var hour = startHour; hour < endHour; hour++)
            {
                var info = situation.Hours[hour];
                var service = hour >= DaySituation.OpeningHour && hour < DaySituation.ClosingHour;
                var warning = type == CalendarEntryType.Shift ? service && info.FewestServers < situation.RequiredServers : info.HasConflict;
                var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var primary = Label(type == CalendarEntryType.Shift ? $"{info.MostStaff} staff" : $"{info.PeakTables}/{Rules.TableCapacities.Length} tables", 10);
                var secondary = Label(type == CalendarEntryType.Shift
                    ? (service ? $"{info.FewestServers}/{situation.RequiredServers} servers" : "Off service")
                    : $"{info.PeakGuests} guests", 9);
                panel.Children.Add(primary); panel.Children.Add(secondary);
                var cell = new Border
                {
                    Child = panel, Height = BandHeight, Padding = new Thickness(3, 0, 0, 0),
                    Background = ColorBrush(warning ? "#FCE4CD" : type == CalendarEntryType.Shift ? "#EDF3E6" : "#EAF2F8"),
                    BorderBrush = Brushes.White, BorderThickness = new Thickness(0, 0, 1, 0),
                    ToolTip = type == CalendarEntryType.Shift
                        ? $"{hour:00}:00 - {hour + 1:00}:00\nPeak staff on duty: {info.MostStaff}\nFewest servers: {info.FewestServers}; required during service: {situation.RequiredServers}"
                        : $"{hour:00}:00 - {hour + 1:00}:00\nPeak concurrently booked tables: {info.PeakTables}/{Rules.TableCapacities.Length}\nPeak simultaneous guests: {info.PeakGuests}\n{(info.HasConflict ? "OVERLAPPING TABLE BOOKINGS" : "No table overlaps")}"
                };
                foreach (var text in panel.Children.OfType<TextBlock>()) text.TextAlignment = TextAlignment.Center;
                var index = hour - startHour;
                band.Children.Add(cell);
                position.Add((width, _) =>
                {
                    var compact = width / hourCount < 60;
                    primary.Text = type == CalendarEntryType.Shift ? $"{info.MostStaff} staff" :
                        $"{info.PeakTables}/{Rules.TableCapacities.Length}" + (compact ? "" : " tables");
                    secondary.Text = type == CalendarEntryType.Shift
                        ? (service ? $"{info.FewestServers}/{situation.RequiredServers} " + (compact ? "srv" : "servers") : "Off service")
                        : $"{info.PeakGuests} " + (compact ? "ppl" : "guests");
                    cell.Width = width / hourCount; Canvas.SetLeft(cell, width * index / hourCount);
                });
            }
            var labels = new StackPanel();
            var labelScroll = new ScrollViewer
            {
                Content = labels, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false
            };
            SetRow(labelScroll, bandRow + 1); Children.Add(labelScroll);
            var timeline = new Canvas { Background = Brushes.White };
            var body = new ScrollViewer
            {
                Content = timeline, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, CanContentScroll = false
            };
            SetColumn(body, 1); SetColumnSpan(body, 2); SetRow(body, bandRow + 1); Children.Add(body);
            AutomationProperties.SetName(body, resource + " schedule");
            body.ScrollChanged += (_, e) => labelScroll.ScrollToVerticalOffset(e.VerticalOffset);
            labelScroll.PreviewMouseWheel += (_, e) => { body.ScrollToVerticalOffset(body.VerticalOffset - e.Delta); e.Handled = true; };
            position.Add((width, height) => { timeline.Width = width; timeline.Height = tracks * height; });
            for (var hour = startHour; hour <= endHour; hour++)
            {
                var index = hour - startHour;
                var line = new Line { Stroke = ColorBrush("#DCE4D7"), StrokeThickness = 1, IsHitTestVisible = false };
                SetZIndex(line, 1);
                timeline.Children.Add(line);
                position.Add((width, height) =>
                {
                    line.X1 = line.X2 = Math.Min(width - 1, width * index / hourCount);
                    line.Y2 = tracks * height;
                });
                if (hour < endHour)
                {
                    var half = new Line { Stroke = ColorBrush("#EDF0E9"), StrokeThickness = 1, StrokeDashArray = [2, 4], IsHitTestVisible = false };
                    SetZIndex(half, 1); timeline.Children.Add(half);
                    position.Add((width, height) =>
                    {
                        half.X1 = half.X2 = width * (index + .5) / hourCount; half.Y2 = tracks * height;
                    });
                }
            }
            var firstTrack = 0;
            for (var row = 0; row < group.Length; row++)
            {
                var lane = group[row];
                var laneTrack = firstTrack;
                var laneTracks = placements[row].Tracks;
                var label = new Button
                {
                    Content = new StackPanel { Children = { Label(lane.Name, 11) } },
                    Padding = new Thickness(10, 0, 4, 0), Margin = new Thickness(0),
                    HorizontalContentAlignment = HorizontalAlignment.Left, Background = ColorBrush("#F7F9F4"),
                    ToolTip = lane.Detail + "\nClick to add a shift or reservation at 10:00."
                };
                label.Click += (_, _) => lane.Add(lane.AddStart ?? start);
                labels.Children.Add(label);
                var background = new Border
                {
                    Background = ColorBrush(row % 2 == 0 ? "#FFFFFF" : "#FAFBF8"),
                    BorderBrush = ColorBrush("#EDF0E9"), BorderThickness = new Thickness(0, 0, 0, 1)
                };
                timeline.Children.Add(background);
                position.Add((width, height) =>
                {
                    label.Height = laneTracks * height;
                    background.Width = width; background.Height = laneTracks * height;
                    Canvas.SetTop(background, laneTrack * height);
                });
                foreach (var placed in placements[row].Entries)
                {
                    var entry = placed.Entry;
                    var text = Label((entry.Start < start ? "< " : "") + entry.Title + (entry.End > end ? " >" : ""), 10);
                    var block = new Button
                    {
                        Content = text, DataContext = entry, Background = ColorBrush(entry.Completed ? "#E9EDE7" :
                            type == CalendarEntryType.Shift ? "#DCEBCB" : "#DCEBF5"),
                        Padding = new Thickness(5, 0, 5, 0), Margin = new Thickness(0),
                        HorizontalContentAlignment = HorizontalAlignment.Stretch, ToolTip = entry.ToolTip
                    };
                    AutomationProperties.SetName(block, entry.ToolTip);
                    SetZIndex(block, 2);
                    block.Click += (_, _) => entry.Open();
                    timeline.Children.Add(block);
                    var from = Math.Max(0, (entry.Start - start).TotalMinutes) / minutes;
                    var through = Math.Min(minutes, (entry.End - start).TotalMinutes) / minutes;
                    var track = laneTrack + placed.Track;
                    position.Add((width, height) =>
                    {
                        Canvas.SetLeft(block, width * from + 1); Canvas.SetTop(block, track * height + 2);
                        block.Width = Math.Max(0, width * (through - from) - 2); block.Height = height - 4;
                    });
                }
                firstTrack += laneTracks;
            }
            timeline.MouseLeftButtonDown += (_, e) =>
            {
                var point = e.GetPosition(timeline);
                if (point.Y < 0 || point.Y >= timeline.Height || point.X < 0 || point.X >= timeline.Width) return;
                var track = point.Y / (timeline.Height / tracks);
                var row = 0; var through = 0;
                while (row < placements.Length && track >= through + placements[row].Tracks) through += placements[row++].Tracks;
                if (row >= group.Length) return;
                var at = Math.Floor(point.X / timeline.Width * minutes / 30) * 30;
                group[row].Add(start.AddMinutes(at));
            };
            if (group.Length == 0)
                timeline.Children.Add(new TextBlock { Text = "No staff scheduled.", Margin = new Thickness(10, 8, 0, 0), Foreground = ColorBrush("#75817A") });
        }
        for (var hour = startHour; hour <= endHour; hour++)
        {
            var index = hour - startHour;
            var text = Label($"{hour:00}:00", 10); text.Width = 36;
            text.TextAlignment = hour == startHour ? TextAlignment.Left : hour == endHour ? TextAlignment.Right : TextAlignment.Center;
            Canvas.SetTop(text, 7); clock.Children.Add(text);
            position.Add((width, _) =>
            {
                text.Visibility = width / hourCount < 38 && index % 2 != 0 && hour != endHour ? Visibility.Collapsed : Visibility.Visible;
                Canvas.SetLeft(text, Math.Clamp(width * index / hourCount - 18, 0, Math.Max(0, width - 36)));
            });
        }
        void LayoutDay()
        {
            var width = Math.Max(1, ActualWidth - LabelWidth - SystemParameters.VerticalScrollBarWidth);
            var rowHeight = Math.Clamp((ActualHeight - ClockHeight - 2 * BandHeight) / totalTracks, 22, 30);
            foreach (var update in position) update(width, rowHeight);
        }
        SizeChanged += (_, _) => LayoutDay();
        LayoutDay();
    }

    private static SolidColorBrush ColorBrush(string color) => new((Color)ColorConverter.ConvertFromString(color));
    private static TextBlock Label(string text, double size) => new()
    {
        Text = text, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap
    };
}
