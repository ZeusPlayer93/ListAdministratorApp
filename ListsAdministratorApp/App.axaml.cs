using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Data.Core;
using Avalonia.Data.Core.Plugins;
using Avalonia.Media;
using Avalonia.Styling;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using System.Linq;
using System;
using Avalonia.Markup.Xaml;
using ListsAdministratorApp.ViewModels;
using ListsAdministratorApp.Services;
using ListsAdministratorApp.Views;
using System.IO;

namespace ListsAdministratorApp;

public partial class App : Application
{
    public IHost? AppHost { get; private set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        ApplyThemeResources(ThemeVariant.Dark);
        ConfigureLogging();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Avoid duplicate validations from both Avalonia and the CommunityToolkit. 
            // More info: https://docs.avaloniaui.net/docs/guides/development-guides/data-validation#manage-validationplugins
            DisableAvaloniaDataAnnotationValidation();

            var window = new MainWindow();
            AppHost = Host.CreateDefaultBuilder()
                .UseSerilog()
                .ConfigureServices(services =>
                {
                    services.AddSingleton(window);
                    services.AddSingleton<IWorkspaceDialogService>(_ => new AvaloniaWorkspaceDialogService(window));
                    services.AddSingleton<MainWindowViewModel>();
                })
                .Build();

            window.DataContext = AppHost.Services.GetRequiredService<MainWindowViewModel>();
            desktop.MainWindow = window;

#if DEBUG
            window.AttachDevTools();
#endif
            desktop.Exit += (_, _) =>
            {
                AppHost?.Dispose();
                Log.CloseAndFlush();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    public void SetThemeVariant(ThemeVariant variant)
    {
        RequestedThemeVariant = variant;
        ApplyThemeResources(variant);
    }

    private void DisableAvaloniaDataAnnotationValidation()
    {
        // Get an array of plugins to remove
        var dataValidationPluginsToRemove =
            BindingPlugins.DataValidators.OfType<DataAnnotationsValidationPlugin>().ToArray();

        // remove each entry found
        foreach (var plugin in dataValidationPluginsToRemove)
        {
            BindingPlugins.DataValidators.Remove(plugin);
        }
    }

    private void ApplyThemeResources(ThemeVariant variant)
    {
        var light = variant == ThemeVariant.Light;

        SetBrush("AppBackgroundBrush", light ? Color.Parse("#F4F7FB") : Color.Parse("#07111F"));
        SetBrush("AppSurfaceBrush", light ? Color.Parse("#FFFFFF") : Color.Parse("#0D1728"));
        SetBrush("AppSurfaceAltBrush", light ? Color.Parse("#F1F6FD") : Color.Parse("#12233C"));
        SetBrush("AppSurfaceHoverBrush", light ? Color.Parse("#E3ECFB") : Color.Parse("#183052"));
        SetBrush("AppBorderBrush", light ? Color.Parse("#C8D5E7") : Color.Parse("#243B5E"));
        SetBrush("AppAccentBrush", Color.Parse("#2E73FF"));
        SetBrush("AppAccentSoftBrush", light ? Color.Parse("#DCE8FF") : Color.Parse("#1746A3"));
        SetBrush("AppTextBrush", light ? Color.Parse("#10233D") : Color.Parse("#EAF1FF"));
        SetBrush("AppMutedTextBrush", light ? Color.Parse("#50627D") : Color.Parse("#9AA9C6"));
        SetBrush("AppDangerBrush", Color.Parse("#E35D5D"));
        SetBrush("AppDangerSoftBrush", light ? Color.Parse("#FCECEF") : Color.Parse("#47202A"));
        SetBrush("AppOverlayBrush", light ? Color.Parse("#C5E8EEF8") : Color.Parse("#C5071120"));
    }

    private void SetBrush(string key, Color color)
    {
        Resources[key] = new SolidColorBrush(color);
    }

    private void ConfigureLogging()
    {
        var logsFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "ListsAdministratorApp",
            "logs");

        Directory.CreateDirectory(logsFolder);

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.Debug()
            .WriteTo.File(
                path: Path.Combine(logsFolder, "app-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                shared: true)
            .CreateLogger();
    }
}
