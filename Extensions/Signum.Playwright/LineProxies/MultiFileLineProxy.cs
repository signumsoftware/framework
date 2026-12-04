namespace Signum.Playwright.LineProxies;

/// <summary>
/// Proxy for MultiFileLine.tsx
/// </summary>
public class MultiFileLineProxy : BaseLineProxy
{
    public MultiFileLineProxy(ILocator element, PropertyRoute route)
        : base(element, route)
    {
    }

    /// <summary>
    /// One row per file. The last row of the table holds the uploader (or "Add more files") and has no
    /// td.item-group, which is what tells it apart.
    /// </summary>
    public ILocator Rows => Element.Locator("table.sf-multi-value > tbody > tr:has(> td.item-group)");

    public ILocator Row(int index) => Rows.Nth(index);

    public ILocator FileInput => Element.Locator("input[type=file]");

    /// <summary>
    /// Once there is a file the uploader is replaced by this button, unless forceShowUploader is set.
    /// </summary>
    public ILocator AddMoreFilesButton => Element.Locator("table.sf-multi-value button.sf-create");

    public Task<int> CountAsync() => Rows.CountAsync();

    public async Task<List<string>> FileNamesAsync()
    {
        var texts = await Rows.Locator(".file-control").AllInnerTextsAsync();

        return texts.Select(t => t.Trim()).ToList();
    }

    public override async Task<object?> GetValueUntypedAsync() => await FileNamesAsync();

    public override async Task SetValueUntypedAsync(object? value)
    {
        if (value is string path)
            await AddFilesAsync(path);
        else if (value is IEnumerable<string> paths)
            await AddFilesAsync(paths.ToArray());
        else
            throw new InvalidOperationException("MultiFileLineProxy expects a file path or a collection of file paths.");
    }

    /// <summary>
    /// Neither the uploader nor "Add more files" is rendered when the line is read-only.
    /// </summary>
    public override async Task<bool> IsReadonlyAsync()
    {
        await Element.Locator("table.sf-multi-value").WaitForAsync(new LocatorWaitForOptions
        {
            State = WaitForSelectorState.Attached
        });

        return await FileInput.Or(AddMoreFilesButton).CountAsync() == 0;
    }

    /// <summary>
    /// Adds the files to the ones already in the line, and waits until each of them has its row: the
    /// file is read (or uploaded) before it is added to the entity, so returning earlier would let the
    /// caller save without it.
    /// </summary>
    public async Task AddFilesAsync(params string[] paths)
    {
        if (paths.Length == 0)
            return;

        var before = await CountAsync();

        if (before > 0 && await FileInput.CountAsync() == 0)
            await AddMoreFilesButton.ClickAsync();

        await FileInput.WaitForAsync(new LocatorWaitForOptions
        {
            State = WaitForSelectorState.Attached
        });

        await FileInput.SetInputFilesAsync(paths);

        await Row(before + paths.Length - 1).WaitForAsync(new LocatorWaitForOptions
        {
            State = WaitForSelectorState.Attached
        });
    }

    public async Task RemoveAsync(int index)
    {
        var before = await CountAsync();

        await Row(index).Locator(".sf-line-button.sf-remove").ClickAsync();

        await Row(before - 1).WaitForAsync(new LocatorWaitForOptions
        {
            State = WaitForSelectorState.Detached
        });
    }
}
