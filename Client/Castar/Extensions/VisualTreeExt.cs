using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Castar.Extensions;

internal static class VisualTreeExt
{
    // Includes the starting object: a click directly on a button is also an action click.
    internal static T? FindAncestor<T>(this DependencyObject? element) where T : DependencyObject
    {
        for (var current = element; current is not null;)
        {
            if (current is T match)
            {
                return match;
            }
            current = current is Visual or Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }
        return null;
    }

    internal static IEnumerable<T> GetVisualDescendants<T>(this DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
            {
                yield return match;
            }
            foreach (var descendant in child.GetVisualDescendants<T>())
            {
                yield return descendant;
            }
        }
    }
}
