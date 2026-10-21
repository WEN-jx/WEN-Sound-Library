using System.Windows;
using WENSoundLibrary.App.ViewModels.Dialogs;

namespace WENSoundLibrary.App.Views.Dialogs;

public partial class OrganizeDialog : Window
{
    public OrganizeDialog()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (DataContext is OrganizeDialogViewModel vm)
            {
                await vm.InitializeAsync();
            }
        };
    }
}
