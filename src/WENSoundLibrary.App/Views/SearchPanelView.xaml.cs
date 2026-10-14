using System.Windows.Controls;

namespace WENSoundLibrary.App.Views;

/// <summary>SearchPanelView 交互后端：暴露聚焦入口（“/”快捷键）。</summary>
public partial class SearchPanelView
{
    public SearchPanelView()
    {
        InitializeComponent();
    }

    public void FocusSearch() => SearchBox.Focus();
}
