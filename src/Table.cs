using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace StygianDps;

/// <summary>A list with columns whose text can be selected and copied. A double click selects the whole cell.</summary>
static class Table
{
    const string Xmlns = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'";

    /// <param name="columns">Title, and the property of a row that is shown there.</param>
    public static void Columns(ListView list, params (string Title, string Field)[] columns)
    {
        var grid = new GridView();
        foreach (var (title, field) in columns) grid.Columns.Add(new() { Header = title, CellTemplate = Cell(field) });
        list.View = grid;

        // The text boxes keep clicks and arrow keys to themselves, but both still have to pick rows.
        list.PreviewMouseDown += (_, e) => { if (Row(e.OriginalSource) is { } row) row.IsSelected = true; };
        list.PreviewMouseDoubleClick += (_, e) => { if (Parent<TextBox>(e.OriginalSource) is { } cell) { cell.Focus(); cell.SelectAll(); e.Handled = true; } };
        list.PreviewKeyDown += (_, e) =>
        {
            int to = list.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
            if (e.OriginalSource is not TextBox || e.Key is not (Key.Up or Key.Down)) return;
            e.Handled = true;
            if (to < 0 || to >= list.Items.Count) return;
            list.SelectedIndex = to; list.ScrollIntoView(list.SelectedItem); list.UpdateLayout();
            (list.ItemContainerGenerator.ContainerFromIndex(to) as ListViewItem)?.Focus();
        };
    }

    /// <summary>Columns only adapt to their content once, so this makes them do it again.</summary>
    public static void Resize(ListView list)
    {
        foreach (var c in ((GridView)list.View).Columns) { c.Width = 0; c.Width = double.NaN; }
    }

    /// <summary>Low rows, in the colours of the chart. The theme's own rows are almost twice as high.</summary>
    public static Style LowRows() => (Style)XamlReader.Parse($$"""
        <Style {{Xmlns}} TargetType='ListViewItem'>
          <Setter Property='Height' Value='24'/>
          <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
          <Setter Property='Template'><Setter.Value>
            <ControlTemplate TargetType='ListViewItem'>
              <Border x:Name='Back' CornerRadius='4' Background='Transparent'><GridViewRowPresenter VerticalAlignment='Center'/></Border>
              <ControlTemplate.Triggers>
                <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Back' Property='Background' Value='#18FFFFFF'/></Trigger>
                <Trigger Property='IsSelected' Value='True'><Setter TargetName='Back' Property='Background' Value='#38FFCE8C'/></Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate>
          </Setter.Value></Setter>
        </Style>
        """);

    static DataTemplate Cell(string field) => (DataTemplate)XamlReader.Parse($$"""
        <DataTemplate {{Xmlns}}>
          <TextBox Text='{Binding {{field}}, Mode=OneWay}' IsReadOnly='True' IsTabStop='False' FocusVisualStyle='{x:Null}' Foreground='White' Background='Transparent'
                   BorderThickness='0' Padding='0' MinWidth='0' MinHeight='0' SelectionBrush='#4CC2FF' SelectionOpacity='0.5'>
            <TextBox.Template><ControlTemplate TargetType='TextBox'><Border x:Name='PART_ContentHost' Background='{TemplateBinding Background}'/></ControlTemplate></TextBox.Template>
          </TextBox>
        </DataTemplate>
        """);

    static ListViewItem? Row(object from) => Parent<ListViewItem>(from);

    static T? Parent<T>(object from) where T : DependencyObject
    {
        var d = from as DependencyObject;
        while (d is not (null or T)) d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }
}
