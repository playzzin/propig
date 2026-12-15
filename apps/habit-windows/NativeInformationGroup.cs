using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace ProPig.Habits;

// Decorative WPF borders have no automation peer. These labelled content regions are navigable.
internal sealed class NativeInformationGroup : Border
{
    protected override AutomationPeer OnCreateAutomationPeer() => new GroupPeer(this);

    private sealed class GroupPeer(NativeInformationGroup owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetClassNameCore() => nameof(NativeInformationGroup);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;
        protected override bool IsControlElementCore() => true;
    }
}
