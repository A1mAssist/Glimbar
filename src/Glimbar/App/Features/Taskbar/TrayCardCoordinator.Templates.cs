
using System.Windows.Controls;
namespace Glimbar.App.Features.Taskbar;

internal sealed partial class TrayCardView
{
    private static ControlTemplate Template(string xaml) =>
        (ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml);

    [System.ThreadStatic] private static ControlTemplate? _scrollTemplate;
    private static ControlTemplate ScrollTemplate => _scrollTemplate ??= Template("""
<ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ScrollViewer">
 <Grid Background="Transparent">
   <Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
   <ScrollContentPresenter x:Name="PART_ScrollContentPresenter" Content="{TemplateBinding Content}" CanContentScroll="{TemplateBinding CanContentScroll}"/>
   <ScrollBar x:Name="PART_VerticalScrollBar" Grid.Column="1" Width="10" Orientation="Vertical" Visibility="{TemplateBinding ComputedVerticalScrollBarVisibility}" Value="{Binding VerticalOffset, RelativeSource={RelativeSource TemplatedParent}, Mode=OneWay}" Maximum="{TemplateBinding ScrollableHeight}" ViewportSize="{TemplateBinding ViewportHeight}">
     <ScrollBar.Template><ControlTemplate TargetType="ScrollBar">
       <Track x:Name="PART_Track" IsDirectionReversed="True" Orientation="Vertical">
        <Track.DecreaseRepeatButton><RepeatButton Command="ScrollBar.PageUpCommand"><RepeatButton.Template><ControlTemplate TargetType="RepeatButton"><Border Background="Transparent"/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.DecreaseRepeatButton>
        <Track.Thumb><Thumb Cursor="Hand"><Thumb.Template><ControlTemplate TargetType="Thumb">
          <Grid Background="Transparent"><Border x:Name="pill" Background="{Binding Foreground, RelativeSource={RelativeSource AncestorType=ScrollViewer}}" Opacity=".55" Width="4" CornerRadius="3" Margin="0,3"/></Grid>
          <ControlTemplate.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="pill" Property="Opacity" Value="1"/><Setter TargetName="pill" Property="Width" Value="6"/></Trigger></ControlTemplate.Triggers>
        </ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
        <Track.IncreaseRepeatButton><RepeatButton Command="ScrollBar.PageDownCommand"><RepeatButton.Template><ControlTemplate TargetType="RepeatButton"><Border Background="Transparent"/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.IncreaseRepeatButton>
       </Track>
     </ControlTemplate></ScrollBar.Template>
   </ScrollBar>
 </Grid>
</ControlTemplate>
""");
}
