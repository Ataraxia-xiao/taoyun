using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Taoyun.App.Infrastructure;
using Taoyun.App.ViewModels;

namespace Taoyun.App.Views;

public partial class PlayView : UserControl
{
    private int? _mouseNote;

    public PlayView() => InitializeComponent();

    private void OnPadDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: NotePadVm pad } && DataContext is PlayViewModel vm)
        {
            _mouseNote = pad.NoteIndex;
            vm.PressNote(pad.NoteIndex);
            e.Handled = true;
        }
    }

    private void OnPadUp(object sender, MouseButtonEventArgs e)
    {
        if (_mouseNote is int idx && DataContext is PlayViewModel vm)
        {
            vm.ReleaseNote(idx);
            _mouseNote = null;
        }
    }

    private void OnPadLeave(object sender, MouseEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: NotePadVm pad }
            && _mouseNote == pad.NoteIndex
            && DataContext is PlayViewModel vm)
        {
            vm.ReleaseNote(pad.NoteIndex);
            _mouseNote = null;
        }
    }
}
