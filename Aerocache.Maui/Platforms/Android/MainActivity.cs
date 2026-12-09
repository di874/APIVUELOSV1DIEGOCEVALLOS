#if ANDROID
using Android.App;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.View;

namespace Aerocache.Maui;

[Activity(
    Theme = "@style/Maui.SplashTheme",
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        // Respetar siempre la barra de estado (hora, batería) y barra de navegación en Android
        if (Window != null)
        {
            WindowCompat.SetDecorFitsSystemWindows(Window, true);
#pragma warning disable CA1422
            Window.SetStatusBarColor(Android.Graphics.Color.ParseColor("#0B1B3D"));
            Window.SetNavigationBarColor(Android.Graphics.Color.ParseColor("#071229"));
#pragma warning restore CA1422
        }
    }
}
#endif
