using System.IO;
using System.Windows;

namespace RestaurantOffice;

public partial class App : Application
{
    private Mutex? instanceMutex;
    private bool ownsMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        instanceMutex = new Mutex(false, "Local\\RestaurantOffice.Desktop");
        try { ownsMutex = instanceMutex.WaitOne(0); }
        catch (AbandonedMutexException) { ownsMutex = true; }
        if (!ownsMutex)
        {
            MessageBox.Show("Restaurant Office is already running. Use the existing window to avoid conflicting edits.",
                "Restaurant Office", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RestaurantOffice", "restaurant.json");
        try
        {
            var store = new OfficeStore(path);
            MainWindow = new MainWindow(store);
            MainWindow.Show();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   System.Text.Json.JsonException or InvalidOperationException)
        {
            MessageBox.Show($"Restaurant Office could not open its data.\n\n{path}\n\n{ex.Message}\n\n" +
                            "Existing data has not been replaced. Check file access or restore restaurant.json.bak.",
                "Unable to start", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (ownsMutex) instanceMutex?.ReleaseMutex();
        instanceMutex?.Dispose();
        base.OnExit(e);
    }
}
