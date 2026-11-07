using System.Diagnostics;
using System.IO;
using System.Windows;

namespace NesiaDownloader.Services;

public interface IWindowManagerService
{
    event Action? OnWindowStateChanged;
    void Minimize();
    void MaximizeOrRestore();
    void Close();
    void DragMove();
    bool IsMaximized();
    void NotifyWindowStateChanged();
    void OpenFile(string? filePath);
    void ShowInFolder(string? filePath);
    void OpenFolder(string folderPath);
}

public sealed class WindowManagerService : IWindowManagerService
{
    public event Action? OnWindowStateChanged;

    public void NotifyWindowStateChanged()
    {
        OnWindowStateChanged?.Invoke();
    }

    public void Minimize()
    {
        Application.Current?.Dispatcher.Invoke(() =>
        {
            if (Application.Current.MainWindow is not null)
                Application.Current.MainWindow.WindowState = WindowState.Minimized;
        });
    }

    public void MaximizeOrRestore()
    {
        Application.Current?.Dispatcher.Invoke(() =>
        {
            if (Application.Current.MainWindow is not null)
            {
                Application.Current.MainWindow.WindowState =
                    Application.Current.MainWindow.WindowState == WindowState.Maximized
                        ? WindowState.Normal
                        : WindowState.Maximized;
            }
        });
    }

    public void Close()
    {
        Application.Current?.Dispatcher.Invoke(() =>
        {
            Application.Current.MainWindow?.Close();
        });
    }

    public void DragMove()
    {
        Application.Current?.Dispatcher.Invoke(() =>
        {
            try
            {
                Application.Current.MainWindow?.DragMove();
            }
            catch { }
        });
    }

    public bool IsMaximized()
    {
        return Application.Current?.Dispatcher.Invoke(() =>
            Application.Current.MainWindow?.WindowState == WindowState.Maximized) ?? false;
    }

    public void OpenFile(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = filePath,
                UseShellExecute = true
            });
        }
        catch { }
    }

    public void ShowInFolder(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return;

        try
        {
            if (File.Exists(filePath))
            {
                Process.Start("explorer.exe", $"/select,\"{filePath}\"");
            }
            else
            {
                var dir = Path.GetDirectoryName(filePath);
                if (Directory.Exists(dir))
                    Process.Start("explorer.exe", $"\"{dir}\"");
            }
        }
        catch { }
    }

    public void OpenFolder(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
            return;

        try
        {
            Directory.CreateDirectory(folderPath);
            Process.Start("explorer.exe", $"\"{folderPath}\"");
        }
        catch { }
    }
}
