using System.Windows;
using WENSoundLibrary.App.ViewModels.Dialogs;

namespace WENSoundLibrary.App.Views.Dialogs;

public partial class AiClassifyDialog : Window
{
    public AiClassifyDialog()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (DataContext is AiClassifyDialogViewModel vm)
            {
                await vm.InitializeAsync();
            }
        };
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
