using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using WpfApp4.Behaviors;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class ResponsiveBehaviorTests
{
    [Theory]
    [InlineData(0.0, 900.0)]
    [InlineData(760.0, 880.0)]
    [InlineData(879.99, 880.0)]
    [InlineData(839.5, 840.0)]
    [InlineData(959.9, 960.0)]
    public void EvaluateIsWide_WhenBelowBreakpoint_ReturnsFalse(double actualWidth, double breakpoint)
    {
        bool result = ResponsiveBehavior.EvaluateIsWide(actualWidth, breakpoint);

        Assert.False(result);
    }

    [Theory]
    [InlineData(880.0, 880.0)]
    [InlineData(840.0, 840.0)]
    [InlineData(900.0, 900.0)]
    [InlineData(960.0, 960.0)]
    public void EvaluateIsWide_WhenEqualToBreakpoint_ReturnsTrue(double actualWidth, double breakpoint)
    {
        bool result = ResponsiveBehavior.EvaluateIsWide(actualWidth, breakpoint);

        Assert.True(result);
    }

    [Theory]
    [InlineData(880.01, 880.0)]
    [InlineData(1024.0, 880.0)]
    [InlineData(1440.0, 960.0)]
    [InlineData(1920.0, 840.0)]
    public void EvaluateIsWide_WhenAboveBreakpoint_ReturnsTrue(double actualWidth, double breakpoint)
    {
        bool result = ResponsiveBehavior.EvaluateIsWide(actualWidth, breakpoint);

        Assert.True(result);
    }

    [Theory]
    [InlineData(double.NaN, 900.0)]
    [InlineData(950.0, double.NaN)]
    [InlineData(double.NaN, double.NaN)]
    [InlineData(-1.0, 900.0)]
    [InlineData(-0.01, 0.0)]
    public void EvaluateIsWide_WhenWidthOrBreakpointInvalid_ReturnsFalse(double actualWidth, double breakpoint)
    {
        bool result = ResponsiveBehavior.EvaluateIsWide(actualWidth, breakpoint);

        Assert.False(result);
    }

    [Fact]
    public void ResponsiveBehavior_WhenArrangedInWpfLayout_TogglesIsWideAndColumnWidths()
    {
        RunOnStaThread(() =>
        {
            const string xaml = """
                <StackPanel xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                            xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                            xmlns:b="clr-namespace:WpfApp4.Behaviors;assembly=WpfApp4.Abstractions"
                            x:Name="RootContainer"
                            b:ResponsiveBehavior.WideBreakpoint="880">
                  <Grid x:Name="CardsGrid">
                    <Grid.ColumnDefinitions>
                      <ColumnDefinition Width="*" />
                      <ColumnDefinition>
                        <ColumnDefinition.Style>
                          <Style TargetType="ColumnDefinition">
                            <Setter Property="Width" Value="0" />
                            <Style.Triggers>
                              <DataTrigger Binding="{Binding Path=(b:ResponsiveBehavior.IsWide), ElementName=RootContainer}"
                                           Value="True">
                                <Setter Property="Width" Value="16" />
                              </DataTrigger>
                            </Style.Triggers>
                          </Style>
                        </ColumnDefinition.Style>
                      </ColumnDefinition>
                      <ColumnDefinition>
                        <ColumnDefinition.Style>
                          <Style TargetType="ColumnDefinition">
                            <Setter Property="Width" Value="0" />
                            <Style.Triggers>
                              <DataTrigger Binding="{Binding Path=(b:ResponsiveBehavior.IsWide), ElementName=RootContainer}"
                                           Value="True">
                                <Setter Property="Width" Value="*" />
                              </DataTrigger>
                            </Style.Triggers>
                          </Style>
                        </ColumnDefinition.Style>
                      </ColumnDefinition>
                    </Grid.ColumnDefinitions>
                  </Grid>
                </StackPanel>
                """;

            StackPanel root = (StackPanel)XamlReader.Parse(xaml);
            Grid cardsGrid = (Grid)root.FindName("CardsGrid");

            root.Measure(new Size(760, 600));
            root.Arrange(new Rect(0, 0, 760, 600));
            root.UpdateLayout();

            Assert.False(ResponsiveBehavior.GetIsWide(root));
            Assert.Equal(new GridLength(0), cardsGrid.ColumnDefinitions[1].Width);
            Assert.Equal(new GridLength(0), cardsGrid.ColumnDefinitions[2].Width);

            root.Measure(new Size(960, 600));
            root.Arrange(new Rect(0, 0, 960, 600));
            root.UpdateLayout();

            Assert.True(ResponsiveBehavior.GetIsWide(root));
            Assert.Equal(new GridLength(16), cardsGrid.ColumnDefinitions[1].Width);
            Assert.Equal(new GridLength(1, GridUnitType.Star), cardsGrid.ColumnDefinitions[2].Width);

            root.Measure(new Size(800, 600));
            root.Arrange(new Rect(0, 0, 800, 600));
            root.UpdateLayout();

            Assert.False(ResponsiveBehavior.GetIsWide(root));
            Assert.Equal(new GridLength(0), cardsGrid.ColumnDefinitions[1].Width);
            Assert.Equal(new GridLength(0), cardsGrid.ColumnDefinitions[2].Width);
        });
    }

    [Fact]
    public void WideBreakpoint_WhenSetTo900_StillTracksWidth()
    {
        RunOnStaThread(() =>
        {
            Border element = new();
            ResponsiveBehavior.SetWideBreakpoint(element, 900);

            element.Measure(new Size(1000, 600));
            element.Arrange(new Rect(0, 0, 1000, 600));
            element.UpdateLayout();

            Assert.True(ResponsiveBehavior.GetIsWide(element));
        });
    }

    private static void RunOnStaThread(Action action)
    {
        ExceptionDispatchInfo? failure = null;

        Thread staThread = new(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ExceptionDispatchInfo.Capture(ex);
            }
        });

        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        staThread.Join();

        failure?.Throw();
    }
}
