using System;
using System.Windows.Controls;
namespace Glimbar.App.Features.Taskbar;

internal sealed partial class TrayCardCoordinator
{
    private static ControlTemplate Template(string xaml) =>
        (ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml);

    private static readonly Lazy<ControlTemplate> SoundTemplate = new(() => Template("""
<ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Slider">
  <Grid Height="30" Background="Transparent">
    <Border Background="#434B5D" Height="6" CornerRadius="3" Margin="5,0"/>
    <Track x:Name="PART_Track">
      <Track.DecreaseRepeatButton>
        <RepeatButton Command="Slider.DecreaseLarge" Focusable="False">
          <RepeatButton.Template><ControlTemplate TargetType="RepeatButton">
            <Border Background="#80BDFF" Height="6" CornerRadius="3" Margin="4,0,-9,0"/>
          </ControlTemplate></RepeatButton.Template>
        </RepeatButton>
      </Track.DecreaseRepeatButton>
      <Track.Thumb>
        <Thumb Width="18" Height="18" Cursor="Hand">
          <Thumb.Template><ControlTemplate TargetType="Thumb">
            <Ellipse Fill="#F4F9FF" Stroke="#AFD6FF" StrokeThickness="1"/>
          </ControlTemplate></Thumb.Template>
        </Thumb>
      </Track.Thumb>
      <Track.IncreaseRepeatButton>
        <RepeatButton Command="Slider.IncreaseLarge" Focusable="False">
          <RepeatButton.Template><ControlTemplate TargetType="RepeatButton"><Border Background="Transparent"/></ControlTemplate></RepeatButton.Template>
        </RepeatButton>
      </Track.IncreaseRepeatButton>
    </Track>
  </Grid>
</ControlTemplate>
"""));
    private static readonly Lazy<ControlTemplate> ScrollTemplate = new(() => Template("""
<ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ScrollViewer">
 <Grid Background="Transparent">
   <Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
   <ScrollContentPresenter x:Name="PART_ScrollContentPresenter" Content="{TemplateBinding Content}" CanContentScroll="False"/>
   <ScrollBar x:Name="PART_VerticalScrollBar" Grid.Column="1" Width="10" Orientation="Vertical" Visibility="{TemplateBinding ComputedVerticalScrollBarVisibility}" Value="{Binding VerticalOffset, RelativeSource={RelativeSource TemplatedParent}, Mode=OneWay}" Maximum="{TemplateBinding ScrollableHeight}" ViewportSize="{TemplateBinding ViewportHeight}">
     <ScrollBar.Template><ControlTemplate TargetType="ScrollBar">
       <Track x:Name="PART_Track" IsDirectionReversed="True" Orientation="Vertical">
        <Track.DecreaseRepeatButton><RepeatButton Command="ScrollBar.PageUpCommand"><RepeatButton.Template><ControlTemplate TargetType="RepeatButton"><Border Background="Transparent"/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.DecreaseRepeatButton>
        <Track.Thumb><Thumb Cursor="Hand"><Thumb.Template><ControlTemplate TargetType="Thumb">
          <Grid Background="Transparent"><Border x:Name="pill" Background="#637189A8" Width="4" CornerRadius="3" Margin="0,3"/></Grid>
          <ControlTemplate.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="pill" Property="Background" Value="#B6CCEB"/><Setter TargetName="pill" Property="Width" Value="6"/></Trigger></ControlTemplate.Triggers>
        </ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
        <Track.IncreaseRepeatButton><RepeatButton Command="ScrollBar.PageDownCommand"><RepeatButton.Template><ControlTemplate TargetType="RepeatButton"><Border Background="Transparent"/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.IncreaseRepeatButton>
       </Track>
     </ControlTemplate></ScrollBar.Template>
   </ScrollBar>
 </Grid>
</ControlTemplate>
"""));
}
