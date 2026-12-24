using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;

namespace AutoEqualizer.SoundDna.Learning;

/// <summary>What the card and the Settings section have in common.</summary>
internal static class LearningControls
{
    public static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Names a live region and has screen readers say it, if it is new.</summary>
    public static void Announce(TextBlock text, string words)
    {
        if (AutomationProperties.GetName(text) == words) return;
        AutomationProperties.SetName(text, words);
        if (words.Length > 0 && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            UIElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>True if the keyboard focus is on nothing, or on something that isn't shown any more.</summary>
    public static bool FocusWasLost() => Keyboard.FocusedElement is not UIElement { IsVisible: true };

    /// <summary>A held Enter would press what takes the focus next, such as Undo right after an answer.</summary>
    public static void IgnoreHeldEnter(object sender, KeyEventArgs e) => e.Handled |= e is { IsRepeat: true, Key: Key.Enter };
}
