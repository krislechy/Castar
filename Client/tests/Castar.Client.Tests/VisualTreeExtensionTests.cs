using Castar.Extensions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

internal static class VisualTreeExtensionTests
{
    internal static void Run()
    {
        var panel = new StackPanel();
        var button = new Button();
        var nestedButton = new Button();
        panel.Children.Add(button);
        panel.Children.Add(new Border { Child = nestedButton });
        Check(button.FindAncestor<Button>() == button, "starting element is included");
        Check(button.FindAncestor<StackPanel>() == panel, "visual ancestor is found");
        Check(panel.GetVisualDescendants<Button>().SequenceEqual([button, nestedButton]), "depth-first descendant order");
        var text = new TextBlock();
        var run = new Run("Text");
        text.Inlines.Add(run);
        Check(run.FindAncestor<TextBlock>() == text, "nonvisual content uses its logical parent");
        Check(((DependencyObject?)null).FindAncestor<Button>() is null, "missing source has no ancestor");
        Console.WriteLine("PASS visual-tree extensions: self, visual/logical parents, ordering and missing source");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
