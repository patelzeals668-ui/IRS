using System.Windows;
using System.Windows.Controls;
using Microsoft.Data.SqlClient;
using PlantReport.Desktop.Services;

namespace PlantReport.Desktop;

public partial class LocalSqlSetupWindow : Window
{
    private bool busy;
    private bool loaded;
    private readonly List<CheckBox> choices = [];

    public LocalSqlSetupWindow()
    {
        InitializeComponent();
        Closing += (_, e) => { if (busy) e.Cancel = true; };
    }

    private void SetBusy(bool value)
    {
        busy = value;
        RefreshButton.IsEnabled = !value;
        Databases.IsEnabled = !value;
        TableList.IsEnabled = !value;
        CloseButton.IsEnabled = !value;
        UpdateApply();
    }

    private void UpdateApply() => ApplyButton.IsEnabled = !busy && choices.Any(c => c.IsChecked == true);

    private void ClearTables()
    {
        choices.Clear();
        TableList.Children.Clear();
        UpdateApply();
    }

    private async void LoadDatabases(object sender, RoutedEventArgs e)
    {
        if (busy || (sender == this && loaded)) return;
        loaded = true;
        SetBusy(true);
        ClearTables();
        Databases.ItemsSource = null;
        try
        {
            StatusText.Text = "Discovering databases on this computer…";
            Databases.ItemsSource = await LocalSqlAccess.DatabasesAsync();
            StatusText.Text = Databases.Items.Count > 0
                ? "Choose the database used by your machine."
                : "No accessible writable user databases were found.";
        }
        catch (SqlException ex) { ShowSqlError(ex); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        { StatusText.Text = "Could not prepare local SQL setup. " + ex.Message; }
        finally { SetBusy(false); }
    }

    private async void LoadTables(object sender, SelectionChangedEventArgs e)
    {
        if (busy || Databases.SelectedItem is not string database) return;
        SetBusy(true);
        ClearTables();
        try
        {
            StatusText.Text = "Discovering tables…";
            foreach (var table in await LocalSqlAccess.TablesAsync(database))
            {
                var check = new CheckBox { Content = table.Display, Tag = table, IsChecked = table.Suggested,
                    Margin = new Thickness(4, 4, 4, 4), MinHeight = 24 };
                check.Checked += (_, _) => UpdateApply();
                check.Unchecked += (_, _) => UpdateApply();
                choices.Add(check);
                TableList.Children.Add(check);
            }
            StatusText.Text = choices.Count == 0 ? "No tables found." : "Review the tables, then authorize access.";
        }
        catch (SqlException ex) { ShowSqlError(ex); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        { StatusText.Text = "Could not load tables. " + ex.Message; }
        finally { SetBusy(false); }
    }

    private async void ApplyAccess(object sender, RoutedEventArgs e)
    {
        if (busy || Databases.SelectedItem is not string database) return;
        var selected = choices.Where(c => c.IsChecked == true).Select(c => (LocalSqlAccess.Table)c.Tag).ToArray();
        if (selected.Length == 0) return;
        var preview = string.Join(", ", selected.Take(12).Select(t => t.Display));
        if (selected.Length > 12) preview += $" and {selected.Length - 12} more";
        if (MessageBox.Show(this,
            $"Authorize {LocalSqlAccess.ServiceAccount} to read {selected.Length} selected table(s) in local database '{database}'?\n\n{preview}\n\nThis creates the service login/user if necessary and grants CONNECT and SELECT. Existing permissions are not removed. Only approve data authorized for PlantReport.",
            "Approve SQL permissions", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        SetBusy(true);
        try
        {
            StatusText.Text = "Applying approved read permissions…";
            await LocalSqlAccess.GrantAsync(database, selected);
            StatusText.Text = $"Permissions saved for {selected.Length} table(s). Close this window, then connect in Data Explorer using localhost, database {database}, Windows authentication. Test the actual service connection before collecting data.";
        }
        catch (SqlException ex) { ShowSqlError(ex); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { StatusText.Text = ex.Message; }
        finally { SetBusy(false); }
    }

    private void ShowSqlError(SqlException ex)
    {
        StatusText.Text = ex.Number == 18456
            ? "SQL Server rejected your current Windows account. Ask the database administrator to run this setup."
            : $"Local SQL setup failed (SQL {ex.Number}). Confirm the local default SQL instance is running with shared memory enabled and ask the database administrator to review the SQL error log.";
    }

    private void CloseWindow(object sender, RoutedEventArgs e) => Close();
}
