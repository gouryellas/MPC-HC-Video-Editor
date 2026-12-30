using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using MpcHcVideoEditor.Models;
using MpcHcVideoEditor.ViewModels;

namespace MpcHcVideoEditor.Views;

/// <summary>A list position, counted from one.</summary>
public sealed class OneUpConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is int index ? index + 1 : value;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

/// <summary>The task list inside the main window: one line per task.</summary>
public partial class TaskListPanel : UserControl
{
    public TaskListPanel()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as MainViewModel);
    }

    private MainViewModel? Model => DataContext as MainViewModel;

    public QueueJob? Selected => JobList.SelectedItem as QueueJob;

    private void Attach(MainViewModel? vm)
    {
        if (vm is null)
        {
            JobList.ItemsSource = null;
            return;
        }

        // Finished tasks drop off. They stay in the queue itself, which still
        // needs them to know what to delete afterwards.
        var view = new ListCollectionView(vm.Queue.Jobs)
        {
            Filter = o => o is QueueJob { State: not JobState.Done },
            IsLiveFiltering = true
        };
        view.LiveFilteringProperties.Add(nameof(QueueJob.State));
        JobList.ItemsSource = view;
    }

    private static QueueJob? JobOf(object sender) => (sender as FrameworkElement)?.DataContext as QueueJob;

    private void Pause_Click(object sender, RoutedEventArgs e)
    {
        if (Model is { } vm) vm.Queue.Paused = !vm.Queue.Paused;
    }

    private void Up_Click(object sender, RoutedEventArgs e)
    {
        if (JobOf(sender) is { } job) Model?.Queue.Move(job, -1);
    }

    private void Down_Click(object sender, RoutedEventArgs e)
    {
        if (JobOf(sender) is { } job) Model?.Queue.Move(job, 1);
    }

    private void Retry_Click(object sender, RoutedEventArgs e)
    {
        if (JobOf(sender) is { } job) Model?.Queue.Retry(job);
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (JobOf(sender) is { } job) Model?.Queue.Discard(job);
    }
}
