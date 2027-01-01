// =============================================================================
//  UiLocalizer.cs  -  traduit les textes ecrits directement dans MainWindow.xaml
//  (les textes crees en code passent par L.T). On parcourt l'arbre logique : boutons, textes,
//  info-bulles, noms pour lecteurs d'ecran. Sans effet en francais.
// =============================================================================
using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Scandium;

internal static class UiLocalizer
{
    public static void Apply(DependencyObject root)
    {
        if (L.Code == "fr") return;
        try { Walk(root, 0); } catch (Exception swallowed) { /* une traduction manquee ne doit jamais empecher le demarrage */ Diag.Note("UiLocalizer:18", swallowed); }
    }

    private static void Walk(DependencyObject? d, int depth)
    {
        if (d == null || depth > 60) return;

        switch (d)
        {
            case TextBlock tb:
                if (!string.IsNullOrEmpty(tb.Text)) tb.Text = L.T(tb.Text);
                break;
            case AutoSuggestBox asb:
                if (!string.IsNullOrEmpty(asb.PlaceholderText)) asb.PlaceholderText = L.T(asb.PlaceholderText);
                break;
            case TextBox box:
                if (!string.IsNullOrEmpty(box.PlaceholderText)) box.PlaceholderText = L.T(box.PlaceholderText);
                break;
        }

        string? name = AutomationProperties.GetName(d);
        if (!string.IsNullOrEmpty(name)) AutomationProperties.SetName(d, L.T(name));
        if (ToolTipService.GetToolTip(d) is string tip && tip.Length > 0) ToolTipService.SetToolTip(d, L.T(tip));

        switch (d)
        {
            case ContentControl cc:                  // boutons, ScrollViewer... : le contenu est un texte ou un autre element
                if (cc.Content is string s) { if (s.Length > 0) cc.Content = L.T(s); }
                else Walk(cc.Content as DependencyObject, depth + 1);
                break;
            case Panel p:
                foreach (UIElement child in p.Children) Walk(child, depth + 1);
                break;
            case Border b:
                Walk(b.Child, depth + 1);
                break;
            case TabView:
                break;                              // les onglets sont crees et traduits en code
        }
    }
}
