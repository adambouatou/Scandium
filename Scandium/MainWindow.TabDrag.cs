// =============================================================================
//  MainWindow.TabDrag.cs  -  glisser-deposer des onglets, avec le glisser-deposer de WINDOWS (OLE) gere par le TabView
//    - reordonner dans la barre                      : fait par le TabView lui-meme (CanReorderTabs)
//    - deposer sur la barre d'une AUTRE fenetre      : TabStripDragOver / TabStripDrop de la fenetre d'arrivee
//    - deposer dans la zone de lecture d'une fenetre : OnRootDragOver / OnRootDrop
//    - deposer ailleurs (bureau, autre appli)        : TabDroppedOutside -> nouvelle fenetre
//    - fichier PDF venant de l'Explorateur           : meme chemin (StorageItems), voir OnRootDrop
//  Chaque fenetre etant un processus, seul un texte (TabTransfer, JSON) traverse : chemin du fichier + eventuelle COPIE TEMPORAIRE
//  contenant les annotations non enregistrees. Page, zoom et defilement passent par data.json (ImportReadingState).
//  La fenetre d'arrivee renvoie un accuse de reception (WM_COPYDATA) : seulement alors l'onglet d'origine se ferme ;
//  si l'ouverture echoue, l'onglet reste la ou il etait (rien n'est jamais perdu).
// =============================================================================
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using IOPath = System.IO.Path;

namespace Scandium;

public sealed partial class MainWindow
{
    private const int VkEscape = 0x1B;

    private bool _reordering;                         // reordonnancement en cours : le lecteur reste sur le meme onglet
    private TabViewItem? _dragItem;                       // onglet en cours de glisser depuis CETTE fenetre (null : aucun glisser)
    private object? _selectedBeforeDrag;
    private bool _dragEscape;                             // Echap appuye pendant le glisser : on annule, on ne detache pas
    private bool _detaching;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _escTimer;
    private readonly Dictionary<string, TabViewItem> _moves = new();       // identifiant de glisser -> onglet (ferme quand l'accuse arrive)
    private readonly HashSet<string> _importedTokens = new();              // un meme depot n'est traite qu'une fois (evenements remontes deux fois)

    // ------------------------------------------------------------------ cote SOURCE
    private void OnTabDragStarting(TabView sender, TabViewTabDragStartingEventArgs args)
    {
        _dragItem = args.Tab;
        _dragEscape = false;
        _selectedBeforeDrag = Tabs.SelectedItem;
        _reordering = true;                               // le lecteur reste sur le meme onglet pendant le reordonnancement
        StartEscapeWatch();

        // Accueil et Parametres se reordonnent mais ne quittent jamais la fenetre : aucune donnee ne les accompagne.
        if (args.Tab.Tag is not DocumentTab tab) return;
        // Impression en cours : le document est utilise par l'impression, il ne peut pas partir (le reordonnancement reste possible).
        if (_busy) return;

        foreach (string stale in _moves.Where(m => !Tabs.TabItems.Contains(m.Value)).Select(m => m.Key).ToList()) _moves.Remove(stale);
        SaveStateOf(tab);                                 // page, zoom, defilement : lus par la fenetre d'arrivee
        _data.Save();
        string token = Guid.NewGuid().ToString("N");
        _moves[token] = args.Tab;
        args.Data.RequestedOperation = DataPackageOperation.Move;
        // Les donnees ne sont preparees que si quelqu'un les demande (une copie du PDF peut etre longue a ecrire).
        args.Data.SetDataProvider(TabTransfer.Format, request => _ = ProvideTransferAsync(request, tab, token));
    }

    private async Task ProvideTransferAsync(DataProviderRequest request, DocumentTab tab, string token)
    {
        DataProviderDeferral deferral = request.GetDeferral();          // avant le premier await : Windows attend la fin
        try
        {
            TabTransfer? transfer = await BuildTransferAsync(tab, token);
            if (transfer != null) request.SetData(transfer.Serialize());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            CrashLog.Write("Préparation de l'onglet à déplacer", ex);
        }
        finally { deferral.Complete(); }
    }

    /// <summary>Ce qui accompagne l'onglet ; s'il a des annotations non enregistrees, elles sont ecrites dans une copie temporaire du PDF.</summary>
    private async Task<TabTransfer?> BuildTransferAsync(DocumentTab tab, string token)
    {
        string? backing = null;
        if (tab.AnnotsDirty)
        {
            if (!tab.Doc.SupportsAnnotations) return null;
            Directory.CreateDirectory(TabTransfer.TransferDir);
            backing = TabTransfer.NewBackingPath(tab.Path, TabTransfer.TransferDir);
            PdfDocument doc = tab.Doc;
            string target = backing;
            bool saved;
            try { saved = await Task.Run(() => doc.Save(target, incremental: false)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                CrashLog.Write("Copie temporaire des annotations impossible", ex);
                saved = false;
            }
            if (!saved) { DeleteQuietly(backing); return null; }
        }
        return new TabTransfer { SourcePid = Environment.ProcessId, SourceHwnd = Hwnd.ToInt64(), Token = token, Path = tab.Path, BackingPath = backing };
    }

    private static void DeleteQuietly(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Diag.Note("TabDrag.DeleteQuietly", ex); }
    }

    private void OnTabDragCompleted(TabView sender, TabViewTabDragCompletedEventArgs args)
    {
        // Attention : TabDroppedOutside arrive APRES cet evenement et a encore besoin de _dragEscape.
        _escTimer?.Stop();
        _dragItem = null;
        _reordering = false;
        // Le reordonnancement a peut-etre change l'onglet selectionne pendant que la vue etait figee : on resynchronise une fois.
        if (!ReferenceEquals(_selectedBeforeDrag, Tabs.SelectedItem)) { ShowCurrentTab(); SyncSettingsHost(); }
        _selectedBeforeDrag = null;
        ResetTabVisualStates();
        ScheduleTabHighlightSync();
    }

    /// <summary>Echap annule le glisser dans Windows ; on ne doit alors surtout pas ouvrir de nouvelle fenetre. On guette la touche pendant tout le glisser.</summary>
    private void StartEscapeWatch()
    {
        try
        {
            _escTimer ??= DispatcherQueue.CreateTimer();
            _escTimer.Interval = TimeSpan.FromMilliseconds(25);
            _escTimer.IsRepeating = true;
            _escTimer.Tick -= OnEscapeTick;
            _escTimer.Tick += OnEscapeTick;
            _escTimer.Start();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { Diag.Note("TabDrag.EscapeWatch", ex); }
    }

    private void OnEscapeTick(Microsoft.UI.Dispatching.DispatcherQueueTimer timer, object args)
    {
        if (WindowInterop.IsKeyDown(VkEscape)) _dragEscape = true;
    }

    /// <summary>Tab lache hors de toute barre d'onglets et hors de toute zone qui l'accepte : bureau, autre application, barre de titre...</summary>
    private async void OnTabDroppedOutside(TabView sender, TabViewTabDroppedOutsideEventArgs args)
    {
        try
        {
            TabViewItem item = args.Tab;
            if (item.Tag is not DocumentTab) return;                                   // Accueil / Parametres ne sortent pas
            if (_dragEscape || WindowInterop.IsKeyDown(VkEscape)) return;              // Echap : annule, rien ne bouge

            WindowInterop.DropTarget under = WindowInterop.WhatIsUnderCursor(Hwnd, out IntPtr other);
            if (under == WindowInterop.DropTarget.OwnWindow && WindowInterop.IsOnTabStrip(Hwnd)) return;     // zone vide de NOTRE barre de titre : l'onglet reste ici
            if (under == WindowInterop.DropTarget.OtherWindow && WindowInterop.IsOnTabStrip(other))
            {
                // Zone vide de la barre de titre d'une autre fenetre Scandium : Windows n'en fait pas une cible, on lui envoie l'onglet directement.
                await SendTabToWindowAsync(item, other);
                return;
            }
            await DetachTabAsync(item, atCursor: true);
        }
        catch (Exception ex) { ReportDropFailure(ex); }        // gestionnaire d'evenement : une exception non geree ici arreterait l'application
    }

    private async Task SendTabToWindowAsync(TabViewItem item, IntPtr other)
    {
        if (item.Tag is not DocumentTab tab || _busy) return;
        string token = Guid.NewGuid().ToString("N");
        TabTransfer? transfer = await BuildTransferAsync(tab, token);
        if (transfer == null) { ShowToast(L.T("Impossible d'ouvrir une nouvelle fenêtre : ") + L.T("Erreur inconnue")); return; }
        _moves[token] = item;
        string json = transfer.Serialize();
        bool sent = await Task.Run(() => WindowInterop.SendTransfer(other, Hwnd, json));
        if (!sent)
        {
            _moves.Remove(token);
            if (transfer.BackingPath != null) DeleteQuietly(transfer.BackingPath);
            ShowToast(L.T("Impossible d'ouvrir une nouvelle fenêtre : ") + L.T("Erreur inconnue"));
        }
        // Succes : l'onglet se ferme quand l'accuse de reception arrive (OnTransferAck).
    }

    /// <summary>Nouvelle fenetre pour cet onglet (lache hors de la fenetre, ou menu « Ouvrir dans une nouvelle fenetre »).</summary>
    private async Task DetachTabAsync(TabViewItem item, bool atCursor)
    {
        if (_detaching) return;
        _detaching = true;
        TabTransfer? transfer = null;
        try
        {
            if (item.Tag is not DocumentTab tab) return;                              // l'onglet d'accueil ne se detache pas
            (int cx, int cy) = WindowInterop.CursorPosition();                         // a noter tout de suite : le curseur bouge pendant la preparation

            // Dernier document de cette fenetre : le sortir sur le bureau ne ferait que recreer la meme fenetre.
            bool onlyDocument = Tabs.TabItems.OfType<TabViewItem>().Count(t => t.Tag is DocumentTab) == 1;
            if (atCursor && onlyDocument) return;

            if (_busy) { ShowToast(L.T("Impression en cours : attendez la fin pour détacher l'onglet.")); return; }
            if (!File.Exists(tab.Path)) { ShowToast(L.T("Fichier introuvable.")); return; }

            transfer = await BuildTransferAsync(tab, Guid.NewGuid().ToString("N"));
            if (transfer == null) { ShowToast(L.T("Impossible d'ouvrir une nouvelle fenêtre : ") + L.T("Erreur inconnue")); return; }
            if (!Tabs.TabItems.OfType<TabViewItem>().Any(t => t == item)) return;      // ferme pendant la preparation
            SaveStateOf(tab);
            _data.Save();

            var psi = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            psi.ArgumentList.Add(tab.Path);
            SizeInt32 size = AppWindow.Size;
            PointInt32 at = atCursor
                ? new PointInt32(cx - 160, cy - 22)                                           // le curseur reste sur la barre d'onglets
                : new PointInt32(AppWindow.Position.X + 40, AppWindow.Position.Y + 40);        // en cascade
            psi.ArgumentList.Add("-pos"); psi.ArgumentList.Add($"{at.X},{at.Y}");
            psi.ArgumentList.Add("-size"); psi.ArgumentList.Add($"{size.Width},{size.Height}");
            if (transfer.BackingPath != null) { psi.ArgumentList.Add("-backing"); psi.ArgumentList.Add(transfer.BackingPath); }
            using Process? started = Process.Start(psi);
            if (started == null) throw new InvalidOperationException(L.T("Erreur inconnue"));
            transfer = null;                                                             // la nouvelle fenetre est proprietaire de la copie temporaire

            await CloseTabAsync(item, skipSavePrompt: true);                             // les modifications voyagent dans la copie temporaire
            if (_closedFiles.Count > 0 && _closedFiles.Peek() == tab.Path) _closedFiles.Pop();   // il est ouvert ailleurs : pas de "rouvrir"
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or IOException or UnauthorizedAccessException)
        {
            CrashLog.Write("Détacher un onglet", ex);
            ShowToast(L.T("Impossible d'ouvrir une nouvelle fenêtre : ") + ex.Message);
        }
        finally
        {
            if (transfer?.BackingPath != null) DeleteQuietly(transfer.BackingPath);      // la fenetre n'a pas demarre : pas de copie orpheline
            _detaching = false;
        }
    }

    // ------------------------------------------------------------------ cote DESTINATION
    private void OnTabStripDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(TabTransfer.Format))
        {
            if (_dragItem != null) return;                   // notre propre onglet au-dessus de notre barre : le TabView gere le reordonnancement
            AcceptForeignTab(e);
            return;
        }
        AcceptFiles(e);
    }

    private async void OnTabStripDrop(object sender, DragEventArgs e)
    {
        try
        {
            if (e.DataView.Contains(TabTransfer.Format)) { if (_dragItem == null) await DropForeignTabAsync(e); return; }
            await DropFilesAsync(e);
        }
        catch (Exception ex) { ReportDropFailure(ex); }      // gestionnaire d'evenement : une exception non geree ici arreterait l'application
    }

    /// <summary>Reste de la fenetre (zone de lecture, panneaux, barre d'outils) : fichiers de l'Explorateur, onglets d'une autre fenetre, et notre propre onglet (= nouvelle fenetre).</summary>
    private void OnRootDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(TabTransfer.Format))
        {
            if (IsOverTabStrip(e)) return;                   // la barre d'onglets decide elle-meme
            if (_dragItem != null)
            {
                // Notre onglet au-dessus de notre zone de lecture : on l'accepte (pas d'icone « interdit ») ; le depot ouvre une nouvelle fenetre.
                e.AcceptedOperation = DataPackageOperation.Move;
                HideDragCaption(e);
            }
            else AcceptForeignTab(e);
            return;
        }
        AcceptFiles(e);
    }

    private async void OnRootDrop(object sender, DragEventArgs e)
    {
        try
        {
            if (e.DataView.Contains(TabTransfer.Format))
            {
                if (IsOverTabStrip(e)) return;
                if (_dragItem is { } own)
                {
                    // Apres la fin du glisser : une nouvelle fenetre s'ouvre pour l'onglet.
                    DispatcherQueue.TryEnqueue(async () => { try { await DetachTabAsync(own, atCursor: true); } catch (Exception ex) { ReportDropFailure(ex); } });
                }
                else await DropForeignTabAsync(e);
                return;
            }
            await DropFilesAsync(e);
        }
        catch (Exception ex) { ReportDropFailure(ex); }
    }

    private void ReportDropFailure(Exception ex)
    {
        CrashLog.Write("Dépôt dans la fenêtre", ex);
        ShowToast(L.T("Erreur : ") + ex.Message);
    }

    private bool IsOverTabStrip(DragEventArgs e)
    {
        Windows.Foundation.Point p = e.GetPosition(Tabs);
        return p.X >= 0 && p.Y >= 0 && p.X <= Tabs.ActualWidth && p.Y <= Tabs.ActualHeight;
    }

    private static void HideDragCaption(DragEventArgs e)
    {
        // Pas de texte « Deplacer » (ecrit dans la langue de Windows) ni de pictogramme : l'image de l'onglet suffit.
        e.DragUIOverride.IsCaptionVisible = false;
        e.DragUIOverride.IsGlyphVisible = false;
    }

    private static void AcceptForeignTab(DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.Move;
        HideDragCaption(e);
    }

    private static void AcceptFiles(DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = L.T("Ouvrir");
    }

    private async Task DropFilesAsync(DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        DragOperationDeferral deferral = e.GetDeferral();
        try
        {
            IReadOnlyList<Windows.Storage.IStorageItem> items = await e.DataView.GetStorageItemsAsync();
            bool any = false;
            foreach (Windows.Storage.IStorageItem item in items)
                if (item is Windows.Storage.StorageFile f && IsSupported(f.Path)) { any = true; await OpenUserFileAsync(f.Path); }
            if (!any && items.Count > 0) ShowToast(L.T("Le fichier est illisible, endommagé ou d'un format non pris en charge."));
        }
        finally { deferral.Complete(); }
    }

    private async Task DropForeignTabAsync(DragEventArgs e)
    {
        DragOperationDeferral deferral = e.GetDeferral();
        try
        {
            object data = await e.DataView.GetDataAsync(TabTransfer.Format);
            await ImportTransferJsonAsync(data as string);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            CrashLog.Write("Onglet reçu d'une autre fenêtre", ex);
            ShowToast(L.T("Erreur : ") + ex.Message);
        }
        finally { deferral.Complete(); }
    }

    /// <summary>Un onglet arrive par WM_COPYDATA (depot sur une zone que Windows ne traite pas comme cible).</summary>
    private void OnTransferReceived(string json)
    {
        DispatcherQueue.TryEnqueue(async () =>
        {
            try { await ImportTransferJsonAsync(json); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                CrashLog.Write("Onglet reçu d'une autre fenêtre", ex);
                ShowToast(L.T("Erreur : ") + ex.Message);
            }
        });
    }

    private async Task ImportTransferJsonAsync(string? json)
    {
        if (!TabTransfer.TryParse(json, TabTransfer.TransferDir, out TabTransfer? t, out string error) || t == null)
        {
            Diag.Note("TabDrag.Import", new InvalidDataException("Données d'onglet refusées : " + error));
            return;
        }
        if (t.SourcePid == Environment.ProcessId) return;                              // jamais d'onglet venant de nous-memes
        if (!_importedTokens.Add(t.Token)) return;                                     // deja traite

        if (!IsSupported(t.Path) || !File.Exists(t.Path)) { ShowToast(L.T("Fichier introuvable.")); return; }
        if (t.BackingPath != null && !File.Exists(t.BackingPath)) { ShowToast(L.T("Erreur : ") + L.T("Erreur inconnue")); return; }
        bool alreadyHere = Tabs.TabItems.OfType<TabViewItem>().Any(x => x.Tag is DocumentTab d && string.Equals(d.Path, t.Path, StringComparison.OrdinalIgnoreCase));
        if (alreadyHere && t.BackingPath != null)
        {
            // Deux versions du meme fichier dans la meme fenetre : on ne fusionne pas les modifications, l'onglet d'origine reste intact.
            ShowToast(L.T("Ce document est déjà ouvert ici : enregistrez ses annotations avant de le déplacer."));
            return;
        }

        ImportReadingState(t.Path);                                                    // page, zoom et defilement enregistres par la fenetre d'origine
        DocumentTab? tab = await OpenPathAsync(t.Path, backingPath: t.BackingPath);
        if (tab == null) return;                                                       // echec (deja signale) : l'onglet d'origine reste en place
        Activate();
        WindowInterop.BringToFront(Hwnd);
        IntPtr source = new IntPtr(t.SourceHwnd);
        string token = t.Token;
        await Task.Run(() => WindowInterop.SendAck(source, Hwnd, token));             // « bien recu » : la fenetre d'origine ferme son onglet
    }

    /// <summary>La fenetre d'arrivee a ouvert l'onglet : on ferme l'original ici (sans question : ses modifications sont parties dans la copie temporaire).</summary>
    private void OnTransferAck(string token)
    {
        DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                if (!_moves.Remove(token, out TabViewItem? item) || !Tabs.TabItems.Contains(item)) return;
                string? path = (item.Tag as DocumentTab)?.Path;
                await CloseTabAsync(item, skipSavePrompt: true);
                if (path != null && _closedFiles.Count > 0 && _closedFiles.Peek() == path) _closedFiles.Pop();     // ouvert ailleurs : pas de "rouvrir"
                // Plus aucun document ici : cette fenetre n'a plus de raison d'etre ouverte (comme l'Explorateur de Windows).
                if (!Tabs.TabItems.OfType<TabViewItem>().Any(t => t.Tag is DocumentTab)) Close();
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                CrashLog.Write("Fermeture de l'onglet déplacé", ex);
            }
        });
    }
}
