namespace TaskSchedulerApp;

public partial class App : Application
{
	public App()
	{
		InitializeComponent();
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		return new Window(new MainPage()) { Title = "Task Scheduler", Width = 1200, Height = 750 };
	}
}
