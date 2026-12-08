using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CodeFlow.Domain;
using Microsoft.Win32;

namespace CodeFlow.Runner.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main()
    {
        var root = new DockPanel {Margin=new Thickness(20)};
        var open = new Button {Content="باز کردن پیشنهاد تغییر…",Padding=new Thickness(12,6,12,6),HorizontalAlignment=HorizontalAlignment.Right};
        var status = new TextBlock {Text="برای بازبینی، فایل JSON پیشنهاد تغییر را انتخاب کنید.",Margin=new Thickness(0,12,0,12),TextWrapping=TextWrapping.Wrap};
        var paths = new ListBox {MinWidth=160,MaxWidth=300,DisplayMemberPath=nameof(Change.Path)};
        var diff = new TextBox {IsReadOnly=true,FontFamily=new FontFamily("Consolas"),TextWrapping=TextWrapping.NoWrap,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto};
        DockPanel.SetDock(open,Dock.Top); DockPanel.SetDock(status,Dock.Top); DockPanel.SetDock(paths,Dock.Left);
        root.Children.Add(open); root.Children.Add(status); root.Children.Add(paths); root.Children.Add(diff);
        var window = new Window {Title="Nexora CodeFlow | بازبینی محلی",Width=920,Height=600,Content=root};
        paths.SelectionChanged += (_,_) => diff.Text=(paths.SelectedItem as Change)?.Diff ?? "";
        open.Click += async (_,_) =>
        {
            var dialog=new OpenFileDialog {Filter="Change proposal (*.json)|*.json",CheckFileExists=true};
            if(dialog.ShowDialog(window)!=true) return;
            paths.ItemsSource=null; diff.Clear(); open.IsEnabled=false;
            try
            {
                var candidate=await Task.Run(()=>{using var stream=File.OpenRead(dialog.FileName);return PreviewInput.Read(stream);});
                paths.ItemsSource=candidate.Changes; paths.SelectedIndex=0;
                status.Text=$"{candidate.Changes.Count} تغییر پیشنهادی | SHA-256: {candidate.CandidateDigest}";
            }
            catch(Exception error) when(error is IOException or UnauthorizedAccessException or JsonException or Rejected)
            {status.Text=error is Rejected ? error.Message : "فایل خوانده نشد یا قالب پیشنهاد معتبر نیست.";}
            finally {open.IsEnabled=true;}
        };
        new System.Windows.Application().Run(window);
    }
}
