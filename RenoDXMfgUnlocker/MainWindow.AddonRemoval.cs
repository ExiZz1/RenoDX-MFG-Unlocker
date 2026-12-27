using System.IO;
using System.Windows;

namespace RenoDXMfgUnlocker;

public partial class MainWindow
{
    private async void HomeRemoveAddon_Click(object sender, RoutedEventArgs e)
    {
        if (AnyFileOperationBusy || homeAssetKind != MfgAssetKind.Addon || !HasCurrentExecutable()) return;
        var root = selectedGameRoot!;
        var exe = selectedExe!;
        var revision = standaloneRevision;
        var l = LocalizedPresentation.Language;
        var service = CreateBackupService(root);
        bool Running(string path) => IsSelectedGameProcessRunning(path, out _);
        bool Current() => Dispatcher.Invoke(() => revision == standaloneRevision && SamePath(root, selectedGameRoot) &&
            SamePath(exe, selectedExe) && homeAssetKind == MfgAssetKind.Addon);
        addonInstallBusy = true;
        RenderStandaloneControls();
        try
        {
            var preview = await Task.Run(() => service.PreviewAddonRemoval(root, exe, Running));
            if (!Current()) return;
            if (preview is null)
            {
                var bundle=await Task.Run(()=>service.ListTransactions(root).FirstOrDefault(t=>
                    t.ManifestVerified&&t.Status=="Completed"&&t.Files.Count>1&&t.Files.Any(f=>
                        SamePath(Path.Combine(root,f.RelativeTargetPath),AddonTargetEvidence.AddonPath(exe)))&&
                    service.ReadRecoveryTarget(root,t.TransactionId)?.RelativeExecutable==Path.GetRelativePath(root,exe).Replace('\\','/')));
                if(!Current())return;
                if(bundle!=null){
                    addonInstallBusy=false;
                    OpenRecoveryPage(focusTransaction:bundle.TransactionId);
                    return;
                }
                if (ShowThemeConfirmation(l.Lookup("Remove Add-on"),
                    l.Lookup("Safe Add-on removal was not verified. Open the game folder?")) && Current()) OpenFolder_Click(sender, e);
                return;
            }
            if (!ShowThemeConfirmation(l.Lookup("Remove Add-on"),
                l.Lookup("Remove this managed Add-on file?") + "\n\n" + preview.Target + "\n\nSHA-256 " + preview.Sha256)) return;
            await service.RemoveAddonAsync(preview, Current, Running);
            Log(l.Lookup("Add-on removed."));
            await RefreshAddonAfterInstallAsync(root, exe);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or System.Security.Cryptography.CryptographicException)
        {
            ShowThemeDialog(l.Lookup("Remove Add-on"), l.Lookup(ex.Message), isError: true);
        }
        finally { addonInstallBusy = false; RequestAddonInspection(); RefreshStandaloneObservation(); }
    }
}
