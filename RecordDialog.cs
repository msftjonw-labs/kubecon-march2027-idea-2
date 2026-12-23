using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RestaurantOffice;

public sealed record Choice(object Value, string Label);

public sealed class RecordDialog : Window
{
    private readonly StackPanel fields = new() { Margin = new Thickness(26, 12, 26, 20) };
    private readonly Dictionary<string, Control> inputs = [];
    private readonly TextBlock error = new()
    {
        Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(26, 10, 26, 10)
    };

    public RecordDialog(Window owner, string title, Action<RecordDialog> save)
    {
        Owner = owner;
        Title = title;
        Width = 530;
        Height = 720;
        MinHeight = 430;
        MaxHeight = SystemParameters.WorkArea.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var root = new DockPanel();
        var heading = new TextBlock { Text = title, FontSize = 24, FontWeight = FontWeights.SemiBold, Margin = new Thickness(26, 22, 26, 8) };
        DockPanel.SetDock(heading, Dock.Top);
        root.Children.Add(heading);
        var footer = new StackPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        footer.Children.Add(error);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(26, 0, 20, 22) };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var submit = new Button { Content = "Save record", IsDefault = true, Background = new SolidColorBrush(Color.FromRgb(32, 83, 62)), Foreground = Brushes.White };
        cancel.Click += (_, _) => Close();
        submit.Click += (_, _) =>
        {
            try { save(this); DialogResult = true; }
            catch (Exception ex) when (ex is InvalidOperationException or FormatException or OverflowException or
                                       System.IO.IOException or UnauthorizedAccessException)
            {
                error.Text = ex.Message;
            }
        };
        buttons.Children.Add(cancel); buttons.Children.Add(submit);
        footer.Children.Add(buttons); root.Children.Add(footer);
        root.Children.Add(new ScrollViewer { Content = fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
    }

    private void Add(string key, string label, Control control)
    {
        fields.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 12, 0, 6), FontWeight = FontWeights.SemiBold, FontSize = 12 });
        fields.Children.Add(control);
        inputs.Add(key, control);
    }

    public void Text(string key, string label, string value, bool multiline = false) =>
        Add(key, label, new TextBox
        {
            Text = value, MinHeight = multiline ? 85 : 38, AcceptsReturn = multiline,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
            MaxLength = multiline ? 4000 : 200
        });

    public void Number(string key, string label, decimal value) => Text(key, label, value.ToString(CultureInfo.CurrentCulture));
    public void Date(string key, string label, DateTime? value) => Add(key, label, new DatePicker { SelectedDate = value });
    public void Select(string key, string label, IEnumerable<Choice> choices, object value)
    {
        var combo = new ComboBox { ItemsSource = choices.ToArray(), DisplayMemberPath = "Label", SelectedValuePath = "Value", MinHeight = 38 };
        combo.SelectedValue = value;
        Add(key, label, combo);
    }
    public void Select(string key, string label, string[] choices, string value) =>
        Select(key, label, choices.Select(x => new Choice(x, x)), value);

    public string String(string key) => ((TextBox)inputs[key]).Text.Trim();
    public decimal Decimal(string key)
    {
        if (!decimal.TryParse(String(key), NumberStyles.Number, CultureInfo.CurrentCulture, out var value))
            throw new InvalidOperationException("Enter a valid number for " + key + ".");
        return value;
    }
    public int Integer(string key)
    {
        if (!int.TryParse(String(key), out var value))
            throw new InvalidOperationException("Enter a whole number for " + key + ".");
        return value;
    }
    public DateTime? OptionalDate(string key)
    {
        var picker = (DatePicker)inputs[key];
        if (string.IsNullOrWhiteSpace(picker.Text)) return null;
        if (!DateTime.TryParse(picker.Text, CultureInfo.CurrentCulture, DateTimeStyles.None, out var date))
            throw new InvalidOperationException("Enter a valid date for " + key + ".");
        return date.Date;
    }
    public DateTime RequiredDate(string key) => OptionalDate(key) ?? throw new InvalidOperationException("Choose a date for " + key + ".");
    public T Selected<T>(string key) => ((ComboBox)inputs[key]).SelectedValue is T value
        ? value : throw new InvalidOperationException("Choose a value for " + key + ".");
    public DateTime DateAndTime(string dateKey, string timeKey)
    {
        if (!TimeOnly.TryParseExact(String(timeKey), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            throw new InvalidOperationException("Enter " + timeKey + " in 24-hour HH:mm format, for example 18:30.");
        return RequiredDate(dateKey).Add(time.ToTimeSpan());
    }
}
