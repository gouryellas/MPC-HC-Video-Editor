using CommunityToolkit.Mvvm.Input;
using MpcHcVideoEditor.Models;
using MpcHcVideoEditor.Services;

namespace MpcHcVideoEditor.ViewModels;

/// <summary>Where the window's sections sit, and whether the task list shows.</summary>
public partial class MainViewModel
{
    public string SectionOrder
    {
        get => _settings.Current.SectionOrder;
        set
        {
            var order = string.Join(", ", SectionLayout.Parse(value));
            if (_settings.Current.SectionOrder == order) return;

            _settings.Current.SectionOrder = order;
            _settings.Save();
            OnPropertyChanged();
        }
    }

    public bool SidePanelOnLeft
    {
        get => _settings.Current.SidePanelOnLeft;
        set
        {
            if (_settings.Current.SidePanelOnLeft == value) return;

            _settings.Current.SidePanelOnLeft = value;
            _settings.Save();
            OnPropertyChanged();
        }
    }

    public bool ShowTaskList
    {
        get => _settings.Current.ShowTaskList;
        set
        {
            if (_settings.Current.ShowTaskList == value) return;

            _settings.Current.ShowTaskList = value;
            _settings.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowTaskListHeader));
        }
    }

    public string ShowTaskListHeader => ShowTaskList ? "Hide task list" : "Show task list";

    [RelayCommand]
    private void ToggleTaskList() => ShowTaskList = !ShowTaskList;

    /// <summary>Removes every job but the one running.</summary>
    [RelayCommand]
    private void ClearTaskList() => _queue.Clear();

    private void LogTask(string what, QueueJob job) =>
        Console.Add($"{what}: {job.Title} from {job.SourceDisplay}", StatusLevel.Normal);
}
