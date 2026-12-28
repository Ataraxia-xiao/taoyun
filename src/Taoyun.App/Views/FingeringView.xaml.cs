using System.Windows.Controls;
using Taoyun.App.ViewModels;

namespace Taoyun.App.Views;

public partial class FingeringView : UserControl
{
    public FingeringView()
    {
        InitializeComponent();
        Board.HoleClicked += (_, hole) =>
        {
            if (DataContext is FingeringViewModel vm)
                vm.ToggleHole(hole);
        };
    }
}
