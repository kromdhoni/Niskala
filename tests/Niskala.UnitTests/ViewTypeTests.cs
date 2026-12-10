using System.Windows;
using System.Windows.Controls;
using Niskala.Desktop.Views;

namespace Niskala.UnitTests;

/// <summary>
/// ShellWindow hosts DashboardView inside a ContentControl. WPF forbids a
/// Window from being a child of another Visual ("Window must be the root of
/// the tree"). DashboardView therefore must be a UserControl, not a Window.
/// The other views are shown with ShowDialog() and may remain Windows.
/// </summary>
public sealed class ViewTypeTests
{
    [Fact]
    public void DashboardView_IsUserControl_NotWindow()
    {
        Assert.True(typeof(UserControl).IsAssignableFrom(typeof(DashboardView)),
            "DashboardView must be a UserControl so it can be hosted in ShellWindow's ContentControl.");
        Assert.False(typeof(Window).IsAssignableFrom(typeof(DashboardView)),
            "DashboardView must NOT be a Window.");
    }

    [Fact]
    public void DialogViews_AreWindows()
    {
        // These are opened with ShowDialog() and must remain Windows.
        Assert.True(typeof(Window).IsAssignableFrom(typeof(GalleryView)));
        Assert.True(typeof(Window).IsAssignableFrom(typeof(SecurityCenterView)));
        Assert.True(typeof(Window).IsAssignableFrom(typeof(TrashView)));
        Assert.True(typeof(Window).IsAssignableFrom(typeof(ChangePasswordView)));
        Assert.True(typeof(Window).IsAssignableFrom(typeof(ImageViewerView)));
        Assert.True(typeof(Window).IsAssignableFrom(typeof(BackupView)));
    }
}
