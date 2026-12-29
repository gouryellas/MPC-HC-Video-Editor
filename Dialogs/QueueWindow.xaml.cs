using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using MpcHcVideoEditor.Models;
using MpcHcVideoEditor.Services;
using MpcHcVideoEditor.ViewModels;

namespace MpcHcVideoEditor.Dialogs;

/// <summary>The jobs in the queue. Stays open beside the editor.</summary>
public partial class QueueWindow : Window
{
    private readonly MainViewModel _vm;

    public QueueWindow(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        JobList.ItemsSource = vm.Queue.Jobs;
        vm.Queue.PropertyChanged += OnQueueChanged;
        Closed += (_, _) => vm.Queue.PropertyChanged -= OnQueueChanged;
        ShowPause();
    }

    private void OnQueueChanged(object? sender, PropertyChangedEventArgs e) => ShowPause();

    private void ShowPause() => PauseButton.Content = _vm.Queue.Paused ? "Resume" : "Pause after this job";

    private QueueJob? Selected => JobList.SelectedItem as QueueJob;

    private void Act(Action<JobQueue, QueueJob> act)
    {
        if (Selected is { } job) act(_vm.Queue, job);
    }

    private void Pause_Click(object sender, RoutedEventArgs e) => _vm.Queue.Paused = !_vm.Queue.Paused;
    private void Up_Click(object sender, RoutedEventArgs e) => Act((q, j) => q.Move(j, -1));
    private void Down_Click(object sender, RoutedEventArgs e) => Act((q, j) => q.Move(j, 1));
    private void Cancel_Click(object sender, RoutedEventArgs e) => Act((q, j) => q.Cancel(j));
    private void Retry_Click(object sender, RoutedEventArgs e) => Act((q, j) => q.Retry(j));
    private void Remove_Click(object sender, RoutedEventArgs e) => Act((q, j) => q.Remove(j));
    private void Clear_Click(object sender, RoutedEventArgs e) => _vm.Queue.ClearFinished();

    // Only a job that has yet to run has an output worth lining work up on.
    private void Menu_Opened(object sender, RoutedEventArgs e) =>
        ThenMenu.IsEnabled = Selected?.State is JobState.Waiting or JobState.Running;

    private void Then_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is { } job && sender is MenuItem { Tag: string tag } && Enum.TryParse<StepKind>(tag, out var kind))
            _vm.ThenDo(job, kind);
    }
}
