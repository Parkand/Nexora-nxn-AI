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
        var sample = new Button {Content="اجرای نمونهٔ دو فایلی",Padding=open.Padding,Margin=new Thickness(8,0,0,0)};
        var toolbar=new StackPanel {Orientation=Orientation.Horizontal,FlowDirection=FlowDirection.RightToLeft};
        toolbar.Children.Add(open); toolbar.Children.Add(sample);
        var status = new TextBlock {Text="برای بازبینی، فایل JSON پیشنهاد تغییر را انتخاب کنید.",Margin=new Thickness(0,12,0,12),TextWrapping=TextWrapping.Wrap};
        var paths = new ListBox {MinWidth=160,MaxWidth=300,DisplayMemberPath=nameof(Change.Path)};
        var diff = new TextBox {IsReadOnly=true,FontFamily=new FontFamily("Consolas"),TextWrapping=TextWrapping.NoWrap,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto};
        status.FlowDirection=FlowDirection.RightToLeft;
        DockPanel.SetDock(toolbar,Dock.Top); DockPanel.SetDock(status,Dock.Top); DockPanel.SetDock(paths,Dock.Left);
        root.Children.Add(toolbar); root.Children.Add(status); root.Children.Add(paths); root.Children.Add(diff);
        var window = new Window {Title="Nexora CodeFlow | بازبینی محلی",Width=920,Height=600,Content=root};
        paths.SelectionChanged += (_,_) => diff.Text=(paths.SelectedItem as Change)?.Diff ?? "";
        async Task Review(Func<Stream> source)
        {
            paths.ItemsSource=null; diff.Clear(); toolbar.IsEnabled=false;
            status.Text="در حال خواندن و بررسی پیشنهاد…";
            try
            {
                var run=await Task.Run(()=>{using var stream=source();return PreviewInput.Run(stream);});
                var candidate=run.Candidate;
                paths.ItemsSource=candidate.Changes; paths.SelectedIndex=0;
                status.Text=$"{candidate.Changes.Count} تغییر پیشنهادی؛ فایل‌ها برای بازبینی آماده‌اند.\nSHA-256: {candidate.CandidateDigest}";
            }
            catch(Exception error) when(error is IOException or UnauthorizedAccessException or JsonException or Rejected)
            {status.Text=error is Rejected ? error.Message : "فایل خوانده نشد یا قالب پیشنهاد معتبر نیست.";}
            finally {toolbar.IsEnabled=true;}
        }
        sample.Click += async (_,_) => await Review(()=>typeof(Program).Assembly.GetManifestResourceStream("Nexora.Sample") ?? throw new FileNotFoundException());
        open.Click += async (_,_) =>
        {
            var dialog=new OpenFileDialog {Filter="Change proposal (*.json)|*.json",CheckFileExists=true};
            if(dialog.ShowDialog(window)==true)
            {
                var file=dialog.FileName;
                await Review(()=>File.OpenRead(file));
            }
        };
        new System.Windows.Application().Run(window);
    }
}
