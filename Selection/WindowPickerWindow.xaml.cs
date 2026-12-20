using System.Windows;
using System.Windows.Input;
using RegionLightOverlay.Services;

namespace RegionLightOverlay.Selection;

public partial class WindowPickerWindow : Window
{
    public WindowInfo? Selected { get; private set; }

    private List<WindowInfo> _all = new();

    public WindowPickerWindow()
    {
        InitializeComponent();
        ReloadWindows();
    }

    private void ReloadWindows()
    {
        var selectedHandle = (WindowList.SelectedItem as WindowInfo)?.Handle ?? IntPtr.Zero;
        _all = WindowEnumerator.EnumerateVisible();
        ApplyFilter(selectedHandle);
    }

    private void ApplyFilter(IntPtr keepSelected)
    {
        var keyword = SearchBox.Text?.Trim() ?? "";

        var view = string.IsNullOrEmpty(keyword)
            ? _all
            : _all.Where(w =>
                w.Title.Contains(keyword, StringComparison.CurrentCultureIgnoreCase) ||
                w.ProcessName.Contains(keyword, StringComparison.OrdinalIgnoreCase)).ToList();

        WindowList.ItemsSource = view;
        CountText.Text = string.IsNullOrEmpty(keyword)
            ? $"共 {_all.Count} 个可见窗口"
            : $"匹配 {view.Count} / {_all.Count} 个窗口";

        if (keepSelected != IntPtr.Zero)
        {
            WindowList.SelectedItem = view.FirstOrDefault(w => w.Handle == keepSelected);
        }
    }

    private void SearchBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        ApplyFilter(IntPtr.Zero);
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        ReloadWindows();
    }

    private void Accept()
    {
        if (WindowList.SelectedItem is not WindowInfo info) return;

        Selected = info;
        DialogResult = true;
    }

    private void Accept_Click(object sender, RoutedEventArgs e)
    {
        Accept();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void WindowList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        Accept();
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
        }
        else if (e.Key == Key.Enter)
        {
            Accept();
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }
}
