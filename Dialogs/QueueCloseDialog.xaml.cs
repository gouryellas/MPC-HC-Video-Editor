using System.Windows;

namespace MpcHcVideoEditor.Dialogs;

public enum QueueCloseChoice { Cancel, Finish, Keep, Discard }

public partial class QueueCloseDialog : Window
{
    public QueueCloseChoice Choice { get; private set; } = QueueCloseChoice.Cancel;

    public QueueCloseDialog() => InitializeComponent();

    private void Finish_Click(object sender, RoutedEventArgs e) => Pick(QueueCloseChoice.Finish);
    private void Keep_Click(object sender, RoutedEventArgs e) => Pick(QueueCloseChoice.Keep);
    private void Discard_Click(object sender, RoutedEventArgs e) => Pick(QueueCloseChoice.Discard);

    private void Pick(QueueCloseChoice choice)
    {
        Choice = choice;
        DialogResult = true;
    }
}
