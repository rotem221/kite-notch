using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Kitte.App;

/// <summary>State that windows follow: says which property changed.
/// (Swift's <c>@Observable</c>.) Main thread only.</summary>
public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Keeps the value and tells whoever listens; true when it was new.</summary>
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Changed(name);
        return true;
    }

    /// <summary>For values worked out from others.</summary>
    protected internal void Changed([CallerMemberName] string name = "") => PropertyChanged?.Invoke(this, new(name));

    /// <summary>Calls <paramref name="update"/> when one of these properties
    /// changes (any of them, with none named), once per turn of the main
    /// thread. Dispose of the result to stop.</summary>
    public IDisposable Follow(Action update, params string[] names)
    {
        var due = false;
        var on = true;
        void Heard(object? _, PropertyChangedEventArgs e)
        {
            if (due || names.Length > 0 && !names.Contains(e.PropertyName)) return;
            due = true;
            MainActor.Post(() => { due = false; if (on) update(); });
        }
        PropertyChanged += Heard;
        return new Ending(() => { on = false; PropertyChanged -= Heard; });
    }

    private sealed class Ending(Action end) : IDisposable { public void Dispose() => end(); }
}
