using Avalonia.Controls;
using Avalonia.Input;

namespace KreatonVideo;

/// <summary>What the program can be told to do. A command is written down once, with its key, and both the menu and the keyboard go by that.</summary>
public sealed class Commands
{
    readonly Dictionary<(Key Key, KeyModifiers With), (Action Run, bool WhileTyping)> _keys = [];
    readonly List<(Control Control, Func<bool> Possible)> _sometimes = [];

    /// <summary>A command in the menu. Its key works as well when the command is greyed out, so that it can say why nothing happens.</summary>
    /// <param name="whileTyping">The key also works in a text field, which has no use for it.</param>
    public MenuItem Item(string text, Action run, KeyGesture? key = null, Func<bool>? possible = null, bool whileTyping = false)
    {
        var item = new MenuItem { Header = text, InputGesture = key };     // only shown: Press handles the keys
        item.Click += (_, _) => run();
        if (key != null) Add(key, run, whileTyping);
        if (possible != null) When(item, possible);
        return item;
    }

    /// <summary>A command that only has a key.</summary>
    public void Add(KeyGesture key, Action run, bool whileTyping = false) => _keys.Add((key.Key, key.KeyModifiers), (run, whileTyping));

    /// <summary>Greys out a button or menu item when it can't be used.</summary>
    public void When(Control control, Func<bool> possible) => _sometimes.Add((control, possible));

    public void Refresh()
    {
        foreach (var (control, possible) in _sometimes) control.IsEnabled = possible();
    }

    /// <summary>Runs the command of a key, and tells whether there is one.</summary>
    public bool Press(Key key, KeyModifiers with, bool typing)
    {
        if (!_keys.TryGetValue((key, with), out var command) || typing && !command.WhileTyping) return false;
        command.Run();
        return true;
    }
}
