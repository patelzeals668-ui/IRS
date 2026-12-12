using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using PlantReport.Desktop.Services;

namespace PlantReport.Desktop;

public partial class MainWindow : Window
{
    private readonly CancellationTokenSource closed = new();
    private readonly BackendAvailabilityService backend;
    private readonly string profileRoot;
    private WebView2? browser;
    private bool browserFailed;

    public MainWindow(int? developmentPort)
    {
        InitializeComponent();
        backend = new BackendAvailabilityService(developmentPort);
        NativeEndpoint.Text = developmentPort.HasValue ? $"Development backend · {backend.Origin.Authority}" : $"Installed Windows service · {backend.Origin.Authority}";
        profileRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PlantReport", developmentPort switch { null => "Desktop", 5080 => "Development", _ => $"Development-{developmentPort}" });
        SourceInitialized += (_, _) => WindowPlacement.Restore(this, profileRoot);
        Closing += (_, _) => WindowPlacement.Save(this, profileRoot);
        Closed += (_, _) =>
        {
            closed.Cancel();
            browser?.Dispose();
        };
        Loaded += async (_, _) => await StartAsync();
    }

    private async Task StartAsync()
    {
        SetNativeStatus(ZeroUI.StatusLevel.Standby, "Connecting");
        Recovery.Visibility = Visibility.Collapsed;
        browserFailed = false;
        Progress.Visibility = Visibility.Visible;
        StartupPanel.Visibility = Visibility.Visible;
        try
        {
            await backend.WaitUntilReadyAsync(message => StartupStatus.Text = message, closed.Token);
            StartupStatus.Text = "Preparing the PlantReport window…";
            await OpenBrowserAsync(closed.Token);
            StartupStatus.Text = "PlantReport is ready.";
            StartupPanel.Visibility = Visibility.Collapsed;
            browser!.Visibility = Visibility.Visible;
            SetNativeStatus(ZeroUI.StatusLevel.Running, "Backend ready");
            browser.Focus();

            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(3), closed.Token);
                if (browserFailed)
                    throw new InvalidOperationException("The embedded application window stopped responding. Select Retry to reopen it.");
                if (!await backend.CheckAsync(closed.Token))
                    throw new InvalidOperationException("The connection to PlantReport was lost. Wait for the Windows service to recover, then select Retry. If the problem continues, ask an administrator to check the service.");
            }
        }
        catch (Exception) when (closed.IsCancellationRequested) { }
        catch (WebView2RuntimeNotFoundException)
        {
            ShowRecovery("Microsoft Edge WebView2 Runtime is required. Ask an administrator to repair the PlantReport installation, then select Retry.");
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or UnauthorizedAccessException or COMException)
        {
            ShowRecovery("Windows could not prepare the PlantReport window. Select Retry. If the problem continues, ask an administrator to check the WebView2 Runtime and your Windows profile.");
            System.Diagnostics.Trace.TraceError(ex.ToString());
        }
        catch (InvalidOperationException ex)
        {
            ShowRecovery(ex.Message);
        }
    }

    private async Task OpenBrowserAsync(CancellationToken cancellation)
    {
        using var startup = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        startup.CancelAfter(TimeSpan.FromSeconds(25));
        var view = new WebView2 { Visibility = Visibility.Hidden };
        browser = view;
        ContentArea.Children.Insert(0, view);
        var options = new CoreWebView2EnvironmentOptions
        {
            ReleaseChannels = CoreWebView2ReleaseChannels.Stable,
            AreBrowserExtensionsEnabled = false,
        };
        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: Path.Combine(profileRoot, "WebView2"), options: options)
            .WaitAsync(startup.Token);
        await view.EnsureCoreWebView2Async(environment).WaitAsync(startup.Token);
        var core = view.CoreWebView2;
        var settings = core.Settings;
        settings.AreDevToolsEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.AreHostObjectsAllowed = false;
        settings.IsWebMessageEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsBuiltInErrorPageEnabled = false;

        var navigated = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        core.NavigationStarting += (_, e) => e.Cancel = !backend.IsApplicationUri(e.Uri) || !backend.IsTrustedListener();
        core.FrameNavigationStarting += (_, e) => e.Cancel = true;
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.PermissionRequested += (_, e) =>
        {
            e.SavesInProfile = false;
            e.State = CoreWebView2PermissionState.Deny;
        };
        core.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;
        core.ProcessFailed += (_, _) =>
        {
            browserFailed = true;
            navigated.TrySetResult(false);
        };
        core.DownloadStarting += (_, e) => BeginDownload(e);
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
            CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested += (_, e) =>
        {
            var address = e.Request.Uri;
            var inlineImage = e.ResourceContext == CoreWebView2WebResourceContext.Image &&
                address.StartsWith("data:", StringComparison.OrdinalIgnoreCase);
            if (!inlineImage && (!backend.IsTrustedListener() ||
                (!backend.IsApplicationUri(address) && !DesktopBackendContract.IsApplicationBlob(backend.Origin, address))))
                e.Response = environment.CreateWebResourceResponse(null, 403, "Blocked by PlantReport", "");
        };
        core.NavigationCompleted += (_, e) => navigated.TrySetResult(e.IsSuccess && e.HttpStatusCode == 200);

        // This flag only controls export notification wording. The page cannot call into native code.
        await core.AddScriptToExecuteOnDocumentCreatedAsync(
            "Object.defineProperty(window, 'plantReportDesktop', { value: true });")
            .WaitAsync(startup.Token);
        if (!await backend.CheckAsync(startup.Token))
            throw new InvalidOperationException("PlantReport stopped responding before the window could open. Check the Windows service and retry.");

        core.Navigate(backend.Origin.AbsoluteUri);
        if (!await navigated.Task.WaitAsync(startup.Token))
            throw new InvalidOperationException("The service responded, but the PlantReport frontend could not load. Repair the installed package and retry.");
    }

    private void BeginDownload(CoreWebView2DownloadStartingEventArgs e)
    {
        e.Handled = true;
        var address = e.DownloadOperation.Uri;
        if ((!backend.IsApplicationUri(address) && !DesktopBackendContract.IsApplicationBlob(backend.Origin, address)) ||
            !backend.IsTrustedListener())
        {
            e.Cancel = true;
            return;
        }

        var deferral = e.GetDeferral();
        Dispatcher.InvokeAsync(() =>
        {
            try
            {
                if (closed.IsCancellationRequested || !backend.IsTrustedListener())
                {
                    e.Cancel = true;
                    return;
                }

                var name = Path.GetFileName(e.ResultFilePath);
                var extension = Path.GetExtension(name).ToLowerInvariant();
                if (extension is not (".pdf" or ".xlsx"))
                {
                    e.Cancel = true;
                    ShowDownload("PlantReport can save PDF and Excel exports.");
                    return;
                }

                var dialog = new Microsoft.Win32.SaveFileDialog
                {
                    Title = "Save PlantReport export",
                    FileName = name,
                    DefaultExt = extension,
                    Filter = extension == ".pdf" ? "PDF files (*.pdf)|*.pdf" : "Excel files (*.xlsx)|*.xlsx",
                    OverwritePrompt = true,
                };
                if (dialog.ShowDialog(this) != true)
                {
                    e.Cancel = true;
                    ShowDownload("Export save cancelled.");
                    return;
                }

                e.ResultFilePath = dialog.FileName;
                var operation = e.DownloadOperation;
                void StateChanged(object? sender, object args)
                {
                    var state = operation.State;
                    if (state == CoreWebView2DownloadState.InProgress)
                        return;
                    operation.StateChanged -= StateChanged;
                    ShowDownload(state == CoreWebView2DownloadState.Completed
                        ? $"Saved {Path.GetFileName(dialog.FileName)}"
                        : $"Could not save {Path.GetFileName(dialog.FileName)}. Check the destination and try the export again.");
                }
                operation.StateChanged += StateChanged;
                StateChanged(null, EventArgs.Empty);
            }
            catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException)
            {
                e.Cancel = true;
                ShowDownload("Windows could not save the export. Check the destination and try again.");
            }
            finally
            {
                deferral.Complete();
            }
        });
    }

    private void ShowDownload(string message)
    {
        DownloadStatus.Text = message;
        DownloadBanner.Visibility = Visibility.Visible;
    }

    private void SetNativeStatus(ZeroUI.StatusLevel level, string label)
    {
        NativeServiceBadge.Status = level;
        NativeServiceBadge.StatusText = label;
        System.Windows.Automation.AutomationProperties.SetName(NativeServiceBadge, $"PlantReport backend: {label}");
    }

    private void ShowRecovery(string message)
    {
        SetNativeStatus(ZeroUI.StatusLevel.Fault, "Unavailable");
        if (browser is { } view)
        {
            ContentArea.Children.Remove(view);
            view.Dispose();
            browser = null;
        }

        DownloadBanner.Visibility = Visibility.Collapsed;
        StartupStatus.Text = message;
        StartupPanel.Visibility = Visibility.Visible;
        Progress.Visibility = Visibility.Collapsed;
        Recovery.Visibility = Visibility.Visible;
    }

    private async void Retry(object sender, RoutedEventArgs e) => await StartAsync();
    private void Exit(object sender, RoutedEventArgs e) => Close();
    private void OpenSqlSetup(object sender, RoutedEventArgs e)
    {
        new LocalSqlSetupWindow { Owner = this }.ShowDialog();
    }

    private void DismissDownload(object sender, RoutedEventArgs e) => DownloadBanner.Visibility = Visibility.Collapsed;
}
