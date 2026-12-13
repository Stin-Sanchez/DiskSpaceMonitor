using System.Windows;

namespace DiskSpaceMonitor.App;

/// <summary>Aviso único explicando que la app corre como administrador.</summary>
public partial class NoticeWindow : Window
{
    public NoticeWindow() => InitializeComponent();

    public bool DontShowAgain => DontShowCheck.IsChecked == true;

    private void Ok_Click(object sender, RoutedEventArgs e) => Close();
}
