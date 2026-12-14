namespace Signum.Playwright;

/// <summary>
/// The tabs of a react-bootstrap Tabs / Tab.Container, found by the eventKey the page gives each of them.
/// react-bootstrap writes that key on the nav item, and unlike the title it does not depend on the culture.
/// </summary>
public static class TabExtensions
{
    /// <summary>
    /// The header of a tab inside the container, selected or not.
    /// </summary>
    public static ILocator Tab(this ILocator container, string eventKey)
    {
        return container.Locator($".nav-tabs .nav-link[data-rr-ui-event-key='{eventKey}']");
    }

    /// <summary>
    /// The header of a tab, but only while it is the selected one: waiting for it to be visible is waiting
    /// for the tab to be open, and waiting for it not to be present is waiting for another one to be.
    /// </summary>
    public static ILocator SelectedTab(this ILocator container, string eventKey)
    {
        return container.Locator($".nav-tabs .nav-link[data-rr-ui-event-key='{eventKey}'][aria-selected='true']");
    }

    /// <summary>
    /// The pane of the selected tab. The panes of the other tabs stay mounted, so anything that also exists
    /// in one of them has to be looked for in here.
    /// </summary>
    public static ILocator ActiveTabPane(this ILocator container)
    {
        return container.Locator(".tab-pane.active");
    }

    /// <summary>
    /// Clicks the header of a tab and waits for it to be the selected one. Returns its pane.
    /// </summary>
    public static async Task<ILocator> SelectTabAsync(this ILocator container, string eventKey, float? timeoutMs = null)
    {
        await container.Tab(eventKey).SafeClickAsync();
        await container.SelectedTab(eventKey).WaitVisibleAsync(timeoutMs);

        return container.ActiveTabPane();
    }
}
