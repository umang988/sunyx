using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using LegionHub.Core;
using LegionHub.Web;

namespace LegionHub;

// The window: the app's page fills it (Web/Host.cs). Closing it hides it to the tray when the user
// keeps that setting on. Hidden for a minute, the page engine is closed to give its memory back.
public partial class MainWindow : Window
{
    internal Host Host { get; }
    readonly DispatcherTimer release = new() { Interval = TimeSpan.FromSeconds(60) };

    public MainWindow()
    {
        InitializeComponent();
        Host = new Host(Root, Note);
        release.Tick += (_, _) =>
        {
            release.Stop();
            Host.Release();
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(Native.Trim));
        };
        // A text shortcut being edited here must not go off while its letters are typed.
        Activated += (_, _) => Api.ClipApi.Focus(true);
        Deactivated += (_, _) => Api.ClipApi.Focus(false);
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) { release.Stop(); _ = Host.Show(); }
            else
            {
                App.WindowHidden();
                if (!App.Quitting && App.Options.Shots == null) release.Start();
            }
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Native.DarkTitleBar(new WindowInteropHelper(this).Handle);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!App.Quitting && Settings.CloseToTray) { e.Cancel = true; Hide(); return; }
        base.OnClosing(e);
        if (!App.Quitting) App.Quit();
    }
}
