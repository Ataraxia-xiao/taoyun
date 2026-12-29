using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Taoyun.App.ViewModels;

namespace Taoyun.App.Views;

public partial class SongsView : UserControl
{
    private SongsViewModel? _vm;

    public SongsView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += (_, _) => AttachViewModel();
        Unloaded += (_, _) => DetachViewModel();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        DetachViewModel();
        AttachViewModel();
    }

    private void AttachViewModel()
    {
        if (DataContext is not SongsViewModel vm || ReferenceEquals(vm, _vm)) return;
        _vm = vm;
        _vm.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void DetachViewModel()
    {
        if (_vm is null) return;
        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _vm = null;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SongsViewModel.ActiveSheetNote) or nameof(SongsViewModel.IsPerformanceMode))
            Dispatcher.BeginInvoke(new Action(ScrollActiveStageNoteIntoView), DispatcherPriority.Background);
    }

    /// <summary>演奏模式音符轨道：当前音符随进度自动滚动到可见位置，长曲谱不会看丢。</summary>
    private void ScrollActiveStageNoteIntoView()
    {
        if (!IsLoaded || DataContext is not SongsViewModel vm || !vm.IsPerformanceMode) return;
        var note = vm.ActiveSheetNote;
        if (note is null) return;
        if (StageNotesList.ItemContainerGenerator.ContainerFromItem(note) is FrameworkElement container)
            container.BringIntoView();
    }
}
