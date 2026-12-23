using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using LeLo.App.ViewModels;

namespace LeLo.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;
    private const int DwmwaUseImmersiveDarkMode = 20;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;

        _viewModel.RequestCloseForUpdate += (_, _) => Close();
        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Closing += OnClosing;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        EnableDarkTitleBar();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        RepoInputBox.Focus();

        // Start non-blocking background auto-update check against tombytee-lab/LeLo-Lab
        _viewModel.StartBackgroundUpdateCheck();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        // If an update finished downloading, automatically install it on app close
        _viewModel.TryInstallPendingUpdateOnClose();
        _viewModel.Dispose();
    }

    private void EnableDarkTitleBar()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;

            var enabled = 1;
            if (DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref enabled, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeBefore20H1, ref enabled, sizeof(int));
            }
        }
        catch
        {
            // Safe fallback on older Windows builds
        }
    }
}
