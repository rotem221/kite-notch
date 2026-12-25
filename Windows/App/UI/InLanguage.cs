using System.Windows;
using System.Windows.Controls;

namespace Kitte.App;

public static class InLanguageExtensions
{
    public static FlowDirection Direction(this AppLanguage l) => l == AppLanguage.Hebrew ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
}

/// <summary>The root of each window: laid out in Kitte's language, and built anew when
/// the person chooses the other one. Dispose of it when the window closes.</summary>
public sealed class InLanguage : Decorator, IDisposable
{
    private readonly Func<WpfElement> build;
    private readonly IDisposable following;
    private AppLanguage shown;

    public InLanguage(AppModel model, Func<WpfElement> build)
    {
        this.build = build;
        Build();
        following = model.Follow(() => { if (Languages.Current != shown) Build(); }, nameof(AppModel.Settings));
    }

    private void Build()
    {
        shown = Languages.Current;
        FlowDirection = shown.Direction();
        var old = Child;
        Child = build();
        (old as IDisposable)?.Dispose();
    }

    public void Dispose()
    {
        following.Dispose();
        (Child as IDisposable)?.Dispose();
    }
}
