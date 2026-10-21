using System.Windows.Forms;
using WENSoundLibrary.App.Infrastructure;
using WENSoundLibrary.Core.Models;

namespace WENSoundLibrary.App.ViewModels.Dialogs;

/// <summary>添加音效库对话框 VM：路径选择（WinForms FolderBrowserDialog）+ 合法校验结果展示。</summary>
public sealed class AddLibraryDialogViewModel : ObservableObject
{
    private readonly AppHost _host;
    private string _rootPath = string.Empty;
    private string _name = string.Empty;
    private string _error = string.Empty;

    public AddLibraryDialogViewModel(AppHost host)
    {
        _host = host;
        BrowseCommand = new RelayCommand(Browse);
        ConfirmCommand = new RelayCommand(Confirm, () => !string.IsNullOrWhiteSpace(RootPath));
    }

    public string RootPath
    {
        get => _rootPath;
        set
        {
            if (SetProperty(ref _rootPath, value))
            {
                ConfirmCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    public string Error
    {
        get => _error;
        private set => SetProperty(ref _error, value);
    }

    public RelayCommand BrowseCommand { get; }
    public RelayCommand ConfirmCommand { get; }

    /// <summary>确认添加成功后的库（对话框据此关闭）。</summary>
    public SoundLibrary? Added { get; private set; }

    private void Browse()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "选择音效库根目录",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
        };
        if (dialog.ShowDialog() == DialogResult.OK)
        {
            RootPath = dialog.SelectedPath;
        }
    }

    private async void Confirm()
    {
        Error = string.Empty;
        // 路径校验/卷探测/数据库写入都放到后台，避免外接盘或网络盘在确认瞬间卡住对话框。
        var result = await Task.Run(() => _host.LibraryService.AddLibraryAsync(
            RootPath,
            string.IsNullOrWhiteSpace(Name) ? null : Name));
        if (result.IsSuccess)
        {
            Added = result.Value;
            Confirmed?.Invoke(this, EventArgs.Empty);
            return;
        }

        Error = $"[{result.Error?.Code}] {result.Error?.Message}";
    }

    public event EventHandler? Confirmed;
}
