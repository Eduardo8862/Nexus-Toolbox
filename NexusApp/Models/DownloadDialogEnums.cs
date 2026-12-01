namespace NexusTools.Models
{
    public enum DownloadDialogMode
    {
        Configure,
        DownloadToUsb,
        InstallLocal
    }

    public enum DialogActionTaken
    {
        Cancelled,
        SelectedOnly,
        DownloadToUsb,
        InstallLocal
    }
}
