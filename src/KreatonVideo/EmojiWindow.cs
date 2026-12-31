using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace KreatonVideo;

/// <summary>The emoticons to choose from. Stays open, so that several can be added.</summary>
public sealed class EmojiWindow : Window
{
    static readonly (string Name, string Items)[] Sets =
    [
        ("Faces", "😀 😃 😄 😁 😆 😅 😂 🙂 🙃 😉 😊 😇 🥰 😍 🤩 😘 😋 😜 🤪 🤓 😎 🥳 🤔 🤨 😐 😶 🙄 😏 😴 🤯 😱 😢 😭 😡 🤖 👻 💀 👽 🎃 😺"),
        ("Hands", "👍 👎 👌 ✌️ 🤞 👏 🙌 🤝 🙏 💪 👋 👉 👈 👆 👇 ✋ ✊ 👀 👤 👥 👨‍💻 👩‍💻 🧑‍🚀 🧑‍🎨 🧑‍🔧"),
        ("Symbols", "⭐ 🌟 ✨ ⚡ 🔥 💧 ❄️ 🌈 ☀️ 🌙 ❤️ 🧡 💛 💚 💙 💜 ✅ ❌ ❓ ❗ ➕ ➖ ⚠️ 🚫 💯 🔔 🔒 🔓 🔑 🛡️ ⚙️ 🔧 🔨 🔗 📌 📍 🏁 🚩 🔄 💡 🎯 🏆 🥇 💎 👑 💬 💥"),
        ("Tech", "💻 🖥️ 🖨️ ⌨️ 🖱️ 📱 ⌚ 📷 📹 🎥 📺 🎙️ 🎧 🔊 🔋 🔌 💾 💿 📁 📂 📄 📝 📊 📈 📉 📋 📎 ✂️ ✏️ 📚 📖 💰 💳 ✉️ 📧 📦 🗑️ 🔍 📡 🎮 🧠 🧩 🧪 🔬"),
        ("Things", "🚀 ✈️ 🚗 🚚 🚲 ⛵ 🏠 🏢 🎁 🎈 🎉 🎊 🎨 🎬 🎤 🎵 🎸 ⚽ 🏀 🎲 🍎 🍕 🍔 🎂 ☕ 🍺 ⏰ ⏳ 📅 🛒 🐶 🐱 🦊 🐼 🦄 🐝 🦋 🐢 🐳 🌵 🌳 🍀 🌻 🌍"),
    ];

    public event Action<string>? Picked;

    public EmojiWindow()
    {
        Title = "Emoticons";
        Icon = App.Icon;
        (Width, Height, MinWidth, MinHeight) = (440, 400, 300, 240);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Look.Panel;

        var tabs = new TabControl();
        foreach (var (name, items) in Sets)
        {
            var wrap = new WrapPanel();
            foreach (var emoji in items.Split(' '))
            {
                var button = new Button
                {
                    Width = 44, Height = 44, Margin = new Thickness(2), Padding = new Thickness(0), Background = Brushes.Transparent,
                    HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                    Content = new TextBlock { Text = emoji, FontSize = 24, LineHeight = 40, FontFamily = new FontFamily("Segoe UI Emoji") },
                };
                AutomationProperties.SetName(button, emoji);
                button.Click += (_, _) => Picked?.Invoke(emoji);
                wrap.Children.Add(button);
            }
            tabs.Items.Add(new TabItem { Header = name, FontSize = 14, Content = new ScrollViewer { Content = wrap } });
        }

        var other = new TextBox { Width = 120, PlaceholderText = "Win + ." };
        ToolTip.SetTip(other, "Press Windows + . in this field for every emoticon there is");
        var add = new Button { Content = "Add" };
        add.Click += (_, _) => { if (!string.IsNullOrWhiteSpace(other.Text)) Picked?.Invoke(other.Text.Trim()); };
        var bottom = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(10),
            Children = { new TextBlock { Text = "Any other:", VerticalAlignment = VerticalAlignment.Center, Foreground = Look.Dim }, other, add },
        };
        var dock = new DockPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        dock.Children.Add(bottom);
        dock.Children.Add(tabs);
        Content = dock;
    }
}
