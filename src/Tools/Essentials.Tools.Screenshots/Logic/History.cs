namespace Essentials.Tools.Screenshots;

/// <summary>Undo and redo over states that never change once made.</summary>
public sealed class History<T>(T first) where T : class
{
    private readonly List<T> _states = [first];
    private int _index;
    private string? _lastStep;

    public T Current => _states[_index];
    public bool CanUndo => _index > 0;
    public bool CanRedo => _index < _states.Count - 1;

    /// <summary>
    /// Adds a state. Repeating the same named step, such as dragging a slider, replaces the last state
    /// so that one undo takes the whole step back.
    /// </summary>
    public void Push(T state, string? step = null)
    {
        _states.RemoveRange(_index + 1, _states.Count - _index - 1);
        if (step is not null && step == _lastStep && _index > 0) _states[_index] = state;
        else
        {
            _states.Add(state);
            _index++;
        }
        _lastStep = step;
    }

    /// <summary>Ends a repeated step, so the next one gets its own undo.</summary>
    public void EndStep() => _lastStep = null;

    public bool Undo() => Go(-1);

    public bool Redo() => Go(1);

    private bool Go(int by)
    {
        _lastStep = null;
        if (_index + by < 0 || _index + by >= _states.Count) return false;
        _index += by;
        return true;
    }
}
