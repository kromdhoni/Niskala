using System.Globalization;
using System.Windows;
using Niskala.Desktop.Converters;

namespace Niskala.UnitTests;

/// <summary>
/// Converter visibility tests. The CreateVaultWindow relies on
/// InverseBooleanToVisibilityConverter to show the password stage first, then
/// the recovery-key stage after Generate. A broken converter makes the
/// recovery key and requested groups invisible.
/// </summary>
public sealed class ConverterTests
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    [Theory]
    [InlineData(true, Visibility.Visible)]
    [InlineData(false, Visibility.Collapsed)]
    public void InverseBooleanToVisibilityConverter_TrueIsVisible_FalseIsCollapsed(
        bool value, Visibility expected)
    {
        // Arrange
        var converter = new InverseBooleanToVisibilityConverter();

        // Act
        var result = converter.Convert(value, typeof(Visibility), null!, Culture);

        // Assert
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(true, Visibility.Collapsed)]
    [InlineData(false, Visibility.Visible)]
    public void BooleanToCollapsedConverter_TrueIsCollapsed_FalseIsVisible(
        bool value, Visibility expected)
    {
        // Arrange
        var converter = new BooleanToCollapsedConverter();

        // Act
        var result = converter.Convert(value, typeof(Visibility), null!, Culture);

        // Assert
        Assert.Equal(expected, result);
    }
}
