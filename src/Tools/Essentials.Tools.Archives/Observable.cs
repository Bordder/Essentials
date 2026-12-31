using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Essentials.Tools.Archives;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Changed(name);
        return true;
    }

    /// <summary>An empty name means that everything changed.</summary>
    protected void Changed([CallerMemberName] string name = "") => PropertyChanged?.Invoke(this, new(name));
}
