using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace MiniVault.Coordinator.Components;

/// <summary>Loads dashboard data and refreshes it when SignalR broadcasts a change.</summary>
public abstract class DashboardPageBase : ComponentBase, IAsyncDisposable
{
    private DotNetObjectReference<DashboardPageBase>? reference;
    private readonly CancellationTokenSource disposal = new();
    private bool subscribed;

    [Inject]
    protected IJSRuntime JS { get; set; } = default!;

    protected abstract Task LoadAsync(CancellationToken cancellationToken);

    protected override Task OnInitializedAsync() => TryLoadAsync();

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender)
        {
            return;
        }

        reference = DotNetObjectReference.Create(this);
        await SafeInvokeAsync("miniVault.subscribe", reference);
        subscribed = true;
        await SafeInvokeAsync("miniVault.refreshIcons");
    }

    [JSInvokable]
    public async Task Refresh()
    {
        if (!await TryLoadAsync())
        {
            return;
        }

        await InvokeAsync(StateHasChanged);
        await SafeInvokeAsync("miniVault.refreshIcons");
    }

    /// <summary>Loads page data; returns false when the page was disposed before or during the load.</summary>
    private async Task<bool> TryLoadAsync()
    {
        if (disposal.IsCancellationRequested)
        {
            return false;
        }

        try
        {
            await LoadAsync(disposal.Token);
            return true;
        }
        catch (OperationCanceledException) when (disposal.IsCancellationRequested)
        {
            return false;
        }
    }

    private async Task SafeInvokeAsync(string identifier, object? argument = null)
    {
        try
        {
            if (argument is null)
            {
                await JS.InvokeVoidAsync(identifier);
            }
            else
            {
                await JS.InvokeVoidAsync(identifier, argument);
            }
        }
        catch (JSDisconnectedException)
        {
            // The circuit is already gone.
        }
        catch (InvalidOperationException)
        {
            // Prerendering has no JS runtime.
        }
    }

    public async ValueTask DisposeAsync()
    {
        await disposal.CancelAsync();

        if (subscribed && reference is not null)
        {
            try
            {
                await JS.InvokeVoidAsync("miniVault.unsubscribe", reference);
            }
            catch (JSDisconnectedException)
            {
                // The circuit is already gone.
            }
        }

        reference?.Dispose();
        disposal.Dispose();
        GC.SuppressFinalize(this);
    }
}