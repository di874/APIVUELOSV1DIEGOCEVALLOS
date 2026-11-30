namespace Aerocache.Maui;

public partial class App : Application
{
    private readonly MainPage _mainPage;

    public App(MainPage mainPage)
    {
        InitializeComponent();
        _mainPage = mainPage;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        return new Window(new NavigationPage(_mainPage)
        {
            BarBackgroundColor = Color.FromArgb("#0B1B3D"),
            BarTextColor = Colors.White
        })
        {
            Title = "AEROCACHE Airlines — Portal Cliente Final (.NET MAUI)",
            Width = 1280,
            Height = 860
        };
    }
}
