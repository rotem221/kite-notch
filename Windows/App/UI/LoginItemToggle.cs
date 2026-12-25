using System.Windows;
using System.Windows.Controls;

namespace Kitte.App;

/// <summary>One switch: open Kitte when the PC starts. Off until the person turns it on.</summary>
public sealed class LoginItemToggle : Decorator
{
    private readonly LoginItem item = LoginItem.Shared;
    private Window? window;

    public LoginItemToggle()
    {
        item.Refresh();
        Child = new Live(Draw, (item, []));
        // It may have been changed in Windows' own list meanwhile.
        Loaded += (_, _) => { window = Window.GetWindow(this); if (window is not null) window.Activated += Again; };
        Unloaded += (_, _) => { if (window is not null) window.Activated -= Again; window = null; };
    }

    private void Again(object? sender, EventArgs e) => item.Refresh();

    private WpfElement Draw()
    {
        var name = Say("פתיחה עם הדלקת המחשב", "Open when the PC starts");
        var words = Ui.Column(1, Forms.Text(name));
        words.VerticalAlignment = VerticalAlignment.Center;
        if (item.NeedsApproval)
        {
            var link = Forms.Link(Say("כבוי ברשימה של Windows. להדליק שם", "Off in Windows’ own list. Turn it on there"), LoginItem.OpenSettings, Forms.Detail);
            link.HorizontalAlignment = HorizontalAlignment.Left;
            words.Children.Add(link);
        }
        else if (item.Failed) words.Children.Add(Forms.Text(Say("Windows לא שמר את הבחירה. אפשר לנסות שוב.", "Windows did not save it. Try again."), Forms.Detail, Look.Now.Bad));
        return Forms.Row(words, new Switch(name, item.IsOn, on => { item.Set(on); if (item.IsOn != on) MainActor.Post(() => (Child as Live)?.Redraw()); }));
    }
}
