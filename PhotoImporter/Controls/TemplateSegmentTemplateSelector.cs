using System.Windows;
using System.Windows.Controls;
using PhotoImporter.Models;

namespace PhotoImporter.Controls;

public class TemplateSegmentTemplateSelector : DataTemplateSelector
{
    public DataTemplate? TokenTemplate { get; set; }
    public DataTemplate? TextTemplate { get; set; }

    public override DataTemplate? SelectTemplate(object? item, DependencyObject container)
    {
        if (item is TemplateSegment segment)
        {
            return segment.Kind == SegmentKind.Token ? TokenTemplate : TextTemplate;
        }

        return base.SelectTemplate(item, container);
    }
}
