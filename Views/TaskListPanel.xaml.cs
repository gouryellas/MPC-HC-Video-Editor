using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using MpcHcVideoEditor.Models;
using MpcHcVideoEditor.Services;
using MpcHcVideoEditor.ViewModels;

namespace MpcHcVideoEditor.Views;

/// <summary>The jobs in the task list, shown inside the main window.</summary>
public partial class TaskListPanel : UserControl
{
    private MainViewModel? _vm;

    public TaskListPanel()
    {
        InitializeComponent();
        ShowPause();
        DataContextChanged += (_, _) => Attach(DataContext as MainViewModel);
    }

    public QueueJob? Selected => JobList.SelectedItem as QueueJob;

    private void Attach(MainViewModel? vm)
    {
        if (_vm is not null) _vm.Queue.PropertyChanged -= OnQueueChanged;
        _vm = vm;
        JobList.ItemsSource = vm?.Queue.Jobs;
        if (vm is not null) vm.Queue.PropertyChanged += OnQueueChanged;
        ShowPause();
    }

    // The columns share the whole width, so none of it is left blank.
    private void JobList_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (JobList.View is not GridView view) return;

        var room = e.NewSize.Width - SystemParameters.VerticalScrollBarWidth - 6;
        if (room <= 0) return;

        double[] shares = { 160, 220, 220, 160 };
        for (var i = 0; i < view.Columns.Count; i++)
            view.Columns[i].Width = room * shares[i] / shares.Sum();
    }

    private void OnQueueChanged(object? sender, PropertyChangedEventArgs e) => ShowPause();

    private void ShowPause() =>
        PauseButton.Content = _vm?.Queue.Paused == true ? "Resume" : "Pause after this job";

    private void Act(Action<JobQueue, QueueJob> act)
    {
        if (_vm is not null && Selected is { } job) act(_vm.Queue, job);
    }

    private void Pause_Click(object sender, RoutedEventArgs e)
    {
        if (_vm is not null) _vm.Queue.Paused = !_vm.Queue.Paused;
    }

    private void Up_Click(object sender, RoutedEventArgs e) => Act((q, j) => q.Move(j, -1));
    private void Down_Click(object sender, RoutedEventArgs e) => Act((q, j) => q.Move(j, 1));
    private void Cancel_Click(object sender, RoutedEventArgs e) => Act((q, j) => q.Cancel(j));
    private void Retry_Click(object sender, RoutedEventArgs e) => Act((q, j) => q.Retry(j));
    private void Remove_Click(object sender, RoutedEventArgs e) => Act((q, j) => q.Remove(j));
    private void Clear_Click(object sender, RoutedEventArgs e) => _vm?.Queue.ClearFinished();
}
